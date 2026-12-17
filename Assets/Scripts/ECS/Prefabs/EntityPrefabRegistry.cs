using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Prefabs
{
    public struct EntityPrefabRegistry : IComponentData
    {
        public NativeHashMap<int, Entity>.ReadOnly Prefabs;
    }

    public static class EntityPrefabUtility
    {
        public static bool TryGetPrefab(in EntityPrefabRegistry registry, int prefabId, out Entity prefab)
        {
            if (prefabId > 0 && registry.Prefabs.IsCreated)
                return registry.Prefabs.TryGetValue(prefabId, out prefab);

            prefab = Entity.Null;
            return false;
        }
    }
}
