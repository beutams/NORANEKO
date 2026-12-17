using System;
using System.Collections.Generic;
using Unity.Collections;

namespace Noraneko.Expressions
{
    public readonly struct ExpressionDiagnostic
    {
        public int NodeId { get; }
        public string Message { get; }

        internal ExpressionDiagnostic(int nodeId, string message)
        {
            NodeId = nodeId;
            Message = message;
        }
    }

    public static class ExpressionCompiler
    {
        // Bound the nested configuration and the evaluator's local stack.
        public const int MaxDepth = 64;

        public static ExpressionProgram Compile(ExpressionConfig config, ExpressionRegistry registry,
            ExpressionSchema schema, ExpressionValueKind expectedType)
        {
            if (TryCompile(config, registry, schema, expectedType, out var program, out var diagnostic))
                return program;

            throw new FormatException($"表达式节点 {diagnostic.NodeId}：{diagnostic.Message}");
        }

        public static bool TryCompile(ExpressionConfig config, ExpressionRegistry registry, ExpressionSchema schema,
            ExpressionValueKind expectedType, out ExpressionProgram program, out ExpressionDiagnostic diagnostic)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (schema == null) throw new ArgumentNullException(nameof(schema));
            if (!ExpressionRegistry.IsSupported(expectedType)) throw new ArgumentOutOfRangeException(nameof(expectedType));

            var compiler = new ProgramBuilder(registry, schema);
            program = compiler.Build(config, expectedType);
            diagnostic = compiler.Diagnostic;
            return program != null;
        }

        private sealed class ProgramBuilder
        {
            private readonly ExpressionRegistry registry;
            private readonly ExpressionSchema schema;
            private readonly Dictionary<int, ExpressionNodeConfig> nodes = new();
            private readonly HashSet<int> visited = new();
            private readonly HashSet<int> path = new();
            private readonly List<ExpressionInstruction> instructions = new();
            private readonly List<ExpressionValue> constants = new();
            private readonly List<GetterBinding> getters = new();
            private readonly List<ExpressionFunction> functions = new();
            private readonly Dictionary<string, int> functionIndices = new(StringComparer.Ordinal);
            private int stackSize;

            public ExpressionDiagnostic Diagnostic { get; private set; }

            public ProgramBuilder(ExpressionRegistry registry, ExpressionSchema schema)
            {
                this.registry = registry;
                this.schema = schema;
            }

            public ExpressionProgram Build(ExpressionConfig config, ExpressionValueKind expectedType)
            {
                if (config?.nodes == null || config.nodes.Length == 0)
                {
                    Fail(0, "表达式缺少根节点。");
                    return null;
                }

                foreach (var node in config.nodes)
                {
                    if (node == null || node.id <= 0 || !nodes.TryAdd(node.id, node))
                    {
                        Fail(node?.id ?? 0, "表达式节点 ID 必须为唯一的正整数。");
                        return null;
                    }
                }

                if (!Emit(config.rootId, expectedType, 1, 0)) return null;
                if (visited.Count != nodes.Count)
                {
                    foreach (var id in nodes.Keys)
                    {
                        if (visited.Contains(id)) continue;
                        Fail(id, "此节点无法从根节点访问。");
                        return null;
                    }
                }

                return new ExpressionProgram(instructions.ToArray(), constants.ToArray(), getters.ToArray(),
                    functions.ToArray(), stackSize, expectedType);
            }

            private bool Emit(int id, ExpressionValueKind expected, int depth, int previousValues)
            {
                if (!nodes.TryGetValue(id, out var node)) return Fail(id, "引用的节点不存在。");
                if (depth > MaxDepth) return Fail(id, $"表达式嵌套超过 {MaxDepth} 层。");
                if (path.Contains(id)) return Fail(id, "节点引用形成循环。");
                if (!visited.Add(id)) return Fail(id, "同一个节点被多个参数槽引用。请为各参数槽提供独立节点。");

                stackSize = Math.Max(stackSize, previousValues + 1);
                path.Add(id);
                var valid = node.kind switch
                {
                    ExpressionNodeKind.Constant => EmitConstant(node, expected),
                    ExpressionNodeKind.Getter => EmitGetter(node, expected),
                    ExpressionNodeKind.Call => EmitCall(node, expected, depth, previousValues),
                    _ => Fail(id, "节点类型无效。")
                };
                path.Remove(id);
                return valid;
            }

