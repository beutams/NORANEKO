using Unity.Entities;
using UnityEngine;
#if UNITY_EDITOR
using Noraneko.Prefabs;
using UnityEditor;
#endif

namespace Noraneko.ECS.Prefabs
{
    public struct EntityPrefabId : IComponentData
    {
        public int Value;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(EntityPrefabAuthoring))]
    public sealed class EntityPrefabAuthoring : MonoBehaviour
    {
#if UNITY_EDITOR
        public static string GetPrefabGuid(GameObject root)
        {
            var path = AssetDatabase.GetAssetPath(root);
            if (string.IsNullOrEmpty(path))
                path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
            if (string.IsNullOrEmpty(path))
                path = AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(root));
            return AssetDatabase.AssetPathToGUID(path);
        }

        private sealed class Baker : Baker<EntityPrefabAuthoring>
        {
            public override void Bake(EntityPrefabAuthoring authoring)
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(EntityPrefabIdMap.AssetName);
                DependsOn(asset);
                var id = EntityPrefabIdMap.ReadForBake(asset).FindId(GetPrefabGuid(authoring.gameObject));
                if (id <= 0)
                {
                    Debug.LogError($"预制体 {authoring.name} 未登记，请检查 Assets/Prefab 下的根节点和编号表。", authoring);
                    return;
                }
                AddComponent(GetEntity(TransformUsageFlags.Dynamic), new EntityPrefabId { Value = id });
            }
        }
#endif
    }
}
