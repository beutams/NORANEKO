using Noraneko.Levels;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace Noraneko.Multiplayer
{
    internal static class GameplayRpc
    {
        public static void Send<T>(EntityManager manager, Entity target, T message) where T : unmanaged, IRpcCommand
        {
            var rpc = manager.CreateEntity(typeof(T), typeof(SendRpcCommandRequest));
            manager.SetComponentData(rpc, message);
            manager.SetComponentData(rpc, new SendRpcCommandRequest { TargetConnection = target });
        }

        public static bool IsConnected(EntityManager manager, Entity entity) =>
            manager.Exists(entity) && manager.HasComponent<NetworkId>(entity) &&
            manager.HasComponent<NetworkStreamConnection>(entity) &&
            !manager.HasComponent<NetworkStreamRequestDisconnect>(entity);
    }

    internal struct LastLevelSnapshot : IComponentData
    {
        public LevelSnapshotRpc Value;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    internal partial class ServerLevelSnapshotSystem : SystemBase
    {
        private EntityQuery connections;
        private ulong sequence;

        protected override void OnCreate()
        {
            connections = GetEntityQuery(ComponentType.ReadOnly<NetworkId>(),
                ComponentType.ReadOnly<NetworkStreamConnection>(), ComponentType.Exclude<NetworkStreamRequestDisconnect>());
        }

        protected override void OnUpdate()
        {
            if (connections.IsEmptyIgnoreFilter) return;
            var current = new LevelSnapshotRpc { RemainingTime = -1 };
            if (SystemAPI.TryGetSingleton<LevelRuntimeState>(out var level))
            {
                current.LevelId = level.LevelId;
                current.InstanceId = level.InstanceId;
                current.Phase = (byte)level.Phase;
                if (level.RemainingSeconds >= 0f) current.RemainingTime = (int)math.ceil(level.RemainingSeconds);
            }

            current.Sequence = ++sequence;
            using var entities = connections.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                if (EntityManager.HasComponent<LastLevelSnapshot>(entity))
                {
                    var last = EntityManager.GetComponentData<LastLevelSnapshot>(entity).Value;
                    if (last.LevelId == current.LevelId && last.InstanceId == current.InstanceId &&
                        last.Phase == current.Phase && last.RemainingTime == current.RemainingTime) continue;
                }
                else EntityManager.AddComponent<LastLevelSnapshot>(entity);

                GameplayRpc.Send(EntityManager, entity, current);
                EntityManager.SetComponentData(entity, new LastLevelSnapshot { Value = current });
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    internal partial class ClientLevelSnapshotSystem : SystemBase
    {
        private EntityQuery messages;
        private Entity connection;
        private ulong lastSequence;

        public LevelSnapshot? Current { get; private set; }

        protected override void OnCreate()
        {
            messages = GetEntityQuery(ComponentType.ReadOnly<LevelSnapshotRpc>(), ComponentType.ReadOnly<ReceiveRpcCommandRequest>());
        }

        protected override void OnUpdate()
        {
            if (!GameplayRpc.IsConnected(EntityManager, connection))
            {
                Current = null;
                connection = Entity.Null;
                lastSequence = 0;
            }

            using var entities = messages.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(entity).SourceConnection;
                var value = EntityManager.GetComponentData<LevelSnapshotRpc>(entity);
                EntityManager.DestroyEntity(entity);
                if (!GameplayRpc.IsConnected(EntityManager, source) || value.Sequence <= lastSequence) continue;
                lastSequence = value.Sequence;
                connection = source;
                Current = value.LevelId > 0 ? new LevelSnapshot(value) : null;
            }
        }
    }
}
