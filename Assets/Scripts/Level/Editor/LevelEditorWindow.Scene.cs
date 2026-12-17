using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.Prefabs.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow
    {
        private Scene preview;
        private GameObject previewRoot;
        private readonly Dictionary<Target, GameObject> items = new();
        private readonly Dictionary<GameObject, Target> targets = new();
        private Sprite marker;
        private bool labels = true;
        private string MapPath => Current?.sceneId != null && maps.TryGetValue(Current.sceneId, out var path) ? path : null;
        private bool Ready => preview.IsValid() && preview.isLoaded && !restoring && !EditorApplication.isPlayingOrWillChangePlaymode;

        private void PlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) CloseMap();
            if (change == PlayModeStateChange.EnteredEditMode) OpenMap();
        }

        private void OpenMap()
        {
            CloseMap();
            if (!this || EditorApplication.isPlayingOrWillChangePlaymode || panels.Count == 0) return;
            mapError = null;
            try
            {
                // A preview scene has its own camera/picking context and cannot enter the build or the main scene.
                preview = randomPage || string.IsNullOrEmpty(MapPath) ? EditorSceneManager.NewPreviewScene()
                    : EditorSceneManager.OpenPreviewScene(MapPath);
                if (!preview.IsValid()) throw new InvalidOperationException("无法创建地图预览。");
                customScene = preview;
                if (string.IsNullOrEmpty(MapPath)) mapError = "请选择已登记的地图。";
                foreach (var obj in preview.GetRootGameObjects())
                {
                    if (paintMode && !showScene) obj.SetActive(false);
                    foreach (var part in obj.GetComponentsInChildren<Transform>(true))
                        part.gameObject.hideFlags |= HideFlags.NotEditable;
                }
                if (Group(activeGroup) == null) activeGroup = Current?.groups.FirstOrDefault()?.Id ?? 0;
                RebuildPreview();
                FrameMap();
            }
            catch (Exception e)
            {
                CloseMap();
                mapError = $"预览失败。{e.Message}";
            }
        }

        private void FrameMap()
        {
            if (paintMode && !randomPage && PaintedMap is MapRecord map)
            {
                var size = new Vector2(map.width, map.height) * map.cellSize;
                LookAt(map.origin + size * .5f, Quaternion.identity, Mathf.Max(size.y * .7f, size.x * .83f), true);
                return;
            }
            in2DMode = true;
            Vector3 center = Current != null ? (Vector3)Current.spawnPosition : Vector3.zero;
            LookAt(center, Quaternion.identity, 12, true);
        }

        private void CloseMap()
        {
            ClosePainting();
            switching = true;
            try
            {
                if (Selection.activeGameObject && targets.ContainsKey(Selection.activeGameObject))
                    Selection.activeObject = null;
                items.Clear();
                targets.Clear();
                previewRoot = null;
                if (preview.IsValid() && EditorSceneManager.IsPreviewScene(preview))
                {
                    customScene = default;
                    EditorSceneManager.ClosePreviewScene(preview);
                }
                preview = default;
                if (marker)
                {
                    var texture = marker.texture;
                    DestroyImmediate(marker);
                    DestroyImmediate(texture);
                }
            }
            finally { switching = false; }
        }

        private GameObject CreatePreview(string label, Transform parent)
        {
            var obj = EditorUtility.CreateGameObjectWithHideFlags(label, HideFlags.DontSaveInBuild | HideFlags.DontSaveInEditor);
            SceneManager.MoveGameObjectToScene(obj, preview);
            if (parent) obj.transform.SetParent(parent, false);
            return obj;
        }

        private void RebuildPreview()
        {
            if (!Ready) return;
            switching = true;
            try
            {
                if (previewRoot) DestroyImmediate(previewRoot);
                items.Clear();
                targets.Clear();
                if (Current == null || randomPage) return;
                previewRoot = CreatePreview("LevelEditorPreview", null);
                RebuildPaintedMap();
                MakeItem(Spawn, previewRoot.transform, "出生点", Current.spawnPosition, 0, new Color(.28f, 1f, .55f));
                foreach (var group in Current.groups)
                {
                    var root = MakeItem(new Target(Kind.Group, group.Id), previewRoot.transform, group.Name, group.Position,
                        0, new Color(1f, .72f, .19f));
                    foreach (var node in group.Objects)
                    {
                        MakeItem(new Target(Kind.Node, group.Id, node.id), root.transform, NodeLabel(node),
                            node.position, node.rotationDegrees, ColorFor(node.Kind), PreviewId(node));
                    }
                    root.SetActive(!hidden.Contains(group.Id));
                }
                if (!paintMode && items.TryGetValue(selected, out var active) && active.activeInHierarchy && !locked.Contains(selected.Group))
                    Selection.activeGameObject = active;
                if (paintMode)
                    foreach (var go in targets.Keys)
                        if (go) go.hideFlags |= HideFlags.NotEditable;
                foreach (var item in items.Values) item.transform.hasChanged = false;
            }
            finally { switching = false; Repaint(); }
        }

        private static int PreviewId(LevelGroupNodeConfig node) => node switch
        {
            MonsterNodeConfig monster => monster.prefabId,
            NpcNodeConfig npc => npc.previewPrefabId,
            MechanismNodeConfig mechanism => mechanism.previewPrefabId,
            ObstacleNodeConfig obstacle => obstacle.previewPrefabId,
            _ => 0
        };

        private void UpdateSelectedPose(string label, Vector3 localPosition, float degrees = 0)
        {
            MarkDirty();
            if (!items.TryGetValue(selected, out var go) || !go) return;
            go.name = label;
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(0, 0, degrees);
            foreach (var part in go.GetComponentsInChildren<Transform>(true)) part.hasChanged = false;
        }

        private GameObject MakeItem(Target key, Transform parent, string label, Vector3 point, float angle,
            Color color, int prefabId = 0)
        {
            var go = CreatePreview(label, parent);
            go.transform.localPosition = point;
            go.transform.localRotation = Quaternion.Euler(0, 0, angle);
            items.Add(key, go);
            targets.Add(go, key);
            var prefab = EntityPrefabCollector.FindPrefab(prefabId);
            var count = 0;
            // Only copy visuals. Running gameplay scripts on a preview could edit data or register entities.
            if (prefab)
            {
                foreach (var src in prefab.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (!src.enabled || !src.sprite) continue;
                    var visual = CreatePreview(src.name, go.transform);
                    visual.transform.localPosition = prefab.transform.InverseTransformPoint(src.transform.position);
                    visual.transform.localRotation = Quaternion.Inverse(prefab.transform.rotation) * src.transform.rotation;
                    visual.transform.localScale = src.transform.lossyScale;
                    var renderer = visual.AddComponent<SpriteRenderer>();
                    renderer.sprite = src.sprite;
                    renderer.flipX = src.flipX;
                    renderer.flipY = src.flipY;
                    renderer.color = src.color;
                    renderer.sortingOrder = 200 + count++;
                    targets.Add(visual, key);
                }
            }
            if (count == 0)
            {
                var renderer = go.AddComponent<SpriteRenderer>();
                renderer.sprite = Marker();
                renderer.color = color;
                renderer.sortingOrder = key.Type == Kind.Group ? 300 : 301;
            }
            if (locked.Contains(key.Group))
                foreach (var child in go.GetComponentsInChildren<Transform>(true)) child.gameObject.hideFlags |= HideFlags.NotEditable;
            return go;
        }

        private Sprite Marker()
        {
            if (marker) return marker;
            var texture = new Texture2D(32, 32, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
            {
                var distance = Mathf.Abs(x - 15.5f) + Mathf.Abs(y - 15.5f);
                texture.SetPixel(x, y, distance > 16 ? Color.clear : distance > 12 ? new Color(.1f,.1f,.1f) : Color.white);
            }
            texture.Apply();
            marker = Sprite.Create(texture, new Rect(0, 0, 32, 32), new Vector2(.5f,.5f), 48);
            marker.hideFlags = HideFlags.HideAndDontSave;
            return marker;
        }

        private static Color ColorFor(LevelEntryKind kind) => kind switch
        {
            LevelEntryKind.Monster => new Color(1f, .36f, .32f),
            LevelEntryKind.Npc => new Color(.55f, .96f, .34f),
            LevelEntryKind.Area => new Color(.28f, .78f, 1f),
            LevelEntryKind.Trigger => new Color(.91f, .5f, 1f),
            LevelEntryKind.Obstacle => new Color(.83f, .84f, .88f),
            _ => new Color(1f, .54f, .22f)
        };

        private Target? KeyOf(GameObject go) => go && targets.TryGetValue(go, out var key) ? key : null;

        private void SelectedInScene()
        {
            if (switching || !Ready || randomPage || paintMode) return;
            if (KeyOf(Selection.activeGameObject) is not Target key)
            {
                if (Selection.activeGameObject && Selection.activeGameObject.scene != preview) return;
                selected = default;
                Repaint();
                return;
            }
            if (locked.Contains(key.Group))
            {
                Selection.activeObject = null;
                return;
            }
            selected = key;
            if (key.Group > 0)
            {
                activeGroup = key.Group;
                folded.Remove(key.Group);
            }
            // A click on a renderer child selects its logical object, including in marquee selections.
            var objects = Selection.gameObjects;
            if (objects.Any(go => KeyOf(go) is Target t && go != items[t]) ||
                (objects.Length > 1 && objects.Contains(items[Spawn])))
                SelectObjects(objects.Select(KeyOf).Where(k => k.HasValue).Select(k => k.Value));
            detailScroll = Vector2.zero;
            Repaint();
            foreach (var panel in panels) panel.MarkDirtyRepaint();
        }

        private void SelectObjects(IEnumerable<Target> keys)
        {
            var editable = keys.Distinct().Where(k => items.TryGetValue(k, out var go) && go &&
                go.activeInHierarchy && !locked.Contains(k.Group)).ToList();
            // Exclude the permanent spawn from native transform tools during marquee or additive selection.
            if (editable.Count > 1 && editable.Remove(Spawn) && selected.Equals(Spawn))
            {
                selected = editable[0];
                activeGroup = selected.Group;
            }
            var objects = editable.Select(k => (UnityEngine.Object)items[k]).ToArray();
            switching = true;
            try { Selection.objects = objects; }
            finally { switching = false; }
        }

        private void Select(Target key, bool additive = false)
        {
            var keys = additive ? SelectionKeys() : new List<Target>();
            selected = key;
            if (key.Group > 0) activeGroup = key.Group;
            if (!keys.Remove(key)) keys.Add(key);
            else selected = keys.LastOrDefault();
            SelectObjects(keys);
            detailScroll = default;
            Repaint();
        }

        private void SyncTransforms()
        {
            if (!Ready || switching || Current == null || !items.Values.Any(go => go && go.transform.hasChanged)) return;
            Record("移动或旋转");
            var changed = false;
            foreach (var pair in items)
            {
                var key = pair.Key;
                if (!pair.Value || !pair.Value.transform.hasChanged || locked.Contains(key.Group)) continue;
                var tr = pair.Value.transform;
                tr.localScale = Vector3.one;
                if (key.Type == Kind.Spawn)
                {
                    Current.spawnPosition = tr.position;
                    tr.rotation = Quaternion.identity;
                }
                else if (key.Type == Kind.Group)
                {
                    var group = Group(key.Group);
                    if (group == null) continue;
                    group.Position = tr.position;
                    // Group rotations are baked into local poses, so the saved group needs just an origin.
                    if (tr.rotation != Quaternion.identity)
                    {
                        var delta = Quaternion.AngleAxis(tr.eulerAngles.z, Vector3.forward);
                        tr.rotation = Quaternion.identity;
                        foreach (Transform child in tr)
                        {
                            child.localPosition = delta * child.localPosition;
                            child.localRotation = delta * child.localRotation;
                        }
                    }
                }
                else if (Group(key.Group)?.FindObject(key.Id) is LevelGroupNodeConfig node)
                {
                    node.position = tr.localPosition;
                    node.rotationDegrees = Mathf.DeltaAngle(0, tr.localEulerAngles.z);
                    tr.localRotation = Quaternion.Euler(0, 0, node.rotationDegrees);
                }
                tr.hasChanged = false;
                changed = true;
            }
            if (changed) MarkDirty();
        }

        protected override void OnSceneGUI()
        {
            var e = Event.current;
            if (Ready && Current != null && !EditorGUIUtility.editingTextField && !switching)
            {
                bool key = e.type == EventType.KeyDown;
                bool command = e.type is EventType.ValidateCommand or EventType.ExecuteCommand;
                bool action = e.control || e.command;
                bool save = key && action && e.keyCode == KeyCode.S || command && e.commandName == "Save";
                bool delete = key && e.keyCode is KeyCode.Delete or KeyCode.Backspace ||
                    command && e.commandName is "Delete" or "SoftDelete";
                bool duplicate = key && action && e.keyCode == KeyCode.D || command && e.commandName == "Duplicate";
                if (save || delete || duplicate)
                {
                    bool execute = e.type != EventType.ValidateCommand;
                    e.Use();
                    if (!save && (randomPage || paintMode)) return;
                    if (execute)
                    {
                        if (save) SaveChanges();
                        else if (delete) DeleteSelection();
                        else DuplicateSelection();
                    }
                    return;
                }
            }
            base.OnSceneGUI();
        }

        private void BeforeScene(SceneView view)
        {
            if (view != this || !Ready || Current == null) return;
            var e = Event.current;
            if (paintMode || randomPage)
            {
                if (e.type is EventType.DragUpdated or EventType.DragPerform)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                    e.Use();
                }
                return;
            }
            if (e.rawType == EventType.MouseUp) SyncTransforms();
            if (e.type is not (EventType.DragUpdated or EventType.DragPerform)) return;
            var drop = DragAndDrop.GetGenericData(DragKey) as Drop;
            if (drop == null && DragAndDrop.objectReferences.Length == 1 && DragAndDrop.objectReferences[0] is GameObject prefab)
            {
                var id = EntityPrefabCollector.FindId(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)));
                if (EntityPrefabCollector.RegisteredUnits.Contains(id))
                    drop = new Drop { Type = Kind.Node, Kind = LevelEntryKind.Monster, Prefab = id };
            }
            // Never allow Unity's default drop handler to create an untracked object in the preview scene.
            DragAndDrop.visualMode = drop != null && !drop.Existing.HasValue
                ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (e.type == EventType.DragPerform && drop != null && !drop.Existing.HasValue)
            {
                var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                if (new Plane(Vector3.forward, Vector3.zero).Raycast(ray, out var distance))
                {
                    DragAndDrop.AcceptDrag();
                    var point = ray.GetPoint(distance);
                    point.z = 0;
                    Place(drop, point);
                }
            }
            e.Use();
        }

        private void DuringScene(SceneView view)
        {
            if (view != this || !Ready || Current == null) return;
            if (randomPage) return;
            if (paintMode) { HandleMapScene(); return; }
            if (Event.current.type == EventType.Repaint && GUIUtility.hotControl == 0) SyncTransforms();
            foreach (var pair in items)
            {
                if (!pair.Value || !pair.Value.activeInHierarchy) continue;
                var center = pair.Value.transform.position;
                var key = pair.Key;
                var active = selected.Equals(key);
                if (labels || active)
                {
                    var shift = key.Type == Kind.Group ? -.36f : .3f;
                    Handles.Label(center + Vector3.up * (HandleUtility.GetHandleSize(center) * shift), pair.Value.name,
                        EditorStyles.whiteMiniLabel);
                }
                if (key.Type != Kind.Node || Group(key.Group)?.FindObject(key.Id) is not AreaNodeConfig area) continue;
                DrawArea(area, center, active);
                if (active && !locked.Contains(key.Group) && Selection.gameObjects.Length <= 1) ResizeArea(area, center);
                foreach (var id in area.triggerNodeIds)
                {
                    var target = new Target(Kind.Node, key.Group, id);
                    if (!items.TryGetValue(target, out var trigger) || !trigger) continue;
                    using var scope = new Handles.DrawingScope(ColorFor(LevelEntryKind.Trigger));
                    Handles.DrawDottedLine(center, trigger.transform.position, 4);
                }
            }
        }

        private static void DrawArea(AreaNodeConfig area, Vector3 point, bool selected)
        {
            if (Event.current.type != EventType.Repaint) return;
            var areaColor = ColorFor(area.Kind);
            var outline = selected ? Color.white : areaColor;
            var fill = new Color(areaColor.r, areaColor.g, areaColor.b, selected ? .18f : .08f);
            if (area.shape.kind == LevelGroupShapeKind.Circle)
            {
                using (new Handles.DrawingScope(fill))
                    Handles.DrawSolidDisc(point, Vector3.forward, Mathf.Abs(area.shape.radius));
                using (new Handles.DrawingScope(outline))
                    Handles.DrawWireDisc(point, Vector3.forward, Mathf.Abs(area.shape.radius));
                return;
            }

            var rotation = Quaternion.AngleAxis(area.rotationDegrees, Vector3.forward);
            var x = rotation * Vector3.right * (.5f * area.shape.size.x);
            var y = rotation * Vector3.up * (.5f * area.shape.size.y);
            Handles.DrawSolidRectangleWithOutline(new[] { point - x - y, point + x - y, point + x + y, point - x + y },
                fill, outline);
        }

        private void ResizeArea(AreaNodeConfig area, Vector3 center)
        {
            using var scope = new Handles.DrawingScope(ColorFor(area.Kind));
            var rotation = Quaternion.AngleAxis(area.rotationDegrees, Vector3.forward);
            var size = HandleUtility.GetHandleSize(center);
            var shape = area.shape;
            EditorGUI.BeginChangeCheck();
            if (shape.kind == LevelGroupShapeKind.Circle)
                shape.radius = DragExtent(center, rotation * Vector3.right, shape.radius, size);
            else
            {
                shape.size.x = 2 * DragExtent(center, rotation * Vector3.right, .5f * shape.size.x, size);
                shape.size.y = 2 * DragExtent(center, rotation * Vector3.up, .5f * shape.size.y, size);
            }
            if (!EditorGUI.EndChangeCheck()) return;
            Record("调整区域");
            area.shape = shape;
            MarkDirty();
        }

        private static float DragExtent(Vector3 center, Vector3 axis, float extent, float size)
        {
            var end = Handles.Slider(center + axis * extent, axis, size * .065f, Handles.RectangleHandleCap, 0);
            return Mathf.Max(.01f, Vector3.Dot(end - center, axis));
        }

    }
}
