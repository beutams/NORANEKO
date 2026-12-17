using System;
using System.Collections.Generic;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Quests
{
    [Serializable]
    public struct QuestGraphEdge
    {
        public string fromNodeId;
        public string fromPortId;
        public string toNodeId;
        public string toPortId;
    }

    [Serializable]
    public sealed class QuestDataRow : DataRowBase
    {
        public const string AssetName = "Assets/Settings/Quests.txt";

        [SerializeField] private int id;
        [SerializeField] private string title;
        [SerializeField] private List<QuestNodeConfig> nodes = new();
        [SerializeField] private List<QuestGraphEdge> edges = new();

        public override int Id => id;
        public string Title { get => title; set => title = value; }
        public IReadOnlyList<QuestNodeConfig> Nodes => nodes;
        public IReadOnlyList<QuestGraphEdge> Edges => edges;

        public QuestDataRow() { }

        public QuestDataRow(int id, string title)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            this.id = id;
            this.title = title;
        }

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            if (!TryParse(dataRowString, out var row, out _)) return false;
            id = row.id;
            title = row.title;
            nodes = row.nodes;
            edges = row.edges;
            return true;
        }

        public static bool TryParse(string json, out QuestDataRow row, out string error)
        {
            row = null;
            try
            {
                var parsed = JsonUtility.FromJson<QuestDataRow>(json);
                error = parsed == null ? "缺少任务图记录。" : parsed.GetValidationError();
                if (error != null) return false;
                row = parsed;
                return true;
            }
            catch (ArgumentException exception)
            {
                error = "任务图 JSON 无法解析。" + exception.Message;
                return false;
            }
        }

        public QuestNodeConfig FindNode(string nodeId)
        {
            return string.IsNullOrEmpty(nodeId) ? null : nodes.Find(node => node.id == nodeId);
        }

        public QuestNodeConfig AddBasicNode(Vector2 position)
        {
            var node = new QuestNodeConfig
            {
                id = Guid.NewGuid().ToString("N"),
                type = QuestNodeConfig.BasicType,
                title = "基础节点",
                note = string.Empty,
                position = position
            };
            nodes.Add(node);
            return node;
        }

        public bool TryAddEdge(QuestGraphEdge edge)
        {
            if (!HasValidEndpoints(edge, FindNode(edge.fromNodeId), FindNode(edge.toNodeId)) ||
                edges.Contains(edge)) return false;
            edges.Add(edge);
            return true;
        }

        public bool RemoveNode(string nodeId)
        {
            var node = FindNode(nodeId);
            if (node == null) return false;
            nodes.Remove(node);
            edges.RemoveAll(edge => edge.fromNodeId == nodeId || edge.toNodeId == nodeId);
            return true;
        }

        public void RemoveEdgeAt(int index) => edges.RemoveAt(index);

        private string GetValidationError()
        {
            if (id <= 0) return "任务 ID 必须为正整数。";
            if (nodes == null || edges == null) return "缺少节点或连线列表。";

            var indexedNodes = new Dictionary<string, QuestNodeConfig>();
            foreach (var node in nodes)
            {
                if (node == null || string.IsNullOrWhiteSpace(node.id) || !indexedNodes.TryAdd(node.id, node))
                    return "节点 ID 为空或重复。";
                if (node.type != QuestNodeConfig.BasicType) return $"未知任务节点类型 {node.type}。";
                if (node.enemyKillCount < 0 || node.prefabId < 0 || node.levelGroupId < 0)
                    return $"节点 {node.id} 的击杀目标参数无效。";
                if (!float.IsFinite(node.position.x) || !float.IsFinite(node.position.y))
                    return $"节点 {node.id} 的画布位置无效。";
            }

            var seenEdges = new HashSet<QuestGraphEdge>();
            foreach (var edge in edges)
            {
                if (string.IsNullOrEmpty(edge.fromNodeId) || !indexedNodes.TryGetValue(edge.fromNodeId, out var source) ||
                    string.IsNullOrEmpty(edge.toNodeId) || !indexedNodes.TryGetValue(edge.toNodeId, out var target) ||
                    !HasValidEndpoints(edge, source, target))
                    return "连线引用了不存在的节点或无效端口。";
                if (!seenEdges.Add(edge)) return "任务图含有重复连线。";
            }

            return null;
        }

        private static bool HasValidEndpoints(QuestGraphEdge edge, QuestNodeConfig source, QuestNodeConfig target)
        {
            return source != null && target != null &&
                source.HasOutputPort(edge.fromPortId) && target.HasInputPort(edge.toPortId);
        }
    }
}
