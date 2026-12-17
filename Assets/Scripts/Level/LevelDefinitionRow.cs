using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Levels
{
    public enum LevelType { Fixed, Random }

    [Serializable, GeneratePropertyBag]
    public struct LevelConfig
    {
        public float sceneTime;
        public float durationSeconds;
        public int environmentPresetId;
    }

    [GeneratePropertyBag]
    internal sealed class LevelJsonRecord
    {
        public int id;
        public string sceneId;
        public LevelType levelType;
        public int mapId;
        public LevelConfig config;
        // Missing coordinates must not silently become a valid origin.
        public float3 spawnPosition = new(float.NaN);
        public List<LevelGroupJsonRecord> groups;
        public List<int> questIds;
    }

    [Serializable]
    public sealed class LevelRecord
    {
        public int id;
        public string sceneId;
        public LevelType levelType;
        public int mapId;
        public LevelConfig config;
        public float3 spawnPosition;
        public List<LevelGroupConfig> groups = new();
        public List<int> questIds = new();

        public static LevelRecord Parse(string json, Func<int, LevelGroupConfig> importLegacy = null)
        {
            if (!JsonSerialization.TryFromJson<LevelJsonRecord>(json, out var row, out var result, LevelGroupConfig.JsonParameters)
                || row == null)
                throw new InvalidDataException(result.Exceptions.Concat(result.Errors).FirstOrDefault().Payload?.ToString()
                    ?? "无法解析关卡配置。");

            var record = new LevelRecord
            {
                id = row.id, sceneId = row.sceneId, levelType = row.levelType, mapId = row.mapId, config = row.config,
                spawnPosition = row.spawnPosition, questIds = row.questIds ?? new()
            };
            foreach (var source in row.groups ?? new List<LevelGroupJsonRecord>())
            {
                if (source == null) throw new InvalidDataException("存在空 Group。");
                LevelGroupConfig group;
                if (source.groupDataId > 0)
                {
                    // The editor resolves old placements once. Each receives an independent object graph.
                    group = importLegacy?.Invoke(source.groupDataId)
                        ?? throw new InvalidDataException($"请在关卡编辑器导入并保存旧版 Group #{source.groupDataId}。");
                    group = group.CopyForPlacement(source.groupId, source.offset);
                }
                else if (!LevelGroupConfig.FromRecord(source, out group, out var error))
                    throw new InvalidDataException($"Group #{source.id} 无效。{error}");
                record.groups.Add(group);
            }
            record.Validate();
            return record;
        }

        private void Validate()
        {
            if (levelType != LevelType.Fixed)
                throw new InvalidDataException($"关卡 #{id} 暂不支持随机关卡或未知类型。");
            if (mapId < 0) throw new InvalidDataException($"关卡 #{id} 的手绘地图编号无效。");
            if (id < 1 || string.IsNullOrWhiteSpace(sceneId) || !math.isfinite(config.sceneTime) ||
                !math.isfinite(config.durationSeconds) || config.durationSeconds < 0 || config.durationSeconds > int.MaxValue / 2f)
                throw new InvalidDataException($"关卡 #{id} 的地图或环境配置无效。");
            if (!math.all(math.isfinite(spawnPosition)))
                throw new InvalidDataException($"关卡 #{id} 缺少有效的出生位置。");
            var used = new HashSet<int>();
            foreach (var group in groups)
                if (group.Id < 1 || !used.Add(group.Id) || !math.all(math.isfinite(group.Position)))
                    throw new InvalidDataException($"关卡 #{id} 的 Group #{group.Id} 重复或无效。");
            used.Clear();
            foreach (var quest in questIds)
                if (quest < 1 || !used.Add(quest)) throw new InvalidDataException($"关卡 #{id} 的任务 #{quest} 重复或无效。");
        }

        public string ToJson()
        {
            Validate();
            using var writer = new JsonWriter(Allocator.Temp, new JsonWriterOptions { Minified = true });
            using (writer.WriteObjectScope())
            {
                writer.WriteKeyValue("id", id);
                writer.WriteKeyValue("sceneId", sceneId);
                writer.WriteKeyValue("levelType", (int)levelType);
                writer.WriteKeyValue("mapId", mapId);
                writer.WriteKey("config");
                writer.WriteValueLiteral(JsonUtility.ToJson(config));
                writer.WriteKey("spawnPosition");
                writer.WriteValueLiteral(JsonUtility.ToJson(spawnPosition));
                writer.WriteKey("groups");
                using (writer.WriteArrayScope())
                    foreach (var group in groups) writer.WriteValueLiteral(group.ToJson());
                writer.WriteKey("questIds");
                JsonSerialization.ToJson(writer, questIds, LevelGroupConfig.JsonParameters);
            }
            return writer.ToString();
        }
    }

    public sealed class LevelDefinitionRow : DataRowBase
    {
        private LevelRecord record;
        public override int Id => record.id;
        public string SceneId => record.sceneId;
        public LevelType LevelType => record.levelType;
        public int MapId => record.mapId;
        public LevelConfig Config => record.config;
        public float3 SpawnPosition => record.spawnPosition;
        public IReadOnlyList<int> QuestIds => record.questIds;
        internal IReadOnlyList<LevelGroupConfig> Groups => record.groups;

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            try { record = LevelRecord.Parse(dataRowString); return true; }
            catch (InvalidDataException e) { Debug.LogError(e.Message); return false; }
        }
    }
}
