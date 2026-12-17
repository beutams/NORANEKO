using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow
    {
        private static readonly string[] MapTools = { "画笔", "矩形", "多边形", "填充", "路径", "散布", "图章", "存片段", "吸管", "橡皮" };
        private static readonly string[] Channels = { "地形", "高度", "物件", "台阶", "阻挡", "遮挡" };
        private static readonly string[] GroundNames = { "空白", "草地", "泥路", "水面", "木板", "岩壁" };
        private static readonly string[] PropNames = { "清除", "松树", "岩石", "帐篷", "围栏", "篝火", "花丛" };
        private readonly MapBrush brush = new();
        private Vector2 paintScroll;
        private int mapLayer;
        private bool paintGrid = true, isolate, showProps = true, showMarkers = true, showScene = true;
        private bool creatingMap, fillWithGrass = true;
        private int overlay, newWidth = 40, newHeight = 24;
        private float newSize = 1;
        private string newMapName = "新地图", fragmentName = "新片段";
        private MapMeshView meshView;
        private Material atlas;
        private string paintError;
        private MapRecord PaintedMap => Current != null && Current.mapId != 0 ?
            session.paintedMaps.Find(m => m.id == Current.mapId && !m.fragment) : null;
        private MapRecord Fragment => session.paintedMaps.Find(m => m.id == brush.FragmentId && m.fragment);

        private void ResetMapSelection()
        {
            CancelMapStroke();
            mapLayer = 0;
            isolate = false;
            creatingMap = false;
            paintScroll = Vector2.zero;
        }

        private void SetPaintMode(bool value)
        {
            SyncTransforms();
            Select(default);
            paintMode = value;
            ResetMapSelection();
            detailScroll = Vector2.zero;
            OpenMap();
        }

        private void ClosePainting()
        {
            CancelMapStroke();
            meshView?.Dispose();
            meshView = null;
        }

        private GameObject MapPreviewObject(string title, Transform parent)
        {
            var go = CreatePreview(title, parent);
            go.hideFlags |= HideFlags.NotEditable;
            return go;
        }

        private void RebuildPaintedMap()
        {
            ClosePainting();
            paintError = null;
            if (!Ready || randomPage) return;
            if (previewRoot) previewRoot.SetActive(!paintMode || showMarkers);
            if (!atlas) atlas = AssetDatabase.LoadAssetAtPath<Material>(MapMeshView.MaterialPath);
            var map = PaintedMap;
            if (map == null) return;
            mapLayer = Mathf.Clamp(mapLayer, 0, map.layers.Count - 1);
            if (!atlas || !atlas.mainTexture) { paintError = "未找到地图材质或图集。"; return; }
            meshView = new MapMeshView(map, atlas, MapPreviewObject("手绘地图", null), MapPreviewObject);
            meshView.Build(paintMode && isolate ? mapLayer : -1, !paintMode || showProps);
            Repaint();
        }

        private void AttachMap(int id, MapRecord created = null)
        {
            Record(created == null ? "关联手绘地图" : "创建并关联手绘地图");
            if (created != null) session.paintedMaps.Add(created);
            Current.mapId = id;
            ResetMapSelection();
            MarkDirty();
            RebuildPaintedMap();
            if (id > 0 && paintMode) FrameMap();
            GUIUtility.ExitGUI();
        }

        private void DrawMapPicker()
        {
            var options = session.paintedMaps.Where(m => !m.fragment).ToList();
            string[] names = new[] { "无 · 仅子场景" }.Concat(options.Select(m => $"#{m.id}  {m.name}")).ToArray();
            int old = Current.mapId == 0 ? 0 : options.FindIndex(m => m.id == Current.mapId) + 1;
            if (old == 0 && Current.mapId != 0) old = -1;
            int next = EditorGUILayout.Popup("手绘地图", old, names);
            if (next != old && next >= 0) AttachMap(next == 0 ? 0 : options[next - 1].id);
            if (old < 0) EditorGUILayout.HelpBox($"地图 #{Current.mapId} 不存在，请重新选择。", MessageType.Error);
            if (paintError != null) EditorGUILayout.HelpBox(paintError, MessageType.Warning);
            if (!paintMode)
            {
                if (GUILayout.Button("绘制地图")) { SetPaintMode(true); GUIUtility.ExitGUI(); }
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(creatingMap ? "取消新建" : "新建地图")) creatingMap = !creatingMap;
                using var disabled = new EditorGUI.DisabledScope(PaintedMap == null);
                if (GUILayout.Button("复制为独立地图"))
                {
                    var copy = MapRecord.Parse(PaintedMap.ToJson());
                    copy.id = NextId(session.paintedMaps.Select(m => m.id));
                    copy.name += " 副本";
                    AttachMap(copy.id, copy);
                }
            }
            if (!creatingMap) return;
            newMapName = EditorGUILayout.TextField("名称", newMapName);
            newWidth = Mathf.Clamp(EditorGUILayout.IntField("宽度（格）", newWidth), 1, MapRecord.MaxSide);
            newHeight = Mathf.Clamp(EditorGUILayout.IntField("高度（格）", newHeight), 1, MapRecord.MaxSide);
            newSize = Mathf.Clamp(EditorGUILayout.FloatField("格子尺寸", newSize), .01f, 100);
            fillWithGrass = EditorGUILayout.Toggle("铺满草地", fillWithGrass);
            using var empty = new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(newMapName) || !float.IsFinite(newSize));
            if (!GUILayout.Button("以当前视图中心创建并关联")) return;
            var map = MapRecord.Create(NextId(session.paintedMaps.Select(m => m.id)), newMapName.Trim(), newWidth,
                newHeight, newSize, pivot);
            if (fillWithGrass) Array.Fill(map.layers[0].cells, (int)MapGround.Grass);
            AttachMap(map.id, map);
        }

        private void DrawMapPalette()
        {
            using var scroll = new EditorGUILayout.ScrollViewScope(paintScroll);
            paintScroll = scroll.scrollPosition;
            EditorGUILayout.LabelField("绘制工具", EditorStyles.boldLabel);
            var tool = (MapTool)GUILayout.SelectionGrid((int)brush.Tool, MapTools, 2);
            if (tool != brush.Tool)
            {
                CancelMapStroke();
                brush.Tool = tool;
                if (tool == MapTool.Scatter)
                {
                    brush.Channel = MapChannel.Prop;
                    if (brush.Prop == MapProp.None) brush.Prop = MapProp.Pine;
                    brush.Radius = Math.Max(brush.Radius, 2);
                }
                if (tool == MapTool.Path)
                {
                    if (brush.Channel != MapChannel.Ground || brush.Ground == MapGround.Grass) brush.Ground = MapGround.Dirt;
                    brush.Channel = MapChannel.Ground;
                }
                if (tool == MapTool.Stamp && Fragment == null)
                    brush.FragmentId = session.paintedMaps.FirstOrDefault(m => m.fragment)?.id ?? 0;
                Repaint();
            }
            EditorGUILayout.Space(8);
            if (tool == MapTool.Stamp)
            {
                EditorGUILayout.LabelField("地图预制片段", EditorStyles.boldLabel);
                foreach (var f in session.paintedMaps.Where(m => m.fragment))
                    if (GUILayout.Toggle(brush.FragmentId == f.id, $"{f.name}   {f.width} × {f.height}", "Button"))
                        brush.FragmentId = f.id;
                return;
            }
            if (tool is MapTool.Extract or MapTool.Erase or MapTool.Pick) return;
            if (tool != MapTool.Scatter)
            {
                EditorGUILayout.LabelField("绘制内容", EditorStyles.boldLabel);
                var channel = (MapChannel)GUILayout.SelectionGrid((int)brush.Channel, Channels, 3);
                if (channel != brush.Channel)
                {
                    brush.Channel = channel;
                    brush.Remove = false;
                    if (channel == MapChannel.Steps) brush.Radius = 0;
                    CancelMapStroke();
                }
            }
            EditorGUILayout.Space(4);
            if (brush.Channel == MapChannel.Ground)
            {
                for (var i = 1; i < GroundNames.Length; i++)
                {
                    var rect = i switch
                    {
                        2 => new RectInt(15, 1, 1, 1),
                        3 => new RectInt(15, 2, 1, 1),
                        4 => new RectInt(8, 0, 1, 1),
                        5 => new RectInt(10, 0, 1, 1),
                        _ => new RectInt(3, 0, 1, 1)
                    };
                    if (AtlasRow(GroundNames[i], rect, (int)brush.Ground == i)) brush.Ground = (MapGround)i;
                }
            }
            if (brush.Channel == MapChannel.Prop)
            {
                for (int i = tool == MapTool.Scatter ? 1 : 0; i < PropNames.Length; i++)
                    if (AtlasRow(PropNames[i], i == 0 ? default : MapMeshView.PropRect((MapProp)i), (int)brush.Prop == i))
                        brush.Prop = (MapProp)i;
            }
            if (brush.Channel == MapChannel.Steps) AtlasRow("纵向台阶", new RectInt(15, 0, 1, 1), true);
        }

        private bool AtlasRow(string text, RectInt source, bool active)
        {
            using var line = new EditorGUILayout.HorizontalScope();
            var r = GUILayoutUtility.GetRect(41, 34, GUILayout.Width(41), GUILayout.Height(34));
            if (Event.current.type == EventType.Repaint && atlas && atlas.mainTexture && source.width > 0)
            {
                float size = Mathf.Min(40f / source.width, 32f / source.height);
                var dest = new Rect(0, 0, source.width * size, source.height * size) { center = r.center };
                GUI.DrawTextureWithTexCoords(dest, atlas.mainTexture, new Rect(source.x / 16f, 1 - source.yMax / 8f,
                    source.width / 16f, source.height / 8f));
            }
            return GUILayout.Toggle(active, text, "Button", GUILayout.Height(32)) ||
                   Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition);
        }

        private void DrawMapInspector()
        {
            EditorGUILayout.LabelField("预制地图", EditorStyles.boldLabel);
            DrawMapPicker();
            var map = PaintedMap;
            if (map == null)
            {
                EditorGUILayout.HelpBox("可选用「晴野 · 营地与溪谷」预览，或新建空白地图。原子场景不写入。", MessageType.Info);
                return;
            }
            int users = session.levels.Count(l => l.mapId == map.id);
            if (users > 1) EditorGUILayout.HelpBox($"此地图由 {users} 个关卡共用。独立修改前可先复制。", MessageType.Warning);
            EditorGUILayout.LabelField($"#{map.id}    {map.width} × {map.height} 格", EditorStyles.miniLabel);
            var name = EditorGUILayout.DelayedTextField("地图名称", map.name);
            var origin = EditorGUILayout.Vector2Field("左下角世界坐标", map.origin);
            var size = Mathf.Clamp(EditorGUILayout.DelayedFloatField("格子尺寸", map.cellSize), .01f, 100f);
            if ((name != map.name || origin != map.origin || size != map.cellSize) && !string.IsNullOrWhiteSpace(name)
                && float.IsFinite(origin.x) && float.IsFinite(origin.y) && float.IsFinite(size))
            {
                Record("地图设置");
                map.name = name;
                map.origin = origin;
                map.cellSize = size;
                MarkDirty();
                RebuildPaintedMap();
            }
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("图层", EditorStyles.boldLabel);
            mapLayer = Mathf.Clamp(mapLayer, 0, map.layers.Count - 1);
            int next = EditorGUILayout.Popup("编辑层", mapLayer, map.layers.Select((l, i) => $"{i} · {l.name}").ToArray());
            if (next >= 0 && next != mapLayer) { mapLayer = next; RebuildPaintedMap(); }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(map.layers.Count >= MapRecord.MaxLayers))
                if (GUILayout.Button("新增上层"))
                {
                    Record("新增上层");
                    mapLayer = map.layers.Count;
                    map.layers.Add(new MapLayer { name = $"上层 {mapLayer}", cells = new int[map.width * map.height] });
                    brush.Height = mapLayer;
                    MarkDirty();
                    RebuildPaintedMap();
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(mapLayer == 0))
                if (GUILayout.Button("删除本层") && EditorUtility.DisplayDialog("删除图层", $"删除「{map.layers[mapLayer].name}」的全部内容？", "删除", "取消"))
                {
                    Record("删除图层");
                    map.layers.RemoveAt(mapLayer--);
                    MarkDirty();
                    RebuildPaintedMap();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUI.BeginChangeCheck();
            isolate = EditorGUILayout.Toggle("只看编辑层", isolate);
            showProps = EditorGUILayout.Toggle("显示物件", showProps);
            showMarkers = EditorGUILayout.Toggle("显示关卡对象", showMarkers);
            if (EditorGUI.EndChangeCheck()) RebuildPaintedMap();
            var scene = EditorGUILayout.Toggle("显示原场景", showScene);
            if (showScene != scene) { showScene = scene; OpenMap(); }
            EditorGUI.BeginChangeCheck();
            paintGrid = EditorGUILayout.Toggle("网格", paintGrid);
            overlay = EditorGUILayout.Popup("本层检查", overlay, new[] { "无", "阻挡", "遮挡", "高度", "台阶" });
            if (EditorGUI.EndChangeCheck()) Repaint();
            EditorGUILayout.Space(6);
            DrawBrushSettings();
        }

        private void DrawBrushSettings()
        {
            EditorGUILayout.LabelField(MapTools[(int)brush.Tool], EditorStyles.boldLabel);
            if (brush.Tool == MapTool.Stamp)
            {
                brush.Rotation = EditorGUILayout.Popup("旋转布局", brush.Rotation, new[] { "0°", "90°", "180°", "270°" });
                brush.Mirror = EditorGUILayout.Toggle("水平镜像", brush.Mirror);
                EditorGUILayout.HelpBox("单击盖章。片段的非空格覆盖当前层，物件保持直立。", MessageType.Info);
                return;
            }
            if (brush.Tool == MapTool.Extract)
            {
                fragmentName = EditorGUILayout.TextField("片段名称", fragmentName);
                EditorGUILayout.HelpBox("框选当前层，松开后加入图章库。", MessageType.Info);
                return;
            }
            if (brush.Tool == MapTool.Pick)
            {
                EditorGUILayout.HelpBox("单击吸取当前格的物件或地形与高度。", MessageType.Info);
                return;
            }
            if (brush.Tool is MapTool.Paint or MapTool.Path or MapTool.Scatter or MapTool.Erase)
            {
                brush.Radius = EditorGUILayout.IntSlider("半径（格）", brush.Radius, 0, 16);
                brush.Square = EditorGUILayout.Toggle("方形笔刷", brush.Square);
            }
            if (brush.Tool == MapTool.Erase)
            {
                EditorGUILayout.HelpBox("清空当前层格子。仅清除物件请使用「物件 → 清除」。", MessageType.Info);
                return;
            }
            if (brush.Tool == MapTool.Scatter) brush.Density = EditorGUILayout.IntSlider("密度 %", brush.Density, 1, 100);
            if (brush.Tool == MapTool.Polygon) EditorGUILayout.HelpBox("逐点单击，双击或回车闭合，Esc 取消。", MessageType.Info);
            if (brush.Tool == MapTool.Path) EditorGUILayout.HelpBox("从起点拖到终点铺设直线，多段路径可重复连接。", MessageType.Info);
            if (brush.Channel == MapChannel.Height)
                brush.HeightMode = GUILayout.Toolbar(brush.HeightMode, new[] { "设定高度", "抬高", "降低" });
            if (brush.Channel == MapChannel.Height && brush.HeightMode != 0)
                brush.Delta = EditorGUILayout.IntSlider("变化层数", brush.Delta, 1, MapTile.MaxHeight);
            else if (brush.Channel == MapChannel.Height || (mapLayer > 0 && brush.Channel == MapChannel.Ground))
                brush.Height = EditorGUILayout.IntSlider("目标高度", brush.Height, 0, MapTile.MaxHeight);
            if (brush.Channel is MapChannel.Blocked or MapChannel.Occluder or MapChannel.Steps)
            {
                brush.Remove = EditorGUILayout.Toggle("移除手绘标记", brush.Remove);
                if (brush.Channel == MapChannel.Steps)
                    EditorGUILayout.HelpBox("在高地南侧的崖壁上点选。两端要有可通行的落脚点。", MessageType.Info);
                else EditorGUILayout.HelpBox("移除手绘标记会保留地形、物件自身产生的标记。", MessageType.Info);
            }
        }
    }
}
