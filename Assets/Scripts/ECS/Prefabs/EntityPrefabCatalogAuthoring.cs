using Unity.Entities;
using UnityEngine;
#if UNITY_EDITOR
using Noraneko.Prefabs;
using UnityEditor;
#endif

namespace Noraneko.ECS.Prefabs
{
    public struct BakedEntityPrefab : IBufferElementData
    {
        public int PrefabId;
        public Entity Prefab;
    }

    [DisallowMultipleComponent]
    public sealed class EntityPrefabCatalogAuthoring : MonoBehaviour
    {
#if UNITY_EDITOR
        private sealed class Baker : Baker<EntityPrefabCatalogAuthoring>
        {
            public override void Bake(EntityPrefabCatalogAuthoring authoring)
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(EntityPrefabIdMap.AssetName);
                DependsOn(asset);
                var map = EntityPrefabIdMap.ReadForBake(asset);
                var catalog = AddBuffer<BakedEntityPrefab>(GetEntity(TransformUsageFlags.None));
                foreach (var entry in map.entries)
                {
                    if (!entry.active) continue;
                    var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null || GetComponent<EntityPrefabAuthoring>(prefab) == null)
                        throw new System.InvalidOperationException($"PrefabId {entry.id} 缺少已标记的预制体 {entry.guid}。");
                    catalog.Add(new BakedEntityPrefab
                    {
                        PrefabId = entry.id,
                        Prefab = GetEntity(prefab, TransformUsageFlags.Dynamic)
                    });
                }
            }
        }
#endif
    }
}
