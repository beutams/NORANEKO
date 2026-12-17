using System;
using System.Collections.Generic;
using Noraneko.ECS.Quests;
using Noraneko.Multiplayer;
using Noraneko.Worlds;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.Quests
{
    public readonly struct QuestSnapshot
    {
        public readonly int QuestId;
        public readonly FixedString64Bytes NodeId;
        public readonly int Progress;
        public readonly int TargetCount;
        public readonly QuestStatus Status;
        public readonly QuestNodeStatus NodeStatus;

        internal QuestSnapshot(QuestSnapshotRpc record)
        {
            QuestId = record.QuestId;
            NodeId = record.NodeId;
            Progress = record.Progress;
            TargetCount = record.TargetCount;
            Status = (QuestStatus)record.Status;
            NodeStatus = (QuestNodeStatus)record.NodeStatus;
        }

        public static IReadOnlyList<QuestSnapshot> Read()
        {
            var world = GameEntry.GetComponent<WorldComponent>()?.ClientWorld;
            return world is { IsCreated: true }
                ? world.GetExistingSystemManaged<ClientQuestSnapshotSystem>()?.Records ?? Array.Empty<QuestSnapshot>()
                : Array.Empty<QuestSnapshot>();
        }

        public static bool Submit(int questId, QuestOperation operation)
        {
            if (questId <= 0 || (operation != QuestOperation.Accept && operation != QuestOperation.Abandon))
                return false;
            var world = GameEntry.GetComponent<WorldComponent>()?.ClientWorld;
            if (world is not { IsCreated: true }) return false;
            var manager = world.EntityManager;
            using var connections = manager.CreateEntityQuery(ComponentType.ReadOnly<NetworkId>(),
                ComponentType.ReadOnly<NetworkStreamInGame>(), ComponentType.ReadOnly<NetworkStreamConnection>());
            if (!connections.TryGetSingletonEntity<NetworkId>(out var connection) || !GameplayRpc.IsConnected(manager, connection))
                return false;
            GameplayRpc.Send(manager, connection, new QuestOperationRpc { QuestId = questId, Operation = (byte)operation });
            return true;
        }
    }

    internal struct QuestSnapshotRpc : IRpcCommand
    {
        public int Revision;
        public int Index;
        public int Count;
        public int QuestId;
        public FixedString64Bytes NodeId;
        public int Progress;
        public int TargetCount;
        public byte Status;
        public byte NodeStatus;
    }

    internal struct QuestOperationRpc : IRpcCommand
    {
        public int QuestId;
        public byte Operation;
    }
}
