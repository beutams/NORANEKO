using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Properties;

namespace Noraneko.Levels
{
    public enum TriggerLogicKind { Entry, Area, Mechanism }

    [Serializable, GeneratePropertyBag]
    public sealed class TriggerLogicNode
    {
        public string id;
        public int kind;
        public float2 position;
        public int objectId;
    }

    [Serializable, GeneratePropertyBag]
    public struct TriggerLogicEdge : IEquatable<TriggerLogicEdge>
    {
        public string from;
        public string to;

        public bool Equals(TriggerLogicEdge other) => from == other.from && to == other.to;
        public override bool Equals(object obj) => obj is TriggerLogicEdge other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(from, to);
    }

    [Serializable, GeneratePropertyBag]
    public sealed class TriggerLogicGraph
    {
        public List<TriggerLogicNode> nodes = new();
        public List<TriggerLogicEdge> edges = new();

        public TriggerLogicNode Find(string id) => id == null ? null : nodes.Find(node => node.id == id);

        public bool TryConnect(string from, string to)
        {
            var target = Find(to);
            if (from == to || Find(from) == null || target == null || target.kind == (int)TriggerLogicKind.Entry)
                return false;

            var edge = new TriggerLogicEdge { from = from, to = to };
            if (edges.Contains(edge)) return false;
            edges.Add(edge);
            return true;
        }

        public bool Remove(string id)
        {
            var node = Find(id);
            if (node == null) return false;
            nodes.Remove(node);
            edges.RemoveAll(edge => edge.from == id || edge.to == id);
            return true;
        }

        public bool References(int objectId) => nodes.Exists(node => node.objectId == objectId);

        internal bool IsValid(IReadOnlyDictionary<int, LevelGroupNodeConfig> objects)
        {
            if (nodes == null || edges == null) return false;

            var index = new Dictionary<string, TriggerLogicNode>(StringComparer.Ordinal);
            var entryCount = 0;
            foreach (var node in nodes)
            {
                if (node == null || string.IsNullOrWhiteSpace(node.id) || !index.TryAdd(node.id, node) ||
                    !math.all(math.isfinite(node.position))) return false;

                switch ((TriggerLogicKind)node.kind)
                {
                    case TriggerLogicKind.Entry when ++entryCount == 1 && node.objectId == 0:
                        break;
                    case TriggerLogicKind.Area when node.objectId == 0 ||
                        (objects.TryGetValue(node.objectId, out var area) && area is AreaNodeConfig):
                        break;
                    case TriggerLogicKind.Mechanism when node.objectId == 0 ||
                        (objects.TryGetValue(node.objectId, out var mechanism) && mechanism is MechanismNodeConfig):
                        break;
                    default:
                        return false;
                }
            }

            var unique = new HashSet<TriggerLogicEdge>();
            foreach (var edge in edges)
            {
                if (string.IsNullOrEmpty(edge.from) || string.IsNullOrEmpty(edge.to) || edge.from == edge.to ||
                    !index.ContainsKey(edge.from) || !index.TryGetValue(edge.to, out var target) ||
                    target.kind == (int)TriggerLogicKind.Entry || !unique.Add(edge)) return false;
            }
            return true;
        }
    }
}
