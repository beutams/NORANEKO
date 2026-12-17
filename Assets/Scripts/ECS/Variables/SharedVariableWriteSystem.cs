using Noraneko.ECS.Death;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderFirst = true)]
    public sealed partial class SharedVariableCommandBufferSystem : EntityCommandBufferSystem
    {
        public unsafe struct Singleton : IComponentData, IECBSingleton
        {
            private UnsafeList<EntityCommandBuffer>* pending;
            private AllocatorManager.AllocatorHandle allocator;

            public EntityCommandBuffer CreateCommandBuffer(WorldUnmanaged world) =>
                EntityCommandBufferSystem.CreateCommandBuffer(ref *pending, allocator, world);

            public void SetPendingBufferList(ref UnsafeList<EntityCommandBuffer> buffers) =>
                pending = (UnsafeList<EntityCommandBuffer>*)UnsafeUtility.AddressOf(ref buffers);

            public void SetAllocator(Allocator value) => allocator = value;
            public void SetAllocator(AllocatorManager.AllocatorHandle value) => allocator = value;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            this.RegisterSingleton<Singleton>(ref PendingBuffers, World.Unmanaged);
        }
    }

    [BurstCompile]
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup))]
    [UpdateAfter(typeof(SharedVariableCommandBufferSystem))]
    [UpdateBefore(typeof(UnitDeathProcessingSystem))]
    public partial struct SharedVariableWriteSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state) =>
            state.Dependency = new ApplyJob().ScheduleParallel(state.Dependency);

        [BurstCompile]
        private partial struct ApplyJob : IJobEntity
        {
            private void Execute(ref DynamicBuffer<SharedVariable> variables,
                ref DynamicBuffer<SharedVariableWriteRequest> requests)
            {
                if (requests.IsEmpty) return;
                var values = variables.Reinterpret<UnitVariable>();
                for (var i = 0; i < requests.Length; i++)
                {
                    var request = requests[i];
                    UnitVariableUtility.Set(values, request.Key, request.Value, request.Operation);
                }
                requests.Clear();
            }
        }
    }
}
