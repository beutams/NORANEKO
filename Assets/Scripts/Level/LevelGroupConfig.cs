using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;


namespace Noraneko.Levels
{
    public enum LevelEntryKind { Npc, Monster, Mechanism, Trigger, Area, Obstacle }
    public enum LevelPointKind { Spawn, Teleport, Move }
    public enum LevelNodeKind { Trigger, Condition, Action }

    public struct LevelGroupBlob
    {
        public BlobArray<LevelGroupObject> Objects;
        public BlobArray<LevelGroupEntry> Entries;
        public BlobArray<LevelGroupPoint> Points;
        public BlobArray<LevelGraphNode> Nodes;
        public BlobArray<LevelGraphEdge> Edges;
    }

    public struct LevelGroupObject
    {
        public int Id;
        public LevelEntryKind Kind;
        public float3 Position;
        public float RotationDegrees;
        public int DefinitionId;
        public int PrefabId => Kind == LevelEntryKind.Monster ? DefinitionId : 0;
        public BlobArray<int> ChatIds;
        public bool InitiallyEnabled;
        public LevelGroupShape Shape;
        public BlobString AreaType;
        public BlobArray<int> TriggerNodeIds;
        public BlobString TriggerEvent;
        public BlobString TargetFilter;
        public LevelTriggerRepeatMode RepeatMode;
    }

    [Serializable, GeneratePropertyBag]
    public struct LevelGroupEntry
    {
        public int id;
        public LevelEntryKind kind;
        public int definitionId;
        public int pointId;
    }

    [Serializable, GeneratePropertyBag]
    public struct LevelGroupPoint
    {
        public int id;
        public LevelPointKind kind;
        public float3 position;
        public float rotationDegrees;
    }

    [Serializable, GeneratePropertyBag]
    public struct LevelGraphNode
    {
        public int id;
        public LevelNodeKind kind;
        public int entryId;
        public int pointId;
    }

    [Serializable, GeneratePropertyBag]
    public struct LevelGraphEdge
    {
        public int fromId;
        public int toId;
    }

    [Serializable]
    public sealed class LevelGroupConfig
    {
        internal static readonly JsonSerializationParameters JsonParameters = new()
        {
            Minified = true,
            DisableSerializedReferences = true,
            UserDefinedAdapters = new List<IJsonAdapter> { new GroupNodeJsonAdapter() }
        };

        [SerializeField] private int id;
        [SerializeField] private string name;
        [SerializeReference] private List<LevelGroupNodeConfig> objects = new();

        // Keep the original layout and graph for groups created before object nodes.
        [SerializeField] private LevelGroupEntry[] entries = Array.Empty<LevelGroupEntry>();
        [SerializeField] private LevelGroupPoint[] points = Array.Empty<LevelGroupPoint>();
        [SerializeField] private LevelGraphNode[] nodes = Array.Empty<LevelGraphNode>();
        [SerializeField] private LevelGraphEdge[] edges = Array.Empty<LevelGraphEdge>();

        public int Id => id;
        public float3 Position;
        public string Name { get => name; set => name = value; }
        public IReadOnlyList<LevelGroupNodeConfig> Objects => objects;

        public LevelGroupConfig() { }

        public LevelGroupConfig(int id, string name)
        {
            this.id = id;
            this.name = name;
        }

        internal LevelGroupConfig CopyForPlacement(int newId, float3 position)
        {
            if (!TryParse(ToJson(), out var copy, out var error)) throw new InvalidOperationException(error);
            copy.id = newId;
            copy.Position = position;
            return copy;
        }

#if UNITY_EDITOR
        public LevelGroupConfig CopyAs(int newId)
        {
            var copy = CopyForPlacement(newId, Position + new float3(.5f, -.5f, 0));
            copy.name += " 副本";
            return copy;
        }
#endif

        public static bool TryParse(string json, out LevelGroupConfig row, out string error)
        {
            row = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "缺少 Group JSON 记录。";
                return false;
            }
            if (!JsonSerialization.TryFromJson<LevelGroupJsonRecord>(json, out var record, out var result, JsonParameters))
            {
                error = result.Exceptions.Concat(result.Errors).FirstOrDefault().Payload?.ToString() ?? "Group JSON 无法解析。";
                return false;
            }
            return FromRecord(record, out row, out error);
        }

