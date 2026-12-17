using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Noraneko.ECS.StateScripts;
using Noraneko.Expressions;
using Noraneko.Worlds;
using Unity.Collections;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using EcsEntity = Unity.Entities.Entity;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.StateScripts.Editor
{
    public sealed partial class StateScriptEditorWindow
    {
        private const double MonitorInterval = 0.1;
        private const double ExecutionFadeSeconds = 0.9;
        private static readonly MethodInfo ReadComponentMethod = FindEntityMethod("GetComponentData", 1);
        private static readonly MethodInfo ReadBufferMethod = FindEntityMethod("GetBuffer", 2);
        private static readonly MethodInfo ReadObjectMethod = FindEntityMethod("GetComponentObject", 1);
        private static readonly MethodInfo ReadSharedMethod = FindEntityMethod("GetSharedComponentManaged", 1);

        private sealed class LiveUnit
        {
            public World World;
            public EcsEntity Entity;
            public string Name;
            public int[] GraphIds;
        }

        private sealed class LiveComponent
        {
            public string Name;
            public string Value;
        }

        private readonly List<LiveUnit> liveUnits = new();
        private readonly List<LiveComponent> liveComponents = new();
        private readonly Dictionary<int, StateScriptNodeState> liveNodeStates = new();
        private readonly HashSet<string> collapsedLiveComponents = new(StringComparer.Ordinal);
        private World liveWorld;
        private EcsEntity liveEntity = EcsEntity.Null;
        private int liveEntryIndex;
        private StateScriptEntry liveEntry;
        private bool hasLiveEntry;
        private double nextMonitorRefresh;
        private string monitorError;

        private bool IsLiveGraph => EditorApplication.isPlaying && liveWorld is { IsCreated: true } &&
                                    hasLiveEntry && liveEntry.GraphId == graphId;

        private void UpdateLiveMonitor()
        {
            if (!EditorApplication.isPlaying)
            {
                if (liveUnits.Count == 0 && liveWorld == null) return;
                liveUnits.Clear();
                ClearLiveSelection();
                monitorError = null;
                Repaint();
                return;
            }
            var now = EditorApplication.timeSinceStartup;
            if (now < nextMonitorRefresh) return;
            nextMonitorRefresh = now + MonitorInterval;
            try
            {
                RefreshLiveSnapshot();
                monitorError = null;
            }
            catch (Exception exception)
            {
                monitorError = exception.GetBaseException().Message;
                liveComponents.Clear();
                liveNodeStates.Clear();
                hasLiveEntry = false;
            }
            Repaint();
        }

        private void RefreshLiveSnapshot()
        {
            liveUnits.Clear();
            var worlds = GameEntry.GetComponent<WorldComponent>();
            if (worlds == null)
            {
                ClearLiveSelection();
                return;
            }
            ReadLiveWorld(worlds.ClientWorld);
            if (worlds.ServerWorld != worlds.ClientWorld) ReadLiveWorld(worlds.ServerWorld);

            if (liveWorld == null || !liveWorld.IsCreated ||
                !liveUnits.Any(item => item.World == liveWorld && item.Entity == liveEntity))
            {
                ClearLiveSelection();
                return;
            }

            var manager = liveWorld.EntityManager;
            var entries = manager.GetBuffer<StateScriptEntry>(liveEntity, true);
            if (liveEntryIndex >= entries.Length)
            {
                ClearLiveSelection();
                return;
            }
            liveEntry = entries[liveEntryIndex];
            hasLiveEntry = true;
            liveNodeStates.Clear();
            var states = manager.GetBuffer<StateScriptNodeState>(liveEntity, true);
            for (var i = 0; i < states.Length; i++)
            {
                var node = states[i];
                if (node.EntryIndex == liveEntryIndex) liveNodeStates[node.NodeId] = node;
            }
            ReadLiveComponents(manager, liveEntity);
        }

        private void ReadLiveWorld(World world)
        {
            if (world == null || !world.IsCreated) return;
            var manager = world.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<StateScriptEntry>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var entries = manager.GetBuffer<StateScriptEntry>(entity, true);
                if (entries.Length == 0) continue;
                var ids = new int[entries.Length];
                for (var i = 0; i < ids.Length; i++) ids[i] = entries[i].GraphId;
                var name = manager.GetName(entity);
                if (string.IsNullOrWhiteSpace(name)) name = $"Entity {entity.Index}:{entity.Version}";
                liveUnits.Add(new LiveUnit { World = world, Entity = entity, Name = name, GraphIds = ids });
            }
        }

        private void ClearLiveSelection()
        {
            liveWorld = null;
            liveEntity = EcsEntity.Null;
            liveEntryIndex = 0;
            hasLiveEntry = false;
            liveNodeStates.Clear();
            liveComponents.Clear();
        }

        private void SelectLiveUnit(LiveUnit unit, int entryIndex)
        {
            liveWorld = unit.World;
            liveEntity = unit.Entity;
            liveEntryIndex = entryIndex;
            graphId = unit.GraphIds[entryIndex];
            nodeId = groupId = 0;
            selectedEdge = -1;
            EndSegmentDrag();
            nextMonitorRefresh = 0;
            RefreshLiveSnapshot();
            Repaint();
        }

        private void DrawLiveUnits()
        {
            if (!EditorApplication.isPlaying) return;
            GUILayout.Label("运行中的单位", EditorStyles.boldLabel);
            if (IsLiveGraph && GUILayout.Button("返回配置"))
            {
                ClearLiveSelection();
                GUIUtility.ExitGUI();
            }
            if (!string.IsNullOrEmpty(monitorError))
                EditorGUILayout.HelpBox(monitorError, MessageType.Warning);
            if (liveUnits.Count == 0)
                GUILayout.Label("当前 World 中没有 StateScript 单位", EditorStyles.miniLabel);
            foreach (var unit in liveUnits)
            {
                if (!Matches(unit.Name) && !Matches(unit.World.Name)) continue;
                var selected = unit.World == liveWorld && unit.Entity == liveEntity;
                if (DrawDirectoryRow($"{unit.Name} · {unit.World.Name}", 0, selected) == DirectoryRowAction.Select)
                {
                    SelectLiveUnit(unit, 0);
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.Space(10);
        }

        private void DrawLiveComponents()
        {
            GUILayout.Space(10);
            GUILayout.Label("实时 ECS 组件", EditorStyles.boldLabel);
            foreach (var component in liveComponents)
            {
                var expanded = !collapsedLiveComponents.Contains(component.Name);
                var next = EditorGUILayout.Foldout(expanded, component.Name, true);
                if (next != expanded)
                {
                    if (next) collapsedLiveComponents.Remove(component.Name);
                    else collapsedLiveComponents.Add(component.Name);
                }
                if (!next) continue;
                GUILayout.Label(component.Value, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawLiveDetails(StateScriptDataRow graph)
        {
            EditorGUILayout.LabelField("运行监视 · 只读", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("World", liveWorld.Name);
            EditorGUILayout.LabelField("Entity", $"{liveEntity.Index}:{liveEntity.Version}");
            var unit = liveUnits.Find(item => item.World == liveWorld && item.Entity == liveEntity);
            if (unit != null && unit.GraphIds.Length > 1)
            {
                var options = unit.GraphIds.Select((id, index) => $"{index + 1}: 图 #{id}").ToArray();
                var next = EditorGUILayout.Popup("运行图", liveEntryIndex, options);
                if (next != liveEntryIndex)
                {
                    SelectLiveUnit(unit, next);
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.LabelField("图", $"#{graph.Id} {graph.title}");
            EditorGUILayout.LabelField("状态", liveEntry.Fault != StateScriptFault.None
                ? $"故障: {liveEntry.Fault}" : liveEntry.Paused != 0 ? "暂停" :
                liveEntry.IsSubgraph != 0 && liveEntry.Running == 0 ? "已准备／未运行" :
                liveEntry.Started != 0 ? "运行中" : "等待启动");
            var node = graph.nodes.Find(item => item.id == nodeId);
            if (node == null) return;
            GUILayout.Space(10);
            EditorGUILayout.LabelField($"#{node.id} {node.label}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("类型", node.kind.ToString());
            if (!liveNodeStates.TryGetValue(node.id, out var state))
            {
                EditorGUILayout.LabelField("运行状态", "当前 World 的编译图不含此节点");
                return;
            }
            EditorGUILayout.LabelField("活动", state.Active != 0 ? "是" : "否");
            EditorGUILayout.LabelField("执行次数", state.ExecutionCount.ToString());
            if (state.ExecutionCount != 0)
                EditorGUILayout.LabelField("距上次执行", $"{Math.Max(0, UnityEngine.Time.realtimeSinceStartupAsDouble - state.LastExecutedRealtime):F2} 秒");
            if (node.kind == StateScriptNodeKind.Listener)
            {
                EditorGUILayout.LabelField("累计时长", $"{state.Elapsed:F2} 秒");
                EditorGUILayout.LabelField("表达式", state.HasValue == 0 ? "尚无结果" :
                    state.LastValue != 0 ? "True" : "False");
            }
            else if (state.HasValue != 0)
                EditorGUILayout.LabelField("上次结果", FormatExpressionValue(state.Value));
        }

        private string LiveNodeSubtitle(StateScriptNodeConfig node)
        {
            var kind = node.kind.ToString();
            if (!IsLiveGraph || !liveNodeStates.TryGetValue(node.id, out var state)) return kind;
            if (node.kind == StateScriptNodeKind.Listener)
                return $"{kind} · {(state.Active != 0 ? "活动" : "停止")} · " +
                       (state.HasValue == 0 ? "未求值" : state.LastValue != 0 ? "True" : "False");
            if (state.HasValue != 0)
                return $"{kind} · {FormatExpressionValue(state.Value)}";
            return $"{kind} · 执行 {state.ExecutionCount} 次";
        }

        private void DrawLiveNodeBorder(Rect rect, int id)
        {
            if (Event.current.type != EventType.Repaint || !IsLiveGraph ||
                !liveNodeStates.TryGetValue(id, out var state) || state.ExecutionCount == 0) return;
            var age = UnityEngine.Time.realtimeSinceStartupAsDouble - state.LastExecutedRealtime;
            var alpha = Mathf.Clamp01(1f - (float)(age / ExecutionFadeSeconds));
            if (alpha <= 0f) return;
            var color = new Color(.22f, 1f, .40f, alpha);
            var width = Mathf.Max(2f, 3f * CanvasZoom);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, width), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - width, rect.width, width), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, width, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - width, rect.y, width, rect.height), color);
        }

        private void DrawLiveGraphBanner(Rect bounds)
        {
            if (!IsLiveGraph || Event.current.type != EventType.Repaint) return;
            var state = liveEntry.Fault != StateScriptFault.None ? $"故障: {liveEntry.Fault}" :
                liveEntry.Paused != 0 ? "暂停" :
                liveEntry.IsSubgraph != 0 && liveEntry.Running == 0 ? "已准备／未运行" :
                liveEntry.Started != 0 ? "运行中" : "等待启动";
            var label = $"{liveWorld.Name} · Entity {liveEntity.Index}:{liveEntity.Version} · {state}";
            var rect = new Rect(10f, 10f, Mathf.Min(bounds.width - 20f, 400f), 23f);
            EditorGUI.DrawRect(rect, new Color(.08f, .13f, .11f, .92f));
            GUI.Label(new Rect(rect.x + 7f, rect.y + 3f, rect.width - 14f, rect.height - 5f),
                label, EditorStyles.miniBoldLabel);
        }

        private void HandleLiveCanvasInput(Rect bounds)
        {
            var e = Event.current;
            if (e.type != EventType.MouseDown || !bounds.Contains(e.mousePosition) || e.button != 0 || e.alt) return;
            for (var i = Graph.nodes.Count - 1; i >= 0; i--)
            {
                var node = Graph.nodes[i];
                if (!Card(node).Contains(e.mousePosition)) continue;
                nodeId = node.id;
                groupId = 0;
                selectedEdge = -1;
                e.Use();
                Repaint();
                return;
            }
        }

        private void ReadLiveComponents(EntityManager manager, EcsEntity entity)
        {
            liveComponents.Clear();
            using var types = manager.GetComponentTypes(entity, Allocator.Temp);
            foreach (var component in types)
            {
                Type type;
                try { type = component.GetManagedType(); }
                catch { continue; }
                if (type == null) continue;
                string value;
                try
                {
                    if (component.IsZeroSized) value = "Tag";
                    else if (component.IsBuffer)
                    {
                        var buffer = ReadBufferMethod.MakeGenericMethod(type).Invoke(manager, new object[] { entity, true });
                        var bufferType = buffer.GetType();
                        var length = (int)bufferType.GetProperty("Length").GetValue(buffer);
                        var item = bufferType.GetProperty("Item");
                        var rows = new string[length];
                        for (var i = 0; i < length; i++)
                            rows[i] = $"[{i}] {FormatLiveValue(item.GetValue(buffer, new object[] { i }))}";
                        value = length == 0 ? "空 Buffer" : string.Join("\n", rows);
                    }
                    else
                    {
                        var method = component.IsSharedComponent ? ReadSharedMethod :
                            component.IsManagedComponent ? ReadObjectMethod : ReadComponentMethod;
                        var data = method.MakeGenericMethod(type).Invoke(manager, new object[] { entity });
                        value = FormatLiveValue(data);
                    }
                }
                catch (Exception exception)
                {
                    value = "读取失败: " + exception.GetBaseException().Message;
                }
                liveComponents.Add(new LiveComponent { Name = type.Name, Value = value });
            }
            liveComponents.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        }

        private static string FormatLiveValue(object value, int depth = 0)
        {
            if (value == null) return "null";
            var type = value.GetType();
            if (depth >= 3 || type.IsPrimitive || type.IsEnum || value is string || value is UnityEngine.Object ||
                type.Namespace is "Unity.Mathematics" or "Unity.Collections") return value.ToString();
            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            if (fields.Length == 0) return value.ToString();
            return string.Join(depth == 0 ? "\n" : ", ",
                fields.Select(field => $"{field.Name}: {FormatLiveValue(field.GetValue(value), depth + 1)}"));
        }

        private static string FormatExpressionValue(ExpressionValue value) => value.Kind switch
        {
            ExpressionValueKind.Bool => value.Bool ? "True" : "False",
            ExpressionValueKind.Float => value.Float.ToString("G4"),
            ExpressionValueKind.Int => value.Int.ToString(),
            ExpressionValueKind.Float2 => value.Float2.ToString(),
            ExpressionValueKind.Float3 => value.Float3.ToString(),
            ExpressionValueKind.Float4 => value.Float4.ToString(),
            ExpressionValueKind.String => value.String.ToString(),
            _ => "无"
        };

        private static MethodInfo FindEntityMethod(string name, int parameterCount) =>
            typeof(EntityManager).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .First(method => method.Name == name && method.IsGenericMethodDefinition &&
                                 method.GetParameters().Length == parameterCount &&
                                 method.GetParameters()[0].ParameterType == typeof(EcsEntity));
    }
}
