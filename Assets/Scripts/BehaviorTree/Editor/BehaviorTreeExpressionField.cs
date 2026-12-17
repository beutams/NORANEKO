using System;
using System.Collections.Generic;
using Noraneko.Expressions;
using Noraneko.Animations.Editor;
using UnityEditor;
using UnityEngine;
using Unity.Mathematics;

namespace Noraneko.BehaviorTrees.Editor
{
    internal static class BehaviorTreeExpressionField
    {
        /// <summary>Returns a new configuration when edited so the host can apply its own undo and save flow.</summary>
        internal static bool Draw(ref ExpressionConfig expression,
            Func<ExpressionSourceSlot, ExpressionGetterDefinition, bool> isGetterAvailable,
            ExpressionValueKind expectedType, string title,
            ExpressionRegistry registry = null, ExpressionSchema schema = null, string[] stringChoices = null)
        {
            registry ??= BehaviorTreeBindings.Expressions;
            schema ??= BehaviorTreeBindings.Schema;

            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                if (expression == null)
                {
                    if (!GUILayout.Button("添加表达式", GUILayout.Width(90))) return false;
                    expression = ExpressionConfig.CreateConstant(DefaultValue(expectedType));
                    return true;
                }
                if (GUILayout.Button("清除", GUILayout.Width(55)))
                {
                    expression = null;
                    return true;
                }
            }

            var draft = new Draft(expression, registry, schema, isGetterAvailable, stringChoices);
            var rootId = draft.DrawNode("结果", expression.rootId, expectedType, 1);
            if (draft.Changed) expression = draft.Build(rootId);
            if (!ExpressionCompiler.TryCompile(expression, registry, schema, expectedType, out _, out var diagnostic))
            {
                var location = diagnostic.NodeId > 0 ? $"节点 {diagnostic.NodeId}：" : string.Empty;
                EditorGUILayout.HelpBox(location + diagnostic.Message, MessageType.Error);
            }
            return draft.Changed;
        }

        private static ExpressionValue DefaultValue(ExpressionValueKind type) => BehaviorTreeValueField.Default(type);

        private sealed class Draft
        {
            private readonly Dictionary<int, ExpressionNodeConfig> nodes = new();
            private readonly HashSet<int> path = new();
            private readonly ExpressionRegistry registry;
            private readonly ExpressionSchema schema;
            private readonly Func<ExpressionSourceSlot, ExpressionGetterDefinition, bool> isGetterAvailable;
            private readonly Dictionary<(ExpressionValueKind Type, bool AllowNestedFunctions), List<Choice>> choices = new();
            private readonly Dictionary<ExpressionValueKind, List<GetterChoice>> getterChoices = new();
            private readonly string[] stringChoices;
            private int nextId = 1;

            public bool Changed { get; private set; }

            public Draft(ExpressionConfig expression, ExpressionRegistry registry, ExpressionSchema schema,
                Func<ExpressionSourceSlot, ExpressionGetterDefinition, bool> isGetterAvailable, string[] stringChoices)
            {
                this.stringChoices = stringChoices;
                this.registry = registry;
                this.schema = schema;
                this.isGetterAvailable = isGetterAvailable;
                if (expression.nodes == null) return;
                foreach (var node in expression.nodes)
                    if (node != null && node.id > 0) nodes.TryAdd(node.id, node);
            }

            public int DrawNode(string label, int id, ExpressionValueKind expectedType, int depth)
            {
                if (depth > ExpressionCompiler.MaxDepth)
                {
                    EditorGUILayout.LabelField(label, "已达表达式嵌套上限");
                    return id;
                }
                if (!path.Add(id))
                {
                    EditorGUILayout.LabelField(label, "节点引用无效");
                    return GUILayout.Button("替换为常量") ? CreateConstant(expectedType) : id;
                }

                try
                {
                    nodes.TryGetValue(id, out var node);
                    var options = GetChoices(expectedType, depth < ExpressionCompiler.MaxDepth);
                    var selected = options.FindIndex(choice => choice.Matches(node, expectedType));
                    var offset = selected < 0 ? 1 : 0;
                    var displayLabels = new string[options.Count + offset];
                    if (offset != 0) displayLabels[0] = "请选择表达式";
                    for (var i = 0; i < options.Count; i++) displayLabels[i + offset] = options[i].Label;

                    var next = EditorGUILayout.Popup(label, selected + offset, displayLabels) - offset;
                    if (next >= 0 && next != selected)
                        return ReplaceNode(id, node, options[next], expectedType);
                    if (next < 0 || node == null) return id;

                    var choice = options[next];
                    using var indent = new EditorGUI.IndentLevelScope();
                    if (choice.Kind == ExpressionNodeKind.Constant) DrawConstant(node);
                    if (choice.Kind == ExpressionNodeKind.Getter) DrawGetter(node, expectedType);
                    if (choice.Function != null) DrawArguments(node, choice.Function, depth);
                    return id;
                }
                finally
                {
                    path.Remove(id);
                }
            }