        internal static bool FromRecord(LevelGroupJsonRecord record, out LevelGroupConfig row, out string error)
        {
            row = null;
            if (record == null || record.id <= 0 || !math.all(math.isfinite(record.position)))
            {
                error = "Group ID 必须是正整数。";
                return false;
            }

            var parsed = new LevelGroupConfig(record.id, record.name)
            {
                Position = record.position,
                entries = record.entries ?? Array.Empty<LevelGroupEntry>(),
                points = record.points ?? Array.Empty<LevelGroupPoint>(),
                nodes = record.nodes ?? Array.Empty<LevelGraphNode>(),
                edges = record.edges ?? Array.Empty<LevelGraphEdge>()
            };
            if (!parsed.ValidateLegacyGraph())
            {
                error = "旧版 Group 的对象、点位或连线引用无效。";
                return false;
            }
            if (record.objects == null) parsed.ImportLegacyObjects();
            else parsed.objects = record.objects;
            if (!parsed.ValidateObjects(out error)) return false;

            row = parsed;
            return true;
        }

        public string ToJson()
        {
            if (!ValidateObjects(out var error)) throw new InvalidOperationException(error);

            using var writer = new JsonWriter(Allocator.Temp, new JsonWriterOptions { Minified = true });
            using (writer.WriteObjectScope())
            {
                writer.WriteKeyValue("id", id);
                writer.WriteKeyValue("name", name ?? string.Empty);
                writer.WriteKey("position");
                writer.WriteValueLiteral(JsonUtility.ToJson(Position));
                WriteArray(writer, "objects", objects);
                if (entries.Length > 0) WriteArray(writer, "entries", entries);
                if (points.Length > 0) WriteArray(writer, "points", points);
                if (nodes.Length > 0) WriteArray(writer, "nodes", nodes);
                if (edges.Length > 0) WriteArray(writer, "edges", edges);
            }
            return writer.ToString();
        }

        private static void WriteArray<T>(JsonWriter writer, string key, T values)
        {
            writer.WriteKey(key);
            JsonSerialization.ToJson(writer, values, JsonParameters);
        }

        public LevelGroupNodeConfig FindObject(int nodeId) => objects.Find(node => node.id == nodeId);

        public LevelGroupNodeConfig AddObject(LevelEntryKind kind)
        {
            var nextId = 0;
            foreach (var node in objects) nextId = Math.Max(nextId, node.id);
            foreach (var entry in entries) nextId = Math.Max(nextId, entry.id);
            var created = LevelGroupNodeConfig.Create(kind);
            created.id = checked(nextId + 1);
            objects.Add(created);
            return created;
        }

#if UNITY_EDITOR
        public bool CanDetach(LevelGroupNodeConfig node)
        {
            if (entries.Any(e => e.id == node.id) || nodes.Any(n => n.entryId == node.id)) return false;
            if (objects.OfType<TriggerNodeConfig>().Any(t => t.logic?.References(node.id) == true)) return false;
            if (objects.OfType<AreaNodeConfig>().Any(a => a.triggerNodeIds.Contains(node.id))) return false;
            return node switch
            {
                AreaNodeConfig area => area.triggerNodeIds.Count == 0,
                TriggerNodeConfig trigger => trigger.logic?.nodes.Any(n => n.objectId > 0) != true,
                _ => true
            };
        }

        public LevelGroupNodeConfig CopyObject(LevelGroupNodeConfig source, bool preserveId = false)
        {
            var node = AddObject(source.Kind);
            int targetId = preserveId && objects.All(item => item == node || item.id != source.id) ? source.id : node.id;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), node);
            node.id = targetId;
            return node;
        }
