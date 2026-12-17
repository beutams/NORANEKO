using System;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow
    {
        private Vector2Int startCell, previousCell;
        private int strokeControl;
        private static readonly Color CursorLine = new(.98f, .92f, .49f);
        private static readonly Color CursorFill = new(1f, .86f, .21f, .22f);
        private static readonly Color GridLine = new(.1f, .18f, .14f, .23f);
        private readonly Vector3[] mapRect = new Vector3[4];

        private void CancelMapStroke()
        {
            if (strokeControl != 0 && GUIUtility.hotControl == strokeControl) GUIUtility.hotControl = 0;
            strokeControl = 0;
            brush.Clear();
        }

        private static Vector2Int CellAt(MapRecord map, Vector2 mouse)
        {
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            if (!new Plane(Vector3.forward, Vector3.zero).Raycast(ray, out var distance)) return new Vector2Int(-1, -1);
            return Vector2Int.FloorToInt(((Vector2)ray.GetPoint(distance) - map.origin) / map.cellSize);
        }

        private void HandleMapScene()
        {
            var e = Event.current;
            var control = GUIUtility.GetControlID("Noraneko.MapPaint".GetHashCode(), FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(control);
            var map = PaintedMap;
            if (map == null || meshView == null) return;
            if (strokeControl != 0 && GUIUtility.hotControl != strokeControl) CancelMapStroke();
            var at = CellAt(map, e.mousePosition);
            var inside = map.Contains(at.x, at.y);
            var clamped = at;
            clamped.Clamp(Vector2Int.zero, new Vector2Int(map.width - 1, map.height - 1));
            if (e.type == EventType.Repaint) { DrawMapOverlay(map, at, inside); return; }
            if (e.type == EventType.MouseMove) { Repaint(); return; }
            if (e.type == EventType.KeyDown && !EditorGUIUtility.editingTextField)
            {
                if (e.keyCode == KeyCode.Escape) { CancelMapStroke(); e.Use(); Repaint(); }
                else if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter && brush.Corners.Count >= 3)
                {
                    brush.Polygon(map);
                    CommitStroke(map, clamped);
                    e.Use();
                }
                return;
            }
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && GUIUtility.hotControl == 0 &&
                HandleUtility.nearestControl == control && inside)
            {
                e.Use();
                if (brush.Tool == MapTool.Polygon)
                {
                    if (brush.Corners.Count == 0 || brush.Corners[^1] != at) brush.Corners.Add(at);
                    if (e.clickCount >= 2 && brush.Corners.Count >= 3)
                    {
                        brush.Polygon(map);
                        CommitStroke(map, at);
                    }
                    Repaint();
                    return;
                }
                if (brush.Tool == MapTool.Pick)
                {
                    int raw = map.At(mapLayer, at.x, at.y);
                    if (raw == 0) { ShowNotification(new GUIContent("当前格为空")); return; }
                    brush.Ground = MapTile.Ground(raw);
                    brush.Prop = MapTile.Prop(raw);
                    brush.Height = MapTile.Height(raw);
                    brush.Channel = brush.Prop != MapProp.None ? MapChannel.Prop : MapChannel.Ground;
                    brush.Tool = MapTool.Paint;
                    Repaint();
                    foreach (var panel in panels) panel.MarkDirtyRepaint();
                    return;
                }
                startCell = previousCell = at;
                strokeControl = GUIUtility.hotControl = control;
                if (IsFreehand) brush.Line(map, at, at);
                Repaint();
                return;
            }
            if (strokeControl == 0 || GUIUtility.hotControl != strokeControl) return;
            if (e.type == EventType.MouseDrag && e.button == 0)
            {
                if (IsFreehand) brush.Line(map, previousCell, clamped);
                previousCell = clamped;
                Repaint();
                e.Use();
            }
            else if (e.rawType == EventType.MouseUp && e.button == 0)
            {
                if (IsFreehand) brush.Line(map, previousCell, clamped);
                if (brush.Tool == MapTool.Rectangle) brush.Rectangle(startCell, clamped);
                if (brush.Tool == MapTool.Fill) brush.Fill(map, mapLayer, startCell);
                if (brush.Tool == MapTool.Path) brush.Line(map, startCell, clamped);
                CommitStroke(map, clamped);
                e.Use();
            }
        }

        private bool IsFreehand => brush.Tool is MapTool.Paint or MapTool.Erase or MapTool.Scatter;

        private void CommitStroke(MapRecord map, Vector2Int end)
        {
            try
            {
                RectInt area;
                if (brush.Tool == MapTool.Extract)
                {
                    if (string.IsNullOrWhiteSpace(fragmentName)) { ShowNotification(new GUIContent("请填写片段名称")); return; }
                    var id = 1;
                    foreach (var m in session.paintedMaps) id = Math.Max(id, checked(m.id + 1));
                    var piece = MapBrush.Extract(map, mapLayer, MapBrush.Bounds(startCell, end), id, fragmentName.Trim());
                    Record("保存地图预制片段");
                    session.paintedMaps.Add(piece);
                    brush.FragmentId = id;
                    brush.Tool = MapTool.Stamp;
                    MarkDirty();
                    return;
                }
                if (brush.Tool == MapTool.Stamp)
                {
                    var piece = Fragment;
                    if (piece == null) { ShowNotification(new GUIContent("请先选择片段")); return; }
                    area = brush.StampArea(piece, end);
                    if (area.xMin < 0 || area.yMin < 0 || area.xMax > map.width || area.yMax > map.height)
                    {
                        ShowNotification(new GUIContent("片段超出地图边界"));
                        return;
                    }
                    Record("放置地图预制片段");
                    brush.Stamp(map, mapLayer, piece, area);
                }
                else
                {
                    Record("绘制地图 · " + MapTools[(int)brush.Tool]);
                    if (!brush.Apply(map, mapLayer, out area))
                    {
                        if (brush.Channel == MapChannel.Steps)
                            ShowNotification(new GUIContent("请选择具有上下落脚点的崖壁"));
                        return;
                    }
                }
                MarkDirty();
                meshView.Refresh(mapLayer, area, showProps);
            }
            finally { CancelMapStroke(); Repaint(); }
        }

        private void DrawMapOverlay(MapRecord map, Vector2Int at, bool inside)
        {
            using var scope = new Handles.DrawingScope(Matrix4x4.TRS(map.origin, Quaternion.identity,
                new Vector3(map.cellSize, map.cellSize, 1)));
            var a = CellAt(map, Vector2.zero);
            var b = CellAt(map, new Vector2(position.width, position.height));
            var min = Vector2Int.Max(Vector2Int.Min(a, b) - Vector2Int.one, Vector2Int.zero);
            var max = Vector2Int.Min(Vector2Int.Max(a, b) + Vector2Int.one, new Vector2Int(map.width, map.height));
            if (min.x >= max.x || min.y >= max.y) return;
            if (paintGrid && max.x - min.x < 160)
            {
                Handles.color = GridLine;
                for (int i = min.x; i <= max.x; i++)
                    Handles.DrawLine(new Vector3(i, min.y), new Vector3(i, max.y));
                for (int j = min.y; j <= max.y; j++)
                    Handles.DrawLine(new Vector3(min.x, j), new Vector3(max.x, j));
                Handles.color = Color.white;
            }
            if (overlay > 0)
            {
                for (int j = min.y; j < max.y; j++)
                for (int i = min.x; i < max.x; i++)
                {
                    var cell = map.Resolve(mapLayer, i, j);
                    if (cell.Ground == MapGround.Empty) continue;
                    var color = overlay switch
                    {
                        1 when !cell.Walkable => new Color(1f, .14f, .16f, .5f),
                        2 when (cell.Flags & MapFlags.Occluder) != 0 => new Color(.6f, .25f, 1f, .48f),
                        3 when cell.Height > 0 => new Color(.1f, .45f, 1f, .18f + .07f * cell.Height),
                        4 when (cell.Flags & MapFlags.Steps) != 0 => new Color(1f, .8f, .13f, .65f),
                        _ => Color.clear
                    };
                    if (color.a > 0) MapBox(new RectInt(i, j, 1, 1), color, Color.clear);
                }
            }
            MapBox(new RectInt(0, 0, map.width, map.height), Color.clear, Color.white);
            var end = strokeControl == 0 ? at : previousCell;
            if (strokeControl != 0 && brush.Tool is MapTool.Rectangle or MapTool.Extract)
            {
                MapBox(MapBrush.Bounds(startCell, end), CursorFill, CursorLine);
                var bounds = MapBrush.Bounds(startCell, end);
                Handles.Label(new Vector3(end.x, end.y + 1), $"{bounds.width} × {bounds.height} 格", EditorStyles.whiteMiniLabel);
                return;
            }
            if (strokeControl != 0 && IsFreehand)
                foreach (var p in brush.Points) MapBox(new RectInt(p, Vector2Int.one), CursorFill, Color.clear);
            Handles.color = CursorLine;
            Vector3 Center(Vector2Int p) => new Vector3(p.x + .5f, p.y + .5f);
            if (strokeControl != 0 && brush.Tool == MapTool.Path)
                Handles.DrawLine(Center(startCell), Center(end), 3f);
            if (brush.Corners.Count > 0)
            {
                for (int i = 1; i < brush.Corners.Count; i++)
                    Handles.DrawLine(Center(brush.Corners[i - 1]), Center(brush.Corners[i]), 2f);
                Handles.DrawLine(Center(brush.Corners[^1]), Center(at), 2f);
                Handles.DrawDottedLine(Center(at), Center(brush.Corners[0]), 4f);
            }
            if (!inside) return;
            var rect = new RectInt(at, Vector2Int.one);
            if (brush.Tool == MapTool.Stamp && Fragment is MapRecord fragment) rect = brush.StampArea(fragment, at);
            else if (IsFreehand || brush.Tool == MapTool.Path)
            {
                var r = brush.Radius;
                rect = new RectInt(at.x - r, at.y - r, 2 * r + 1, 2 * r + 1);
                if (!brush.Square && r > 0) Handles.DrawWireDisc(Center(at), Vector3.forward, r + .5f);
            }
            MapBox(rect, CursorFill, CursorLine);
            var sample = map.Resolve(mapLayer, at.x, at.y);
            Handles.Label(Center(at) + Vector3.up * .6f,
                $"({at.x}, {at.y})  {GroundNames[(int)sample.Ground]}  高度 {sample.Height}", EditorStyles.whiteMiniLabel);
        }

        private void MapBox(RectInt area, Color fill, Color outline)
        {
            mapRect[0] = new Vector3(area.xMin, area.yMin);
            mapRect[1] = new Vector3(area.xMin, area.yMax);
            mapRect[2] = new Vector3(area.xMax, area.yMax);
            mapRect[3] = new Vector3(area.xMax, area.yMin);
            Handles.DrawSolidRectangleWithOutline(mapRect, fill, outline);
        }
    }
}
