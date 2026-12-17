using System;
using System.Linq;
using Noraneko.Chats.Editor;
using Noraneko.Prefabs.Editor;
using Noraneko.Quests.Editor;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow
    {
        private static readonly string[] AreaShapes = { "圆形", "矩形" };
        private ReorderableList npcChats;

        private void DrawRight()
        {
            using var scroll = new EditorGUILayout.ScrollViewScope(detailScroll);
            detailScroll = scroll.scrollPosition;
            if (referenceError != null || mapError != null)
                EditorGUILayout.HelpBox(referenceError ?? mapError, MessageType.Warning);
            if (loadError != null || Current == null) return;
            if (randomPage) return;
            if (paintMode) { DrawMapInspector(); return; }
            if (!TargetExists(selected)) selected = default;
            if (session.Migrated) EditorGUILayout.HelpBox("已将旧 Group 引用导入关卡，保存后生效。", MessageType.Info);
            if (selected.Type == Kind.Level) { DrawLevel(); return; }
            if (selected.Type == Kind.Quest) { DrawQuest(); return; }
            var many = SelectionKeys().Count;
            if (many > 1)
            {
                EditorGUILayout.LabelField($"已选中 {many} 个物体", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("在地图上可整体移动或旋转。选择一个物体查看配置。", MessageType.Info);
            }
            using var disabled = new EditorGUI.DisabledScope(locked.Contains(selected.Group));
            if (many <= 1) DrawInspector();
            if (selected.Type == Kind.Spawn) return;
            EditorGUILayout.Space(12);
            using var buttons = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("复制")) { DuplicateSelection(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("删除")) { DeleteSelection(); GUIUtility.ExitGUI(); }
        }

        private void BeginFields()
        {
            if (Event.current.type is not (EventType.Layout or EventType.Repaint)) Record("编辑配置");
            EditorGUI.BeginChangeCheck();
        }

        private void DrawLevel()
        {
            var level = Current;
            EditorGUILayout.LabelField("关卡配置", EditorStyles.boldLabel);
            BeginFields();
            level.id = EditorGUILayout.DelayedIntField("关卡 ID", level.id);
            var choices = maps.Keys.ToArray();
            var old = Array.IndexOf(choices, level.sceneId);
            var choice = EditorGUILayout.Popup("子场景", old, choices);
            if (choice >= 0) level.sceneId = choices[choice];
            level.config.sceneTime = EditorGUILayout.FloatField("场景时间", level.config.sceneTime);
            level.config.durationSeconds = Mathf.Max(0, EditorGUILayout.FloatField("时限（秒）", level.config.durationSeconds));
            level.config.environmentPresetId = EditorGUILayout.IntField("环境预设", level.config.environmentPresetId);
            if (EditorGUI.EndChangeCheck())
            {
                MarkDirty();
                if (choice != old) SwitchLevel(selectedIndex);
            }
            EditorGUILayout.Space(12);
            DrawMapPicker();
            EditorGUILayout.HelpBox("拖动物体库条目到地图。选择组或组内物体后，新对象会放入该组。双击目录项可定位。", MessageType.Info);
            if (GUILayout.Button("关联任务")) ShowQuestMenu();
            if (GUILayout.Button("重新打开地图")) OpenMap();
            using var disabled = new EditorGUI.DisabledScope(session.levels.Count < 2);
            if (!GUILayout.Button("删除关卡") || !EditorUtility.DisplayDialog("删除关卡", $"删除关卡 #{level.id} 和其组内数据？", "删除", "取消")) return;
            Record("删除关卡");
            session.levels.RemoveAt(selectedIndex);
            MarkDirty();
            SwitchLevel(Math.Min(selectedIndex, session.levels.Count - 1));
            GUIUtility.ExitGUI();
        }

        private void DrawInspector()
        {
            var group = Group(selected.Group);
            if (selected.Type == Kind.Spawn)
            {
                EditorGUILayout.LabelField("出生点", EditorStyles.boldLabel);
                BeginFields();
                Current.spawnPosition = EditorGUILayout.Vector3Field("地图位置", Current.spawnPosition);
                if (EditorGUI.EndChangeCheck()) UpdateSelectedPose("出生点", Current.spawnPosition);
                if (GUILayout.Button("定位出生点")) LookAt(Current.spawnPosition, Quaternion.identity, 4, true);
                return;
            }

            if (selected.Type == Kind.Group)
            {
                EditorGUILayout.LabelField($"Group  #{group.Id}", EditorStyles.boldLabel);
                BeginFields();
                group.Name = EditorGUILayout.TextField("名称", group.Name);
                group.Position = EditorGUILayout.Vector3Field("地图位置", group.Position);
                if (EditorGUI.EndChangeCheck()) UpdateSelectedPose(group.Name, group.Position);
                EditorGUILayout.LabelField("组内物体", group.Objects.Count.ToString());
                return;
            }

            var node = group.FindObject(selected.Id);
            EditorGUILayout.LabelField($"{Label(node.Kind)}   #{node.id}", EditorStyles.boldLabel);
            var destination = EditorGUILayout.IntPopup("所属 Group", group.Id,
                Current.groups.Select(g => $"#{g.Id}  {g.Name}").ToArray(), Current.groups.Select(g => g.Id).ToArray());
            if (destination != group.Id)
            {
                MoveObject(selected, destination);
                GUIUtility.ExitGUI();
            }
            int oldPrefab = PreviewId(node);
            BeginFields();
            node.name = EditorGUILayout.TextField("名称", node.name ?? "");
            node.position = EditorGUILayout.Vector3Field(node is TriggerNodeConfig ? "标记位置" : "组内位置", node.position);
            if (node is not TriggerNodeConfig) node.rotationDegrees = EditorGUILayout.FloatField("方向（度）", node.rotationDegrees);
            DrawObjectFields(node);
            if (EditorGUI.EndChangeCheck())
            {
                if (PreviewId(node) != oldPrefab) FinishEdit(selected);
                else UpdateSelectedPose(NodeLabel(node), node.position, node.rotationDegrees);
            }
            if (node is NpcNodeConfig npc) DrawNpcChats(npc);
            if (node is AreaNodeConfig area)
            {
                EditorGUILayout.LabelField("绑定触发器", EditorStyles.boldLabel);
                if (!group.Objects.Any(n => n is TriggerNodeConfig)) EditorGUILayout.LabelField("本组暂无触发器", EditorStyles.miniLabel);
                foreach (var trigger in group.Objects.OfType<TriggerNodeConfig>())
                {
                    bool bound = area.triggerNodeIds.Contains(trigger.id);
                    if (EditorGUILayout.ToggleLeft(NodeLabel(trigger), bound) == bound) continue;
                    Record("绑定触发器");
                    if (bound) area.triggerNodeIds.Remove(trigger.id);
                    else area.triggerNodeIds.Add(trigger.id);
                    MarkDirty();
                }
            }
            if (node is TriggerNodeConfig logic)
            {
                EditorGUILayout.HelpBox("标记位置仅供编辑器定位。", MessageType.Info);
                if (GUILayout.Button("编辑触发器逻辑")) TriggerLogicEditorWindow.Open(this, group, logic);
            }
        }

        private void DrawNpcChats(NpcNodeConfig npc)
        {
            var ids = npc.chatIds;
            if (npcChats == null || !ReferenceEquals(npcChats.list, ids))
            {
                npcChats = new ReorderableList(ids, typeof(int), true, true, false, false)
                {
                    elementHeight = EditorGUIUtility.singleLineHeight + 6,
                    footerHeight = 2,
                    drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Chat 列表 · 拖动排序"),
                    onReorderCallback = _ => MarkDirty(),
                    drawElementCallback = (rect, index, _, _) =>
                    {
                        if (index < 0 || index >= ids.Count) return;
                        var id = ids[index];
                        bool found = chats.TryGetValue(id, out var chat);
                        rect.y += 2;
                        rect.height = EditorGUIUtility.singleLineHeight;
                        EditorGUI.LabelField(new Rect(rect.x, rect.y, rect.width - 84, rect.height),
                            found ? $"#{id}  {chat.Name}" : $"#{id}  已失效");
                        using (new EditorGUI.DisabledScope(!found))
                            if (GUI.Button(new Rect(rect.xMax - 82, rect.y, 40, rect.height), "编辑", EditorStyles.miniButton))
                                ChatGraphEditorWindow.OpenChat(id);
                        if (GUI.Button(new Rect(rect.xMax - 40, rect.y, 40, rect.height), "移除", EditorStyles.miniButton))
                        {
                            Record("解除 Chat 关联");
                            ids.RemoveAt(index);
                            npcChats.index = Math.Min(index, ids.Count - 1);
                            MarkDirty();
                            GUIUtility.ExitGUI();
                        }
                    }
                };
            }
            if (Event.current.rawType == EventType.MouseUp) Record("调整 Chat 顺序");
            npcChats.DoLayoutList();
            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("添加 Chat", EditorStyles.popup))
            {
                var menu = new GenericMenu();
                foreach (var chat in chats.Values.OrderBy(c => c.Id))
                {
                    if (ids.Contains(chat.Id)) continue;
                    menu.AddItem(new GUIContent($"#{chat.Id}  {chat.Name}"), false, () =>
                    {
                        if (Group(selected.Group)?.FindObject(selected.Id) != npc || ids.Contains(chat.Id)) return;
                        Record("关联 Chat");
                        ids.Add(chat.Id);
                        MarkDirty();
                    });
                }
                if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("没有可添加的已保存 Chat"));
                menu.ShowAsContext();
            }
            if (GUILayout.Button("Chat 编辑器", GUILayout.Width(88))) ChatGraphEditorWindow.OpenChat(0);
        }

        private int PreviewField(int id)
        {
            var prefab = EntityPrefabCollector.FindPrefab(id);
            var choice = (GameObject)EditorGUILayout.ObjectField("预览预制体", prefab, typeof(GameObject), false);
            if (choice == prefab) return id;
            if (!choice) return 0;
            var next = EntityPrefabCollector.FindId(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(choice)));
            if (next > 0) return next;
            ShowNotification(new GUIContent("请选择已登记的实体预制体"));
            return id;
        }

        private void DrawObjectFields(LevelGroupNodeConfig node)
        {
            switch (node)
            {
                case NpcNodeConfig npc:
                    npc.previewPrefabId = PreviewField(npc.previewPrefabId);
                    npc.npcDefinitionId = EditorGUILayout.IntField("NPC 定义 ID", npc.npcDefinitionId);
                    break;
                case MonsterNodeConfig monster:
                    monster.prefabId = EntityPrefabCollector.DrawUnitPopup("怪物 Prefab", monster.prefabId, false);
                    break;
                case MechanismNodeConfig mechanism:
                    mechanism.previewPrefabId = PreviewField(mechanism.previewPrefabId);
                    mechanism.mechanismDefinitionId = EditorGUILayout.IntField("机关定义 ID", mechanism.mechanismDefinitionId);
                    break;
                case TriggerNodeConfig trigger:
                    trigger.triggerEvent = EditorGUILayout.TextField("触发事件", trigger.triggerEvent ?? string.Empty);
                    trigger.targetFilter = EditorGUILayout.TextField("目标过滤", trigger.targetFilter ?? string.Empty);
                    trigger.repeatMode = (LevelTriggerRepeatMode)EditorGUILayout.EnumPopup("重复模式", trigger.repeatMode);
                    break;
                case AreaNodeConfig area:
                    area.areaType = EditorGUILayout.TextField("区域类型", area.areaType ?? string.Empty);
                    var shape = area.shape;
                    var index = shape.kind == LevelGroupShapeKind.Circle ? 0 : 1;
                    shape.kind = EditorGUILayout.Popup("范围形状", index, AreaShapes) == 0
                        ? LevelGroupShapeKind.Circle : LevelGroupShapeKind.Box;
                    if (shape.kind == LevelGroupShapeKind.Circle)
                        shape.radius = EditorGUILayout.FloatField("半径", shape.radius);
                    else shape.size = EditorGUILayout.Vector2Field("宽高", new Vector2(shape.size.x, shape.size.y));
                    area.shape = shape;
                    break;
                case ObstacleNodeConfig obstacle:
                    obstacle.previewPrefabId = PreviewField(obstacle.previewPrefabId);
                    obstacle.obstacleDefinitionId = EditorGUILayout.IntField("阻挡物配置 ID", obstacle.obstacleDefinitionId);
                    obstacle.initiallyEnabled = EditorGUILayout.Toggle("初始启用", obstacle.initiallyEnabled);
                    break;
            }
        }


        private void DrawQuest()
        {
            int id = selected.Id;
            EditorGUILayout.LabelField($"任务 #{id}   {QuestName(id)}", EditorStyles.boldLabel);
            if (quests.TryGetValue(id, out var quest))
            {
                if (GUILayout.Button("打开任务图")) QuestGraphEditorWindow.OpenQuest(id);
                foreach (var groupId in quest.Nodes.Where(n => n.enemyKillCount > 0 && n.levelGroupId > 0)
                             .Select(n => n.levelGroupId).Distinct())
                {
                    if (Group(groupId) == null) EditorGUILayout.HelpBox($"本关没有目标 Group #{groupId}。", MessageType.Warning);
                    else if (GUILayout.Button($"定位目标 Group #{groupId}"))
                    {
                        Select(new Target(Kind.Group, groupId));
                        LookAt(Group(groupId).Position, Quaternion.identity, 4, true);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (GUILayout.Button("解除关联")) { DeleteSelection(); GUIUtility.ExitGUI(); }
        }
    }
}
