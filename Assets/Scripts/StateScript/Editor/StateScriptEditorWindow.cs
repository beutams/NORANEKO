using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIGameFramework.Architecture;
using Noraneko.BehaviorTrees.Editor;
using Noraneko.ECS.ComponentAccess;
using Noraneko.ECS.StateScripts;
using Noraneko.Expressions;
using Noraneko.ECS;
using Noraneko.Skills;
using Noraneko.Utilities.Editor;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.StateScripts.Editor
{
    public sealed partial class StateScriptEditorWindow : NodeGraphEditorWindow
    {
        private const string NextGraphIdComment = "# StateScriptNextId: ";
        private static readonly string[] GraphModeLabels = { "主图", "子图" };
        private static readonly string[] GroupSideLabels = { "标记组", "客户端组", "服务器组" };
        private static readonly string[] InputStartStop = { "Start", "Stop" };
        private static readonly string[] InputDefault = { "In" };
        private static readonly string[] OutputNext = { "Next" };
        private static readonly string[] OutputCondition = { "True", "False" };
        private static readonly string[] OutputEventListener = { "OnStart", "OnEvent", "OnStop" };
        private static readonly string[] CombatEventNames = Enum.GetNames(typeof(CombatEventType)).Skip(1).ToArray();
        private static readonly string[] OutputListenerAll =
            { "OnStart", "OnUpdate", "OnStop", "OnTrue", "OnFalse", "OnChangeTrue", "OnChangeFalse" };
        private static readonly string[] OutputRunSubgraph =
            { "OnStart", "OnUpdate", "OnStop", "OnEnd", "OnUnavailable" };
        private static readonly string[] OutputSwitchSubgraph = { "Next", "OnUnavailable" };
        private static readonly string[] Empty = Array.Empty<string>();

        [SerializeField] private List<StateScriptDataRow> graphs = new();
        [SerializeField] private List<string> comments = new();
        [SerializeField] private string sourceText;
        [SerializeField] private bool sourceExists;
        [SerializeField] private string unitGuid;
        [SerializeField] private int graphId;
        [SerializeField] private int selectedMainGraphId;
        [SerializeField] private int selectedSubgraphId;
        [SerializeField] private int nextGraphId = 1;
        [SerializeField] private int nodeId;
        [SerializeField] private int groupId;
        [SerializeField] private int selectedEdge = -1;
        [SerializeField] private bool dirty;
        private bool loaded;
        private GraphMode sidebarMode;
        private string status;
        private IReadOnlyList<PrefabComponentMatch<StateScriptAuthoring>> units =
            Array.Empty<PrefabComponentMatch<StateScriptAuthoring>>();
        private PrefabComponentMatch<StateScriptAuthoring> selectedUnit;
        private readonly HashSet<string> getterIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> setterIds = new(StringComparer.Ordinal);
        private readonly List<(Type AuthoringType, ComponentAccessDefinition[] Variables)> unitVariableGroups = new();
        private readonly HashSet<Type> collapsedVariableGroups = new();
        private int moving;
        private Vector2 movingStartMouse;
        private Vector2 movingStartPosition;
        private bool movingUndoRecorded;
        private float? snapGuideX;
        private float? snapGuideY;
        private int connecting;
        private int draggingEdge = -1;
        private int draggingSegment = -1;
        private Vector2 segmentDragStartMouse;
        private List<Vector2> segmentDragStartPath;
        private List<Vector2> segmentDragStartWaypoints;
        private bool segmentDragStartHasCustomEndAxes;
        private bool segmentDragStartHorizontal;
        private bool segmentDragEndHorizontal;
        private bool segmentUndoRecorded;
        private string connectingPort;
        private Vector2 pointer;
        private bool canvasFocused;
        private int draggingGroup;
        private bool resizingGroup;
        private Rect groupDragStartBounds;
        private Vector2 groupDragStartMouse;
        private bool groupUndoRecorded;
        private bool rightMousePressed;
        private bool rightMouseDragged;
        private bool suppressContextClick;
        private Vector2 rightMouseStart;
        private Rect groupDraft;

        private StateScriptDataRow Graph => graphs.Find(graph => graph.Id == graphId);
        protected override GraphMode AvailableModes => GraphMode.General | GraphMode.Directory;
        protected override string[] ModeLabels => GraphModeLabels;
        protected override bool HasGraphConnectionSelection => false;

        [MenuItem("Tools/StateScript Editor")]
        private static void Open() => GetWindow<StateScriptEditorWindow>("StateScript 编辑器").minSize = new Vector2(1050, 520);

        [Shortcut("NORANEKO/Save StateScripts", typeof(StateScriptEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((StateScriptEditorWindow)args.context).SaveChanges();

        protected override void OnEnable()
        {
            base.OnEnable();
            saveChangesMessage = "StateScript 图配置有未保存的修改。";
            if (!loaded) LoadTable();
            RefreshUnits();
            sidebarMode = Mode;
            SelectGraphForMode();
            EditorApplication.projectChanged += RefreshUnits;
            EditorApplication.update += UpdateLiveMonitor;
            Undo.undoRedoPerformed += OnUndoRedo;
            hasUnsavedChanges = dirty;
        }

        protected override void OnDisable()
        {
            EditorApplication.projectChanged -= RefreshUnits;
            EditorApplication.update -= UpdateLiveMonitor;
            Undo.undoRedoPerformed -= OnUndoRedo;
            base.OnDisable();
        }

        private void OnUndoRedo()
        {
            skillDirty = true;
            dirty = hasUnsavedChanges = true;
            Repaint();
        }

        private void OnGUI()
        {
            if (sidebarMode != Mode)
            {
                if (Graph != null)
                {
                    if (sidebarMode == GraphMode.General && Graph.graphKind == StateScriptGraphKind.Unit)
                        selectedMainGraphId = graphId;
                    else if (sidebarMode == GraphMode.Directory && Graph.graphKind == StateScriptGraphKind.Subgraph)
                        selectedSubgraphId = graphId;
                }
                sidebarMode = Mode;
                ClearLiveSelection();
                ResetUnitGraphDrag();
                SelectGraphForMode();
            }
            if (Event.current.type == EventType.MouseDown) canvasFocused = CanvasRect.Contains(Event.current.mousePosition);
            DrawEditorLayout(status);
        }

        private void SelectGraphForMode()
        {
            var kind = Mode == GraphMode.Directory ? StateScriptGraphKind.Subgraph : StateScriptGraphKind.Unit;
            var remembered = Mode == GraphMode.Directory ? selectedSubgraphId : selectedMainGraphId;
            var selected = graphs.FirstOrDefault(graph => graph.Id == remembered && graph.graphKind == kind);
            if (selected == null && Graph?.graphKind == kind) selected = Graph;
            if (selected == null && kind == StateScriptGraphKind.Unit)
                selected = UnitGraphs(unitGuid).FirstOrDefault();
            selected ??= graphs.FirstOrDefault(graph => graph.graphKind == kind);
            graphId = selected?.Id ?? 0;
            nodeId = groupId = 0;
            selectedEdge = -1;
            EndSegmentDrag();
        }

        private void RefreshUnits()
        {
            units = PrefabComponentQuery.Find<StateScriptAuthoring>("Assets/Prefab/Unit");
            selectedUnit = units.FirstOrDefault(unit => unit.Guid == unitGuid);
            if (selectedUnit.Component == null && units.Count > 0) selectedUnit = units[0];
            unitGuid = selectedUnit.Guid;
            getterIds.Clear();
            setterIds.Clear();
            unitVariableGroups.Clear();
            var types = new HashSet<Type>();
            if (selectedUnit.Prefab != null)
                foreach (var component in PrefabComponentQuery.GetComponents<MonoBehaviour>(selectedUnit.Prefab))
                    types.Add(component.GetType());
            foreach (var getter in ComponentAccessRegistry.Default.Query(null, false, types)) getterIds.Add(getter.Id);
            foreach (var setter in ComponentAccessRegistry.Default.Query(null, true, types)) setterIds.Add(setter.Id);
            foreach (var type in types.OrderBy(type => type.Name, StringComparer.Ordinal))
            {
                var variables = ComponentAccessRegistry.Default.Definitions
                    .Where(accessor => AccessBelongsToComponent(accessor, type))
                    .OrderBy(accessor => accessor.Id, StringComparer.Ordinal).ToArray();
                if (variables.Length > 0) unitVariableGroups.Add((type, variables));
            }
            Repaint();
        }

        private static bool AccessBelongsToComponent(ComponentAccessDefinition accessor, Type authoringType) =>
            accessor.CanRead && accessor.GetterAuthoringType?.IsAssignableFrom(authoringType) == true ||
            accessor.CanWrite && accessor.SetterAuthoringType?.IsAssignableFrom(authoringType) == true;

        protected override void DrawToolbarContents()
        {
            using (new EditorGUI.DisabledScope(!dirty))
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();
            if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) &&
                (!dirty || EditorUtility.DisplayDialog("重新读取", "丢弃未保存的 StateScript 修改？", "读取", "取消")))
                LoadTable();
            GUILayout.FlexibleSpace();
            GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
        }

        protected override void DrawTypes()
        {
            DrawGraphSidebar(false);
        }

        protected override void DrawDirectory()
        {
            DrawGraphSidebar(true);
        }

        private void DrawGraphSidebar(bool subgraphs)
        {
            DrawLiveUnits();
            if (IsLiveGraph)
            {
                DrawLiveComponents();
                return;
            }
            if (subgraphs) DrawSubgraphs();
            else
            {
                GUILayout.Label("单位", EditorStyles.boldLabel);
                foreach (var unit in units)
                {
                    if (unit.Prefab == null || !Matches(unit.Prefab.name)) continue;
                    if (DrawDirectoryRow(unit.Prefab.name, 0, unit.Guid == unitGuid, tooltip: unit.AssetPath)
                        != DirectoryRowAction.Select) continue;
                    unitGuid = unit.Guid;
                    selectedUnit = unit;
                    ClearLiveSelection();
                    RefreshUnits();
                    SelectFirstUnitGraph();
                    GUIUtility.ExitGUI();
                }
                DrawUnitGraphs();
                DrawUnassignedGraphs();
            }
            if (!subgraphs) DrawUnitVariables();
            if (Graph == null) return;
            GUILayout.Space(10);
            GUILayout.Label("运行端分组", EditorStyles.boldLabel);
            foreach (var group in Graph.groups)
                if (DrawDirectoryRow($"{group.title} · {GroupSideLabels[(int)group.side]}", 0, groupId == group.id)
                    == DirectoryRowAction.Select)
                {
                    groupId = group.id;
                    nodeId = 0;
                    selectedEdge = -1;
                    GUIUtility.ExitGUI();
                }
        }

        private void DrawUnitVariables()
        {
            GUILayout.Space(10);
            GUILayout.Label("变量", EditorStyles.boldLabel);
            if (selectedUnit.Component == null)
            {
                GUILayout.Label("选择单位后显示可用变量", EditorStyles.miniLabel);
                return;
            }
            var shown = false;
            foreach (var (authoringType, variables) in unitVariableGroups)
            {
                var componentMatches = Matches(authoringType.Name) || Matches(authoringType.FullName);
                var matched = variables.Where(accessor => componentMatches || Matches(accessor.Id)).ToArray();
                if (matched.Length == 0) continue;
                shown = true;
                var expanded = !collapsedVariableGroups.Contains(authoringType);
                var action = DrawDirectoryRow($"{authoringType.Name} ({matched.Length})", 0, false,
                    hasChildren: true, expanded: expanded, tooltip: authoringType.FullName);
                if (action != DirectoryRowAction.None)
                {
                    if (!collapsedVariableGroups.Add(authoringType)) collapsedVariableGroups.Remove(authoringType);
                    Repaint();
                    GUIUtility.ExitGUI();
                }
                if (!expanded) continue;
                foreach (var accessor in matched)
                {
                    var get = accessor.CanRead && accessor.GetterAuthoringType?.IsAssignableFrom(authoringType) == true;
                    var set = accessor.CanWrite && accessor.SetterAuthoringType?.IsAssignableFrom(authoringType) == true;
                    var access = get && set ? "Get/Set" : get ? "Get" : "Set";
                    var row = GUILayoutUtility.GetRect(0f, 22f, GUILayout.ExpandWidth(true));
                    GUI.Label(new Rect(row.x + 24f, row.y + 2f, row.width - 24f, row.height - 2f),
                        new GUIContent($"{accessor.Id}  ·  {accessor.ValueType}  ·  {access}",
                            accessor.ComponentType.FullName), EditorStyles.miniLabel);
                }
            }
            if (!shown) GUILayout.Label("该单位没有可用变量", EditorStyles.miniLabel);
        }

        private void ShowGraphListContextMenu(Rect row, StateScriptDataRow graph)
        {
            var e = Event.current;
            if (e.type != EventType.ContextClick || !row.Contains(e.mousePosition)) return;
            var menu = new GenericMenu();
            if (Mode == GraphMode.Directory)
                menu.AddItem(new GUIContent("新建子图"), false, CreateSubgraph);
            else if (selectedUnit.Component != null)
                menu.AddItem(new GUIContent("新建主图"), false, CreateGraph);
            else menu.AddDisabledItem(new GUIContent("新建主图"));
            if (graph != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent($"删除图 #{graph.Id}"), false, () => DeleteGraph(graph));
            }
            menu.ShowAsContext();
            e.Use();
        }

        private void CreateGraph()
        {
            if (selectedUnit.Component == null) return;
            Undo.RecordObject(this, "Create StateScript");
            var id = NextGraphId();
            var graph = new StateScriptDataRow(id, "StateScript " + id);
            graph.unitGuid = unitGuid;
            graph.unitOrder = NextUnitGraphOrder(unitGuid);
            graph.nodes.Add(new StateScriptNodeConfig { id = 1, kind = StateScriptNodeKind.Entry,
                label = "入口", position = new Vector2(40f, 80f) });
            graphs.Add(graph);
            graphId = id;
            selectedMainGraphId = id;
            nodeId = groupId = 0;
            selectedEdge = -1;
            EndSegmentDrag();
            MarkDirty();
        }

        private int NextGraphId()
        {
            var id = nextGraphId;
            nextGraphId = checked(id + 1);
            return id;
        }

        private void CreateSubgraph()
        {
            Undo.RecordObject(this, "Create StateScript Subgraph");
            var id = NextGraphId();
            var graph = new StateScriptDataRow(id, "子图 " + id)
            {
                graphKind = StateScriptGraphKind.Subgraph
            };
            graph.nodes.Add(new StateScriptNodeConfig { id = 1, kind = StateScriptNodeKind.Entry,
                label = "入口", position = new Vector2(40f, 80f) });
            graph.nodes.Add(new StateScriptNodeConfig { id = 2, kind = StateScriptNodeKind.EndSubgraph,
                label = "结束子图", position = new Vector2(370f, 80f) });
            graph.edges.Add(new StateScriptEdgeConfig { from = 1, output = "Next", to = 2, input = "In" });
            graphs.Add(graph);
            graphId = id;
            selectedSubgraphId = id;
            nodeId = groupId = 0;
            selectedEdge = -1;
            EndSegmentDrag();
            MarkDirty();
        }

        private void DeleteGraph(StateScriptDataRow graph)
        {
            var index = graphs.IndexOf(graph);
            if (index < 0 || !EditorUtility.DisplayDialog("删除 StateScript",
                    $"删除图 #{graph.Id} {graph.title}？", "删除", "取消")) return;
            Undo.RecordObject(this, "Delete StateScript");
            graphs.RemoveAt(index);
            if (graphId == graph.Id)
            {
                graphId = graph.graphKind == StateScriptGraphKind.Subgraph
                    ? graphs.FirstOrDefault(item => item.graphKind == StateScriptGraphKind.Subgraph)?.Id ?? 0
                    : UnitGraphs(unitGuid).FirstOrDefault()?.Id ?? 0;
                if (graph.graphKind == StateScriptGraphKind.Subgraph) selectedSubgraphId = graphId;
                else selectedMainGraphId = graphId;
                nodeId = groupId = 0;
                selectedEdge = -1;
                EndSegmentDrag();
            }
            MarkDirty();
        }

        protected override void DrawDetails()
        {
            var graph = Graph;
            if (graph == null)
            {
                EditorGUILayout.HelpBox(Mode == GraphMode.Directory
                    ? "在左侧新建或选择子图。" : "在左侧选择单位并新建主图。", MessageType.Info);
                return;
            }
            if (IsLiveGraph)
            {
                DrawLiveDetails(graph);
                return;
            }
            if (selectedEdge >= 0 && selectedEdge < graph.edges.Count)
            {
                var edge = graph.edges[selectedEdge];
                var from = graph.nodes.Find(item => item.id == edge.from);
                var to = graph.nodes.Find(item => item.id == edge.to);
                if (from != null && to != null)
                {
                    EditorGUILayout.LabelField($"连线 #{edge.from} → #{edge.to}", EditorStyles.boldLabel);
                    Undo.RecordObject(this, "Edit StateScript Edge");
                    EditorGUI.BeginChangeCheck();
                    var outputs = Outputs(from.kind);
                    var inputs = Inputs(to.kind);
                    if (outputs.Length > 0)
                        edge.output = outputs[EditorGUILayout.Popup("输出", Math.Max(0, Array.IndexOf(outputs, edge.output)), outputs)];
                    if (inputs.Length > 0)
                        edge.input = inputs[EditorGUILayout.Popup("输入", Math.Max(0, Array.IndexOf(inputs, edge.input)), inputs)];
                    if (EditorGUI.EndChangeCheck()) MarkDirty();
                    EditorGUILayout.HelpBox("拖动任一线段调整走向；按住 Shift 可吸附到同一连线的平行段、端口轴线或网格，共线段会合并。", MessageType.Info);
                    if ((edge.hasCustomEndAxes || edge.waypoints is { Count: > 0 }) &&
                        GUILayout.Button("重置连线走向"))
                    {
                        Undo.RecordObject(this, "Reset StateScript Connection");
                        edge.waypoints = null;
                        edge.hasCustomEndAxes = false;
                        edge.startHorizontal = false;
                        edge.endHorizontal = false;
                        MarkDirty();
                    }
                }
                return;
            }
            var node = graph.nodes.Find(item => item.id == nodeId);
            if (node != null)
            {
                Undo.RecordObject(this, "Edit StateScript Node");
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.LabelField($"#{node.id} {node.kind}", EditorStyles.boldLabel);
                node.label = EditorGUILayout.TextField("名称", node.label ?? string.Empty);
                EditorGUILayout.LabelField("所属分组", string.Join("、",
                    graph.groups.Where(item => StateScriptGroupLayout.Contains(item, node))
                        .Select(item => item.title)));
                if (node.kind == StateScriptNodeKind.EventListener)
                {
                    node.eventType = (CombatEventType)(1 + EditorGUILayout.Popup("事件类型",
                        Mathf.Clamp((int)node.eventType - 1, 0, CombatEventNames.Length - 1), CombatEventNames));
                    if (node.eventType == CombatEventType.Move) node.eventRole = CombatEventRole.Source;
                    else node.eventRole = (CombatEventRole)EditorGUILayout.EnumPopup("监听身份", node.eventRole);
                    EditorGUILayout.LabelField("运行端", "Server");
                }
                if ((node.kind is StateScriptNodeKind.Condition or StateScriptNodeKind.Listener) &&
                    BehaviorTreeExpressionField.Draw(ref node.condition,
                        (slot, getter) => slot.Id == "event" || graph.graphKind == StateScriptGraphKind.Subgraph ||
                                          selectedUnit.Component == null || getterIds.Contains(getter.Id),
                        ExpressionValueKind.Bool, node.kind == StateScriptNodeKind.Listener ? "监听表达式" : "条件表达式", CombatExpressions.Registry,
                        node.kind == StateScriptNodeKind.Listener ? StateScriptBindings.Schema : CombatExpressions.ScriptSchema)) MarkDirty();
                if (node.kind == StateScriptNodeKind.Assignment) DrawAssignment(node);
                if (node.kind == StateScriptNodeKind.ExecuteSkill) DrawSkillActions(node);
                if (node.kind is StateScriptNodeKind.SwitchSubgraph or StateScriptNodeKind.RunSubgraph)
                {
                    node.subgraphSlot = EditorGUILayout.TextField("运行槽", node.subgraphSlot ?? "main");
                    if (node.kind == StateScriptNodeKind.SwitchSubgraph &&
                        BehaviorTreeExpressionField.Draw(ref node.subgraphIdExpression,
                            (slot, getter) => graph.graphKind == StateScriptGraphKind.Subgraph ||
                                              selectedUnit.Component == null || getterIds.Contains(getter.Id),
                            ExpressionValueKind.Int, "子图 ID 表达式", StateScriptBindings.Expressions,
                            StateScriptBindings.Schema)) MarkDirty();
                }
                if (EditorGUI.EndChangeCheck()) MarkDirty();
                return;
            }
            var group = graph.groups.Find(item => item.id == groupId);
            if (group != null)
            {
                Undo.RecordObject(this, "Edit StateScript Group");
                EditorGUI.BeginChangeCheck();
                group.title = EditorGUILayout.TextField("名称", group.title ?? string.Empty);
                group.side = (StateScriptSide)EditorGUILayout.Popup("运行端", (int)group.side, GroupSideLabels);
                group.bounds = EditorGUILayout.RectField("画布范围", group.bounds);
                if (EditorGUI.EndChangeCheck()) MarkDirty();
                var contained = graph.nodes.Where(item => StateScriptGroupLayout.Contains(group, item))
                    .Select(item => $"#{item.id} {item.label}").ToArray();
                EditorGUILayout.HelpBox("矩形内节点（按节点中心判定）：" +
                    (contained.Length == 0 ? "无" : string.Join("、", contained)), MessageType.Info);
                if (GUILayout.Button("删除分组"))
                {
                    Undo.RecordObject(this, "Delete StateScript Group");
                    graph.groups.Remove(group);
                    groupId = 0;
                    MarkDirty();
                }
                return;
            }
            Undo.RecordObject(this, "Edit StateScript Graph");
            EditorGUI.BeginChangeCheck();
            graph.title = EditorGUILayout.TextField("图名称", graph.title ?? string.Empty);
            DrawGraphOwnership(graph);
            if (StateScriptDataRow.IsEnabledConditionEmpty(graph.enabledCondition))
                graph.enabledCondition = null;
            if (BehaviorTreeExpressionField.Draw(ref graph.enabledCondition,
                    (_, getter) => graph.graphKind == StateScriptGraphKind.Subgraph ||
                                   selectedUnit.Component == null || getterIds.Contains(getter.Id),
                    ExpressionValueKind.Bool, "启用条件（空表示始终启用）",
                    StateScriptBindings.Expressions, StateScriptBindings.Schema)) MarkDirty();
            if (EditorGUI.EndChangeCheck()) MarkDirty();
            EditorGUILayout.HelpBox("右键单击画布新增节点；按住右键拖出矩形，松开后选择分组类型。已有分组可拖动标题移动、拖动右下角缩放；拖动节点时按住 Shift 可对齐其他节点。", MessageType.Info);
        }

        private static bool IsCreatableKind(StateScriptNodeKind kind) =>
            kind is StateScriptNodeKind.Condition or StateScriptNodeKind.Assignment or
                StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener or StateScriptNodeKind.SwitchSubgraph or
                StateScriptNodeKind.RunSubgraph or StateScriptNodeKind.EndSubgraph or
                StateScriptNodeKind.ExecuteSkill;

        private void DrawAssignment(StateScriptNodeConfig node)
        {
            var options = ComponentAccessRegistry.Default.Definitions
                .Where(item => item.CanWrite && (Graph.graphKind == StateScriptGraphKind.Subgraph ||
                    selectedUnit.Component == null || setterIds.Contains(item.Id)))
                .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
            var index = Array.FindIndex(options, item => item.Id == node.setterId);
            var labels = new[] { "选择 Set 项" }.Concat(options.Select(item => item.Id)).ToArray();
            var next = EditorGUILayout.Popup("Set 项", index + 1, labels) - 1;
            if (next != index)
            {
                node.setterParameters = Array.Empty<string>();
                node.setterId = next >= 0 ? options[next].Id : string.Empty;
                node.value = next >= 0 ? ExpressionConfig.CreateConstant(
                    BehaviorTreeValueField.Default(options[next].ValueType)) : null;
            }
            if (next < 0) return;
            if (AccessParameterField.Draw(options[next].SetterParameters, ref node.setterParameters,
                    out var ignoreValue)) MarkDirty();
            if (ignoreValue) return;
            if (BehaviorTreeExpressionField.Draw(ref node.value,
                    (slot, getter) => slot.Id == "event" || Graph.graphKind == StateScriptGraphKind.Subgraph ||
                                      selectedUnit.Component == null || getterIds.Contains(getter.Id),
                    options[next].ValueType, "赋值表达式", CombatExpressions.Registry,
                    CombatExpressions.ScriptSchema, Graph.graphKind == StateScriptGraphKind.Subgraph ? null :
                        Noraneko.Animations.Editor.AnimationSelection.ForAssignment(selectedUnit.Prefab, node.setterId))) MarkDirty();
        }

        protected override void HandleGraphCanvasInput(Rect bounds)
        {
            var graph = Graph;
            if (graph == null) return;
            if (IsLiveGraph)
            {
                HandleLiveCanvasInput(bounds);
                return;
            }
            var e = Event.current;
            var mouse = e.mousePosition;
            if (e.type == EventType.MouseDown && e.button == 1 && bounds.Contains(mouse))
            {
                rightMousePressed = true;
                rightMouseDragged = false;
                suppressContextClick = false;
                rightMouseStart = mouse;
                groupDraft = new Rect(mouse, Vector2.zero);
                e.Use();
                return;
            }
            if (rightMousePressed)
            {
                if (e.type == EventType.MouseDrag)
                {
                    if ((mouse - rightMouseStart).sqrMagnitude >= 64f) rightMouseDragged = true;
                    if (rightMouseDragged)
                    {
                        groupDraft = Rect.MinMaxRect(Mathf.Min(rightMouseStart.x, mouse.x),
                            Mathf.Min(rightMouseStart.y, mouse.y), Mathf.Max(rightMouseStart.x, mouse.x),
                            Mathf.Max(rightMouseStart.y, mouse.y));
                        Repaint();
                    }
                    e.Use();
                    return;
                }
                if ((e.type == EventType.MouseUp && e.button == 1) || e.type == EventType.ContextClick)
                {
                    FinishRightGesture(graph, mouse);
                    e.Use();
                    return;
                }
                if (e.type == EventType.MouseLeaveWindow ||
                    (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
                {
                    rightMousePressed = rightMouseDragged = false;
                    Repaint();
                    e.Use();
                    return;
                }
            }
            if (e.type == EventType.ContextClick && bounds.Contains(mouse))
            {
                if (suppressContextClick) suppressContextClick = false;
                else ShowNodeContextMenu(graph, CanvasToWorld(mouse));
                e.Use();
                return;
            }
            if (draggingGroup != 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    if (graph.groups.Find(item => item.id == draggingGroup) is { } group)
                    {
                        var delta = (mouse - groupDragStartMouse) / CanvasZoom;
                        var next = groupDragStartBounds;
                        if (resizingGroup)
                        {
                            next.width = Mathf.Max(80f, next.width + delta.x);
                            next.height = Mathf.Max(60f, next.height + delta.y);
                        }
                        else next.position += delta;
                        if (next != group.bounds)
                        {
                            if (!groupUndoRecorded)
                            {
                                Undo.RecordObject(this, "Move StateScript Group");
                                groupUndoRecorded = true;
                            }
                            group.bounds = next;
                            MarkDirty();
                        }
                    }
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    draggingGroup = 0;
                    e.Use();
                }
                else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                {
                    if (graph.groups.Find(item => item.id == draggingGroup) is { } group && groupUndoRecorded)
                    {
                        group.bounds = groupDragStartBounds;
                        MarkDirty();
                    }
                    draggingGroup = 0;
                    e.Use();
                }
                return;
            }
            if (draggingEdge >= 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    if (draggingEdge < graph.edges.Count && segmentDragStartPath != null)
                    {
                        var delta = mouse - segmentDragStartMouse;
                        var horizontal = IsHorizontal(segmentDragStartPath, draggingSegment);
                        if (e.shift) delta = SnapSegmentDelta(segmentDragStartPath, draggingSegment, delta);
                        if (Mathf.Abs(horizontal ? delta.y : delta.x) > .25f)
                        {
                            if (!segmentUndoRecorded)
                            {
                                Undo.RecordObject(this, "Adjust StateScript Connection");
                                segmentUndoRecorded = true;
                            }
                            var route = SimplifyWirePath(DragSegment(segmentDragStartPath, draggingSegment, delta));
                            var edge = graph.edges[draggingEdge];
                            edge.waypoints = route.Skip(1).Take(route.Count - 2)
                                .Select(CanvasToWorld).ToList();
                            edge.hasCustomEndAxes = true;
                            edge.startHorizontal = IsHorizontal(route, 0);
                            edge.endHorizontal = IsHorizontal(route, route.Count - 2);
                            MarkDirty();
                        }
                        else if (segmentUndoRecorded)
                        {
                            var edge = graph.edges[draggingEdge];
                            edge.waypoints = segmentDragStartWaypoints == null
                                ? null : new List<Vector2>(segmentDragStartWaypoints);
                            edge.hasCustomEndAxes = segmentDragStartHasCustomEndAxes;
                            edge.startHorizontal = segmentDragStartHorizontal;
                            edge.endHorizontal = segmentDragEndHorizontal;
                            MarkDirty();
                        }
                    }
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    EndSegmentDrag();
                    e.Use();
                }
                else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                {
                    if (segmentUndoRecorded && draggingEdge < graph.edges.Count)
                    {
                        var edge = graph.edges[draggingEdge];
                        edge.waypoints = segmentDragStartWaypoints;
                        edge.hasCustomEndAxes = segmentDragStartHasCustomEndAxes;
                        edge.startHorizontal = segmentDragStartHorizontal;
                        edge.endHorizontal = segmentDragEndHorizontal;
                        MarkDirty();
                    }
                    EndSegmentDrag();
                    e.Use();
                }
                return;
            }
            if (moving != 0 || connecting != 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    if (moving != 0 && graph.nodes.Find(item => item.id == moving) is { } node)
                    {
                        var next = movingStartPosition + (mouse - movingStartMouse) / CanvasZoom;
                        if (e.shift) next = SnapNodePosition(node, next);
                        else ClearSnapGuides();
                        if ((next - node.position).sqrMagnitude > 0.0001f)
                        {
                            if (!movingUndoRecorded)
                            {
                                Undo.RecordObject(this, "Move StateScript Node");
                                movingUndoRecorded = true;
                            }
                            node.position = next;
                            MarkDirty();
                        }
                    }
                    pointer = mouse;
                    Repaint();
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    if (connecting != 0 && FindPort(mouse, false, out var target, out var input))
                    {
                        if (!graph.edges.Any(edge => edge.from == connecting && edge.output == connectingPort &&
                                                     edge.to == target.id && edge.input == input))
                        {
                            Undo.RecordObject(this, "Connect StateScript Nodes");
                            graph.edges.Add(new StateScriptEdgeConfig
                            { from = connecting, output = connectingPort, to = target.id, input = input });
                            MarkDirty();
                        }
                    }
                    moving = connecting = 0;
                    ClearSnapGuides();
                    e.Use();
                }
                else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                {
                    if (movingUndoRecorded && graph.nodes.Find(item => item.id == moving) is { } node)
                    {
                        node.position = movingStartPosition;
                        MarkDirty();
                    }
                    moving = connecting = 0;
                    ClearSnapGuides();
                    e.Use();
                }
                return;
            }
            if (e.type == EventType.MouseDown && e.button == 0 && bounds.Contains(mouse))
            {
                GUI.FocusControl(null);
                EditorGUIUtility.editingTextField = false;
                selectedEdge = -1;
                groupId = 0;
                if (FindPort(mouse, true, out var source, out var output))
                {
                    connecting = source.id;
                    connectingPort = output;
                    pointer = mouse;
                    nodeId = source.id;
                }
                else if (graph.nodes.LastOrDefault(item => Card(item).Contains(mouse)) is { } node)
                {
                    moving = node.id;
                    nodeId = node.id;
                    movingStartMouse = mouse;
                    movingStartPosition = node.position;
                    movingUndoRecorded = false;
                    ClearSnapGuides();
                }
                else if (TryHitWire(mouse, out var edge, out var segment))
                {
                    nodeId = 0;
                    selectedEdge = edge;
                    draggingEdge = edge;
                    draggingSegment = segment;
                    segmentDragStartMouse = mouse;
                    segmentDragStartPath = WirePath(graph.edges[edge]);
                    segmentDragStartWaypoints = graph.edges[edge].waypoints == null
                        ? null : new List<Vector2>(graph.edges[edge].waypoints);
                    segmentDragStartHasCustomEndAxes = graph.edges[edge].hasCustomEndAxes;
                    segmentDragStartHorizontal = graph.edges[edge].startHorizontal;
                    segmentDragEndHorizontal = graph.edges[edge].endHorizontal;
                    segmentUndoRecorded = false;
                }
                else if (graph.groups.LastOrDefault(item => WorldToCanvas(item.bounds).Contains(mouse)) is { } group)
                {
                    nodeId = 0;
                    groupId = group.id;
                    var rect = WorldToCanvas(group.bounds);
                    resizingGroup = new Rect(rect.xMax - 14f, rect.yMax - 14f, 14f, 14f).Contains(mouse);
                    if (resizingGroup || new Rect(rect.x, rect.y, rect.width, 24f).Contains(mouse))
                    {
                        draggingGroup = group.id;
                        groupDragStartBounds = group.bounds;
                        groupDragStartMouse = mouse;
                        groupUndoRecorded = false;
                    }
                }
                else nodeId = 0;
                e.Use();
                Repaint();
            }
            if (canvasFocused && IsCanvasDelete(e))
            {
                if (selectedEdge >= 0 && selectedEdge < graph.edges.Count)
                {
                    Undo.RecordObject(this, "Delete StateScript Edge");
                    graph.edges.RemoveAt(selectedEdge);
                    selectedEdge = -1;
                    MarkDirty();
                }
                else if (graph.nodes.Find(item => item.id == nodeId) is { } node && node.kind != StateScriptNodeKind.Entry)
                {
                    Undo.RecordObject(this, "Delete StateScript Node");
                    graph.nodes.Remove(node);
                    graph.edges.RemoveAll(edge => edge.from == node.id || edge.to == node.id);
                    nodeId = 0;
                    MarkDirty();
                }
                else if (graph.groups.Find(item => item.id == groupId) is { } group)
                {
                    Undo.RecordObject(this, "Delete StateScript Group");
                    graph.groups.Remove(group);
                    groupId = 0;
                    MarkDirty();
                }
                e.Use();
            }
        }

        protected override void DrawGraphCanvas(Rect bounds)
        {
            if (Graph == null) return;
            var showOrder = Event.current.type == EventType.Repaint;
            var clientOrder = showOrder ? GetNodeOrder(StateScriptSide.Client) : null;
            var serverOrder = showOrder ? GetNodeOrder(StateScriptSide.Server) : null;
            foreach (var group in Graph.groups)
            {
                var rect = WorldToCanvas(group.bounds);
                var color = group.id == groupId ? Color.cyan : group.side switch
                {
                    StateScriptSide.Client => new Color(.35f, .72f, 1f),
                    StateScriptSide.Server => new Color(1f, .64f, .31f),
                    _ => Color.gray
                };
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 2), color);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2, rect.width, 2), color);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2, rect.height), color);
                EditorGUI.DrawRect(new Rect(rect.xMax - 2, rect.y, 2, rect.height), color);
                GUI.Label(new Rect(rect.x + 5, rect.y + 3, rect.width - 10, 22),
                    $"{group.title} · {GroupSideLabels[(int)group.side]}");
                EditorGUI.DrawRect(new Rect(rect.xMax - 10f, rect.yMax - 10f, 10f, 10f), color);
            }
            DrawWires();
            var guideColor = new Color(0.32f, 0.88f, 0.95f, 0.85f);
            if (moving != 0 && snapGuideX.HasValue)
                EditorGUI.DrawRect(new Rect(WorldToCanvas(new Vector2(snapGuideX.Value, 0f)).x,
                    0f, 1f, bounds.height), guideColor);
            if (moving != 0 && snapGuideY.HasValue)
                EditorGUI.DrawRect(new Rect(0f, WorldToCanvas(new Vector2(0f, snapGuideY.Value)).y,
                    bounds.width, 1f), guideColor);
            foreach (var edge in Graph.edges)
            {
                if (!CrossesSides(edge)) continue;
                var path = WirePath(edge);
                if (path is not { Count: > 1 }) continue;
                var point = path[path.Count / 2];
                GUI.Label(new Rect(point.x + 6f, point.y - 18f, 72f, 18f), "跨端断开", EditorStyles.miniLabel);
            }
            foreach (var node in Graph.nodes)
            {
                var rect = Card(node);
                DrawCardFrame(rect, node.id == nodeId);
                DrawCardHeader(rect, node.label ?? node.kind.ToString(), LiveNodeSubtitle(node));
                DrawNodeOrderBadge(rect, node.id, clientOrder, serverOrder);
                foreach (var input in Inputs(node.kind)) DrawPort(node, input, false);
                foreach (var output in Outputs(node.kind)) DrawPort(node, output, true);
                DrawLiveNodeBorder(rect, node.id);
            }
            if (rightMousePressed && rightMouseDragged)
            {
                var color = new Color(.32f, .88f, .95f);
                EditorGUI.DrawRect(new Rect(groupDraft.x, groupDraft.y, groupDraft.width, 2f), color);
                EditorGUI.DrawRect(new Rect(groupDraft.x, groupDraft.yMax - 2f, groupDraft.width, 2f), color);
                EditorGUI.DrawRect(new Rect(groupDraft.x, groupDraft.y, 2f, groupDraft.height), color);
                EditorGUI.DrawRect(new Rect(groupDraft.xMax - 2f, groupDraft.y, 2f, groupDraft.height), color);
            }
            if (connecting != 0 && Graph.nodes.Find(item => item.id == connecting) is { } source)
                DrawWire(DefaultWirePath(PortPoint(source, connectingPort, true), pointer),
                    new Color(.38f, .73f, 1f), 2.5f);
            DrawLiveGraphBanner(bounds);
        }

        private Dictionary<int, int> GetNodeOrder(StateScriptSide side)
        {
            var order = new Dictionary<int, int>();
            try
            {
                var nodeIds = StateScriptCompiler.GetUpdateOrder(Graph, side);
                for (var i = 0; i < nodeIds.Length; i++) order[nodeIds[i]] = i + 1;
            }
            catch (FormatException)
            {
                // Incomplete graphs remain editable; their sequence appears when compilation succeeds.
            }
            return order;
        }

        private void DrawNodeOrderBadge(Rect card, int id,
            IReadOnlyDictionary<int, int> clientOrder, IReadOnlyDictionary<int, int> serverOrder)
        {
            var client = clientOrder != null && clientOrder.TryGetValue(id, out var clientIndex)
                ? clientIndex : 0;
            var server = serverOrder != null && serverOrder.TryGetValue(id, out var serverIndex)
                ? serverIndex : 0;
            if (client == 0 && server == 0) return;
            var label = client != 0 && server != 0 ? $"C{client}  S{server}" :
                client != 0 ? $"C{client}" : $"S{server}";
            var height = Mathf.Max(18f, 20f * CanvasZoom);
            var width = Mathf.Max(27f, (label.Length * 9f + 12f) * CanvasZoom);
            var badge = new Rect(card.x + 4f, card.y - height + 3f, width, height);
            EditorGUI.DrawRect(badge, new Color(.08f, .14f, .20f));
            var style = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = Mathf.Clamp(Mathf.RoundToInt(11f * CanvasZoom), 9, 13),
                normal = { textColor = Color.white }
            };
            GUI.Label(badge, label, style);
        }

        private static string[] Inputs(StateScriptNodeKind kind) => kind switch
        {
            StateScriptNodeKind.Entry => Empty,
            StateScriptNodeKind.Listener or StateScriptNodeKind.EventListener or StateScriptNodeKind.RunSubgraph => InputStartStop,
            _ => InputDefault
        };

        private static string[] Outputs(StateScriptNodeKind kind) => kind switch
        {
            StateScriptNodeKind.Condition => OutputCondition,
            StateScriptNodeKind.Listener => OutputListenerAll,
            StateScriptNodeKind.EventListener => OutputEventListener,
            StateScriptNodeKind.SwitchSubgraph => OutputSwitchSubgraph,
            StateScriptNodeKind.RunSubgraph => OutputRunSubgraph,
            StateScriptNodeKind.AttackEvent or StateScriptNodeKind.EndSubgraph => Empty,
            _ => OutputNext
        };

        private Rect Card(StateScriptNodeConfig node)
        {
            return WorldToCanvas(CardWorldRect(node, node.position));
        }

        private static Rect CardWorldRect(StateScriptNodeConfig node, Vector2 position)
        {
            var count = Mathf.Max(Inputs(node.kind).Length, Outputs(node.kind).Length);
            return new Rect(position, new Vector2(230f, 76f + count * 24f));
        }

        private Vector2 SnapNodePosition(StateScriptNodeConfig node, Vector2 position)
        {
            var movingRect = CardWorldRect(node, position);
            var movingX = new[] { movingRect.center.x, movingRect.xMin, movingRect.xMax };
            var movingY = new[] { movingRect.center.y, movingRect.yMin, movingRect.yMax };
            var bestX = 8f / CanvasZoom;
            var bestY = bestX;
            var offsetX = 0f;
            var offsetY = 0f;
            ClearSnapGuides();
            foreach (var other in Graph.nodes)
            {
                if (other.id == node.id) continue;
                var target = CardWorldRect(other, other.position);
                var targetX = new[] { target.center.x, target.xMin, target.xMax };
                var targetY = new[] { target.center.y, target.yMin, target.yMax };
                foreach (var source in movingX)
                    foreach (var destination in targetX)
                    {
                        var distance = Mathf.Abs(destination - source);
                        if (distance >= bestX) continue;
                        bestX = distance;
                        offsetX = destination - source;
                        snapGuideX = destination;
                    }
                foreach (var source in movingY)
                    foreach (var destination in targetY)
                    {
                        var distance = Mathf.Abs(destination - source);
                        if (distance >= bestY) continue;
                        bestY = distance;
                        offsetY = destination - source;
                        snapGuideY = destination;
                    }
            }
            return position + new Vector2(offsetX, offsetY);
        }

        private void ClearSnapGuides()
        {
            snapGuideX = null;
            snapGuideY = null;
        }

        private Vector2 PortPoint(StateScriptNodeConfig node, string port, bool output)
        {
            var ports = output ? Outputs(node.kind) : Inputs(node.kind);
            var index = Array.IndexOf(ports, port);
            var rect = Card(node);
            return new Vector2(output ? rect.xMax : rect.xMin,
                rect.y + (73 + Mathf.Max(0, index) * 24) * CanvasZoom);
        }

        private void DrawPort(StateScriptNodeConfig node, string name, bool output)
        {
            var point = PortPoint(node, name, output);
            DrawDisc(point, Mathf.Max(5f, 7f * CanvasZoom), new Color(.05f, .08f, .1f));
            DrawDisc(point, Mathf.Max(3.5f, 5f * CanvasZoom), new Color(.37f, .72f, 1f));
            var rect = Card(node);
            GUI.Label(new Rect(output ? rect.xMax - 100 * CanvasZoom : rect.x + 13 * CanvasZoom,
                point.y - 9 * CanvasZoom, 92 * CanvasZoom, 20 * CanvasZoom), name, EditorStyles.miniLabel);
        }

        private bool FindPort(Vector2 mouse, bool output, out StateScriptNodeConfig found, out string name)
        {
            foreach (var node in Graph.nodes)
                foreach (var port in output ? Outputs(node.kind) : Inputs(node.kind))
                    if ((mouse - PortPoint(node, port, output)).sqrMagnitude <= 12f * 12f)
                    { found = node; name = port; return true; }
            found = null;
            name = null;
            return false;
        }

        private List<Vector2> WirePath(StateScriptEdgeConfig edge)
        {
            var from = Graph.nodes.Find(node => node.id == edge.from);
            var to = Graph.nodes.Find(node => node.id == edge.to);
            if (from == null || to == null) return null;
            var start = PortPoint(from, edge.output, true);
            var end = PortPoint(to, edge.input, false);
            if (edge.hasCustomEndAxes && edge.waypoints is { Count: 0 } &&
                (Mathf.Abs(start.x - end.x) < .01f || Mathf.Abs(start.y - end.y) < .01f))
                return new List<Vector2> { start, end };
            if (edge.waypoints is { Count: > 0 })
            {
                var path = new List<Vector2>(edge.waypoints.Count + 2) { start };
                foreach (var waypoint in edge.waypoints) path.Add(WorldToCanvas(waypoint));
                path.Add(end);
                var startHorizontal = edge.hasCustomEndAxes ? edge.startHorizontal : from != to;
                var endHorizontal = edge.hasCustomEndAxes ? edge.endHorizontal : from != to;
                path[1] = startHorizontal
                    ? new Vector2(path[1].x, start.y) : new Vector2(start.x, path[1].y);
                path[^2] = endHorizontal
                    ? new Vector2(path[^2].x, end.y) : new Vector2(end.x, path[^2].y);
                return path;
            }
            if (from != to) return DefaultWirePath(start, end);
            var card = Card(from);
            var bottom = card.yMax + 16f;
            var right = card.xMax + 16f;
            var top = card.yMin - 16f;
            return new List<Vector2>
            {
                start, new(start.x, bottom), new(right, bottom), new(right, top), new(end.x, top), end
            };
        }

        private static List<Vector2> DefaultWirePath(Vector2 start, Vector2 end)
        {
            var middleX = (start.x + end.x) * .5f;
            return new List<Vector2>
            {
                start, new(middleX, start.y), new(middleX, end.y), end
            };
        }

        private StateScriptSide? NodeSide(StateScriptNodeConfig node)
        {
            var side = StateScriptSide.Common;
            foreach (var group in Graph.groups)
            {
                if (group.side == StateScriptSide.Common || !StateScriptGroupLayout.Contains(group, node)) continue;
                if (side != StateScriptSide.Common && side != group.side) return null;
                side = group.side;
            }
            return side;
        }

        private bool CrossesSides(StateScriptEdgeConfig edge)
        {
            var from = Graph.nodes.Find(node => node.id == edge.from);
            var to = Graph.nodes.Find(node => node.id == edge.to);
            if (from == null || to == null) return false;
            var source = NodeSide(from);
            var target = NodeSide(to);
            return source.HasValue && target.HasValue &&
                source.Value != StateScriptSide.Common && target.Value != StateScriptSide.Common &&
                source.Value != target.Value;
        }

        private void DrawWires()
        {
            var normal = new Color(.35f, .72f, 1f);
            var disconnected = new Color(1f, .52f, .29f);
            for (var i = 0; i < Graph.edges.Count; i++)
            {
                if (i == selectedEdge) continue;
                var path = WirePath(Graph.edges[i]);
                if (path != null) DrawWire(path, CrossesSides(Graph.edges[i]) ? disconnected : normal,
                    Mathf.Max(2f, 3f * CanvasZoom));
            }
            if (selectedEdge >= 0 && selectedEdge < Graph.edges.Count)
            {
                var path = WirePath(Graph.edges[selectedEdge]);
                if (path != null) DrawWire(path, new Color(1f, .92f, .62f),
                    Mathf.Max(4f, 5f * CanvasZoom));
            }
            for (var i = 0; i < Graph.edges.Count; i++)
            {
                var path = WirePath(Graph.edges[i]);
                if (path == null) continue;
                for (var segment = 0; segment < path.Count - 1; segment++)
                {
                    var a = path[segment];
                    var b = path[segment + 1];
                    if ((b - a).sqrMagnitude < 1f) continue;
                    var horizontal = IsHorizontal(path, segment);
                    var rect = horizontal
                        ? Rect.MinMaxRect(Mathf.Min(a.x, b.x) - 5f, a.y - 7f,
                            Mathf.Max(a.x, b.x) + 5f, a.y + 7f)
                        : Rect.MinMaxRect(a.x - 7f, Mathf.Min(a.y, b.y) - 5f,
                            a.x + 7f, Mathf.Max(a.y, b.y) + 5f);
                    EditorGUIUtility.AddCursorRect(rect,
                        horizontal ? MouseCursor.ResizeVertical : MouseCursor.ResizeHorizontal);
                }
            }
        }

        private static void DrawWire(IReadOnlyList<Vector2> path, Color color, float width)
        {
            for (var i = 0; i < path.Count - 1; i++)
                DrawStraightLine(path[i], path[i + 1], color, width);
        }

        private bool TryHitWire(Vector2 mouse, out int edgeIndex, out int segmentIndex)
        {
            edgeIndex = segmentIndex = -1;
            var nearest = 8f * 8f;
            for (var i = 0; i < Graph.edges.Count; i++)
            {
                var path = WirePath(Graph.edges[i]);
                if (path == null) continue;
                for (var segment = 0; segment < path.Count - 1; segment++)
                {
                    var a = path[segment];
                    var b = path[segment + 1];
                    if ((b - a).sqrMagnitude < 1f) continue;
                    var distance = DistanceToSegmentSquared(mouse, a, b);
                    if (distance > nearest) continue;
                    nearest = distance;
                    edgeIndex = i;
                    segmentIndex = segment;
                }
            }
            return edgeIndex >= 0;
        }

        private static float DistanceToSegmentSquared(Vector2 point, Vector2 a, Vector2 b)
        {
            var segment = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / segment.sqrMagnitude);
            return (point - (a + segment * t)).sqrMagnitude;
        }

        private static bool IsHorizontal(IReadOnlyList<Vector2> path, int index) =>
            Mathf.Abs(path[index + 1].x - path[index].x) >=
            Mathf.Abs(path[index + 1].y - path[index].y);

        private List<Vector2> DragSegment(IReadOnlyList<Vector2> original, int index, Vector2 delta)
        {
            var path = new List<Vector2>(original);
            var horizontal = IsHorizontal(original, index);
            var shift = horizontal ? new Vector2(0f, delta.y) : new Vector2(delta.x, 0f);
            if (index > 0 && index < original.Count - 2)
            {
                path[index] += shift;
                path[index + 1] += shift;
                return path;
            }

            var segment = original[index + 1] - original[index];
            var length = horizontal ? Mathf.Abs(segment.x) : Mathf.Abs(segment.y);
            var stub = Mathf.Min(24f * CanvasZoom, length * .5f);
            var along = horizontal
                ? new Vector2(Mathf.Sign(segment.x) * stub, 0f)
                : new Vector2(0f, Mathf.Sign(segment.y) * stub);
            if (index == 0)
            {
                path.Insert(1, original[0] + along);
                path.Insert(2, original[0] + along + shift);
                path[3] += shift;
            }
            else
            {
                path[index] += shift;
                var beforeEnd = original[index + 1] - along;
                path.Insert(index + 1, beforeEnd + shift);
                path.Insert(index + 2, beforeEnd);
            }
            return path;
        }

        private Vector2 SnapSegmentDelta(IReadOnlyList<Vector2> path, int index, Vector2 delta)
        {
            var horizontal = IsHorizontal(path, index);
            var originalAxis = horizontal ? path[index].y : path[index].x;
            var axis = originalAxis + (horizontal ? delta.y : delta.x);
            var snapped = axis;
            var nearest = 12f;

            void Consider(float candidate)
            {
                var distance = Mathf.Abs(axis - candidate);
                if (distance >= nearest) return;
                nearest = distance;
                snapped = candidate;
            }

            Consider(horizontal ? path[0].y : path[0].x);
            Consider(horizontal ? path[^1].y : path[^1].x);
            for (var segment = 0; segment < path.Count - 1; segment++)
            {
                if (segment == index || IsHorizontal(path, segment) != horizontal ||
                    (path[segment + 1] - path[segment]).sqrMagnitude < 1f) continue;
                Consider(horizontal ? path[segment].y : path[segment].x);
            }

            var world = CanvasToWorld(horizontal ? new Vector2(0f, axis) : new Vector2(axis, 0f));
            var grid = Mathf.Round((horizontal ? world.y : world.x) / 40f) * 40f;
            var gridPoint = WorldToCanvas(horizontal ? new Vector2(0f, grid) : new Vector2(grid, 0f));
            Consider(horizontal ? gridPoint.y : gridPoint.x);

            if (horizontal) delta.y = snapped - originalAxis;
            else delta.x = snapped - originalAxis;
            return delta;
        }

        private static List<Vector2> SimplifyWirePath(List<Vector2> path)
        {
            const float tolerance = .01f;
            for (var i = 1; i < path.Count;)
            {
                if ((path[i] - path[i - 1]).sqrMagnitude <= tolerance * tolerance)
                    path.RemoveAt(i);
                else i++;
            }
            for (var i = 1; i < path.Count - 1;)
            {
                var a = path[i - 1];
                var b = path[i];
                var c = path[i + 1];
                var sameHorizontal = Mathf.Abs(a.y - b.y) <= tolerance &&
                    Mathf.Abs(b.y - c.y) <= tolerance;
                var sameVertical = Mathf.Abs(a.x - b.x) <= tolerance &&
                    Mathf.Abs(b.x - c.x) <= tolerance;
                if (sameHorizontal || sameVertical)
                {
                    path.RemoveAt(i);
                    if (i > 1) i--;
                }
                else i++;
            }
            return path;
        }

        private void EndSegmentDrag()
        {
            draggingEdge = draggingSegment = -1;
            segmentDragStartPath = null;
            segmentDragStartWaypoints = null;
            segmentUndoRecorded = false;
        }

        private static void DrawDisc(Vector2 center, float radius, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            using (new Handles.DrawingScope(color, Matrix4x4.identity))
                Handles.DrawSolidDisc(new Vector3(center.x, center.y, 0f), Vector3.forward, radius);
        }

        private void AddNode(StateScriptNodeKind kind, Vector2 position)
        {
            if (Graph == null || !IsCreatableKind(kind)) return;
            if (kind == StateScriptNodeKind.EndSubgraph && Graph.graphKind != StateScriptGraphKind.Subgraph) return;
            Undo.RecordObject(this, "Add StateScript Node");
            var id = 1;
            while (Graph.nodes.Any(node => node.id == id)) id++;
            Graph.nodes.Add(new StateScriptNodeConfig
            {
                id = id, kind = kind, label = kind.ToString(), position = position,
                condition = (kind is StateScriptNodeKind.Condition or StateScriptNodeKind.Listener)
                    ? ExpressionConfig.CreateConstant(ExpressionValue.FromBool(false)) : null,
                subgraphSlot = kind is StateScriptNodeKind.SwitchSubgraph or StateScriptNodeKind.RunSubgraph
                    ? "main" : null,
                subgraphIdExpression = kind == StateScriptNodeKind.SwitchSubgraph
                    ? ExpressionConfig.CreateConstant(ExpressionValue.FromInt(0)) : null
            });
            nodeId = id;
            MarkDirty();
        }

        private void FinishRightGesture(StateScriptDataRow graph, Vector2 mouse)
        {
            var dragged = rightMouseDragged || (mouse - rightMouseStart).sqrMagnitude >= 64f;
            rightMousePressed = rightMouseDragged = false;
            suppressContextClick = true;
            if (dragged)
            {
                var min = CanvasToWorld(Vector2.Min(rightMouseStart, mouse));
                var max = CanvasToWorld(Vector2.Max(rightMouseStart, mouse));
                var rect = new Rect(min, new Vector2(Mathf.Max(20f, max.x - min.x),
                    Mathf.Max(20f, max.y - min.y)));
                ShowGroupTypeMenu(graph, rect);
            }
            else ShowNodeContextMenu(graph, CanvasToWorld(mouse));
            Repaint();
        }

        private void ShowNodeContextMenu(StateScriptDataRow graph, Vector2 position)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("新增节点/控制节点/条件"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.Condition, position); });
            menu.AddItem(new GUIContent("新增节点/行为节点/赋值"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.Assignment, position); });
            menu.AddItem(new GUIContent("新增节点/状态节点/事件监听"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.EventListener, position); });
            menu.AddItem(new GUIContent("新增节点/状态节点/监听"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.Listener, position); });
            menu.AddItem(new GUIContent("新增节点/行为节点/切换子图"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.SwitchSubgraph, position); });
            menu.AddItem(new GUIContent("新增节点/行为节点/执行技能"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.ExecuteSkill, position); });
            menu.AddItem(new GUIContent("新增节点/状态节点/运行子图"), false,
                () => { if (Graph == graph) AddNode(StateScriptNodeKind.RunSubgraph, position); });
            if (graph.graphKind == StateScriptGraphKind.Subgraph)
                menu.AddItem(new GUIContent("新增节点/结束节点/结束子图"), false,
                    () => { if (Graph == graph) AddNode(StateScriptNodeKind.EndSubgraph, position); });
            menu.ShowAsContext();
        }

        private void ShowGroupTypeMenu(StateScriptDataRow graph, Rect rect)
        {
            var menu = new GenericMenu();
            foreach (var side in new[] { StateScriptSide.Common, StateScriptSide.Client, StateScriptSide.Server })
            {
                var selectedSide = side;
                menu.AddItem(new GUIContent(GroupSideLabels[(int)side]), false,
                    () => { if (Graph == graph) CreateGroup(rect, selectedSide); });
            }
            menu.ShowAsContext();
        }

        private void CreateGroup(Rect rect, StateScriptSide side)
        {
            Undo.RecordObject(this, "Group StateScript Nodes");
            var id = 1;
            while (Graph.groups.Any(group => group.id == id)) id++;
            var group = new StateScriptGroupConfig { id = id, title = "分组 " + id,
                side = side, bounds = rect };
            Graph.groups.Add(group);
            groupId = id;
            nodeId = 0;
            selectedEdge = -1;
            MarkDirty();
        }

        private void LoadTable()
        {
            try
            {
                var text = File.Exists(StateScriptDataRow.AssetName)
                    ? File.ReadAllText(StateScriptDataRow.AssetName, Encoding.UTF8) : null;
                var next = new List<StateScriptDataRow>();
                var notes = new List<string>();
                var savedNextId = 1;
                using var reader = new StringReader(text ?? string.Empty);
                while (reader.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("#", StringComparison.Ordinal))
                    {
                        if (line.StartsWith(NextGraphIdComment, StringComparison.Ordinal) &&
                            int.TryParse(line.Substring(NextGraphIdComment.Length), out var parsed) && parsed > 0)
                            savedNextId = Math.Max(savedNextId, parsed);
                        else notes.Add(line);
                        continue;
                    }
                    if (!StateScriptDataRow.TryParse(line, out var row, out var error))
                        throw new InvalidDataException(error);
                    if (next.Any(item => item.Id == row.Id)) throw new InvalidDataException($"图 ID {row.Id} 重复。");
                    next.Add(row);
                }
                if (text == null) notes.Add("# One GF DataTable JSON row per StateScript graph.");
                graphs = next;
                LoadSkills();
                nextGraphId = Math.Max(savedNextId, graphs.Count == 0 ? 1 : checked(graphs.Max(graph => graph.Id) + 1));
                comments = notes;
                sourceText = text;
                sourceExists = text != null;
                dirty = hasUnsavedChanges = false;
                loaded = true;
                status = null;
                if (Graph == null) graphId = graphs.Count > 0 ? graphs[0].Id : 0;
                SelectGraphForMode();
                nodeId = groupId = 0;
                selectedEdge = -1;
                EndSegmentDrag();
            }
            catch (Exception ex) { status = ex.Message; }
            Repaint();
        }

        public override void SaveChanges()
        {
            if (!loaded || !dirty) return;
            var path = StateScriptDataRow.AssetName;
            var temp = Path.Combine(Path.GetDirectoryName(path), $".StateScripts.{Guid.NewGuid():N}.tmp");
            var skillPath = Skill.AssetName;
            var skillTemp = Path.Combine(Path.GetDirectoryName(skillPath), $".Skills.{Guid.NewGuid():N}.tmp");
            var graphBackup = Path.Combine(Path.GetDirectoryName(path), $".StateScripts.{Guid.NewGuid():N}.bak");
            var graphWritten = false;
            try
            {
                foreach (var graph in graphs)
                {
                    StateScriptCompiler.Compile(graph, StateScriptSide.Client);
                    StateScriptCompiler.Compile(graph, StateScriptSide.Server);
                }
                ValidateSkills();
                NormalizeUnitGraphOrders();
                var text = string.Join("\n", comments.Append(NextGraphIdComment + nextGraphId)
                    .Concat(graphs.Select(graph => JsonUtility.ToJson(graph)))) + "\n";
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                var current = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
                if (sourceExists != (current != null) || sourceExists && current != sourceText)
                    throw new IOException("配置已被其他工具修改，请重新读取。");
                var currentSkills = File.Exists(skillPath) ? File.ReadAllText(skillPath, Encoding.UTF8) : null;
                if (skillSourceExists != (currentSkills != null) || skillSourceExists && currentSkills != skillSourceText)
                    throw new IOException("技能配置已被其他工具修改，请重新读取。");
                string skillText = null;
                if (skillDirty)
                {
                    skillText = SerializeSkills();
                    File.WriteAllText(skillTemp, skillText, new UTF8Encoding(false));
                }
                if (sourceExists) File.Replace(temp, path, graphBackup);
                else File.Move(temp, path);
                graphWritten = true;
                if (skillDirty)
                {
                    if (skillSourceExists) File.Replace(skillTemp, skillPath, null);
                    else File.Move(skillTemp, skillPath);
                    skillSourceText = skillText;
                    skillSourceExists = true;
                    skillDirty = false;
                }
                sourceText = text;
                sourceExists = true;
                dirty = false;
                status = "StateScript 已保存。";
                base.SaveChanges();
                AssetDatabase.ImportAsset(path);
                if (skillText != null) AssetDatabase.ImportAsset(skillPath);
            }
            catch (Exception ex)
            {
                if (graphWritten)
                {
                    if (File.Exists(graphBackup)) File.Copy(graphBackup, path, true);
                    else if (!sourceExists && File.Exists(path)) File.Delete(path);
                }
                EditorUtility.DisplayDialog("无法保存 StateScript", ex.Message, "确定");
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(skillTemp)) File.Delete(skillTemp);
                if (File.Exists(graphBackup)) File.Delete(graphBackup);
            }
        }

        public override void DiscardChanges()
        {
            LoadTable();
            base.DiscardChanges();
        }

        private void MarkDirty()
        {
            dirty = hasUnsavedChanges = true;
            status = null;
            Repaint();
        }
    }
}
