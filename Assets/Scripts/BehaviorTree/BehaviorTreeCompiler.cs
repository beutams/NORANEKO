using System;
using System.Collections.Generic;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.BehaviorTrees
{
    internal struct BehaviorTreeNode
    {
        public BehaviorNodeKind Kind;
        public int FunctionIndex;
        public int FirstChild;
        public int ChildCount;
        public int Binding;
    }

    internal struct BehaviorTreeBlob
    {
        public int Root;
        public BlobArray<BehaviorTreeNode> Nodes;
        public BlobArray<int> Children;
        public BlobArray<ExpressionValue> Parameters;
        public BlobArray<BehaviorTreeActionBlob> Actions;
        public BlobArray<ExpressionProgramBlob> Conditions;
        public BlobArray<BehaviorTreeAssignmentBlob> Assignments;
    }

    internal struct BehaviorTreeActionBlob
    {
        public int FunctionIndex;
        public int ParameterOffset;
        public int ParameterCount;
    }

    internal struct BehaviorTreeAssignmentBlob
    {
        public SetterBinding Setter;
        public ExpressionProgramBlob Expression;
    }

    internal readonly struct CompiledBehaviorAction
    {
        public readonly BehaviorTreeActionDefinition Definition;
        public readonly int ParameterOffset;
        public int ParameterCount => Definition.Parameters.Count;

        public CompiledBehaviorAction(BehaviorTreeActionDefinition definition, int parameterOffset)
        {
            Definition = definition;
            ParameterOffset = parameterOffset;
        }
    }

    internal readonly struct CompiledBehaviorAssignment
    {
        public readonly SetterBinding Setter;
        public readonly ExpressionProgram Expression;

        public CompiledBehaviorAssignment(SetterBinding setter, ExpressionProgram expression)
        {
            Setter = setter;
            Expression = expression;
        }
    }

    public sealed class BehaviorTreeProgram
    {
        private readonly BehaviorTreeNode[] nodes;
        private readonly int[] children;
        private readonly ExpressionValue[] parameters;

        internal readonly ExpressionProgram[] Conditions;
        internal readonly CompiledBehaviorAction[] Actions;
        internal readonly CompiledBehaviorAssignment[] Assignments;
        internal readonly int Root;

        internal BehaviorTreeProgram(int root, BehaviorTreeNode[] nodes, int[] children, ExpressionValue[] parameters,
            ExpressionProgram[] conditions, CompiledBehaviorAction[] actions,
            CompiledBehaviorAssignment[] assignments)
        {
            Root = root;
            this.nodes = nodes;
            this.children = children;
            this.parameters = parameters;
            Conditions = conditions;
            Actions = actions;
            Assignments = assignments;
        }

        internal BlobAssetReference<BehaviorTreeBlob> BuildBlob(int expressionFunctionOffset, Allocator allocator)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<BehaviorTreeBlob>();
                root.Root = Root;
                builder.Construct(ref root.Nodes, nodes);
                builder.Construct(ref root.Children, children);
                builder.Construct(ref root.Parameters, parameters);

                var actionData = builder.Allocate(ref root.Actions, Actions.Length);
                for (var i = 0; i < Actions.Length; i++)
                    actionData[i] = new BehaviorTreeActionBlob
                    {
                        FunctionIndex = Noraneko.StaticFunctions.GeneratedStaticFunctionBindings.BehaviorActions
                            .IndexOf(Actions[i].Definition.Id),
                        ParameterOffset = Actions[i].ParameterOffset,
                        ParameterCount = Actions[i].ParameterCount
                    };

                var conditions = builder.Allocate(ref root.Conditions, Conditions.Length);
                for (var i = 0; i < Conditions.Length; i++)
                {
                    ref var condition = ref conditions[i];
                    var program = Conditions[i];
                    BuildExpression(ref builder, ref condition, program, expressionFunctionOffset);
                    expressionFunctionOffset += program.Functions.Length;
                }

                var assignments = builder.Allocate(ref root.Assignments, Assignments.Length);
                for (var i = 0; i < Assignments.Length; i++)
                {
                    ref var assignment = ref assignments[i];
                    assignment.Setter = Assignments[i].Setter;
                    var program = Assignments[i].Expression;
                    if (program == null) continue;
                    BuildExpression(ref builder, ref assignment.Expression, program, expressionFunctionOffset);
                    expressionFunctionOffset += program.Functions.Length;
                }
                return builder.CreateBlobAssetReference<BehaviorTreeBlob>(allocator);
            }
            finally
            {
                builder.Dispose();
            }
        }

        private static void BuildExpression(ref BlobBuilder builder, ref ExpressionProgramBlob destination,
            ExpressionProgram program, int functionOffset)
        {
            builder.Construct(ref destination.Instructions, program.Instructions);
            builder.Construct(ref destination.Constants, program.Constants);
            builder.Construct(ref destination.Getters, program.Getters);
            destination.StackSize = program.StackSize;
            destination.FunctionOffset = functionOffset;
        }
    }

    public static class BehaviorTreeCompiler
    {
        private const int MaxDepth = 128;

        public static BehaviorTreeProgram Compile(BehaviorTreeDataRow row, BehaviorTreeActionRegistry actions,
            ExpressionRegistry expressions, ExpressionSchema schema)
        {
            if (row == null) throw new ArgumentNullException(nameof(row));
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            if (expressions == null) throw new ArgumentNullException(nameof(expressions));
            if (schema == null) throw new ArgumentNullException(nameof(schema));
            if (row.nodes == null || row.nodes.Count == 0) throw new FormatException($"行为树 {row.Id} 缺少根节点。");

            var ids = new Dictionary<int, int>();
            for (var i = 0; i < row.nodes.Count; i++)
            {
                var node = row.nodes[i];
                if (node == null || node.id <= 0 || !ids.TryAdd(node.id, i))
                    throw new FormatException($"行为树 {row.Id} 的节点 ID 必须为唯一的正整数。");
                if (!float.IsFinite(node.position.x) || !float.IsFinite(node.position.y))
                    throw Error(row.Id, node.id, "画布位置无效。");
            }

            if (!ids.TryGetValue(row.rootId, out var root)) throw new FormatException($"行为树 {row.Id} 的根节点无效。");

            var nodes = new BehaviorTreeNode[row.nodes.Count];
            var parents = new int[nodes.Length];
            var children = new List<int>();
            var conditions = new List<ExpressionProgram>();
            var boundActions = new List<CompiledBehaviorAction>();
            var assignments = new List<CompiledBehaviorAssignment>();
            var parameters = new List<ExpressionValue>();
            for (var i = 0; i < nodes.Length; i++)
            {
                var config = row.nodes[i];
                var node = new BehaviorTreeNode
                {
                    Kind = config.kind,
                    FirstChild = children.Count
                };
                node.ChildCount = config.children?.Count ?? 0;
                CheckChildren(row.Id, config, node.ChildCount);
                node.FunctionIndex = BehaviorNodeFunctions.Bind(config.kind);
                if (config.children != null)
                {
                    foreach (var childId in config.children)
                    {
                        if (!ids.TryGetValue(childId, out var child) || child == root || ++parents[child] > 1)
                            throw Error(row.Id, config.id, "子节点不存在、指向根节点或被重复连接。");
                        children.Add(child);
                    }
                }

                if (node.Kind == BehaviorNodeKind.Condition)
                {
                    if (!BehaviorTreeCondition.TryCompile(config.condition, expressions, schema, out var program, out var diagnostic))
                    {
                        var location = diagnostic.NodeId > 0 ? $"表达式节点 {diagnostic.NodeId}：" : string.Empty;
                        throw Error(row.Id, config.id, location + diagnostic.Message);
                    }
                    node.Binding = conditions.Count;
                    conditions.Add(program);
                }
                else if (node.Kind == BehaviorNodeKind.Action)
                {
                    if (!actions.TryGet(config.actionId, out var action))
                        throw Error(row.Id, config.id, $"动作 {config.actionId} 未登记。");
                    var values = config.parameters ?? Array.Empty<ExpressionValue>();
                    if (values.Length != action.Parameters.Count)
                        throw Error(row.Id, config.id, "动作参数数量不匹配。");
                    for (var index = 0; index < values.Length; index++)
                        if (!values[index].IsValid || values[index].Kind != action.Parameters[index].DefaultValue.Kind)
                            throw Error(row.Id, config.id, $"参数 {action.Parameters[index].Label} 的类型或值无效。");

                    var error = action.Validate?.Invoke(values);
                    if (error != null) throw Error(row.Id, config.id, error);
                    node.Binding = boundActions.Count;
                    boundActions.Add(new CompiledBehaviorAction(action, parameters.Count));
                    parameters.AddRange(values);
                }
                else if (node.Kind == BehaviorNodeKind.Assignment)
                {
                    if (!BehaviorTreeAssignment.TryCompile(config.setterId, config.setterParameters, config.assignmentValue,
                            expressions, schema, out var program, out var setter, out var diagnostic))
                    {
                        var location = diagnostic.NodeId > 0 ? $"表达式节点 {diagnostic.NodeId}：" : string.Empty;
                        throw Error(row.Id, config.id, location + diagnostic.Message);
                    }
                    node.Binding = assignments.Count;
                    assignments.Add(new CompiledBehaviorAssignment(setter, program));
                }

                nodes[i] = node;
            }

            CheckReachability(row.Id, root, nodes, children);
            return new BehaviorTreeProgram(root, nodes, children.ToArray(), parameters.ToArray(),
                conditions.ToArray(), boundActions.ToArray(), assignments.ToArray());
        }

        public static bool TryCompile(BehaviorTreeDataRow row, BehaviorTreeActionRegistry actions,
            ExpressionRegistry expressions, ExpressionSchema schema, out BehaviorTreeProgram program, out string error)
        {
            try
            {
                program = Compile(row, actions, expressions, schema);
                error = null;
                return true;
            }
            catch (FormatException exception)
            {
                program = null;
                error = exception.Message;
                return false;
            }
        }

        private static void CheckChildren(int treeId, BehaviorTreeNodeConfig node, int count)
        {
            var valid = node.kind switch
            {
                BehaviorNodeKind.Sequence or BehaviorNodeKind.Selector => count > 0,
                BehaviorNodeKind.Inverter => count == 1,
                BehaviorNodeKind.Condition or BehaviorNodeKind.Action or BehaviorNodeKind.Assignment => count == 0,
                _ => false
            };
            if (!valid) throw Error(treeId, node.id, "节点类型或子节点数量无效。");
        }

        private static void CheckReachability(int treeId, int root, BehaviorTreeNode[] nodes, List<int> children)
        {
            var pending = new Stack<(int Node, int Depth)>();
            pending.Push((root, 1));
            var count = 0;
            while (pending.TryPop(out var item))
            {
                if (++count > nodes.Length) throw new FormatException($"行为树 {treeId} 存在循环。");
                if (item.Depth > MaxDepth)
                    throw new FormatException($"行为树 {treeId} 的节点层级超过 {MaxDepth} 层。");
                var node = nodes[item.Node];
                for (var i = 0; i < node.ChildCount; i++)
                    pending.Push((children[node.FirstChild + i], item.Depth + 1));
            }

            if (count != nodes.Length) throw new FormatException($"行为树 {treeId} 存在未连接到根节点的分支或循环。");
        }

        private static FormatException Error(int treeId, int nodeId, string error) =>
            new($"行为树 {treeId} 节点 {nodeId}：{error}");
    }
}
