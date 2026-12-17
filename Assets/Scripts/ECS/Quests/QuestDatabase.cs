using System;
using System.Collections.Generic;
using System.Text;
using Noraneko.Quests;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Quests
{
    internal struct QuestDefinition
    {
        public BlobArray<QuestNodeDefinition> Nodes;
        public BlobArray<int> Prerequisites;
        public BlobArray<int> EvaluationOrder;
    }

    internal struct QuestNodeDefinition
    {
        public FixedString64Bytes NodeId;
        public int TargetCount;
        public int PrefabId;
        public int GroupId;
        public int FirstPrerequisite;
        public int PrerequisiteCount;
    }

    internal static class QuestDatabase
    {
        internal const int SnapshotNodeLimit = 65536;

        public static BlobAssetReference<QuestDefinition> Build(QuestDataRow row)
        {
            var count = row.Nodes.Count;
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            var prerequisites = new List<int>[count];
            var successors = new List<int>[count];
            for (var i = 0; i < count; i++)
            {
                indices.Add(row.Nodes[i].id, i);
                prerequisites[i] = new List<int>();
                successors[i] = new List<int>();
            }
            foreach (var edge in row.Edges)
            {
                var source = indices[edge.fromNodeId];
                var target = indices[edge.toNodeId];
                prerequisites[target].Add(source);
                successors[source].Add(target);
            }

            var order = new List<int>(count);
            var ready = new Queue<int>();
            var incoming = new int[count];
            for (var i = 0; i < count; i++)
            {
                incoming[i] = prerequisites[i].Count;
                if (incoming[i] == 0) ready.Enqueue(i);
            }
            while (ready.TryDequeue(out var index))
            {
                order.Add(index);
                foreach (var next in successors[index])
                    if (--incoming[next] == 0) ready.Enqueue(next);
            }
            if (count == 0 || order.Count != count) return default;
            foreach (var node in row.Nodes)
                if (Encoding.UTF8.GetByteCount(node.id) > new FixedString64Bytes().Capacity) return default;

            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<QuestDefinition>();
            var nodes = builder.Allocate(ref root.Nodes, count);
            var links = builder.Allocate(ref root.Prerequisites, row.Edges.Count);
            var evaluation = builder.Allocate(ref root.EvaluationOrder, count);
            var cursor = 0;
            for (var i = 0; i < count; i++)
            {
                var config = row.Nodes[i];
                nodes[i] = new QuestNodeDefinition
                {
                    NodeId = config.id, TargetCount = config.enemyKillCount,
                    PrefabId = config.prefabId, GroupId = config.levelGroupId,
                    FirstPrerequisite = cursor, PrerequisiteCount = prerequisites[i].Count
                };
                foreach (var previous in prerequisites[i]) links[cursor++] = previous;
                evaluation[i] = order[i];
            }
            return builder.CreateBlobAssetReference<QuestDefinition>(Allocator.Persistent);
        }
    }
}