            private bool EmitConstant(ExpressionNodeConfig node, ExpressionValueKind expected)
            {
                if (node.arguments is { Length: > 0 }) return Fail(node.id, "常量节点不接收参数。");
                if (!node.constant.IsValid) return Fail(node.id, "常量值无效。");
                if (!CheckType(node.id, expected, node.constant.Kind)) return false;

                instructions.Add(new ExpressionInstruction
                {
                    Kind = ExpressionInstructionKind.Constant, Operand = constants.Count, NodeId = node.id
                });
                var constant = node.constant;
                if (constant.Kind == ExpressionValueKind.String && node.stringConstant != null)
                {
                    FixedString64Bytes text = default;
                    if (text.CopyFrom(node.stringConstant) != CopyError.None)
                        return Fail(node.id, $"字符串不能超过 {FixedString64Bytes.UTF8MaxLengthInBytes} 个 UTF-8 字节。");
                    constant = ExpressionValue.FromString(text);
                }
                constants.Add(constant);
                return true;
            }

            private bool EmitGetter(ExpressionNodeConfig node, ExpressionValueKind expected)
            {
                if (node.arguments is { Length: > 0 }) return Fail(node.id, "Getter 节点通过上下文槽取值。");
                if (!registry.TryGetGetter(node.symbolId, out var getter))
                    return Fail(node.id, $"Getter {node.symbolId} 未登记。");
                if (!CheckType(node.id, expected, getter.ReturnType)) return false;
                if (!AccessParameter.TryBind(getter.Parameters, node.accessParameters, out var parameters, out var error))
                    return Fail(node.id, error);
                if (!schema.TryGetSlotIndex(node.sourceSlot, out var slot))
                    return Fail(node.id, $"上下文槽 {node.sourceSlot} 不可用。");
                if (schema.Slots[slot].SourceType != getter.SourceType)
                    return Fail(node.id, $"上下文槽 {node.sourceSlot} 与 Getter 的数据源类型不匹配。");

                instructions.Add(new ExpressionInstruction
                {
                    Kind = ExpressionInstructionKind.Getter, Operand = getters.Count, NodeId = node.id
                });
                getters.Add(new GetterBinding(new FixedString128Bytes(getter.Id), getter.Index, slot,
                    getter.ReturnType, parameters));
                return true;
            }

            private bool EmitCall(ExpressionNodeConfig node, ExpressionValueKind expected, int depth, int previousValues)
            {
                if (!registry.TryGetFunction(node.symbolId, out var function))
                    return Fail(node.id, $"函数 {node.symbolId} 未登记。");
                if (!CheckType(node.id, expected, function.ReturnType)) return false;
                if ((node.arguments?.Length ?? 0) != function.ParameterTypes.Count)
                    return Fail(node.id, $"函数 {function.Label} 需要 {function.ParameterTypes.Count} 个参数。");

                if (function.Mode != ExpressionEvaluationMode.Eager)
                    return EmitShortCircuit(node, function.Mode, depth, previousValues);

                for (var i = 0; i < function.ParameterTypes.Count; i++)
                    if (!Emit(node.arguments[i], function.ParameterTypes[i], depth + 1, previousValues + i))
                        return false;

                if (!functionIndices.TryGetValue(function.Id, out var index))
                {
                    index = functions.Count;
                    functionIndices.Add(function.Id, index);
                    functions.Add(function.Execute);
                }
                instructions.Add(new ExpressionInstruction
                {
                    Kind = ExpressionInstructionKind.Call, Operand = index, NodeId = node.id,
                    ParameterCount = (byte)function.ParameterTypes.Count, ResultType = function.ReturnType
                });
                return true;
            }

            private bool EmitShortCircuit(ExpressionNodeConfig node, ExpressionEvaluationMode mode, int depth, int previousValues)
            {
                if (!Emit(node.arguments[0], ExpressionValueKind.Bool, depth + 1, previousValues)) return false;
                var branchIndex = instructions.Count;
                instructions.Add(default);
                if (!Emit(node.arguments[1], ExpressionValueKind.Bool, depth + 1, previousValues)) return false;

                instructions[branchIndex] = new ExpressionInstruction
                {
                    Kind = mode == ExpressionEvaluationMode.And
                        ? ExpressionInstructionKind.JumpIfFalse : ExpressionInstructionKind.JumpIfTrue,
                    Operand = instructions.Count, NodeId = node.id
                };
                return true;
            }

            private bool CheckType(int id, ExpressionValueKind expected, ExpressionValueKind actual) =>
                expected == actual || Fail(id, $"期望 {expected}，实际为 {actual}。");

            private bool Fail(int id, string message)
            {
                Diagnostic = new ExpressionDiagnostic(id, message);
                return false;
            }
        }
    }
}
