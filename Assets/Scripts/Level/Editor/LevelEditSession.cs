using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    // Transient Undo target. The only persisted data is the GF table, never a Unity asset.
    internal sealed class LevelEditSession : ScriptableObject
    {
        private const string Path = "Assets/Settings/Levels.txt";
        private const string LegacyPath = "Assets/Settings/LevelGroups.txt";
        public List<LevelRecord> levels = new();
        public List<MapRecord> paintedMaps = new();
        [SerializeField] private List<string> mapHeaders = new();
        [SerializeField] private List<string> headers = new();
        [SerializeField] internal int revision;
        public bool Migrated { get; private set; }

        internal static void CheckChatUnused(int id)
        {
            void Check(LevelRecord level)
            {
                foreach (var group in level.groups)
                foreach (var npc in group.Objects.OfType<NpcNodeConfig>())
                    if (npc.chatIds.Contains(id))
                        throw new InvalidOperationException($"Chat #{id} 仍被关卡 #{level.id} 的 Group #{group.Id} / NPC #{npc.id} 引用，请先解除关联并保存。");
            }
            foreach (var draft in Resources.FindObjectsOfTypeAll<LevelEditSession>())
                foreach (var level in draft.levels) Check(level);
            if (!File.Exists(Path)) return;
            foreach (var line in File.ReadLines(Path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                Check(LevelRecord.Parse(line));
            }
        }

        internal string Read(out string originalMaps)
        {
            var content = File.ReadAllText(Path);
            var next = new List<LevelRecord>();
            var comments = new List<string>();
            Dictionary<int, LevelGroupConfig> legacy = null;
            LevelGroupConfig Import(int id)
            {
                if (legacy == null)
                {
                    legacy = new();
                    foreach (var line in File.ReadLines(LegacyPath))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        if (!LevelGroupConfig.TryParse(line, out var group, out var error)) throw new InvalidDataException(error);
                        legacy.Add(group.Id, group);
                    }
                }
                return legacy.TryGetValue(id, out var value) ? value : null;
            }

            using var reader = new StringReader(content);
            while (reader.ReadLine() is string row)
            {
                if (string.IsNullOrWhiteSpace(row)) continue;
                if (row.StartsWith("#", StringComparison.Ordinal)) comments.Add(row);
                else next.Add(LevelRecord.Parse(row, Import));
            }
            originalMaps = ReadMaps();
            Undo.ClearUndo(this);
            Migrated = legacy != null;
            levels = next;
            headers = comments;
            revision = 0;
            return content;
        }

        internal string ReadMaps()
        {
            var nextMaps = new List<MapRecord>();
            var nextHeaders = new List<string>();
            var ids = new HashSet<int>();
            var mapText = File.ReadAllText(MapDataRow.AssetName);
            using var mapReader = new StringReader(mapText);
            while (mapReader.ReadLine() is string line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.StartsWith("#", StringComparison.Ordinal)) { nextHeaders.Add(line); continue; }
                var map = MapRecord.Parse(line);
                if (!ids.Add(map.id)) throw new InvalidDataException($"重复的地图或片段 ID #{map.id}。");
                nextMaps.Add(map);
            }
            paintedMaps = nextMaps;
            mapHeaders = nextHeaders;
            return mapText;
        }

        internal string Write(string originalContent, ref string originalMaps, IReadOnlyDictionary<string, string> maps, IEnumerable<int> quests,
            IEnumerable<int> chats)
        {
            if (levels.Count == 0) throw new InvalidDataException("请至少保留一个关卡。");
            var ids = new HashSet<int>();
            var tasks = new HashSet<int>(quests);
            var chatIds = new HashSet<int>(chats);
            var lines = new List<string>(headers);
            var mapLines = new List<string>(mapHeaders);
            var idsByMap = new HashSet<int>();
            foreach (var map in paintedMaps)
            {
                if (!idsByMap.Add(map.id)) throw new InvalidDataException($"重复的地图或片段 ID #{map.id}。");
                var line = map.ToJson();
                var copy = MapRecord.Parse(line);
                if (copy.layers.Count != map.layers.Count || copy.layers.Where((l, i) =>
                    !l.cells.SequenceEqual(map.layers[i].cells)).Any())
                    throw new InvalidDataException($"地图 #{map.id} 无法完整读回。");
                mapLines.Add(line);
            }
            foreach (var level in levels)
            {
                if (level.mapId != 0 && !paintedMaps.Any(m => m.id == level.mapId && !m.fragment))
                    throw new InvalidDataException($"关卡 #{level.id} 引用了无效的手绘地图 #{level.mapId}。");
                if (!ids.Add(level.id)) throw new InvalidDataException($"重复的关卡 ID #{level.id}。");
                if (string.IsNullOrEmpty(level.sceneId) || !maps.ContainsKey(level.sceneId))
                    throw new InvalidDataException($"关卡 #{level.id} 必须选择已登记的地图。");
                foreach (var id in level.questIds)
                    if (!tasks.Contains(id)) throw new InvalidDataException($"关卡 #{level.id} 的任务 #{id} 不存在。");
                foreach (var group in level.groups)
                foreach (var npc in group.Objects.OfType<NpcNodeConfig>())
                foreach (var id in npc.chatIds)
                    if (!chatIds.Contains(id))
                        throw new InvalidDataException($"关卡 #{level.id} 的 Group #{group.Id} 中，NPC #{npc.id} 引用了不存在的 Chat #{id}。");
                var json = level.ToJson();
                var check = LevelRecord.Parse(json);
                if (check.mapId != level.mapId || check.levelType != level.levelType ||
                    check.groups.Count != level.groups.Count || check.groups.Where((g, i) =>
                        g.Objects.Count != level.groups[i].Objects.Count).Any())
                    throw new InvalidDataException($"关卡 #{level.id} 的组内数据无法完整读回。");
                for (var i = 0; i < level.groups.Count; i++)
                    foreach (var npc in level.groups[i].Objects.OfType<NpcNodeConfig>())
                        if (check.groups[i].FindObject(npc.id) is not NpcNodeConfig copy || !copy.chatIds.SequenceEqual(npc.chatIds))
                            throw new InvalidDataException($"关卡 #{level.id} 中 NPC #{npc.id} 的 Chat 列表无法完整读回。");
                lines.Add(json);
            }
            var content = string.Join("\n", lines) + "\n";
            var mapContent = string.Join("\n", mapLines) + "\n";
            var temp = $"Assets/Settings/.Levels.{Guid.NewGuid():N}.tmp";
            var mapTemp = temp + ".maps";
            var backup = temp + ".bak";
            var changedMaps = originalMaps != mapContent;
            try
            {
                File.WriteAllText(temp, content, new UTF8Encoding(false));
                if (changedMaps) File.WriteAllText(mapTemp, mapContent, new UTF8Encoding(false));
                if (File.ReadAllText(Path) != originalContent) throw new IOException("关卡表已在外部更改。请重新读取后再保存。");
                if (File.ReadAllText(MapDataRow.AssetName) != originalMaps)
                    throw new IOException("地图表已在外部更改。请重新读取后再保存。");
                if (changedMaps) File.Replace(mapTemp, MapDataRow.AssetName, backup);
                try { if (originalContent != content) File.Replace(temp, Path, null); }
                catch
                {
                    if (changedMaps) File.Replace(backup, MapDataRow.AssetName, null);
                    throw;
                }
                originalMaps = mapContent;
                if (changedMaps) File.Delete(backup);
                Migrated = false;
                if (changedMaps) AssetDatabase.ImportAsset(MapDataRow.AssetName);
                if (originalContent != content) AssetDatabase.ImportAsset(Path);
                return content;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(mapTemp)) File.Delete(mapTemp);
            }
        }
    }
}
