using System;
using System.Collections.Generic;
using Noraneko.ECS.Quests;
using Noraneko.Quests;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace Noraneko.Multiplayer
{
    internal sealed class QuestSnapshotSendState : IComponentData
    {
        public int Revision;
        public int NextRecord;
        public QuestSnapshotRpc[] Records;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    internal partial class ServerQuestSnapshotSystem : SystemBase
    {
        private const int MaxRecordsPerConnectionPerFrame = 16;
        private EntityQuery connections;
        private EntityQuery quests;
        private EntityQuery requests;
        private int capturedRevision;
        private QuestSnapshotRpc[] snapshot = Array.Empty<QuestSnapshotRpc>();

        protected override void OnCreate()
        {
            connections = GetEntityQuery(ComponentType.ReadOnly<NetworkId>(),
                ComponentType.ReadOnly<NetworkStreamConnection>(), ComponentType.Exclude<NetworkStreamRequestDisconnect>());
            quests = GetEntityQuery(ComponentType.ReadOnly<QuestData>(), ComponentType.ReadOnly<QuestNodeProgress>());
            requests = GetEntityQuery(ComponentType.ReadOnly<QuestOperationRpc>(), ComponentType.ReadOnly<ReceiveRpcCommandRequest>());
            RequireForUpdate<QuestRuntimeVersion>();
        }

        protected override void OnUpdate()
        {
            ReceiveRequests();
            var revision = SystemAPI.GetSingleton<QuestRuntimeVersion>().Value;
            if (revision == 0 || connections.IsEmptyIgnoreFilter) return;
            if (capturedRevision != revision)
            {
                snapshot = Collect();
                capturedRevision = revision;
            }
            using var entities = connections.ToEntityArray(Allocator.Temp);
            foreach (var connection in entities)
            {
                QuestSnapshotSendState sent;
                if (EntityManager.HasComponent<QuestSnapshotSendState>(connection))
                    sent = EntityManager.GetComponentObject<QuestSnapshotSendState>(connection);
                else
                {
                    sent = new QuestSnapshotSendState();
                    EntityManager.AddComponentObject(connection, sent);
                }

                if (sent.Records == null && sent.Revision != revision)
                {
                    sent.Revision = revision;
                    sent.NextRecord = 0;
                    sent.Records = snapshot;
                }
                if (sent.Records == null) continue;
                if (sent.Records.Length == 0)
                {
                    GameplayRpc.Send(EntityManager, connection, new QuestSnapshotRpc { Revision = sent.Revision });
                    sent.Records = null;
                    continue;
                }

                var end = Math.Min(sent.Records.Length, sent.NextRecord + MaxRecordsPerConnectionPerFrame);
                for (var i = sent.NextRecord; i < end; i++)
                {
                    var record = sent.Records[i];
                    record.Revision = sent.Revision;
                    record.Index = i;
                    record.Count = sent.Records.Length;
                    GameplayRpc.Send(EntityManager, connection, record);
                }
                sent.NextRecord = end;
                if (end == sent.Records.Length) sent.Records = null;
            }
        }

        private QuestSnapshotRpc[] Collect()
        {
            var records = new List<QuestSnapshotRpc>();
            using var entities = quests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var quest = EntityManager.GetComponentData<QuestData>(entity);
                if (quest.Status == QuestStatus.Available) continue;
                foreach (var node in EntityManager.GetBuffer<QuestNodeProgress>(entity, true))
                {
                    records.Add(new QuestSnapshotRpc
                    {
                        QuestId = quest.QuestId, NodeId = node.NodeId, Progress = node.Progress,
                        TargetCount = node.TargetCount, Status = (byte)quest.Status, NodeStatus = (byte)node.Status
                    });
                }
            }
            return records.ToArray();
        }

        private void ReceiveRequests()
        {
            using var entities = requests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(entity).SourceConnection;
                var request = EntityManager.GetComponentData<QuestOperationRpc>(entity);
                EntityManager.DestroyEntity(entity);
                if (!GameplayRpc.IsConnected(EntityManager, source) ||
                    !EntityManager.HasComponent<NetworkStreamInGame>(source) ||
                    request.QuestId <= 0 || request.Operation > (byte)QuestOperation.Abandon) continue;

                var pending = SystemAPI.GetSingletonBuffer<QuestOperationRequest>();
                if (pending.Length >= 64) continue;
                pending.Add(new QuestOperationRequest { QuestId = request.QuestId, Operation = (QuestOperation)request.Operation });
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    internal partial class ClientQuestSnapshotSystem : SystemBase
    {
        private EntityQuery messages;
        private Entity connection;
        private int revision;
        private QuestSnapshot[] incoming;
        private bool[] received;
        private int count;

        public IReadOnlyList<QuestSnapshot> Records { get; private set; } = Array.Empty<QuestSnapshot>();

        protected override void OnCreate()
        {
            messages = GetEntityQuery(ComponentType.ReadOnly<QuestSnapshotRpc>(), ComponentType.ReadOnly<ReceiveRpcCommandRequest>());
        }

        protected override void OnUpdate()
        {
            if (connection != Entity.Null && !GameplayRpc.IsConnected(EntityManager, connection))
            {
                connection = Entity.Null;
                revision = 0;
                incoming = null;
                received = null;
                Records = Array.Empty<QuestSnapshot>();
            }

            using var entities = messages.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(entity).SourceConnection;
                var record = EntityManager.GetComponentData<QuestSnapshotRpc>(entity);
                EntityManager.DestroyEntity(entity);
                if (!GameplayRpc.IsConnected(EntityManager, source) || record.Revision < revision ||
                    record.Count < 0 || record.Count > QuestDatabase.SnapshotNodeLimit ||
                    (record.Count != 0 && (record.Index < 0 || record.Index >= record.Count))) continue;

                connection = source;
                if (record.Revision > revision)
                {
                    revision = record.Revision;
                    incoming = record.Count == 0 ? null : new QuestSnapshot[record.Count];
                    received = record.Count == 0 ? null : new bool[record.Count];
                    count = 0;
                    if (record.Count == 0) Records = Array.Empty<QuestSnapshot>();
                }

                if (incoming == null || incoming.Length != record.Count || received[record.Index]) continue;
                incoming[record.Index] = new QuestSnapshot(record);
                received[record.Index] = true;
                count++;
                if (count < incoming.Length) continue;

                Records = Array.AsReadOnly(incoming);
                incoming = null;
                received = null;
            }
        }
    }
}
