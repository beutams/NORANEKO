using Noraneko.ECS.Attributes;
using Noraneko.ECS.Buffs;
using Noraneko.ECS.Prefabs;
using Noraneko.ECS.UnitQuery;
using Noraneko.Levels;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Death
{
    // The settlement system records the source only for a lethal hit.
    public struct UnitDeathSource : IComponentData
    {
        public Entity Killer;
        public bool CanTriggerEvent;
        public CombatEventContext Event;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(BuffTriggerSystem))]
    public sealed partial class UnitDeathPlaybackSystem : EntityCommandBufferSystem { }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderLast = true)]
    public partial struct UnitDeathProcessingSystem : ISystem
    {
        private EntityQuery units;
        private NativeList<EnemyKilled> confirmedKills;

        public void OnCreate(ref SystemState state)
        {
            units = state.GetEntityQuery(ComponentType.ReadWrite<UnitHealthDefense>());
            confirmedKills = new NativeList<EnemyKilled>(16, Allocator.Persistent);
            state.RequireForUpdate(units);
            state.RequireForUpdate<ServerGameplayEventStream>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var unitCount = units.CalculateEntityCount();
            confirmedKills.Clear();
            if (confirmedKills.Capacity < unitCount) confirmedKills.Capacity = unitCount;

            var playback = state.World.GetExistingSystemManaged<UnitDeathPlaybackSystem>();
            var commands = playback.CreateCommandBuffer();
            var events = state.World.GetExistingSystemManaged<CombatEventPlaybackSystem>();
            var levelId = SystemAPI.TryGetSingleton<LevelWorldState>(out var level)
                ? level.InstanceId : 0;
            var job = new ConfirmDeathsJob
            {
                Sources = state.GetComponentLookup<UnitDeathSource>(true),
                Signals = events.CreateCommandBuffer().AsParallelWriter(),
                SignalStream = SystemAPI.GetSingletonEntity<ServerGameplaySignalStream>(),
                Identities = state.GetComponentLookup<UnitIdentity>(true),
                PrefabIds = state.GetComponentLookup<EntityPrefabId>(true),
                Kills = confirmedKills.AsParallelWriter(),
                Commands = commands.AsParallelWriter(),
                LevelInstanceId = levelId
            };
            state.Dependency = job.ScheduleParallel(units, state.Dependency);
            state.Dependency.Complete();

            var stream = SystemAPI.GetSingletonEntity<ServerGameplayEventStream>();
            for (var i = 0; i < confirmedKills.Length; i++)
                ServerGameplayEvents.Publish(state.EntityManager, stream, confirmedKills[i]);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (confirmedKills.IsCreated) confirmedKills.Dispose();
        }

        [BurstCompile]
        private partial struct ConfirmDeathsJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<UnitDeathSource> Sources;
            public EntityCommandBuffer.ParallelWriter Signals;
            public Entity SignalStream;
            [ReadOnly] public ComponentLookup<UnitIdentity> Identities;
            [ReadOnly] public ComponentLookup<EntityPrefabId> PrefabIds;
            public NativeList<EnemyKilled>.ParallelWriter Kills;
            public EntityCommandBuffer.ParallelWriter Commands;
            public int LevelInstanceId;

            private void Execute(Entity entity, [EntityIndexInQuery] int sortKey,
                ref UnitHealthDefense health)
            {
                if (health.IsDead != 0 || health.CurrentHealth > 0f) return;

                health.CurrentHealth = 0f;
                health.IsDead = 1;
                Sources.TryGetComponent(entity, out var source);
                if (source.CanTriggerEvent)
                {
                    var evt = ServerGameplaySignalUtility.Create(CombatEventType.Kill,
                        source.Killer, entity, 0, in source.Event);
                    ServerGameplaySignalUtility.Record(Signals, sortKey, SignalStream, evt);
                }

                if (Identities.HasComponent(entity) && Identities[entity].Kind == UnitIdentityKind.Enemy)
                {
                    Kills.AddNoResize(new EnemyKilled
                    {
                        LevelInstanceId = LevelInstanceId,
                        GroupId = 0,
                        PrefabId = PrefabIds.HasComponent(entity) ? PrefabIds[entity].Value : 0,
                        Killer = source.Killer
                    });
                }

                if (health.DeathPolicy != UnitDeathPolicy.Keep)
                    Commands.DestroyEntity(sortKey, entity);
            }
        }
    }
}
