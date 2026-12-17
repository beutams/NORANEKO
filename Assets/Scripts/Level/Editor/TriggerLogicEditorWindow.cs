using System;
using System.Collections.Generic;
using System.Linq;
using AIGameFramework.Architecture;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    public sealed class TriggerLogicEditorWindow : NodeGraphEditorWindow
    {
        private static readonly string[] Labels = { "入口", "区域引用", "机关引用" };

        [SerializeField] private LevelEditorWindow owner;
        [SerializeField] private int levelId;
        [SerializeField] private int groupId;
        [SerializeField] private int triggerId;

        private LevelGroupConfig group;
        private TriggerNodeConfig trigger;
        private string selectedNode;
        private int selectedEdge = -1;
        private int selectedKind = -1;
        private string moving;
        private string connecting;
        private Vector2 pointer;
        private int gesture;
        private bool canvasFocused;

        private TriggerLogicGraph Graph => trigger?.logic;
        protected override bool HasGraphConnectionSelection => selectedEdge >= 0;

        internal static void Open(LevelEditorWindow editor, LevelGroupConfig sourceGroup, TriggerNodeConfig source)
        {
            var window = GetWindow<TriggerLogicEditorWindow>("触发器逻辑");
            window.owner = editor;
            window.levelId = editor.EditingLevel.id;
            window.group = sourceGroup;
            window.trigger = source;
            window.groupId = sourceGroup.Id;
            window.triggerId = source.id;
            window.minSize = new Vector2(850, 420);
            window.ClearSelection();
            window.Repaint();
        }

        private void OnGUI()
        {
            group = owner && owner.EditingLevel?.id == levelId ? owner.ResolveGroup(groupId) : null;
            var current = group?.FindObject(triggerId) as TriggerNodeConfig;
            if (current == null)
            {
                EditorGUILayout.HelpBox("请在关卡编辑器中打开对应关卡和触发器。", MessageType.Info);
                return;
            }
            if (!ReferenceEquals(current, trigger))
            {
                ClearSelection();
                trigger = current;
            }
            if (Event.current.type is not (EventType.Layout or EventType.Repaint)) owner.Record("触发器逻辑");
            DrawEditorLayout();
        }

        [Shortcut("NORANEKO/Save Trigger Logic", typeof(TriggerLogicEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((TriggerLogicEditorWindow)args.context).SaveChanges();

        public override void SaveChanges()
        {
            if (owner) owner.SaveChanges();
        }

        protected override void DrawToolbarContents()
        {
            GUILayout.Label($"Group {groupId} / 触发器 {triggerId}", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("保存关卡", EditorStyles.toolbarButton)) SaveChanges();
        }

        protected override void DrawTypes()
        {
            for (var i = 0; i < Labels.Length; i++)
                if (Matches(Labels[i]))
                    DrawPaletteItem(i.ToString(), Labels[i], 0, selectedKind == i, id => selectedKind = int.Parse(id));

            using (new EditorGUI.DisabledScope(selectedKind < 0 || !CanAdd(selectedKind)))
                if (GUILayout.Button("添加节点"))
                    AddNode(selectedKind, CanvasToWorld(CanvasRect.size * 0.5f));
        }

        private bool CanAdd(int kind) =>
            kind >= 0 && kind < Labels.Length &&
            (kind != (int)TriggerLogicKind.Entry || Graph?.nodes.Exists(node => node.kind == kind) != true);

        private void AddNode(int kind, Vector2 position)
        {
            if (!CanAdd(kind)) return;
            trigger.logic ??= new TriggerLogicGraph();
            var id = Guid.NewGuid().ToString("N");
            Graph.nodes.Add(new TriggerLogicNode
            {
                id = id, kind = kind, position = new float2(position.x, position.y)
            });
            selectedNode = id;
            selectedEdge = -1;
            owner.MarkDirty();
        }

        protected override void DrawDetails()
        {
            var node = Graph?.Find(selectedNode);
            if (node == null)
            {
                EditorGUILayout.HelpBox("从左侧拖入节点，拖动输出端口至另一个节点的输入端口进行连接。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField(Labels[node.kind], EditorStyles.boldLabel);
            if (node.kind != (int)TriggerLogicKind.Entry)
            {
                var choices = group.Objects.Where(item => node.kind == (int)TriggerLogicKind.Area
                    ? item is AreaNodeConfig : item is MechanismNodeConfig).ToArray();
                var labels = new[] { "未选择" }.Concat(choices.Select(item => $"#{item.id} {item.name}")).ToArray();
                var previous = Array.FindIndex(choices, item => item.id == node.objectId) + 1;
                var next = EditorGUILayout.Popup("Group 内对象", previous, labels);
                if (next != previous)
                {
                    node.objectId = next == 0 ? 0 : choices[next - 1].id;
                    owner.MarkDirty();
                }
            }
        }

        protected override void HandleGraphCanvasInput(Rect bounds)
        {
            if (HandlePaletteDrop(bounds, id => int.TryParse(id, out var kind) && CanAdd(kind),
                    (id, position) => AddNode(int.Parse(id), position))) return;

            var e = Event.current;
            var mouse = e.mousePosition;
            var control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.MouseDown) canvasFocused = bounds.Contains(mouse);
            if (Graph == null) return;

            if (gesture != 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    var node = Graph.Find(moving);
                    if (node != null)
                    {
                        node.position += new float2(e.delta.x, e.delta.y) / CanvasZoom;
                        owner.MarkDirty();
                    }
                    pointer = mouse;
                    Repaint();
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    var target = connecting == null ? null : FindPort(mouse, false);
                    if (bounds.Contains(mouse) && target != null && Graph.TryConnect(connecting, target.id))
                    {
                        selectedNode = null;
                        selectedEdge = Graph.edges.Count - 1;
                        owner.MarkDirty();
                    }
                    EndGesture();
                    e.Use();
                }
                else if (e.type == EventType.MouseLeaveWindow ||
                         (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
                {
                    EndGesture();
                    e.Use();
                }
                return;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && canvasFocused)
            {
                GUI.FocusControl(null);
                EditorGUIUtility.editingTextField = false;
                ClearSelection();
                var output = FindPort(mouse, true);
                var node = output ?? Graph.nodes.FindLast(item => Card(item).Contains(mouse));
                if (node == null) selectedEdge = FindEdge(mouse);
                else
                {
                    selectedNode = node.id;
                    connecting = output?.id;
                    moving = output == null ? node.id : null;
                    pointer = mouse;
                    gesture = control;
                    GUIUtility.hotControl = control;
                }
                Repaint();
                e.Use();
                GUIUtility.ExitGUI();
            }
            if (canvasFocused && CancelConnectionSelection(e, ClearSelection)) return;

            if (canvasFocused && IsCanvasDelete(e) && (selectedNode != null || HasGraphConnectionSelection))
            {
                DeleteSelection();
                e.Use();
            }
        }

        protected override void DrawGraphCanvas(Rect bounds)
        {
            if (Graph == null) return;
            DrawNodeConnections(Connections(), HasGraphConnectionSelection, selectedEdge);

            foreach (var node in Graph.nodes)
            {
                var rect = Card(node);
                DrawCardFrame(rect, node.id == selectedNode);
                DrawCardHeader(rect, Labels[node.kind], node.objectId > 0 ? $"#{node.objectId}" : string.Empty);
                if (node.kind != (int)TriggerLogicKind.Entry) DrawNodePort(rect, output: false);
                DrawNodePort(rect, output: true);
            }

            if (Graph.Find(connecting) is { } source)
            {
                var target = FindPort(pointer, output: false);
                if (target == null) DrawNodeConnectionPreview(Card(source), pointer);
                else DrawNodeConnectionPreview(Card(source), Card(target));
            }
        }

        private void ClearSelection()
        {
            selectedNode = null;
            selectedEdge = -1;
            EndGesture();
        }

        private void EndGesture()
        {
            if (gesture != 0 && GUIUtility.hotControl == gesture) GUIUtility.hotControl = 0;
            gesture = 0;
            connecting = moving = null;
            Repaint();
        }

        private void DeleteSelection()
        {
            if (Graph == null) return;
            if (selectedEdge >= 0 && selectedEdge < Graph.edges.Count) Graph.edges.RemoveAt(selectedEdge);
            else if (!Graph.Remove(selectedNode)) return;
            ClearSelection();
            owner.MarkDirty();
        }

        private Rect Card(TriggerLogicNode node) =>
            GetNodeRect(new Vector2(node.position.x, node.position.y));

        private TriggerLogicNode FindPort(Vector2 mouse, bool output) =>
            Graph.nodes.FindLast(node => (output || node.kind != (int)TriggerLogicKind.Entry) &&
                HitNodePort(Card(node), output, mouse));

        private int FindEdge(Vector2 mouse) =>
            TryHitGraphConnection(Connections(), mouse, out var selected, out _) ? selected : -1;

        private IEnumerable<GraphConnection<int>> Connections()
        {
            for (var i = 0; i < Graph.edges.Count; i++)
            {
                var edge = Graph.edges[i];
                var from = Graph.Find(edge.from);
                var to = Graph.Find(edge.to);
                if (from != null && to != null) yield return CreateNodeConnection(i, Card(from), Card(to));
            }
        }
    }
}
