using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Noraneko.Animations.Editor
{
    internal static class AnimationSetTable
    {
        private const string NextId = "# AnimationSetNextId: ";

        public static string Read() => File.ReadAllText(AnimationSetData.AssetName);

        public static List<AnimationSetData> Parse(string text, out int nextId)
        {
            nextId = 1;
            var rows = new List<AnimationSetData>();
            var ids = new HashSet<int>();
            using var reader = new StringReader(text);
            while (reader.ReadLine() is string line)
            {
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(NextId, StringComparison.Ordinal))
                {
                    if (!int.TryParse(line.Substring(NextId.Length), out var id) || id < 1)
                        throw new FormatException("动画集下一 ID 无效。");
                    nextId = Math.Max(id, nextId);
                }
                if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                var row = JsonUtility.FromJson<AnimationSetData>(line);
                if (row == null || row.Id <= 0 || !ids.Add(row.Id))
                    throw new FormatException("动画集 ID 无效或重复。");
                nextId = Math.Max(nextId, checked(row.Id + 1));
                rows.Add(row);
            }
            return rows;
        }

        public static string Serialize(IEnumerable<AnimationSetData> sets, int nextId)
        {
            var output = new StringBuilder("# GF DataTable - Animation sets\n");
            output.Append(NextId).Append(nextId).Append('\n');
            foreach (var set in sets.OrderBy(s => s.Id))
                output.Append(JsonUtility.ToJson(set)).Append('\n');
            return output.ToString();
        }
    }
}
