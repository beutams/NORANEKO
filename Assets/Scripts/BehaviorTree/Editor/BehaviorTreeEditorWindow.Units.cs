using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.ECS.BehaviorTrees;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Noraneko.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace Noraneko.BehaviorTrees.Editor
{
    public sealed partial class BehaviorTreeEditorWindow
    {
        private const string UnitPrefabFolder = "Assets/Prefab/Unit";
        private static readonly string[] UnitModeLabels = { "单位列表", "目录" };

        [SerializeField] private string unitGuid;
        private IReadOnlyList<PrefabComponentMatch<BehaviorTreeAgentAuthoring>> units =
            Array.Empty<PrefabComponentMatch<BehaviorTreeAgentAuthoring>>();
        private PrefabComponentMatch<BehaviorTreeAgentAuthoring> selectedUnit;
        private readonly HashSet<string> selectedUnitGetterIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> selectedUnitSetterIds = new(StringComparer.Ordinal);
        private readonly HashSet<int> collapsedDirectoryNodes = new();
        private bool unitListDirty;

        protected override string[] ModeLabels => UnitModeLabels;

        private void MarkUnitsDirty()
        {
            unitListDirty = true;
            Repaint();
        }

        private void RefreshUnits()
        {
            units = PrefabComponentQuery.Find<BehaviorTreeAgentAuthoring>(UnitPrefabFolder);
            unitListDirty = false;

            foreach (var unit in units)
            {
                if (unit.Guid != unitGuid) continue;
                SelectUnit(unit);
                return;
            }
            SelectUnit(string.IsNullOrEmpty(unitGuid) && units.Count != 0 ? units[0] : default);
        }

        private void SelectUnit(PrefabComponentMatch<BehaviorTreeAgentAuthoring> unit)
        {
            var nextTreeId = unit.Component != null ? unit.Component.TreeId : 0;
            var selectionChanged = unitGuid != unit.Guid || treeId != nextTreeId;
            selectedUnit = unit;
            unitGuid = unit.Guid;
            treeId = nextTreeId;
            RefreshUnitAccessors();
            if (selectionChanged) ResetTreeView();
        }

        private void RefreshUnitAccessors()
        {
            selectedUnitGetterIds.Clear();
            selectedUnitSetterIds.Clear();
            var authoringTypes = new HashSet<Type>();
            foreach (var component in PrefabComponentQuery.GetComponents<MonoBehaviour>(selectedUnit.Prefab))
                authoringTypes.Add(component.GetType());

            foreach (var getter in ComponentAccessRegistry.Default.Query(
                valueType: null, writable: false, authoringTypes: authoringTypes))
                selectedUnitGetterIds.Add(getter.Id);
            foreach (var setter in ComponentAccessRegistry.Default.Query(
                valueType: null, writable: true, authoringTypes: authoringTypes))
                selectedUnitSetterIds.Add(setter.Id);
        }

        private bool IsUnitGetterAvailable(ExpressionSourceSlot slot, ExpressionGetterDefinition getter) =>
            slot.Id != BehaviorTreeBindings.SelfSourceSlotId || selectedUnitGetterIds.Contains(getter.Id);

        private void ResetTreeView()
        {
            ResetGraphView();
            collapsedDirectoryNodes.Clear();
        }

        protected override void DrawTypes()
        {
            if (units.Count == 0)
            {
                EditorGUILayout.HelpBox("Assets/Prefab/Unit 下没有挂载 BehaviorTreeAgentAuthoring 的单位 Prefab。", MessageType.Info);
                return;
            }

            foreach (var unit in units)
            {
                if (unit.Component == null || unit.Prefab == null) continue;
                var title = $"{unit.Prefab.name}  ·  #{unit.Component.TreeId}";
                if (!Matches(title) && !Matches(unit.AssetPath)) continue;
                if (DrawDirectoryRow(title, 0, unit.Guid == unitGuid, tooltip: unit.AssetPath) != DirectoryRowAction.Select)
                    continue;

                SelectUnit(unit);
                GUIUtility.ExitGUI();
            }
        }

        protected override void DrawDirectory()
        {
            if (Tree is not { } tree)
            {
                EditorGUILayout.HelpBox(loadError ?? UnitSelectionMessage(), loadError == null ? MessageType.Info : MessageType.Error);
                return;
            }
            if (tree.nodes.Count == 0)
            {
                EditorGUILayout.HelpBox("在画布中点击右键添加节点。", MessageType.Info);
                return;
            }

            var nodes = tree.nodes.ToDictionary(node => node.id);
            var matches = string.IsNullOrEmpty(SearchText) ? null : FindDirectoryMatches(tree);
            if (matches is { Count: 0 })
            {
                EditorGUILayout.LabelField("没有匹配的节点", EditorStyles.miniLabel);
                return;
            }
            var shown = new HashSet<int>();

            DrawDirectoryBranch(tree.rootId, nodes, matches, shown);

            var detached = FindDetachedRoots(tree, nodes);
            if (detached.Any(id => matches == null || matches.Contains(id)))
            {
                GUILayout.Space(8);
                GUILayout.Label("未连接节点", EditorStyles.miniBoldLabel);
                foreach (var id in detached) DrawDirectoryBranch(id, nodes, matches, shown);
            }
        }

        private void DrawDirectoryBranch(int root, Dictionary<int, BehaviorTreeNodeConfig> nodes,
            HashSet<int> matches, HashSet<int> shown)
        {
            var searching = matches != null;
            var pending = new Stack<(int Id, int Depth)>();
            pending.Push((root, 0));
            while (pending.TryPop(out var entry))
            {
                if (!nodes.TryGetValue(entry.Id, out var node) || (searching && !matches.Contains(entry.Id)) ||
                    !shown.Add(entry.Id)) continue;

                var hasChildren = node.children.Any(nodes.ContainsKey);
                var expanded = searching || !collapsedDirectoryNodes.Contains(entry.Id);
                var action = DrawDirectoryRow(DirectoryLabel(node), entry.Depth, nodeId == entry.Id,
                    hasChildren, expanded, lockExpansion: searching);
                if (action == DirectoryRowAction.ToggleFoldout)
                {
                    if (expanded) collapsedDirectoryNodes.Add(entry.Id);
                    else collapsedDirectoryNodes.Remove(entry.Id);
                    Repaint();
                    GUIUtility.ExitGUI();
                }
                if (action == DirectoryRowAction.Select)
                {
                    FocusNode(node);
                    GUIUtility.ExitGUI();
                }

                if (!expanded) continue;
                for (var index = node.children.Count - 1; index >= 0; index--)
                    pending.Push((node.children[index], entry.Depth + 1));
            }
        }

        private HashSet<int> FindDirectoryMatches(BehaviorTreeDataRow tree)
        {
            var parents = tree.nodes.SelectMany(node => node.children.Select(child => (Child: child, Parent: node.id)))
                .ToLookup(link => link.Child, link => link.Parent);
            var pending = new Stack<int>(tree.nodes.Where(node => Matches(DirectoryLabel(node))).Select(node => node.id));
            var matches = new HashSet<int>();
            while (pending.TryPop(out var id))
            {
                if (!matches.Add(id)) continue;
                foreach (var parent in parents[id]) pending.Push(parent);
            }
            return matches;
        }

        private static List<int> FindDetachedRoots(BehaviorTreeDataRow tree, Dictionary<int, BehaviorTreeNodeConfig> nodes)
        {
            var visited = new HashSet<int>();
            MarkDirectoryBranch(tree.rootId, nodes, visited);

            var parented = new HashSet<int>(tree.nodes.SelectMany(node => node.children));
            var roots = new List<int>();
            foreach (var node in tree.nodes)
                if (!parented.Contains(node.id) && !visited.Contains(node.id))
                {
                    roots.Add(node.id);
                    MarkDirectoryBranch(node.id, nodes, visited);
                }

            // Let an imported, disconnected cycle be selected and repaired from the directory.
            foreach (var node in tree.nodes)
                if (!visited.Contains(node.id))
                {
                    roots.Add(node.id);
                    MarkDirectoryBranch(node.id, nodes, visited);
                }
            return roots;
        }

        private static void MarkDirectoryBranch(int root, Dictionary<int, BehaviorTreeNodeConfig> nodes, HashSet<int> visited)
        {
            var pending = new Stack<int>();
            pending.Push(root);
            while (pending.TryPop(out var id))
            {
                if (!nodes.TryGetValue(id, out var node) || !visited.Add(id)) continue;
                foreach (var child in node.children) pending.Push(child);
            }
        }

        private static string DirectoryLabel(BehaviorTreeNodeConfig node) =>
            $"#{node.id}  {node.label ?? Kinds[(int)node.kind]}";

        private string UnitSelectionMessage()
        {
            if (selectedUnit.Component == null) return "先从单位列表选择一个 Prefab。";
            if (treeId <= 0) return "请在单位 Prefab 的 BehaviorTreeAgentAuthoring 上设置有效的树 ID。";
            return $"单位绑定的树 #{treeId} 尚无配置，可从工具栏创建。";
        }
    }
}
