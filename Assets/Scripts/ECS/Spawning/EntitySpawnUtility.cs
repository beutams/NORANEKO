using Noraneko.ECS.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Noraneko.ECS.Spawning
{
    public static class EntitySpawnUtility
    {
        // The returned entity is deferred. Use it only for subsequent commands in the same ECB.
        public static bool TryInstantiate(in EntityPrefabRegistry registry,
            in ComponentLookup<LocalTransform> transforms, EntityCommandBuffer.ParallelWriter commands,
            int sortKey, int prefabId, float3 position, out Entity instance)
        {
            instance = Entity.Null;
            return EntityPrefabUtility.TryGetPrefab(in registry, prefabId, out var prefab) &&
                   TryInstantiate(prefab, in transforms, commands, sortKey, position, out instance);
        }

        // Type-specific spawners can validate a resolved prefab before recording any commands.
        internal static bool TryInstantiate(Entity prefab, in ComponentLookup<LocalTransform> transforms,
            EntityCommandBuffer.ParallelWriter commands, int sortKey, float3 position, out Entity instance)
        {
            instance = Entity.Null;
            if (!math.all(math.isfinite(position)) || !transforms.TryGetComponent(prefab, out var transform))
                return false;

            transform.Position = position;
            instance = commands.Instantiate(sortKey, prefab);
            commands.SetComponent(sortKey, instance, transform);
            return true;
        }
    }
}