            private List<Choice> GetChoices(ExpressionValueKind type, bool allowNestedFunctions)
            {
                var key = (type, allowNestedFunctions);
                if (choices.TryGetValue(key, out var list)) return list;
                list = new List<Choice>
                {
                    new(ExpressionNodeKind.Constant, "常量"),
                    new(ExpressionNodeKind.Getter, "Get")
                };
                foreach (var function in registry.GetFunctions(type))
                    if (allowNestedFunctions || function.ParameterTypes.Count == 0)
                        list.Add(new Choice(ExpressionNodeKind.Call, $"函数 · {function.Label}", function.Id, function: function));

                choices.Add(key, list);
                return list;
            }

            private List<GetterChoice> GetGetterChoices(ExpressionValueKind type)
            {
                if (getterChoices.TryGetValue(type, out var list)) return list;

                list = new List<GetterChoice>();
                foreach (var slot in schema.Slots)
                {
                    foreach (var getter in registry.GetGetters(type, slot.SourceType))
                    {
                        if (isGetterAvailable != null && !isGetterAvailable(slot, getter)) continue;
                        var label = schema.Slots.Count == 1 ? getter.Id : $"{slot.Id} · {getter.Id}";
                        list.Add(new GetterChoice(label, getter.Id, slot.Id));
                    }
                }

                getterChoices.Add(type, list);
                return list;
            }

            private void DrawGetter(ExpressionNodeConfig node, ExpressionValueKind type)
            {
                var options = GetGetterChoices(type);
                var selected = options.FindIndex(choice => choice.Id == node.symbolId && choice.SourceSlot == node.sourceSlot);
                var offset = selected < 0 ? 1 : 0;
                var labels = new string[options.Count + offset];
                if (offset != 0)
                {
                    if (string.IsNullOrEmpty(node.symbolId))
                        labels[0] = options.Count == 0 ? "没有可用的 Get 函数" : "请选择 Get 函数";
                    else
                    {
                        labels[0] = $"{node.symbolId}（当前不可用）";
                    }
                }

                for (var i = 0; i < options.Count; i++) labels[i + offset] = options[i].Label;
                using var disabled = new EditorGUI.DisabledScope(options.Count == 0);
                var next = EditorGUILayout.Popup("值", selected + offset, labels) - offset;
                if (next < 0) return;
                var choice = options[next];
                var parameters = next == selected ? node.accessParameters : Array.Empty<string>();
                var edited = registry.TryGetGetter(choice.Id, out var getter) &&
                    AccessParameterField.Draw(getter.Parameters, ref parameters, out _, showError: false);
                if (next == selected && !edited) return;
                nodes[node.id] = new ExpressionNodeConfig
                {
                    id = node.id, kind = ExpressionNodeKind.Getter, symbolId = choice.Id, sourceSlot = choice.SourceSlot,
                    accessParameters = parameters
                };
                Changed = true;
            }

            private void DrawConstant(ExpressionNodeConfig node)
            {
                if (node.constant.Kind == ExpressionValueKind.String)
                {
                    var text = AnimationSelection.DrawName("值", node.stringConstant, stringChoices);
                    if (text == node.stringConstant || string.IsNullOrEmpty(text) && string.IsNullOrEmpty(node.stringConstant)) return;
                    nodes[node.id] = new ExpressionNodeConfig
                    {
                        id = node.id, kind = node.kind, constant = ExpressionValue.FromString(default), stringConstant = text
                    };
                    Changed = true;
                    return;
                }
                var previous = node.constant;
                EditorGUI.BeginChangeCheck();
                var value = BehaviorTreeValueField.Draw("值", previous);
                if (!EditorGUI.EndChangeCheck()) return;

                nodes[node.id] = new ExpressionNodeConfig { id = node.id, kind = node.kind, constant = value };
                Changed = true;
            }

            private void DrawArguments(ExpressionNodeConfig node, ExpressionFunctionDefinition function, int depth)
            {
                var previous = node.arguments ?? Array.Empty<int>();
                var next = new int[function.ParameterTypes.Count];
                var update = false;
                for (var index = 0; index < next.Length; index++)
                {
                    var existing = index < previous.Length ? previous[index] : 0;
                    var label = next.Length == 2 ? (index == 0 ? "左参数" : "右参数") : $"参数 {index + 1}";
                    next[index] = DrawNode(label, existing, function.ParameterTypes[index], depth + 1);
                    update |= existing != next[index];
                }
                if (previous.Length != next.Length && GUILayout.Button("修复参数列表"))
                {
                    for (var i = 0; i < next.Length; i++)
                        if (!nodes.ContainsKey(next[i])) next[i] = CreateConstant(function.ParameterTypes[i]);
                    update = true;
                }
                if (!update) return;

                nodes[node.id] = new ExpressionNodeConfig
                {
                    id = node.id, kind = node.kind, symbolId = node.symbolId, arguments = next
                };
                Changed = true;
            }

