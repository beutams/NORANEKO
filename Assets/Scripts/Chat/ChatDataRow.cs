using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Chats
{
    public static class ChatBindings
    {
        public static ExpressionRegistry Expressions { get; } = ExpressionRegistry.CreateDefault();
        public static ExpressionSchema Schema { get; } = new(
            new ExpressionSourceSlot("player", "玩家", "unit"), new ExpressionSourceSlot("npc", "NPC", "unit"));

        static ChatBindings() => ComponentAccessRegistry.Default.RegisterGetters(Expressions, "unit");
    }

    [GeneratePropertyBag]
    internal sealed class ChatJsonRecord
    {
        public int id;
        public string name;
        public string description;
        public ExpressionConfig condition;
        public List<ChatNodeConfig> nodes;
        public List<ChatEdgeConfig> edges;
    }

    [Serializable]
    public sealed class ChatDataRow : DataRowBase
    {
        public const string AssetName = "Assets/Settings/Chats.txt";
        private static readonly JsonSerializationParameters Options = new()
        {
            Minified = true, DisableSerializedReferences = true,
            UserDefinedAdapters = new List<IJsonAdapter> { new ChatNodeConfig.Adapter() }
        };

        [SerializeField] private int id;
        [SerializeField] private string name;
        [SerializeField] private string description;
        public ExpressionConfig condition;
        [SerializeReference] private List<ChatNodeConfig> nodes = new();
        [SerializeField] private List<ChatEdgeConfig> edges = new();

        public override int Id => id;
        public string Name { get => name; set => name = value; }
        public string Description { get => description; set => description = value; }
        public IReadOnlyList<ChatNodeConfig> Nodes => nodes;
        public IReadOnlyList<ChatEdgeConfig> Edges => edges;
        public bool HasCondition => condition != null &&
            (condition.rootId != 0 || condition.nodes is { Length: > 0 });

        public ChatDataRow() { }

        public ChatDataRow(int id)
        {
            if (id < 1) throw new ArgumentOutOfRangeException(nameof(id));
            this.id = id;
            name = $"Chat {id}";
            AddNode(ChatEntryNodeConfig.TypeId, float2.zero);
        }

        public ChatNodeConfig FindNode(string nodeId) => nodes.Find(n => n.id == nodeId);

        public ChatNodeConfig AddNode(string typeId, float2 position)
        {
            if (typeId == ChatEntryNodeConfig.TypeId && nodes.Any(n => n is ChatEntryNodeConfig))
                throw new InvalidOperationException("一张 Chat 图只能有一个入口。");
            var node = ChatNodeConfig.Create(typeId, position);
            nodes.Add(node);
            return node;
        }

        public bool RemoveNode(string nodeId)
        {
            var node = FindNode(nodeId);
            if (node == null || node is ChatEntryNodeConfig) return false;
            nodes.Remove(node);
            edges.RemoveAll(e => e.fromNodeId == nodeId || e.toNodeId == nodeId);
            return true;
        }

        public void RemoveEdgeAt(int index) => edges.RemoveAt(index);

        private bool ValidEndpoints(ChatEdgeConfig edge) =>
            edge.fromNodeId != edge.toNodeId &&
            FindNode(edge.fromNodeId)?.HasPort(edge.fromPortId, true) == true &&
            FindNode(edge.toNodeId)?.HasPort(edge.toPortId, false) == true;

        public bool TryConnect(ChatEdgeConfig edge)
        {
            if (!ValidEndpoints(edge) || edges.Exists(e =>
                e.fromNodeId == edge.fromNodeId && e.fromPortId == edge.fromPortId)) return false;
            edges.Add(edge);
            return true;
        }

        private string Validate()
        {
            if (id < 1 || string.IsNullOrWhiteSpace(name)) return "Chat 需要正整数 ID 和名称。";
            if (nodes == null || edges == null) return "缺少节点或连线列表。";
            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                if (node == null || string.IsNullOrWhiteSpace(node.id) || !nodeIds.Add(node.id))
                    return "节点 ID 为空或重复。";
                if (!math.all(math.isfinite(node.position))) return "节点位置无效。";
            }
            if (nodes.Count(n => n is ChatEntryNodeConfig) != 1) return "每张 Chat 图需要一个入口。";
            var connections = new HashSet<(string, string)>();
            foreach (var edge in edges)
                if (!ValidEndpoints(edge) || !connections.Add((edge.fromNodeId, edge.fromPortId)))
                    return "连线端点无效或一个输出端口连接了多条线。";
            if (HasCondition && !ExpressionCompiler.TryCompile(condition, ChatBindings.Expressions, ChatBindings.Schema,
                    ExpressionValueKind.Bool, out _, out var diagnostic))
                return $"显示条件无效。{diagnostic.Message}";
            return null;
        }

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            if (!TryParse(dataRowString, out var parsed, out _)) return false;
            id = parsed.id;
            name = parsed.name;
            description = parsed.description;
            condition = parsed.condition;
            nodes = parsed.nodes;
            edges = parsed.edges;
            return true;
        }

        public static bool TryParse(string json, out ChatDataRow row, out string error)
        {
            row = null;
            if (!JsonSerialization.TryFromJson<ChatJsonRecord>(json, out var data, out var result, Options) || data == null)
            {
                error = result.Exceptions.Concat(result.Errors).FirstOrDefault().Payload?.ToString() ?? "无法解析 Chat 图。";
                return false;
            }
            var parsed = new ChatDataRow
            {
                id = data.id, name = data.name, description = data.description, condition = data.condition,
                nodes = data.nodes, edges = data.edges
            };
            if (!parsed.HasCondition) parsed.condition = null;
            error = parsed.Validate();
            if (error != null) return false;
            row = parsed;
            return true;
        }

        public string ToJson()
        {
            var error = Validate();
            if (error != null) throw new InvalidDataException($"Chat #{id} 保存失败。{error}");
            using var writer = new JsonWriter(Allocator.Temp, new JsonWriterOptions { Minified = true });
            using (writer.WriteObjectScope())
            {
                writer.WriteKeyValue("id", id);
                writer.WriteKeyValue("name", name);
                writer.WriteKeyValue("description", description ?? string.Empty);
                if (HasCondition)
                {
                    writer.WriteKey("condition");
                    writer.WriteValueLiteral(JsonUtility.ToJson(condition));
                }
                writer.WriteKey("nodes");
                JsonSerialization.ToJson(writer, nodes, Options);
                writer.WriteKey("edges");
                JsonSerialization.ToJson(writer, edges, Options);
            }
            return writer.ToString();
        }

#if UNITY_EDITOR
        public static Dictionary<int, ChatDataRow> ReadTable(string text, List<string> comments = null)
        {
            var result = new Dictionary<int, ChatDataRow>();
            using var reader = new StringReader(text ?? "");
            int index = 0;
            while (reader.ReadLine() is string line)
            {
                index++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.StartsWith("#", StringComparison.Ordinal)) { comments?.Add(line); continue; }
                if (!TryParse(line, out var chat, out var error))
                    throw new InvalidDataException($"Chats.txt 第 {index} 行无效。{error}");
                if (!result.TryAdd(chat.Id, chat)) throw new InvalidDataException($"重复的 Chat ID #{chat.Id}。");
            }
            return result;
        }
#endif
    }
}
