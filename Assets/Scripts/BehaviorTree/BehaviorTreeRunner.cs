using Noraneko.ECS.BehaviorTrees;
using Noraneko.Expressions;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.BehaviorTrees
{
    internal struct BehaviorTreeFrame
    {
        public int Node;
        public int NextChild;
        public byte HasChildResult;
        public BehaviorTreeStatus ChildResult;
        public BehaviorActionState Action;
    }

    public static unsafe class BehaviorTreeRunner
    {
        internal static BehaviorTreeStatus Tick<TContext>(
            in BlobAssetReference<BehaviorTreeBlob> treeReference,
            in NativeBehaviorTreeCatalog catalog,
            DynamicBuffer<BehaviorTreePathFrame> path,
            Entity entity, float deltaTime, ref TContext expressions)
            where TContext : unmanaged, IBehaviorTreeAssignmentContext
        {
            if (!treeReference.IsCreated) return BehaviorTreeStatus.Failure;
            ref var tree = ref treeReference.Value;
            if (tree.Root < 0 || tree.Root >= tree.Nodes.Length) return BehaviorTreeStatus.Failure;
            if (path.Length == 0)
                path.Add(new BehaviorTreePathFrame { Value = new BehaviorTreeFrame { Node = tree.Root } });

            // A valid acyclic tree completes no more than a few transitions per node in one tick.
            var maxSteps = tree.Nodes.Length * 4 + 8;
            for (var step = 0; step < maxSteps; step++)
            {
                var depth = path.Length - 1;
                var frame = path[depth].Value;
                if (frame.Node < 0 || frame.Node >= tree.Nodes.Length)
                {
                    path.Clear();
                    return BehaviorTreeStatus.Failure;
                }

                var node = tree.Nodes[frame.Node];
                if (node.FunctionIndex < 0 || node.FunctionIndex >= catalog.NodeRuns.Length)
                {
                    path.Clear();
                    return BehaviorTreeStatus.Failure;
                }

                var call = new BehaviorNodeCall
                {
                    ChildCount = node.ChildCount,
                    NextChild = frame.NextChild,
                    HasChildResult = frame.HasChildResult,
                    ChildResult = frame.ChildResult
                };
                var decision = default(BehaviorNodeDecision);
                catalog.NodeRuns[node.FunctionIndex].Invoke(ref call, ref decision);

                switch (decision.Command)
                {
                    case BehaviorNodeCommand.EnterChild:
                    {
                        if (decision.ChildIndex < 0 || decision.ChildIndex >= node.ChildCount ||
                            path.Length >= tree.Nodes.Length)
                        {
                            path.Clear();
                            return BehaviorTreeStatus.Failure;
                        }
                        frame.NextChild = decision.NextChild;
                        frame.HasChildResult = 0;
                        path[depth] = new BehaviorTreePathFrame { Value = frame };
                        var child = tree.Children[node.FirstChild + decision.ChildIndex];
                        path.Add(new BehaviorTreePathFrame { Value = new BehaviorTreeFrame { Node = child } });
                        break;
                    }
                    case BehaviorNodeCommand.EvaluateCondition:
                    {
                        if (node.Binding < 0 || node.Binding >= tree.Conditions.Length)
                        {
                            path.Clear();
                            return BehaviorTreeStatus.Failure;
                        }
                        ref var condition = ref tree.Conditions[node.Binding];
                        var status = BehaviorTreeCondition.Evaluate(ref condition,
                            catalog.ExpressionFunctions, ref expressions);
                        if (Complete(path, status)) return status;
                        break;
                    }
                    case BehaviorNodeCommand.ExecuteAction:
                    {
                        if (node.Binding < 0 || node.Binding >= tree.Actions.Length)
                        {
                            path.Clear();
                            return BehaviorTreeStatus.Failure;
                        }
                        var action = tree.Actions[node.Binding];
                        if (action.FunctionIndex < 0 || action.FunctionIndex >= catalog.ActionTicks.Length)
                        {
                            path.Clear();
                            return BehaviorTreeStatus.Failure;
                        }
                        var actionCall = new BehaviorActionCall
                        {
                            Entity = entity,
                            DeltaTime = math.isfinite(deltaTime) && deltaTime > 0f ? deltaTime : 0f,
                            Parameters = (ExpressionValue*)tree.Parameters.GetUnsafePtr() + action.ParameterOffset,
                            ParameterCount = action.ParameterCount
                        };
                        var actionState = frame.Action;
                        var status = catalog.ActionTicks[action.FunctionIndex].Invoke(ref actionCall, ref actionState);
                        actionState.HasTicked = true;
                        frame.Action = actionState;
                        if (status == BehaviorTreeStatus.Running)
                        {
                            path[depth] = new BehaviorTreePathFrame { Value = frame };
                            return status;
                        }
                        if (status != BehaviorTreeStatus.Success) status = BehaviorTreeStatus.Failure;
                        var stop = catalog.ActionStops[action.FunctionIndex];
                        if (stop.IsCreated)
                            stop.Invoke(ref actionCall, ref actionState,
                                status == BehaviorTreeStatus.Success
                                    ? BehaviorActionExit.Success : BehaviorActionExit.Failure);
                        if (Complete(path, status)) return status;
                        break;
                    }
                    case BehaviorNodeCommand.ExecuteAssignment:
                    {
                        if (node.Binding < 0 || node.Binding >= tree.Assignments.Length)
                        {
                            path.Clear();
                            return BehaviorTreeStatus.Failure;
                        }
                        ref var assignment = ref tree.Assignments[node.Binding];
                        var status = BehaviorTreeAssignment.Execute(ref assignment,
                            catalog.ExpressionFunctions, ref expressions);
                        if (Complete(path, status)) return status;
                        break;
                    }
                    case BehaviorNodeCommand.Complete:
                        if (Complete(path, decision.Status)) return decision.Status;
                        break;
                    default:
                        path.Clear();
                        return BehaviorTreeStatus.Failure;
                }
            }

            path.Clear();
            return BehaviorTreeStatus.Failure;
        }

        internal static void Abort(in BlobAssetReference<BehaviorTreeBlob> treeReference,
            in NativeBehaviorTreeCatalog catalog, DynamicBuffer<BehaviorTreePathFrame> path, Entity entity)
        {
            if (path.Length == 0) return;
            if (treeReference.IsCreated)
            {
                ref var tree = ref treeReference.Value;
                var frame = path[path.Length - 1].Value;
                if (frame.Node >= 0 && frame.Node < tree.Nodes.Length)
                {
                    var node = tree.Nodes[frame.Node];
                    if (node.Kind == BehaviorNodeKind.Action &&
                        node.Binding >= 0 && node.Binding < tree.Actions.Length)
                    {
                        var action = tree.Actions[node.Binding];
                        if (action.FunctionIndex >= 0 && action.FunctionIndex < catalog.ActionStops.Length)
                        {
                            var stop = catalog.ActionStops[action.FunctionIndex];
                            if (stop.IsCreated)
                            {
                                var call = new BehaviorActionCall
                                {
                                    Entity = entity,
                                    Parameters = (ExpressionValue*)tree.Parameters.GetUnsafePtr() +
                                        action.ParameterOffset,
                                    ParameterCount = action.ParameterCount
                                };
                                var state = frame.Action;
                                stop.Invoke(ref call, ref state, BehaviorActionExit.Aborted);
                            }
                        }
                    }
                }
            }
            path.Clear();
        }

        private static bool Complete(DynamicBuffer<BehaviorTreePathFrame> path, BehaviorTreeStatus status)
        {
            path.RemoveAt(path.Length - 1);
            if (path.Length == 0) return true;
            var parentIndex = path.Length - 1;
            var parent = path[parentIndex].Value;
            parent.HasChildResult = 1;
            parent.ChildResult = status;
            path[parentIndex] = new BehaviorTreePathFrame { Value = parent };
            return false;
        }
    }
}
