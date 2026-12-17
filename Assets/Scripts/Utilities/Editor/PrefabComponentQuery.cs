using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Utilities.Editor
{
    public readonly struct PrefabComponentMatch<T> where T : Component
    {
        public string Guid { get; }
        public string AssetPath { get; }
        public GameObject Prefab { get; }
        public T Component { get; }

        internal PrefabComponentMatch(string guid, string assetPath, GameObject prefab, T component)
        {
            Guid = guid;
            AssetPath = assetPath;
            Prefab = prefab;
            Component = component;
        }
    }

    public static class PrefabComponentQuery
    {
        public static IReadOnlyList<T> GetComponents<T>(GameObject prefab) where T : Component
        {
            if (prefab == null) return Array.Empty<T>();

            var components = new List<T>();
            prefab.GetComponents(components);
            components.RemoveAll(component => component == null);
            return components;
        }

        public static IReadOnlyList<PrefabComponentMatch<T>> Find<T>(string folder) where T : Component
        {
            folder = folder?.Trim().Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                return Array.Empty<PrefabComponentMatch<T>>();

            var matches = new List<PrefabComponentMatch<T>>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null && prefab.TryGetComponent<T>(out var component))
                    matches.Add(new PrefabComponentMatch<T>(guid, path, prefab, component));
            }
            matches.Sort((left, right) => StringComparer.Ordinal.Compare(left.AssetPath, right.AssetPath));
            return matches;
        }
    }
}
