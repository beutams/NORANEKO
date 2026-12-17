using System;
using System.Collections.Generic;
using Noraneko.Prefabs.Editor;
using Unity.Scenes.Editor;
using UnityEditor;
using UnityEditor.Build;
using Hash128 = Unity.Entities.Hash128;

namespace Noraneko.Resource.Editor
{
    public sealed class SubSceneBuildRegistration : IEntitySceneBuildAdditions
    {
        public HashSet<Hash128> RegisterAdditionalEntityScenesToBuild()
        {
            EntityPrefabCollector.ValidateForBuild();
            var catalog = AssetDatabase.LoadAssetAtPath<SubSceneCatalog>(SubSceneCatalog.AssetName);
            if (catalog == null || !catalog.TryGetScene(catalog.InitialSceneId, out _))
                throw new BuildFailedException("子场景目录缺少有效的初始地图。");
            if (!catalog.TryGetScene(Noraneko.ECS.Prefabs.EntityPrefabRuntimeSetup.SceneId, out _))
                throw new BuildFailedException("子场景目录缺少 EntityPrefabs 公共子场景。");

            using var serializedCatalog = new SerializedObject(catalog);
            var entries = serializedCatalog.FindProperty("scenes");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var sceneGuids = new HashSet<Hash128>();
            for (var index = 0; index < entries.arraySize; index++)
            {
                var entry = entries.GetArrayElementAtIndex(index);
                var id = entry.FindPropertyRelative("id").stringValue;
                if (!ids.Add(id) || !catalog.TryGetScene(id, out _))
                    throw new BuildFailedException($"子场景目录的条目“{id}”重复或无效。");

                var guid = ReadSceneGuid(entry);
                if (!sceneGuids.Add(guid))
                    throw new BuildFailedException($"子场景“{id}”引用了目录中已登记的地图。");
            }

            return sceneGuids;
        }

        // Keep the scene picker and build registration on the same EntitySceneReference layout.
        internal static Hash128 ReadSceneGuid(SerializedProperty entry)
        {
            var value = entry.FindPropertyRelative("reference.Id.GlobalId.AssetGUID.Value");
            if (value == null)
                throw new BuildFailedException($"无法读取子场景“{entry.FindPropertyRelative("id").stringValue}”的 GUID。");
            return new Hash128(
                (uint)value.FindPropertyRelative("x").longValue,
                (uint)value.FindPropertyRelative("y").longValue,
                (uint)value.FindPropertyRelative("z").longValue,
                (uint)value.FindPropertyRelative("w").longValue);
        }
    }
}
