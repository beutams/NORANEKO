using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Noraneko.ECS;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.StateScripts
{
    public enum StateScriptPort : byte
    {
        In, Start, Stop, Next, True, False, OnTrue, OnFalse,
        OnChangeTrue, OnChangeFalse, OnStart, OnUpdate, OnStop, OnEnd, OnUnavailable, OnEvent
    }

    internal struct StateScriptNodeBlob
    {
        public int Id;
        public StateScriptNodeKind Kind;
        public int SkillId;
        public CombatEventType EventType;
        public CombatEventRole EventRole;
        public int Setter;
        public FixedString64Bytes SubgraphSlot;
        public int Expression;
        public int FirstEdge;
        public int EdgeCount;
    }

    internal struct StateScriptEdgeBlob
    {
        public int To;
        public StateScriptPort Output;
        public StateScriptPort Input;
    }

    internal struct StateScriptGraphBlob
    {
        public int Entry;
        public int EnabledExpression;
        public StateScriptGraphKind Kind;
        public byte HasEnd;
        public BlobArray<SetterBinding> Setters;
        public BlobArray<StateScriptNodeBlob> Nodes;
        public BlobArray<StateScriptEdgeBlob> Edges;
        public BlobArray<int> UpdateOrder;
        public BlobArray<int> EventListeners;
        public BlobArray<ExpressionProgramBlob> Expressions;
    }

    public static class StateScriptBindings
    {
        public static ExpressionRegistry Expressions { get; } = ExpressionRegistry.CreateDefault();
        public static ExpressionSchema Schema { get; } =
            new(new ExpressionSourceSlot("self", "自己", "unit"));

        static StateScriptBindings() =>
            ComponentAccessRegistry.Default.RegisterGetters(Expressions, "unit");
    }

    public sealed class StateScriptProgram
    {
        internal readonly StateScriptNodeBlob[] Nodes;
        internal readonly StateScriptEdgeBlob[] Edges;
        internal readonly SetterBinding[] Setters;
        internal readonly int[] UpdateOrder;
        internal readonly ExpressionProgram[] Expressions;
        internal readonly int Entry;
        internal readonly int EnabledExpression;
        internal readonly StateScriptGraphKind Kind;
        internal readonly byte HasEnd;

        internal StateScriptProgram(StateScriptNodeBlob[] nodes, StateScriptEdgeBlob[] edges,
            int[] updateOrder, SetterBinding[] setters, ExpressionProgram[] expressions, int entry, int enabledExpression,
            StateScriptGraphKind kind, byte hasEnd)
        {
            Nodes = nodes;
            Setters = setters;
            Edges = edges;
            UpdateOrder = updateOrder;
            Expressions = expressions;
            Entry = entry;
            EnabledExpression = enabledExpression;
            Kind = kind;
            HasEnd = hasEnd;
        }

        internal BlobAssetReference<StateScriptGraphBlob> BuildBlob(int functionOffset, Allocator allocator)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<StateScriptGraphBlob>();
            root.Entry = Entry;
            root.EnabledExpression = EnabledExpression;
            root.Kind = Kind;
            root.HasEnd = HasEnd;
            builder.Construct(ref root.Nodes, Nodes);
            builder.Construct(ref root.Setters, Setters);
            builder.Construct(ref root.Edges, Edges);
            builder.Construct(ref root.UpdateOrder, UpdateOrder);
            builder.Construct(ref root.EventListeners, UpdateOrder
                .Where(i => Nodes[i].Kind == StateScriptNodeKind.EventListener).ToArray());
            var expressions = builder.Allocate(ref root.Expressions, Expressions.Length);
            for (var i = 0; i < Expressions.Length; i++)
            {
                var source = Expressions[i];
                ref var target = ref expressions[i];
                builder.Construct(ref target.Instructions, source.Instructions);
                builder.Construct(ref target.Constants, source.Constants);
                builder.Construct(ref target.Getters, source.Getters);
                target.StackSize = source.StackSize;
                target.FunctionOffset = functionOffset;
                functionOffset += source.Functions.Length;
            }
            return builder.CreateBlobAssetReference<StateScriptGraphBlob>(allocator);
        }
    }

    public static class StateScriptCompiler
    {
        public static int[] GetUpdateOrder(StateScriptDataRow row, StateScriptSide side)
        {
            var program = Compile(row, side);
            return program.UpdateOrder.Where(index => program.Nodes[index].Kind is StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener)
                .Select(index => program.Nodes[index].Id).ToArray();
        }

        public static StateScriptProgram Compile(StateScriptDataRow row, StateScriptSide side)
        {
            if (row == null) throw new ArgumentNullException(nameof(row));
            if (side == StateScriptSide.Common) throw new ArgumentException("需要客户端或服务器端。", nameof(side));
            if (!Enum.IsDefined(typeof(StateScriptGraphKind), row.graphKind))
                throw Error(row, "图类型无效。");
            var groups = new Dictionary<int, StateScriptGroupConfig>();
            foreach (var group in row.groups ?? throw Error(row, "缺少分组列表。"))
                if (group == null || group.id <= 0 || !groups.TryAdd(group.id, group) ||
                    !Enum.IsDefined(typeof(StateScriptSide), group.side) ||
                    !float.IsFinite(group.bounds.x) || !float.IsFinite(group.bounds.y) ||
                    !float.IsFinite(group.bounds.width) || !float.IsFinite(group.bounds.height) ||
                    group.bounds.width <= 0f || group.bounds.height <= 0f)
                    throw Error(row, "分组 ID、运行端或矩形范围无效。");

            var all = new Dictionary<int, StateScriptNodeConfig>();
            foreach (var node in row.nodes ?? throw Error(row, "缺少节点列表。"))
            {
                if (node == null || node.id <= 0 || !all.TryAdd(node.id, node) ||
                    !Enum.IsDefined(typeof(StateScriptNodeKind), node.kind) ||
                    !float.IsFinite(node.position.x) || !float.IsFinite(node.position.y))
                    throw Error(row, "节点 ID、类型或位置无效。");
                if (node.kind == StateScriptNodeKind.AttackEvent)
                    throw Error(row, $"节点 {node.id} 的攻击事件接收接口尚未定义，当前不能保存为可运行配置。");
            }
            var roles = all.Keys.ToDictionary(id => id, _ => StateScriptSide.Common);
            foreach (var group in groups.Values)
            {
                if (group.side == StateScriptSide.Common) continue;
                foreach (var node in all.Values)
                {
                    if (!StateScriptGroupLayout.Contains(group, node)) continue;
                    if (roles[node.id] != StateScriptSide.Common && roles[node.id] != group.side)
                        throw Error(row, $"节点 {node.id} 同时位于客户端和服务器组。");
                    roles[node.id] = group.side;
                }
            }
            foreach (var node in all.Values)
            {
                if (node.kind != StateScriptNodeKind.EventListener) continue;
                if (roles[node.id] == StateScriptSide.Client)
                    throw Error(row, $"事件监听节点 {node.id} 只能在服务器或公共区域使用。");
                if (node.eventType == CombatEventType.None || !Enum.IsDefined(typeof(CombatEventType), node.eventType) ||
                    !Enum.IsDefined(typeof(CombatEventRole), node.eventRole))
                    throw Error(row, $"事件监听节点 {node.id} 的事件或身份无效。");
                roles[node.id] = StateScriptSide.Server;
            }
            var entries = all.Values.Count(node => node.kind == StateScriptNodeKind.Entry);
            if (entries != 1) throw Error(row, "需要且只能有一个入口节点。");
            if (row.graphKind == StateScriptGraphKind.Subgraph &&
                !all.Values.Any(node => node.kind == StateScriptNodeKind.EndSubgraph))
                throw Error(row, "子图需要至少一个结束子图节点。");
            if (row.graphKind == StateScriptGraphKind.Unit &&
                all.Values.Any(node => node.kind == StateScriptNodeKind.EndSubgraph))
                throw Error(row, "单位主图不能包含结束子图节点。");
            var entryConfig = all.Values.First(node => node.kind == StateScriptNodeKind.Entry);
            if (roles[entryConfig.id] != StateScriptSide.Common)
                throw Error(row, "入口节点必须属于公共区域。");

            var kept = row.nodes.Where(node => roles[node.id] is StateScriptSide.Common ||
                roles[node.id] == side).ToArray();
            var indices = kept.Select((node, index) => (node.id, index)).ToDictionary(pair => pair.id, pair => pair.index);
            if (row.edges == null) throw Error(row, "缺少连线列表。");
            var uniqueEdges = new HashSet<(int, string, int, string)>();
            foreach (var edge in row.edges)
            {
                if (edge == null || !all.TryGetValue(edge.from, out var source) ||
                    !all.TryGetValue(edge.to, out var target) ||
                    !Enum.TryParse(edge.output, out StateScriptPort output) ||
                    !Enum.TryParse(edge.input, out StateScriptPort input) ||
                    edge.waypoints != null && edge.waypoints.Any(point =>
                        !float.IsFinite(point.x) || !float.IsFinite(point.y)) ||
                    !ValidOutput(source.kind, output) || !ValidInput(target.kind, input) ||
                    !uniqueEdges.Add((edge.from, edge.output, edge.to, edge.input)))
                    throw Error(row, "连线引用或端口无效。");
            }
            var compiledEdges = new List<StateScriptEdgeBlob>();
            var compiledNodes = new StateScriptNodeBlob[kept.Length];
            var setters = new List<SetterBinding>();
            var expressions = new List<ExpressionProgram>();
            var enabledExpression = -1;
            if (!StateScriptDataRow.IsEnabledConditionEmpty(row.enabledCondition))
            {
                expressions.Add(ExpressionCompiler.Compile(row.enabledCondition, StateScriptBindings.Expressions,
                    StateScriptBindings.Schema, ExpressionValueKind.Bool));
                enabledExpression = 0;
            }
            for (var i = 0; i < kept.Length; i++)
            {
                var config = kept[i];
                var node = new StateScriptNodeBlob
                {
                    Id = config.id,
                    Kind = config.kind,
                    SkillId = config.skillId,
                    EventType = config.eventType,
                    EventRole = config.eventType == CombatEventType.Move ? CombatEventRole.Source : config.eventRole,
                    FirstEdge = compiledEdges.Count,
                    Expression = -1
                };
                if (config.kind is StateScriptNodeKind.Condition or StateScriptNodeKind.Listener)
                {
                    var program = ExpressionCompiler.Compile(config.condition, CombatExpressions.Registry,
                        config.kind == StateScriptNodeKind.Listener ? StateScriptBindings.Schema :
                            CombatExpressions.ScriptSchema, ExpressionValueKind.Bool);
                    node.Expression = expressions.Count;
                    expressions.Add(program);
                }
                if (config.kind == StateScriptNodeKind.Assignment)
                {
                    if (!SetterBinding.TryBind(config.setterId, config.setterParameters, out var setter, out var error))
                        throw Error(row, $"节点 {config.id} 的 Set 配置无效。{error}");
                    node.Setter = setters.Count;
                    setters.Add(setter);
                    if (!setter.Parameters.IgnoreValue)
                    {
                        node.Expression = expressions.Count;
                        expressions.Add(ExpressionCompiler.Compile(config.value, CombatExpressions.Registry,
                            CombatExpressions.ScriptSchema, setter.ValueType));
                    }
                }
                if (config.kind is StateScriptNodeKind.SwitchSubgraph or StateScriptNodeKind.RunSubgraph)
                {
                    if (string.IsNullOrWhiteSpace(config.subgraphSlot) ||
                        new FixedString64Bytes(config.subgraphSlot).Length == 0)
                        throw Error(row, $"节点 {config.id} 需要运行槽。");
                    node.SubgraphSlot = new FixedString64Bytes(config.subgraphSlot);
                }
                if (config.kind == StateScriptNodeKind.SwitchSubgraph)
                {
                    var program = ExpressionCompiler.Compile(config.subgraphIdExpression,
                        StateScriptBindings.Expressions, StateScriptBindings.Schema, ExpressionValueKind.Int);
                    node.Expression = expressions.Count;
                    expressions.Add(program);
                }
                if (config.kind == StateScriptNodeKind.ExecuteSkill && config.skillId <= 0)
                    throw Error(row, $"节点 {config.id} 需要有效的技能 ID。");

                foreach (var edge in row.edges.Where(edge => edge != null && edge.from == config.id && indices.ContainsKey(edge.to))
                             .OrderBy(edge => all[edge.to].position.y).ThenBy(edge => edge.to))
                {
                    if (!Enum.TryParse(edge.output, out StateScriptPort output) ||
                        !Enum.TryParse(edge.input, out StateScriptPort input) ||
                        !ValidOutput(config.kind, output) || !ValidInput(all[edge.to].kind, input))
                        throw Error(row, $"节点 {config.id} 的连线端口无效。");
                    compiledEdges.Add(new StateScriptEdgeBlob { To = indices[edge.to], Output = output, Input = input });
                }
                node.EdgeCount = compiledEdges.Count - node.FirstEdge;
                compiledNodes[i] = node;
            }

            var entry = indices[entryConfig.id];
            var colors = new byte[kept.Length];
            for (var i = 0; i < kept.Length; i++) CheckImmediateCycle(i);
            var visited = new bool[kept.Length];
            var queue = new Queue<int>();
            var order = new List<int>();
            queue.Enqueue(entry);
            visited[entry] = true;
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (compiledNodes[current].Kind is StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener or StateScriptNodeKind.RunSubgraph)
                    order.Add(current);
                var node = compiledNodes[current];
                for (var j = 0; j < node.EdgeCount; j++)
                {
                    var target = compiledEdges[node.FirstEdge + j].To;
                    if (visited[target]) continue;
                    visited[target] = true;
                    queue.Enqueue(target);
                }
            }
            // Side pruning can leave a branch disconnected; those nodes remain inert in this World.
            return new StateScriptProgram(compiledNodes, compiledEdges.ToArray(), order.ToArray(),
                setters.ToArray(), expressions.ToArray(), entry, enabledExpression, row.graphKind,
                (byte)(compiledNodes.Where((node, index) => visited[index])
                    .Any(node => node.Kind == StateScriptNodeKind.EndSubgraph) ? 1 : 0));

            void CheckImmediateCycle(int index)
            {
                if (compiledNodes[index].Kind is StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener or StateScriptNodeKind.RunSubgraph) return;
                if (colors[index] == 2) return;
                if (colors[index] == 1) throw Error(row, $"节点 {compiledNodes[index].Id} 形成即时执行循环。");
                colors[index] = 1;
                var node = compiledNodes[index];
                for (var j = 0; j < node.EdgeCount; j++)
                    CheckImmediateCycle(compiledEdges[node.FirstEdge + j].To);
                colors[index] = 2;
            }
        }

        private static bool ValidInput(StateScriptNodeKind kind, StateScriptPort port) => kind switch
        {
            StateScriptNodeKind.Entry => false,
            StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener or StateScriptNodeKind.RunSubgraph =>
                port is StateScriptPort.Start or StateScriptPort.Stop,
            _ => port == StateScriptPort.In
        };

        private static bool ValidOutput(StateScriptNodeKind kind, StateScriptPort port) => kind switch
        {
            StateScriptNodeKind.Entry or StateScriptNodeKind.Assignment or StateScriptNodeKind.ExecuteSkill =>
                port == StateScriptPort.Next,
            StateScriptNodeKind.SwitchSubgraph =>
                port is StateScriptPort.Next or StateScriptPort.OnUnavailable,
            StateScriptNodeKind.Condition => port is StateScriptPort.True or StateScriptPort.False,
            StateScriptNodeKind.EventListener => port is StateScriptPort.OnStart or StateScriptPort.OnEvent or StateScriptPort.OnStop,
            StateScriptNodeKind.Listener => port is StateScriptPort.OnStart or StateScriptPort.OnUpdate or
                StateScriptPort.OnStop or StateScriptPort.OnTrue or StateScriptPort.OnFalse or
                StateScriptPort.OnChangeTrue or StateScriptPort.OnChangeFalse,
            StateScriptNodeKind.RunSubgraph => port is StateScriptPort.OnStart or StateScriptPort.OnUpdate or
                StateScriptPort.OnStop or StateScriptPort.OnEnd or StateScriptPort.OnUnavailable,
            _ => false
        };

        private static FormatException Error(StateScriptDataRow row, string detail) =>
            new($"StateScript {row.Id}：{detail}");
    }
}