#endif

        public bool TryRemoveObject(int nodeId)
        {
            var item = FindObject(nodeId);
            if (item == null || Array.Exists(nodes, node => node.entryId == nodeId) ||
                objects.OfType<TriggerNodeConfig>().Any(trigger => trigger.logic?.References(nodeId) == true)) return false;
            objects.Remove(item);
            entries = Array.FindAll(entries, entry => entry.id != nodeId);
            foreach (var area in objects.OfType<AreaNodeConfig>()) area.triggerNodeIds.Remove(nodeId);
            return true;
        }

        private bool ValidateLegacyGraph()
        {
            var pointIds = new HashSet<int>();
            foreach (var point in points)
                if (point.id <= 0 || !pointIds.Add(point.id)) return false;

            var entryIds = new HashSet<int>();
            foreach (var entry in entries)
                if (entry.id <= 0 || !entryIds.Add(entry.id) || !pointIds.Contains(entry.pointId) ||
                    !Enum.IsDefined(typeof(LevelEntryKind), entry.kind)) return false;

            var nodeIds = new HashSet<int>();
            foreach (var node in nodes)
                if (node.id <= 0 || !nodeIds.Add(node.id) ||
                    (node.entryId != 0 && !entryIds.Contains(node.entryId)) ||
                    (node.pointId != 0 && !pointIds.Contains(node.pointId))) return false;

            foreach (var edge in edges)
                if (!nodeIds.Contains(edge.fromId) || !nodeIds.Contains(edge.toId)) return false;

            return true;
        }

        private void ImportLegacyObjects()
        {
            var pointIndex = points.ToDictionary(point => point.id);
            foreach (var entry in entries)
            {
                var point = pointIndex[entry.pointId];
                var node = LevelGroupNodeConfig.Create(entry.kind);
                node.id = entry.id;
                node.position = point.position;
                node.rotationDegrees = point.rotationDegrees;
                switch (node)
                {
                    case NpcNodeConfig npc: npc.npcDefinitionId = entry.definitionId; break;
                    case MonsterNodeConfig monster: monster.prefabId = entry.definitionId; break;
                    case MechanismNodeConfig mechanism: mechanism.mechanismDefinitionId = entry.definitionId; break;
                    case ObstacleNodeConfig obstacle: obstacle.obstacleDefinitionId = entry.definitionId; break;
                }
                objects.Add(node);
            }
        }

        private bool ValidateObjects(out string error)
        {
            var lookup = new Dictionary<int, LevelGroupNodeConfig>();
            foreach (var node in objects)
            {
                if (node == null || node.id <= 0 || !lookup.TryAdd(node.id, node))
                {
                    error = "对象节点 ID 为空、无效或重复。";
                    return false;
                }
                if (!math.all(math.isfinite(node.position)) || !math.isfinite(node.rotationDegrees))
                {
                    error = $"节点 {node.id} 的位置或方向无效。";
                    return false;
                }
                if (node is NpcNodeConfig npc)
                {
                    npc.chatIds ??= new List<int>();
                    var chats = new HashSet<int>();
                    if (npc.chatIds.Any(id => id <= 0 || !chats.Add(id)))
                    {
                        error = $"NPC #{node.id} 的 Chat ID 无效或重复。";
                        return false;
                    }
                }
                if (node is TriggerNodeConfig trigger && !trigger.shape.IsValid(optional: true) ||
                    node is AreaNodeConfig area && !area.shape.IsValid(optional: false))
                {
                    error = $"节点 {node.id} 的范围无效。";
                    return false;
                }
            }
            foreach (var trigger in objects.OfType<TriggerNodeConfig>())
            {
                if (trigger.logic == null || trigger.logic.IsValid(lookup)) continue;
                error = $"触发器 {trigger.id} 的逻辑节点、连线或 Group 对象引用无效。";
                return false;
            }
            foreach (var area in objects.OfType<AreaNodeConfig>())
            {
                var usedIds = new HashSet<int>();
                if (area.triggerNodeIds != null && area.triggerNodeIds.All(triggerId =>
                    usedIds.Add(triggerId) && lookup.TryGetValue(triggerId, out var target) && target is TriggerNodeConfig))
                    continue;
                error = $"区域 {area.id} 绑定了重复或不存在的触发器。";
                return false;
            }
            error = null;
            return true;
        }

        internal BlobAssetReference<LevelGroupBlob> BuildBlob()
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<LevelGroupBlob>();
                var published = builder.Allocate(ref root.Objects, objects.Count);
                for (var i = 0; i < objects.Count; i++)
                {
                    var node = objects[i];
                    ref var value = ref published[i];
                    value.Id = node.id;
                    value.Kind = node.Kind;
                    value.Position = node is TriggerNodeConfig ? float3.zero : node.position;
                    value.RotationDegrees = node is TriggerNodeConfig ? 0 : node.rotationDegrees;
                    switch (node)
                    {
                        case NpcNodeConfig npc:
                            value.DefinitionId = npc.npcDefinitionId;
                            builder.Construct(ref value.ChatIds, npc.chatIds.ToArray());
                            break;
                        case MonsterNodeConfig monster:
                            value.DefinitionId = monster.prefabId;
                            break;
                        case MechanismNodeConfig mechanism:
                            value.DefinitionId = mechanism.mechanismDefinitionId;
                            break;
                        case ObstacleNodeConfig obstacle:
                            value.DefinitionId = obstacle.obstacleDefinitionId;
                            value.InitiallyEnabled = obstacle.initiallyEnabled;
                            break;
                        case AreaNodeConfig area:
                            value.Shape = area.shape;
                            builder.AllocateString(ref value.AreaType, area.areaType ?? string.Empty);
                            builder.Construct(ref value.TriggerNodeIds, area.triggerNodeIds.ToArray());
                            break;
                        case TriggerNodeConfig trigger:
                            value.Shape = trigger.shape;
                            value.RepeatMode = trigger.repeatMode;
                            builder.AllocateString(ref value.TriggerEvent, trigger.triggerEvent ?? string.Empty);
                            builder.AllocateString(ref value.TargetFilter, trigger.targetFilter ?? string.Empty);
                            break;
                    }
                }
                builder.Construct(ref root.Entries, entries);
                builder.Construct(ref root.Points, points);
                builder.Construct(ref root.Nodes, nodes);
                builder.Construct(ref root.Edges, edges);
                return builder.CreateBlobAssetReference<LevelGroupBlob>(Allocator.Persistent);
            }
            finally
            {
                builder.Dispose();
            }
        }

        private sealed class GroupNodeJsonAdapter : IJsonAdapter<LevelGroupNodeConfig>
        {
            public void Serialize(in JsonSerializationContext<LevelGroupNodeConfig> context, LevelGroupNodeConfig value)
            {
                context.Writer.WriteValueLiteral(JsonUtility.ToJson(value));
            }

            public LevelGroupNodeConfig Deserialize(in JsonDeserializationContext<LevelGroupNodeConfig> context)
            {
                var view = context.SerializedValue;
                if (!view.AsObjectView().TryGetValueAsString("type", out var type))
                    throw new FormatException("Group 对象节点缺少 type。");
                return type switch
                {
                    NpcNodeConfig.TypeId => context.DeserializeValue<NpcNodeConfig>(view),
                    MonsterNodeConfig.TypeId => context.DeserializeValue<MonsterNodeConfig>(view),
                    MechanismNodeConfig.TypeId => context.DeserializeValue<MechanismNodeConfig>(view),
                    TriggerNodeConfig.TypeId => context.DeserializeValue<TriggerNodeConfig>(view),
                    AreaNodeConfig.TypeId => context.DeserializeValue<AreaNodeConfig>(view),
                    ObstacleNodeConfig.TypeId => context.DeserializeValue<ObstacleNodeConfig>(view),
                    _ => throw new FormatException($"未知的 Group 对象节点类型 {type}。")
                };
            }
        }
    }

    [GeneratePropertyBag]
    internal sealed class LevelGroupJsonRecord
    {
        public int id;
        public string name;
        public float3 position;
        public int groupDataId;
        public int groupId;
        public float3 offset;
        public List<LevelGroupNodeConfig> objects;
        public LevelGroupEntry[] entries;
        public LevelGroupPoint[] points;
        public LevelGraphNode[] nodes;
        public LevelGraphEdge[] edges;
    }
}
