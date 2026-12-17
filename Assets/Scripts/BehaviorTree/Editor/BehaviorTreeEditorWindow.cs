using System;
using System.Collections.Generic;
using System.Linq;
using AIGameFramework.Architecture;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.BehaviorTrees.Editor
{
    public sealed partial class BehaviorTreeEditorWindow : FlowGraphEditorWindow<BehaviorTreeNodeConfig, (int From, int To)>
    {
        private static readonly string[] Kinds = { "顺序", "选择", "条件", "动作", "反转", "赋值" };
        [SerializeField] private List<BehaviorTreeDataRow> trees = new();
        private int treeId;
        [SerializeField] private int nodeId;

        private BehaviorTreeDataRow Tree => selectedUnit.Component != null ? trees.Find(tree => tree.Id == treeId) : null;
        protected override GraphMode AvailableModes => GraphMode.General | GraphMode.Directory;

        [MenuItem("Tools/Behavior Tree Editor")]
        private static void Open() =>
            GetWindow<BehaviorTreeEditorWindow>("行为树编辑器").minSize = new Vector2(950, 480);

        protected override void OnEnable()
        {
            base.OnEnable();
            saveChangesMessage = "行为树表有未保存的修改。";
            if (!loaded) LoadTable();
            RefreshUnits();
            EditorApplication.projectChanged += MarkUnitsDirty;
            hasUnsavedChanges = dirty;
        }

        protected override void OnDisable()
        {
            EditorApplication.projectChanged -= MarkUnitsDirty;
            base.OnDisable();
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Layout)
            {
                if (unitListDirty) RefreshUnits();
                else if (selectedUnit.Component != null && selectedUnit.Component.TreeId != treeId) SelectUnit(selectedUnit);
            }
            DrawEditorLayout(status);
        }

        [Shortcut("NORANEKO/Save Behavior Trees", typeof(BehaviorTreeEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((BehaviorTreeEditorWindow)args.context).SaveChanges();

        protected override void DrawToolbarContents()
        {
            using (new EditorGUI.DisabledScope(!dirty))
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();

            if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) &&
                (!dirty || EditorUtility.DisplayDialog("重新读取行为树表", "放弃未保存的修改？", "重新读取", "取消")))
            {
                LoadTable();
                RefreshUnits();
                GUIUtility.ExitGUI();
            }

            if (loaded && selectedUnit.Component != null)
            {
                var unitName = selectedUnit.Prefab.name;
                GUILayout.Label(new GUIContent($"{unitName}  ·  树 #{treeId}", selectedUnit.AssetPath), EditorStyles.miniLabel);
                var tree = Tree;
                if (treeId > 0 && tree == null && GUILayout.Button("创建行为树", EditorStyles.toolbarButton))
                {
                    trees.Add(new BehaviorTreeDataRow(treeId, $"{unitName} 行为树"));
                    ResetTreeView();
                    MarkDirty();
                    GUIUtility.ExitGUI();
                }

                if (tree != null && GUILayout.Button("删除行为树", EditorStyles.toolbarButton) &&
                    EditorUtility.DisplayDialog("删除行为树",
                        $"移除 {TreeLabel(tree)}？绑定此树 ID 的所有单位都会失去这份配置。", "删除", "取消"))
                {
                    trees.Remove(tree);
                    ResetTreeView();
                    MarkDirty();
                    GUIUtility.ExitGUI();
                }
            }

            GUILayout.FlexibleSpace();
            if (loaded) GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
        }

        protected override void DrawDetails()
        {
            if (!loaded || Tree == null)
            {
                EditorGUILayout.HelpBox(loadError ?? UnitSelectionMessage(), loadError == null ? MessageType.Info : MessageType.Error);
                return;
            }

            var node = FindNode(nodeId);
            if (node == null)
            {
                EditorGUI.BeginChangeCheck();
                Tree.title = EditorGUILayout.TextField("行为树名称", Tree.title ?? string.Empty);
                if (EditorGUI.EndChangeCheck()) MarkDirty();
                return;
            }

            EditorGUILayout.LabelField($"#{node.id} {Kinds[(int)node.kind]}", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            node.label = EditorGUILayout.TextField("节点名称", node.label ?? string.Empty);
            if (EditorGUI.EndChangeCheck()) MarkDirty();

            if (Tree.rootId == node.id) EditorGUILayout.LabelField("根节点");
            else if (ParentOf(node.id) == null && GUILayout.Button("设为根节点"))
            {
                Tree.rootId = node.id;
                MarkDirty();
            }

            if (node.kind == BehaviorNodeKind.Condition)
            {
                EditorGUILayout.LabelField("返回类型", BehaviorTreeCondition.ResultType.ToString());
                if (BehaviorTreeExpressionField.Draw(ref node.condition, IsUnitGetterAvailable,
                        BehaviorTreeCondition.ResultType, "条件表达式")) MarkDirty();
            }
            if (node.kind == BehaviorNodeKind.Action) DrawAction(node);
            if (node.kind == BehaviorNodeKind.Assignment) DrawAssignment(node);
            if (CanHaveChildren(node)) DrawOrder(node);
        }

        private void DrawAssignment(BehaviorTreeNodeConfig node)
        {
            var targets = GetUnitSetters();
            var index = Array.FindIndex(targets, target => target.Id == node.setterId);
            var labels = new[] { "选择赋值目标" }.Concat(targets.Select(target => target.Id)).ToArray();
            var selected = EditorGUILayout.Popup("Set 项", index + 1, labels) - 1;
            if (selected != index)
            {
                var previousType = ComponentAccessRegistry.Default.TryGet(node.setterId, out var previous)
                    ? previous.ValueType : (ExpressionValueKind?)null;
                node.setterParameters = Array.Empty<string>();
                node.setterId = selected >= 0 ? targets[selected].Id : string.Empty;
                if (selected >= 0 && (node.assignmentValue == null || previousType != targets[selected].ValueType))
                    node.assignmentValue = ExpressionConfig.CreateConstant(
                        BehaviorTreeValueField.Default(targets[selected].ValueType));
                MarkDirty();
            }
            if (selected < 0)
            {
                EditorGUILayout.HelpBox(string.IsNullOrEmpty(node.setterId)
                    ? "请选择当前单位可写的组件数据项。"
                    : "当前单位没有此可写组件数据项。", MessageType.Warning);
                return;
            }

            if (AccessParameterField.Draw(targets[selected].SetterParameters, ref node.setterParameters,
                    out var ignoreValue)) MarkDirty();
            if (ignoreValue) return;
            if (BehaviorTreeExpressionField.Draw(ref node.assignmentValue, IsUnitGetterAvailable,
                    targets[selected].ValueType, "赋值表达式", stringChoices:
                    Noraneko.Animations.Editor.AnimationSelection.ForAssignment(selectedUnit.Prefab, node.setterId))) MarkDirty();
        }

        private ComponentAccessDefinition[] GetUnitSetters() =>
            ComponentAccessRegistry.Default.Definitions
                .Where(target => target.CanWrite && selectedUnitSetterIds.Contains(target.Id))
                .OrderBy(target => target.Id, StringComparer.Ordinal)
                .ToArray();

        private void DrawAction(BehaviorTreeNodeConfig node)
        {
            var actions = BehaviorTreeBindings.Actions.Definitions.ToArray();
            var index = Array.FindIndex(actions, action => action.Id == node.actionId);
            var labels = new[] { "选择动作" }.Concat(actions.Select(action => action.Label)).ToArray();
            var selected = EditorGUILayout.Popup("动作", index + 1, labels) - 1;
            if (selected != index)
            {
                node.actionId = selected >= 0 ? actions[selected].Id : string.Empty;
                node.parameters = selected >= 0 ? GetDefaults(actions[selected]) : Array.Empty<ExpressionValue>();
                MarkDirty();
            }
            if (selected < 0) return;
            var definition = actions[selected];
            if (node.parameters == null || node.parameters.Length != definition.Parameters.Count ||
                node.parameters.Where((value, i) => value.Kind != definition.Parameters[i].DefaultValue.Kind).Any())
            {
                if (GUILayout.Button("重置参数"))
                {
                    node.parameters = GetDefaults(definition);
                    MarkDirty();
                }
                return;
            }

            for (var i = 0; i < node.parameters.Length; i++)
            {
                var current = node.parameters[i];
                var label = definition.Parameters[i].Label;
                EditorGUI.BeginChangeCheck();
                var next = BehaviorTreeValueField.Draw(label, current);
                if (!EditorGUI.EndChangeCheck()) continue;
                node.parameters[i] = next;
                MarkDirty();
            }
        }

        private void DrawOrder(BehaviorTreeNodeConfig node)
        {
            EditorGUILayout.LabelField("子节点执行顺序", EditorStyles.boldLabel);
            for (var i = 0; i < node.children.Count; i++)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                var child = node.children[i];
                GUILayout.Label($"{i + 1}. #{child} {FindNode(child)?.label}");
                using (new EditorGUI.DisabledScope(i == 0))
                    if (GUILayout.Button("上移", GUILayout.Width(40))) MoveChild(node, i, i - 1);
                using (new EditorGUI.DisabledScope(i == node.children.Count - 1))
                    if (GUILayout.Button("下移", GUILayout.Width(40))) MoveChild(node, i, i + 1);
            }
        }

        private void MoveChild(BehaviorTreeNodeConfig node, int from, int to)
        {
            (node.children[from], node.children[to]) = (node.children[to], node.children[from]);
            MarkDirty();
            GUIUtility.ExitGUI();
        }

        private void AddNode(BehaviorNodeKind kind, Vector2 position)
        {
            var id = 1;
            while (FindNode(id) != null) id++;
            var node = new BehaviorTreeNodeConfig { id = id, kind = kind, label = Kinds[(int)kind], position = position };
            if (kind == BehaviorNodeKind.Condition) node.condition = BehaviorTreeCondition.CreateDefault();
            if (kind == BehaviorNodeKind.Assignment && GetUnitSetters() is { Length: > 0 } targets)
            {
                node.setterId = targets[0].Id;
                node.assignmentValue = ExpressionConfig.CreateConstant(
                    BehaviorTreeValueField.Default(targets[0].ValueType));
            }
            if (kind == BehaviorNodeKind.Action && BehaviorTreeBindings.Actions.TryGet(BehaviorTreeBindings.WaitId, out var wait))
            {
                node.actionId = wait.Id;
                node.parameters = GetDefaults(wait);
            }
            Tree.nodes.Add(node);
            if (Tree.rootId == 0) Tree.rootId = id;
            SelectNode(node);
            MarkDirty();
        }

        protected override void DeleteSelection()
        {
            if (SelectedEdge is { } edge)
            {
                if (FindNode(edge.From)?.children.Remove(edge.To) != true) return;
            }
            else
            {
                var node = SelectedNode;
                if (node == null) return;
                foreach (var other in Tree.nodes) other.children.RemoveAll(id => id == node.id);
                Tree.nodes.Remove(node);
                if (Tree.rootId == node.id) Tree.rootId = 0;
            }
            SelectNode(null);
            MarkDirty();
        }

        private bool Connect(BehaviorTreeNodeConfig source, BehaviorTreeNodeConfig target)
        {
            if (source == null || target == null || !CanHaveChildren(source) || target.id == Tree.rootId ||
                ParentOf(target.id) != null || (source.kind == BehaviorNodeKind.Inverter && source.children.Count > 0))
                return false;
            var visited = new HashSet<int>();
            for (var step = source; step != null; step = ParentOf(step.id))
                if (step.id == target.id || !visited.Add(step.id)) return false;
            source.children.Add(target.id);
            return true;
        }

        private BehaviorTreeNodeConfig FindNode(int id) => Tree?.nodes.Find(node => node.id == id);
        private BehaviorTreeNodeConfig ParentOf(int id) => Tree?.nodes.Find(node => node.children.Contains(id));
        private static string TreeLabel(BehaviorTreeDataRow tree) => $"#{tree.Id} {tree.title}";
        private static bool CanHaveChildren(BehaviorTreeNodeConfig node) =>
            node.kind is BehaviorNodeKind.Sequence or BehaviorNodeKind.Selector or BehaviorNodeKind.Inverter;

        private static ExpressionValue[] GetDefaults(BehaviorTreeActionDefinition action) =>
            action.Parameters.Select(parameter => parameter.DefaultValue).ToArray();
    }
}
