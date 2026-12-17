using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Noraneko.StateScripts.Editor
{
    public sealed partial class StateScriptEditorWindow
    {
        private int pressedUnitGraphIndex = -1;
        private string pressedUnitGraphGuid;
        private Vector2 pressedUnitGraphPosition;
        private bool draggingUnitGraph;
        private int unitGraphDropIndex = -1;

        internal void SelectUnitByGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;
            unitGuid = guid;
            RefreshUnits();
            SelectFirstUnitGraph();
            Focus();
        }

        private List<StateScriptDataRow> UnitGraphs(string guid) => graphs
            .Where(graph => graph.graphKind == StateScriptGraphKind.Unit && graph.unitGuid == guid)
            .OrderBy(graph => graph.unitOrder).ThenBy(graph => graph.Id).ToList();

        private void SelectFirstUnitGraph()
        {
            graphId = UnitGraphs(unitGuid).FirstOrDefault()?.Id ?? 0;
            selectedMainGraphId = graphId;
            nodeId = groupId = 0;
            selectedEdge = -1;
            EndSegmentDrag();
        }

        private int NextUnitGraphOrder(string guid)
        {
            var assigned = UnitGraphs(guid);
            return assigned.Count == 0 ? 0 : assigned.Max(graph => graph.unitOrder) + 1;
        }

        private void ResetUnitGraphDrag()
        {
            pressedUnitGraphIndex = -1;
            pressedUnitGraphGuid = null;
            draggingUnitGraph = false;
            unitGraphDropIndex = -1;
        }

        private void DrawUnitGraphs()
        {
            if (selectedUnit.Component == null) return;
            var assigned = UnitGraphs(unitGuid);
            var header = GUILayoutUtility.GetRect(0f, 26f, GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(header.x, header.y + 3f, header.width - 28f, 20f),
                "该单位的图 · 拖拽排序", EditorStyles.boldLabel);
            if (GUI.Button(new Rect(header.xMax - 25f, header.y + 2f, 24f, 22f), "+"))
            {
                CreateGraph();
                GUIUtility.ExitGUI();
            }
            if (assigned.Count == 0)
                GUILayout.Label("点 + 新建图", EditorStyles.miniLabel);

            var rows = new List<Rect>(assigned.Count);
            var input = Event.current;
            for (var i = 0; i < assigned.Count; i++)
            {
                var graph = assigned[i];
                var row = GUILayoutUtility.GetRect(0f, 27f, GUILayout.ExpandWidth(true));
                rows.Add(row);
                if (graph.Id == graphId) EditorGUI.DrawRect(row, new Color(.22f, .34f, .45f));
                GUI.Label(new Rect(row.x + 8f, row.y + 3f, row.width - 12f, 22f),
                    new GUIContent($"≡  {i + 1}. #{graph.Id} {graph.title}", "拖拽调整图的运行顺序"),
                    EditorStyles.label);
                ShowGraphListContextMenu(row, graph);
                if (input.type != EventType.MouseDown || input.button != 0 ||
                    !row.Contains(input.mousePosition)) continue;
                pressedUnitGraphIndex = i;
                pressedUnitGraphGuid = unitGuid;
                pressedUnitGraphPosition = input.mousePosition;
                draggingUnitGraph = false;
                unitGraphDropIndex = i;
                graphId = graph.Id;
                selectedMainGraphId = graphId;
                nodeId = groupId = 0;
                selectedEdge = -1;
                EndSegmentDrag();
                input.Use();
                Repaint();
            }
            HandleUnitGraphDrag(assigned, rows);
        }

        private void HandleUnitGraphDrag(List<StateScriptDataRow> assigned, List<Rect> rows)
        {
            if (pressedUnitGraphIndex < 0 || pressedUnitGraphGuid != unitGuid) return;
            var input = Event.current;
            if (input.type == EventType.MouseDrag)
            {
                if ((input.mousePosition - pressedUnitGraphPosition).sqrMagnitude > 16f)
                    draggingUnitGraph = true;
                if (!draggingUnitGraph) return;
                unitGraphDropIndex = FindDropIndex(rows, input.mousePosition.y);
                input.Use();
                Repaint();
            }
            else if (input.type == EventType.Repaint && draggingUnitGraph && rows.Count > 0)
            {
                var insert = Mathf.Clamp(unitGraphDropIndex, 0, rows.Count);
                var y = insert == rows.Count ? rows[^1].yMax : rows[insert].yMin;
                EditorGUI.DrawRect(new Rect(rows[0].x + 5f, y - 1f, rows[0].width - 10f, 2f),
                    new Color(.30f, .90f, .95f));
            }
            else if (input.type == EventType.MouseUp && input.button == 0)
            {
                var source = pressedUnitGraphIndex;
                var insert = FindDropIndex(rows, input.mousePosition.y);
                var target = insert > source ? insert - 1 : insert;
                var wasDragging = draggingUnitGraph;
                ResetUnitGraphDrag();
                if (!wasDragging || target == source || target < 0 || target >= assigned.Count) return;
                Undo.RecordObject(this, "Reorder Unit StateScripts");
                var graph = assigned[source];
                assigned.RemoveAt(source);
                assigned.Insert(target, graph);
                for (var i = 0; i < assigned.Count; i++) assigned[i].unitOrder = i;
                MarkDirty();
                input.Use();
                GUIUtility.ExitGUI();
            }
            else if (input.type == EventType.MouseLeaveWindow ||
                     input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
                ResetUnitGraphDrag();
        }

        private static int FindDropIndex(IReadOnlyList<Rect> rows, float y)
        {
            for (var i = 0; i < rows.Count; i++)
                if (y < rows[i].center.y) return i;
            return rows.Count;
        }

        private void DrawUnassignedGraphs()
        {
            var unassigned = graphs.Where(graph => graph.graphKind == StateScriptGraphKind.Unit &&
                                                  (string.IsNullOrEmpty(graph.unitGuid) ||
                                                  units.All(unit => unit.Guid != graph.unitGuid))).ToArray();
            if (unassigned.Length == 0) return;
            GUILayout.Space(10f);
            GUILayout.Label("未归属的旧图", EditorStyles.boldLabel);
            foreach (var graph in unassigned)
            {
                var action = DrawDirectoryRow($"#{graph.Id} {graph.title}", 0, graph.Id == graphId);
                ShowGraphListContextMenu(GUILayoutUtility.GetLastRect(), graph);
                if (action != DirectoryRowAction.Select) continue;
                graphId = graph.Id;
                selectedMainGraphId = graphId;
                nodeId = groupId = 0;
                selectedEdge = -1;
                EndSegmentDrag();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawGraphOwnership(StateScriptDataRow graph)
        {
            if (graph.graphKind == StateScriptGraphKind.Subgraph)
            {
                EditorGUILayout.LabelField("类型", "独立子图");
                EditorGUILayout.LabelField("子图 ID", graph.Id.ToString());
                if (GUILayout.Button("复制子图 ID"))
                    EditorGUIUtility.systemCopyBuffer = graph.Id.ToString();
                return;
            }
            var owner = units.FirstOrDefault(unit => unit.Guid == graph.unitGuid);
            EditorGUILayout.LabelField("所属单位", owner.Prefab == null ? "未归属或单位缺失" : owner.Prefab.name);
            if (selectedUnit.Component == null || graph.unitGuid == unitGuid) return;
            if (!GUILayout.Button($"归入 {selectedUnit.Prefab.name}")) return;
            Undo.RecordObject(this, "Move StateScript to Unit");
            graph.unitGuid = unitGuid;
            graph.unitOrder = NextUnitGraphOrder(unitGuid);
            MarkDirty();
            GUIUtility.ExitGUI();
        }

        private void DrawSubgraphs()
        {
            GUILayout.Space(10f);
            var header = GUILayoutUtility.GetRect(0f, 26f, GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(header.x, header.y + 3f, header.width - 28f, 20f),
                "独立子图", EditorStyles.boldLabel);
            if (GUI.Button(new Rect(header.xMax - 25f, header.y + 2f, 24f, 22f), "+"))
            {
                CreateSubgraph();
                GUIUtility.ExitGUI();
            }
            foreach (var graph in graphs.Where(item => item.graphKind == StateScriptGraphKind.Subgraph)
                         .OrderBy(item => item.Id))
            {
                if (!Matches(graph.title) && !Matches(graph.Id.ToString())) continue;
                var action = DrawDirectoryRow($"#{graph.Id} {graph.title}", 0, graph.Id == graphId);
                ShowGraphListContextMenu(GUILayoutUtility.GetLastRect(), graph);
                if (action != DirectoryRowAction.Select) continue;
                graphId = graph.Id;
                selectedSubgraphId = graphId;
                nodeId = groupId = 0;
                selectedEdge = -1;
                EndSegmentDrag();
                GUIUtility.ExitGUI();
            }
        }

        private void NormalizeUnitGraphOrders()
        {
            foreach (var guid in graphs.Where(graph => !string.IsNullOrEmpty(graph.unitGuid))
                         .Select(graph => graph.unitGuid).Distinct())
            {
                var assigned = UnitGraphs(guid);
                for (var i = 0; i < assigned.Count; i++) assigned[i].unitOrder = i;
            }
        }
    }
}
