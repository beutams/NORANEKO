using Noraneko.Animations;
using Noraneko.ECS.Animations;
using Noraneko.ECS.Death;
using Noraneko.ECS.Prefabs;
using Noraneko.ECS.UnitQuery;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace Noraneko.ECS.Spawning
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup))]
    [UpdateAfter(typeof(UnitSpawnCommandBufferSystem))]
    [UpdateBefore(typeof(UnitDeathProcessingSystem))]
    public partial struct UnitSpawnSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<UnitSpawnRequest>();
            state.RequireForUpdate<EntityPrefabRegistry>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var requests = SystemAPI.GetSingletonBuffer<UnitSpawnRequest>();
            if (requests.IsEmpty) return;

            using var commands = new EntityCommandBuffer(Allocator.TempJob);
            var job = new SpawnJob
            {
                Requests = requests.AsNativeArray(),
                Registry = SystemAPI.GetSingleton<EntityPrefabRegistry>(),
                Identities = state.GetComponentLookup<UnitIdentity>(true),
                Transforms = state.GetComponentLookup<LocalTransform>(true),
                Animations = state.GetComponentLookup<AnimationComponent>(true),
                Commands = commands.AsParallelWriter()
            };
            state.Dependency = job.Schedule(requests.Length, 32, state.Dependency);
            state.Dependency.Complete();

            // Playback changes archetypes and invalidates the request buffer's current handle.
            requests.Clear();
            commands.Playback(state.EntityManager);
        }

        [BurstCompile]
        private struct SpawnJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<UnitSpawnRequest> Requests;
            [ReadOnly] public EntityPrefabRegistry Registry;
            [ReadOnly] public ComponentLookup<UnitIdentity> Identities;
            [ReadOnly] public ComponentLookup<LocalTransform> Transforms;
            [ReadOnly] public ComponentLookup<AnimationComponent> Animations;
            public EntityCommandBuffer.ParallelWriter Commands;

            public void Execute(int index)
            {
                var request = Requests[index];
                if (!math.all(math.isfinite(request.Facing)) ||
                    !EntityPrefabUtility.TryGetPrefab(in Registry, request.PrefabId, out var prefab) ||
                    !Identities.HasComponent(prefab) ||
                    !EntitySpawnUtility.TryInstantiate(prefab, in Transforms, Commands, index,
                        request.Position, out var instance)) return;

                if (!math.any(request.Facing != float2.zero) ||
                    !Animations.TryGetComponent(prefab, out var animation)) return;

                AnimationAuthoring.SetFacing(ref animation, request.Facing);
                if (math.abs(animation.Facing.x) > 0.0001f)
                    animation.LastTwoDirectionFacing = animation.Facing.x < 0
                        ? AnimationFacing.Left : AnimationFacing.Right;
                Commands.SetComponent(index, instance, animation);
            }
        }
    }
}
