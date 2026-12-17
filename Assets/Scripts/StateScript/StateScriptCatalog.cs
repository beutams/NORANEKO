using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.Expressions;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.StateScripts
{
    internal struct StateScriptUnitGraphRange
    {
        public int Start;
        public int Count;
    }

    internal struct NativeStateScriptCatalog : IDisposable
    {
        [ReadOnly] public NativeHashMap<int, int> Indices;
        [ReadOnly] public NativeHashMap<FixedString64Bytes, StateScriptUnitGraphRange> UnitRanges;
        [ReadOnly] public NativeArray<int> UnitGraphIds;
        [ReadOnly] public NativeArray<BlobAssetReference<StateScriptGraphBlob>> Graphs;
        [ReadOnly] public NativeArray<FunctionPointer<ExpressionFunction>> ExpressionFunctions;

        public bool TryGet(int id, out BlobAssetReference<StateScriptGraphBlob> graph)
        {
            graph = default;
            return Indices.IsCreated && Indices.TryGetValue(id, out var index) &&
                   (graph = Graphs[index]).IsCreated;
        }

        public bool TryGetSubgraph(int id, out BlobAssetReference<StateScriptGraphBlob> graph)
        {
            if (!TryGet(id, out graph) || graph.Value.Kind != StateScriptGraphKind.Subgraph ||
                graph.Value.HasEnd == 0)
            {
                graph = default;
                return false;
            }
            return true;
        }

        public bool TryGetUnitGraphs(in FixedString64Bytes guid, out StateScriptUnitGraphRange range)
        {
            range = default;
            return UnitRanges.IsCreated && UnitRanges.TryGetValue(guid, out range);
        }

        public void Dispose()
        {
            if (Graphs.IsCreated)
            {
                for (var i = 0; i < Graphs.Length; i++)
                    if (Graphs[i].IsCreated) Graphs[i].Dispose();
                Graphs.Dispose();
            }
            if (Indices.IsCreated) Indices.Dispose();
            if (UnitRanges.IsCreated) UnitRanges.Dispose();
            if (UnitGraphIds.IsCreated) UnitGraphIds.Dispose();
            if (ExpressionFunctions.IsCreated) ExpressionFunctions.Dispose();
            this = default;
        }
    }

    public sealed class StateScriptCatalog
    {
        private readonly Dictionary<int, StateScriptProgram> programs = new();
        private readonly Dictionary<string, List<(int Order, int GraphId)>> unitGraphs = new(StringComparer.Ordinal);

        public StateScriptCatalog(IEnumerable<StateScriptDataRow> rows, StateScriptSide side)
        {
            foreach (var row in rows)
            {
                if (programs.ContainsKey(row.Id)) throw new FormatException($"StateScript ID {row.Id} 重复。");
                programs.Add(row.Id, StateScriptCompiler.Compile(row, side));
                if (row.graphKind != StateScriptGraphKind.Unit || string.IsNullOrEmpty(row.unitGuid)) continue;
                if (!Guid.TryParseExact(row.unitGuid, "N", out _) || row.unitOrder < 0)
                    throw new FormatException($"StateScript {row.Id} 的所属单位或顺序无效。");
                var guid = row.unitGuid.ToLowerInvariant();
                if (!unitGraphs.TryGetValue(guid, out var assigned))
                    unitGraphs.Add(guid, assigned = new List<(int Order, int GraphId)>());
                assigned.Add((row.unitOrder, row.Id));
            }
        }

        internal NativeStateScriptCatalog BuildNative(Allocator allocator)
        {
            var ordered = programs.OrderBy(pair => pair.Key).ToArray();
            var owned = unitGraphs.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
            var ownedCount = owned.Sum(pair => pair.Value.Count);
            var functionCount = ordered.Sum(pair => pair.Value.Expressions.Sum(program => program.Functions.Length));
            var native = new NativeStateScriptCatalog();
            try
            {
                native.Indices = new NativeHashMap<int, int>(Math.Max(1, ordered.Length), allocator);
                native.UnitRanges = new NativeHashMap<FixedString64Bytes, StateScriptUnitGraphRange>(
                    Math.Max(1, owned.Length), allocator);
                native.UnitGraphIds = new NativeArray<int>(ownedCount, allocator);
                native.Graphs = new NativeArray<BlobAssetReference<StateScriptGraphBlob>>(ordered.Length, allocator);
                native.ExpressionFunctions = new NativeArray<FunctionPointer<ExpressionFunction>>(functionCount, allocator);
                var offset = 0;
                for (var i = 0; i < ordered.Length; i++)
                {
                    native.Indices.Add(ordered[i].Key, i);
                    native.Graphs[i] = ordered[i].Value.BuildBlob(offset, allocator);
                    foreach (var program in ordered[i].Value.Expressions)
                        foreach (var function in program.Functions)
                            native.ExpressionFunctions[offset++] = BurstCompiler.CompileFunctionPointer(function);
                }
                var graphCursor = 0;
                foreach (var unit in owned)
                {
                    native.UnitRanges.Add(new FixedString64Bytes(unit.Key), new StateScriptUnitGraphRange
                    {
                        Start = graphCursor, Count = unit.Value.Count
                    });
                    foreach (var item in unit.Value.OrderBy(item => item.Order).ThenBy(item => item.GraphId))
                        native.UnitGraphIds[graphCursor++] = item.GraphId;
                }
                return native;
            }
            catch
            {
                native.Dispose();
                throw;
            }
        }
    }
}
