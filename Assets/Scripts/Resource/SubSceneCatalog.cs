using System;
using Unity.Entities.Serialization;
using UnityEngine;

namespace Noraneko.Resource
{
    public sealed class SubSceneCatalog : ScriptableObject
    {
        public const string AssetName = "Assets/Settings/SubSceneCatalog.asset";

        [Serializable]
        private struct Entry
        {
            public string id;
            public EntitySceneReference reference;
        }

        [SerializeField] private string initialSceneId;
        [SerializeField] private Entry[] scenes = Array.Empty<Entry>();

        public string InitialSceneId => initialSceneId;

        public bool TryGetScene(string sceneId, out EntitySceneReference reference)
        {
            reference = default;
            if (string.IsNullOrWhiteSpace(sceneId)) return false;

            foreach (var entry in scenes)
            {
                if (!string.Equals(entry.id, sceneId, StringComparison.Ordinal)) continue;

                reference = entry.reference;
                return reference.IsReferenceValid;
            }

            return false;
        }
    }
}
