using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Unity.Collections;
using Noraneko.ECS.Attributes;
using Noraneko.ECS.BehaviorTrees;

namespace Noraneko.ECS.Movement
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(BehaviorTreeSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct UnitMovementSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var playback = state.World.GetExistingSystemManaged<CombatEventPlaybackSystem>();
            state.Dependency = new MoveUnits
            {
                Stream = SystemAPI.GetSingletonEntity<ServerGameplaySignalStream>(),
                Outgoing = playback.CreateCommandBuffer().AsParallelWriter(),
                Listeners = state.GetBufferLookup<UnitEventListener>(true),
                DeltaTime = SystemAPI.Time.DeltaTime,
                Health = state.GetComponentLookup<UnitHealthDefense>(true)
            }.ScheduleParallel(state.Dependency);
            playback.AddJobHandleForProducer(state.Dependency);
        }

        [BurstCompile]
        private partial struct MoveUnits : IJobEntity
        {
            public Entity Stream;
            public EntityCommandBuffer.ParallelWriter Outgoing;
            [ReadOnly] public BufferLookup<UnitEventListener> Listeners;
            public float DeltaTime;
            [ReadOnly] public ComponentLookup<UnitHealthDefense> Health;

            private void Execute(Entity entity, [EntityIndexInQuery] int sortKey, ref LocalTransform transform, in MoveIntent intent, in MoveSpeed speed)
            {
                if (Health.HasComponent(entity) && Health[entity].IsDead != 0) return;
                var displacement = MovementUtility.CalculateDisplacement(intent.Direction, speed.FinalUnitsPerSecond, DeltaTime);
                transform.Position += new float3(displacement, 0f);
                if (!intent.CanTriggerEvent || !Listeners.TryGetBuffer(entity, out var listeners) ||
                    listeners.IsEmpty || math.lengthsq(displacement) <= 0f) return;
                var evt = ServerGameplaySignalUtility.Create(CombatEventType.Move, entity,
                    Entity.Null, math.length(displacement), default);
                evt.Direction = math.normalizesafe(displacement);
                ServerGameplaySignalUtility.Record(Outgoing, sortKey, Stream, evt);
            }
        }
    }
}
