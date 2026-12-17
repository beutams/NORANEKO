using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace Noraneko.ECS.Spawning
{
    // Play producer commands before the spawn job reads this tick's requests.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderFirst = true)]
    public sealed partial class UnitSpawnCommandBufferSystem : EntityCommandBufferSystem
    {
        private Entity requests;

        public unsafe struct Singleton : IComponentData, IECBSingleton
        {
            private UnsafeList<EntityCommandBuffer>* pending;
            private AllocatorManager.AllocatorHandle allocator;
            internal Entity Stream;

            // Obtain this singleton via SystemAPI in the producer system, once per scheduled job.
            public UnitSpawnWriter CreateWriter(WorldUnmanaged world)
            {
                var commands = EntityCommandBufferSystem.CreateCommandBuffer(ref *pending, allocator, world);
                return new UnitSpawnWriter(Stream, commands.AsParallelWriter());
            }

            public void SetPendingBufferList(ref UnsafeList<EntityCommandBuffer> buffers) =>
                pending = (UnsafeList<EntityCommandBuffer>*)UnsafeUtility.AddressOf(ref buffers);

            public void SetAllocator(Allocator value) => allocator = value;
            public void SetAllocator(AllocatorManager.AllocatorHandle value) => allocator = value;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            requests = EntityManager.CreateEntity(typeof(UnitSpawnRequest));
            EntityManager.SetName(requests, "Unit Spawn Requests");
            this.RegisterSingleton<Singleton>(ref PendingBuffers, World.Unmanaged);
            EntityManager.GetComponentDataRW<Singleton>(SystemHandle).ValueRW.Stream = requests;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (EntityManager.Exists(requests)) EntityManager.DestroyEntity(requests);
        }
    }
}