            private int ReplaceNode(int id, ExpressionNodeConfig previous, Choice choice, ExpressionValueKind type)
            {
                if (id <= 0 || previous == null) id = GetNewId();
                var node = new ExpressionNodeConfig
                {
                    id = id, kind = choice.Kind, symbolId = choice.SymbolId
                };
                if (choice.Kind == ExpressionNodeKind.Constant) node.constant = DefaultValue(type);
                if (choice.Function != null)
                {
                    registry.TryGetFunction(previous?.symbolId, out var previousFunction);
                    var parameters = choice.Function.ParameterTypes;
                    node.arguments = new int[parameters.Count];
                    for (var i = 0; i < parameters.Count; i++)
                    {
                        var canKeep = previous?.arguments != null && i < previous.arguments.Length &&
                            previousFunction != null && i < previousFunction.ParameterTypes.Count &&
                            previousFunction.ParameterTypes[i] == parameters[i] && nodes.ContainsKey(previous.arguments[i]) &&
                            !path.Contains(previous.arguments[i]);
                        node.arguments[i] = canKeep ? previous.arguments[i] : CreateConstant(parameters[i]);
                    }
                }

                nodes[id] = node;
                Changed = true;
                return id;
            }

            private int CreateConstant(ExpressionValueKind type)
            {
                var id = GetNewId();
                nodes.Add(id, new ExpressionNodeConfig
                {
                    id = id, kind = ExpressionNodeKind.Constant, constant = DefaultValue(type)
                });
                Changed = true;
                return id;
            }

            private int GetNewId()
            {
                while (nodes.ContainsKey(nextId) || path.Contains(nextId)) nextId++;
                return nextId++;
            }

            public ExpressionConfig Build(int rootId)
            {
                var pending = new Stack<int>();
                var reachable = new HashSet<int>();
                var output = new List<ExpressionNodeConfig>();
                pending.Push(rootId);
                while (pending.TryPop(out var id))
                {
                    if (!reachable.Add(id) || !nodes.TryGetValue(id, out var node)) continue;
                    output.Add(node);
                    if (node.arguments == null) continue;
                    foreach (var argument in node.arguments) pending.Push(argument);
                }
                output.Sort((left, right) => left.id.CompareTo(right.id));
                return new ExpressionConfig { rootId = rootId, nodes = output.ToArray() };
            }
        }

        private readonly struct GetterChoice
        {
            public readonly string Label;
            public readonly string Id;
            public readonly string SourceSlot;

            public GetterChoice(string label, string id, string sourceSlot)
            {
                Label = label;
                Id = id;
                SourceSlot = sourceSlot;
            }
        }

        private readonly struct Choice
        {
            public readonly ExpressionNodeKind Kind;
            public readonly string Label;
            public readonly string SymbolId;
            public readonly ExpressionFunctionDefinition Function;

            public Choice(ExpressionNodeKind kind, string label, string symbolId = null,
                ExpressionFunctionDefinition function = null)
            {
                Kind = kind;
                Label = label;
                SymbolId = symbolId;
                Function = function;
            }

            public bool Matches(ExpressionNodeConfig node, ExpressionValueKind type)
            {
                if (node == null || node.kind != Kind) return false;
                return Kind switch
                {
                    ExpressionNodeKind.Constant => node.constant.Kind == type,
                    ExpressionNodeKind.Getter => true,
                    _ => node.symbolId == SymbolId
                };
            }
        }
    }

    internal static class BehaviorTreeValueField
    {
        internal static ExpressionValue Default(ExpressionValueKind type) => type switch
        {
            ExpressionValueKind.String => ExpressionValue.FromString(default),
            ExpressionValueKind.Bool => ExpressionValue.FromBool(false),
            ExpressionValueKind.Int => ExpressionValue.FromInt(0),
            ExpressionValueKind.Float2 => ExpressionValue.FromFloat2(default),
            ExpressionValueKind.Float3 => ExpressionValue.FromFloat3(default),
            ExpressionValueKind.Float4 => ExpressionValue.FromFloat4(default),
            _ => ExpressionValue.FromFloat(0f)
        };

        internal static ExpressionValue Draw(string label, ExpressionValue value)
        {
            switch (value.Kind)
            {
                case ExpressionValueKind.Bool:
                    return ExpressionValue.FromBool(EditorGUILayout.Toggle(label, value.Bool));
                case ExpressionValueKind.Int:
                    return ExpressionValue.FromInt(EditorGUILayout.IntField(label, value.Int));
                case ExpressionValueKind.Float2:
                {
                    var current = value.Float2;
                    var next = EditorGUILayout.Vector2Field(label, new Vector2(current.x, current.y));
                    return ExpressionValue.FromFloat2(new float2(next.x, next.y));
                }
                case ExpressionValueKind.Float3:
                {
                    var current = value.Float3;
                    var next = EditorGUILayout.Vector3Field(label, new Vector3(current.x, current.y, current.z));
                    return ExpressionValue.FromFloat3(new float3(next.x, next.y, next.z));
                }
                case ExpressionValueKind.Float4:
                {
                    var current = value.Float4;
                    var next = EditorGUILayout.Vector4Field(label, new Vector4(current.x, current.y, current.z, current.w));
                    return ExpressionValue.FromFloat4(new float4(next.x, next.y, next.z, next.w));
                }
                default:
                    return ExpressionValue.FromFloat(EditorGUILayout.FloatField(label, value.Float));
            }
        }
    }
}
