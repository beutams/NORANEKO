using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.Expressions;
using Noraneko.StaticFunctions;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.BehaviorTrees
{
    // This value is copied into jobs; the owning Server World disposes it after its jobs complete.
    internal struct NativeBehaviorTreeCatalog : IDisposable
    {
        [ReadOnly] public NativeHashMap<int, int> Indices;
        [ReadOnly] public NativeArray<BlobAssetReference<BehaviorTreeBlob>> Trees;
        [ReadOnly] public NativeArray<FunctionPointer<ExpressionFunction>> ExpressionFunctions;
        [ReadOnly] public NativeArray<FunctionPointer<BehaviorActionTick>> ActionTicks;
        [ReadOnly] public NativeArray<FunctionPointer<BehaviorActionStop>> ActionStops;
        [ReadOnly] public NativeArray<FunctionPointer<BehaviorNodeRun>> NodeRuns;

        public bool TryGet(int treeId, out BlobAssetReference<BehaviorTreeBlob> tree)
        {
            tree = default;
            if (!Indices.IsCreated || !Indices.TryGetValue(treeId, out var index)) return false;
            tree = Trees[index];
            return tree.IsCreated;
        }

        public void Dispose()
        {
            if (Trees.IsCreated)
            {
                for (var i = 0; i < Trees.Length; i++)
                    if (Trees[i].IsCreated) Trees[i].Dispose();
                Trees.Dispose();
            }
            if (Indices.IsCreated) Indices.Dispose();
            if (ExpressionFunctions.IsCreated) ExpressionFunctions.Dispose();
            if (ActionTicks.IsCreated) ActionTicks.Dispose();
            if (ActionStops.IsCreated) ActionStops.Dispose();
            if (NodeRuns.IsCreated) NodeRuns.Dispose();
            this = default;
        }
    }

    public sealed class BehaviorTreeCatalog : IDisposable
    {
        private readonly Dictionary<int, BehaviorTreeProgram> trees = new();

        public BehaviorTreeCatalog(IEnumerable<BehaviorTreeDataRow> rows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            try
            {
                foreach (var row in rows)
                {
                    if (trees.ContainsKey(row.Id)) throw new FormatException($"行为树 ID {row.Id} 重复。");
                    var tree = BehaviorTreeCompiler.Compile(row, BehaviorTreeBindings.Actions,
                        BehaviorTreeBindings.Expressions, BehaviorTreeBindings.Schema);
                    trees.Add(row.Id, tree);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal NativeBehaviorTreeCatalog BuildNative(Allocator allocator)
        {
            var ordered = trees.OrderBy(entry => entry.Key).ToArray();
            var functionCount = ordered.Sum(entry =>
                entry.Value.Conditions.Sum(condition => condition.Functions.Length) +
                entry.Value.Assignments.Sum(assignment => assignment.Expression?.Functions.Length ?? 0));
            var result = new NativeBehaviorTreeCatalog();
            try
            {
                result.Indices = new NativeHashMap<int, int>(Math.Max(1, ordered.Length), allocator);
                result.Trees = new NativeArray<BlobAssetReference<BehaviorTreeBlob>>(ordered.Length, allocator);
                result.ExpressionFunctions = new NativeArray<FunctionPointer<ExpressionFunction>>(
                    functionCount, allocator, NativeArrayOptions.UninitializedMemory);

                var actionSet = GeneratedStaticFunctionBindings.BehaviorActions;
                result.ActionTicks = new NativeArray<FunctionPointer<BehaviorActionTick>>(
                    actionSet.Count, allocator, NativeArrayOptions.UninitializedMemory);
                result.ActionStops = new NativeArray<FunctionPointer<BehaviorActionStop>>(
                    actionSet.Count, allocator);
                result.NodeRuns = BehaviorNodeFunctions.CreateNative(allocator);
                for (var i = 0; i < actionSet.Count; i++)
                    result.ActionTicks[i] = BurstCompiler.CompileFunctionPointer(actionSet.Get(i));
                foreach (var action in BehaviorTreeBindings.Actions.Definitions)
                {
                    if (action.Stop == null) continue;
                    var index = actionSet.IndexOf(action.Id);
                    result.ActionStops[index] = BurstCompiler.CompileFunctionPointer(action.Stop);
                }

                var functionOffset = 0;
                for (var i = 0; i < ordered.Length; i++)
                {
                    var pair = ordered[i];
                    result.Indices.Add(pair.Key, i);
                    result.Trees[i] = pair.Value.BuildBlob(functionOffset, allocator);
                    foreach (var condition in pair.Value.Conditions)
                        foreach (var function in condition.Functions)
                            result.ExpressionFunctions[functionOffset++] =
                                BurstCompiler.CompileFunctionPointer(function);
                    foreach (var assignment in pair.Value.Assignments)
                    {
                        if (assignment.Expression == null) continue;
                        foreach (var function in assignment.Expression.Functions)
                            result.ExpressionFunctions[functionOffset++] =
                                BurstCompiler.CompileFunctionPointer(function);
                    }
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        public bool TryGet(int treeId, out BehaviorTreeProgram program) => trees.TryGetValue(treeId, out program);

        public void Dispose()
        {
            trees.Clear();
        }
    }
}
