#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Prefabs
{
    [Serializable]
    public sealed class EntityPrefabIdMap
    {
        public const string AssetName = "Assets/Settings/EntityPrefabIds.json";

        [Serializable]
        public sealed class Entry
        {
            public int id;
            public string guid;
            public bool active;
        }

        public int nextId;
        public List<Entry> entries;

        [NonSerialized] private Dictionary<string, Entry> byGuid;
        private static EntityPrefabIdMap bakedMap;
        private static Hash128 bakedHash;

        public static EntityPrefabIdMap Parse(string json)
        {
            var map = JsonUtility.FromJson<EntityPrefabIdMap>(json);
            if (map?.entries == null || map.nextId <= 0)
                throw new InvalidDataException($"实体预制编号表损坏，请恢复 {AssetName}。");

            map.byGuid = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<int>();
            foreach (var entry in map.entries)
            {
                if (entry == null || entry.id <= 0 || entry.id >= map.nextId ||
                    !Guid.TryParseExact(entry.guid, "N", out var guid) || guid == Guid.Empty ||
                    !ids.Add(entry.id) || !map.byGuid.TryAdd(entry.guid, entry))
                    throw new InvalidDataException($"{AssetName} 存在无效或重复的 PrefabId、GUID，或 nextId 已回退。");
            }
            return map;
        }

        public static EntityPrefabIdMap ReadForBake(TextAsset asset)
        {
            if (asset == null) throw new FileNotFoundException(AssetName);
            var hash = AssetDatabase.GetAssetDependencyHash(AssetName);
            if (bakedMap == null || hash != bakedHash)
            {
                bakedMap = Parse(asset.text);
                bakedHash = hash;
            }
            return bakedMap;
        }

        public int FindId(string guid) =>
            !string.IsNullOrEmpty(guid) && byGuid.TryGetValue(guid, out var entry) && entry.active ? entry.id : 0;

        public bool Reconcile(IEnumerable<string> currentGuids)
        {
            var remaining = new SortedSet<string>(currentGuids, StringComparer.OrdinalIgnoreCase);
            var changed = false;
            // Keep retired entries so restoring a .meta restores the original id.
            foreach (var entry in entries)
            {
                var active = remaining.Remove(entry.guid);
                changed |= entry.active != active;
                entry.active = active;
            }
            foreach (var guid in remaining)
            {
                if (!Guid.TryParseExact(guid, "N", out var parsed) || parsed == Guid.Empty)
                    throw new InvalidDataException($"无效的预制体 GUID {guid}。");
                var entry = new Entry { id = nextId, guid = guid, active = true };
                nextId = checked(nextId + 1);
                entries.Add(entry);
                byGuid.Add(guid, entry);
                changed = true;
            }
            return changed;
        }
    }
}
#endif
