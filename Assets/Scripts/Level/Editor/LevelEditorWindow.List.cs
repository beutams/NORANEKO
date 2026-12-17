using System;
using System.Collections.Generic;
using System.Linq;
using Noraneko.Prefabs.Editor;
using Noraneko.Quests.Editor;
using UnityEditor;
using UnityEngine;
using static Noraneko.Levels.LevelEntryKind;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow
    {
        private const string DragKey = "Noraneko.LevelEditor.Drop";
        private sealed class Drop
        {
            internal Kind Type;
            internal LevelEntryKind Kind;
            internal int Prefab;
            internal Target? Existing;
        }

        private Vector2 libraryScroll, treeScroll;
        private string search = "";
        private bool unitsExpanded = true;
        private Drop pending;
        private Vector2 press;

        private static string Label(LevelEntryKind kind) => kind switch
        {
            Npc => "NPC", Monster => "怪物", Mechanism => "机关", Trigger => "触发器", Area => "区域",
            Obstacle => "阻挡物", _ => kind.ToString()
        };

        private static string NodeLabel(LevelGroupNodeConfig node) =>
            $"{Label(node.Kind)}  #{node.id}  {node.name}";

        private void DrawLeft()
        {
            if (randomPage && loadError == null)
            {
                EditorGUILayout.LabelField("随机关卡", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("后续在这里配置地形和建筑等随机内容。", MessageType.Info);
                return;
            }
            if (loadError != null || Current == null)
            {
                EditorGUILayout.HelpBox(loadError ?? "请先新建关卡。", MessageType.Info);
                return;
            }
            if (paintMode) { DrawMapPalette(); return; }
            DrawPalette();
            DrawHierarchy();
        }

        private void DrawPalette()
        {
            EditorGUILayout.LabelField("物体库   ·   拖到地图放置", EditorStyles.boldLabel);
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            using var list = new EditorGUILayout.ScrollViewScope(libraryScroll,
                GUILayout.Height(Mathf.Clamp(position.height * .31f, 115, 340)));
            libraryScroll = list.scrollPosition;
            PaletteRow("Group", new Drop { Type = Kind.Group });
            foreach (LevelEntryKind type in Enum.GetValues(typeof(LevelEntryKind)))
                PaletteRow(Label(type), new Drop { Type = Kind.Node, Kind = type });
            unitsExpanded = EditorGUILayout.Foldout(unitsExpanded, "怪物预制体", true);
            if (!unitsExpanded) return;
            foreach (var id in EntityPrefabCollector.RegisteredUnits)
            {
                var prefab = EntityPrefabCollector.FindPrefab(id);
                if (prefab) PaletteRow($"    {prefab.name}   #{id}", new Drop { Type = Kind.Node, Kind = Monster, Prefab = id });
            }
        }

        private void PaletteRow(string label, Drop item)
        {
            if (!string.IsNullOrEmpty(search) && label.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) return;
            var rect = GUILayoutUtility.GetRect(0, 21, GUILayout.ExpandWidth(true));
            if (rect.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(rect, new Color(.3f, .6f, .9f, .19f));
            if (Event.current.type == EventType.Repaint)
                for (var i = -1; i <= 1; i++)
                    EditorGUI.DrawRect(new Rect(rect.x + 3, rect.center.y + i * 3, 9, 1), Color.gray);
            EditorGUI.LabelField(new Rect(rect.x + 18, rect.y, rect.width - 18, rect.height), label);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Pan);
            BeginDrag(rect, item);
        }

        private void BeginDrag(Rect rect, Drop item)
        {
            var e = Event.current;
            var id = GUIUtility.GetControlID(FocusType.Passive, rect);
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                pending = item;
                press = e.mousePosition;
                GUIUtility.hotControl = id;
                e.Use();
            }
            else if (GUIUtility.hotControl == id && e.type == EventType.MouseDrag && pending != null && (e.mousePosition - press).sqrMagnitude > 16)
            {
                GUIUtility.hotControl = 0;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = Array.Empty<UnityEngine.Object>();
                DragAndDrop.SetGenericData(DragKey, pending);
                DragAndDrop.StartDrag("放置关卡物体");
                pending = null;
                e.Use();
            }
            else if (GUIUtility.hotControl == id && e.rawType == EventType.MouseUp)
            {
                GUIUtility.hotControl = 0;
                pending = null;
            }
        }

        private void DrawHierarchy()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("已放置对象", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("+ Group", EditorStyles.toolbarButton))
                {
                    Place(new Drop { Type = Kind.Group }, new Vector3(pivot.x, pivot.y, 0));
                    GUIUtility.ExitGUI();
                }
            }
            using var list = new EditorGUILayout.ScrollViewScope(treeScroll);
            treeScroll = list.scrollPosition;
            TreeRow($"关卡 #{Current.id}  {Current.sceneId}", default);
            TreeRow("出生点", Spawn);
            foreach (var group in Current.groups)
            {
                var id = group.Id;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(folded.Contains(id) ? "▸" : "▾", EditorStyles.label, GUILayout.Width(14)))
                    {
                        if (!folded.Remove(id)) folded.Add(id);
                    }
                    TreeRow($"#{id}  {group.Name}", new Target(Kind.Group, id));
                    FlagButton(hidden, id, "隐", "显示或隐藏组");
                    FlagButton(locked, id, "锁", "允许或禁止编辑组");
                }
                if (folded.Contains(id)) continue;
                foreach (var node in group.Objects)
                    TreeRow("      " + NodeLabel(node), new Target(Kind.Node, id, node.id));
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("关联任务");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("+", EditorStyles.toolbarButton, GUILayout.Width(25))) ShowQuestMenu();
            }
            foreach (var id in Current.questIds)
                TreeRow($"#{id}  {QuestName(id)}", new Target(Kind.Quest, id: id));
        }

        private void FlagButton(HashSet<int> flags, int id, string text, string tip)
        {
            if (GUILayout.Toggle(flags.Contains(id), new GUIContent(text, tip), EditorStyles.miniButton,
                    GUILayout.Width(25)) == flags.Contains(id)) return;
            if (!flags.Remove(id)) flags.Add(id);
            RebuildPreview();
        }

        private void TreeRow(string label, Target key)
        {
            var rect = GUILayoutUtility.GetRect(0, 22, GUILayout.ExpandWidth(true));
            var e = Event.current;
            var hover = rect.Contains(e.mousePosition);
            if (selected.Equals(key) || key.Type != Kind.Level && items.TryGetValue(key, out var obj) && obj && Selection.Contains(obj))
                EditorGUI.DrawRect(rect, new Color(.24f, .52f, .8f, .62f));
            else if (hover) EditorGUI.DrawRect(rect, new Color(.24f, .52f, .8f, .18f));
            EditorGUI.LabelField(rect, new GUIContent(label, label), EditorStyles.label);

            if (key.Type == Kind.Group && hover && (e.type is EventType.DragUpdated or EventType.DragPerform) &&
                DragAndDrop.GetGenericData(DragKey) is Drop drag && drag.Existing is Target source)
            {
                var allow = CanMove(source, key.Group);
                if (!allow && !locked.Contains(key.Group) && key.Group != source.Group)
                    ShowNotification(new GUIContent("不能跨组移动已锁定或存在组内引用的对象"));
                DragAndDrop.visualMode = allow ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Rejected;
                if (e.type == EventType.DragPerform && allow)
                {
                    DragAndDrop.AcceptDrag();
                    MoveObject(source, key.Group);
                    GUIUtility.ExitGUI();
                }
                e.Use();
                return;
            }
            if (hover && e.type == EventType.MouseDown && e.button == 0)
            {
                Select(key, e.control || e.command || e.shift);
                if (e.clickCount == 2 && items.TryGetValue(key, out var go) && go) LookAt(go.transform.position, Quaternion.identity, 4, true);
                if (key.Type != Kind.Node) { e.Use(); pending = null; }
            }
            if (key.Type == Kind.Node) BeginDrag(rect, new Drop { Existing = key });
        }

        private bool CanMove(Target source, int destination)
        {
            var group = Group(source.Group);
            var node = group?.FindObject(source.Id);
            return node != null && source.Group != destination && Group(destination) != null &&
                !locked.Contains(source.Group) && !locked.Contains(destination) && group.CanDetach(node);
        }

        private void MoveObject(Target source, int destination)
        {
            if (!CanMove(source, destination))
            {
                ShowNotification(new GUIContent("请先解除组内引用并解锁 Group"));
                return;
            }
            Record("移动到其他组");
            var group = Group(source.Group);
            var next = Group(destination);
            var node = next.CopyObject(group.FindObject(source.Id), true);
            node.position += group.Position - next.Position;
            group.TryRemoveObject(source.Id);
            FinishEdit(new Target(Kind.Node, next.Id, node.id));
        }

        private void Place(Drop drop, Vector3 point)
        {
            if (Current == null || drop.Existing.HasValue || drop.Type is not (Kind.Group or Kind.Node)) return;
            var group = Group(activeGroup);
            if (drop.Type == Kind.Node && group != null && (locked.Contains(group.Id) || hidden.Contains(group.Id)))
            {
                ShowNotification(new GUIContent("请先显示并解锁目标组"));
                return;
            }
            Record("放置物体");
            if (drop.Type == Kind.Group || group == null)
            {
                var id = NextId(Current.groups.Select(g => g.Id));
                group = new LevelGroupConfig(id, $"Group {id}") { Position = point };
                Current.groups.Add(group);
            }
            if (drop.Type == Kind.Group) { FinishEdit(new Target(Kind.Group, group.Id)); return; }
            var node = group.AddObject(drop.Kind);
            node.position = (Unity.Mathematics.float3)point - group.Position;
            if (node is MonsterNodeConfig enemy) enemy.prefabId = drop.Prefab;
            FinishEdit(new Target(Kind.Node, group.Id, node.id));
        }

        private void FinishEdit(Target key)
        {
            selected = key;
            if (key.Group > 0)
            {
                activeGroup = key.Group;
                folded.Remove(key.Group);
            }
            else if (Group(activeGroup) == null) activeGroup = Current?.groups.FirstOrDefault()?.Id ?? 0;
            MarkDirty();
            RebuildPreview();
        }

        private List<Target> SelectionKeys()
        {
            var keys = Selection.gameObjects.Select(KeyOf).Where(k => k.HasValue).Select(k => k.Value).Distinct().ToList();
            if (keys.Count == 0 && TargetExists(selected) && selected.Type != Kind.Level) keys.Add(selected);
            var parents = keys.Where(k => k.Type == Kind.Group).Select(k => k.Group).ToHashSet();
            keys.RemoveAll(k => locked.Contains(k.Group) || k.Type == Kind.Node && parents.Contains(k.Group));
            return keys;
        }

        private void DuplicateSelection()
        {
            var keys = SelectionKeys();
            keys.RemoveAll(k => k.Type == Kind.Spawn);
            if (keys.Count == 0) return;
            Record("复制物体");
            var result = new List<Target>();
            foreach (var key in keys)
            {
                if (key.Type == Kind.Group)
                {
                    var copy = Group(key.Group).CopyAs(NextId(Current.groups.Select(g => g.Id)));
                    Current.groups.Add(copy);
                    result.Add(new Target(Kind.Group, copy.Id));
                }
                if (key.Type == Kind.Node)
                {
                    var group = Group(key.Group);
                    var copy = group.CopyObject(group.FindObject(key.Id));
                    copy.position.x += .5f;
                    result.Add(new Target(Kind.Node, group.Id, copy.id));
                }
            }
            if (result.Count == 0) return;
            FinishEdit(result[0]);
            SelectObjects(result);
        }

        private void DeleteSelection()
        {
            var keys = SelectionKeys();
            keys.RemoveAll(k => k.Type == Kind.Spawn);
            if (keys.Count == 0) return;
            Record("删除物体");
            foreach (var key in keys)
            {
                switch (key.Type)
                {
                    case Kind.Group:
                        Current.groups.RemoveAll(g => g.Id == key.Group);
                        locked.Remove(key.Group);
                        hidden.Remove(key.Group);
                        folded.Remove(key.Group);
                        break;
                    case Kind.Node:
                        if (!Group(key.Group).TryRemoveObject(key.Id))
                            ShowNotification(new GUIContent("仍被触发逻辑引用的对象已保留"));
                        break;
                    case Kind.Quest: Current.questIds.Remove(key.Id); break;
                }
            }
            FinishEdit(default);
        }

        private string QuestName(int id) => quests.TryGetValue(id, out var quest) ? quest.Title : "任务缺失";

        private void ShowQuestMenu()
        {
            var menu = new GenericMenu();
            foreach (var quest in quests.Values)
            {
                if (Current.questIds.Contains(quest.Id)) continue;
                menu.AddItem(new GUIContent($"#{quest.Id}  {quest.Title}"), false, () =>
                {
                    Record("关联任务");
                    Current.questIds.Add(quest.Id);
                    FinishEdit(new Target(Kind.Quest, id: quest.Id));
                });
            }
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("没有可关联的已保存任务"));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("打开任务编辑器"), false, () => QuestGraphEditorWindow.OpenQuest(0));
            menu.ShowAsContext();
        }
    }
}
