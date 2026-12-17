using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Noraneko.Chats;
using Noraneko.ECS.Prefabs;
using Noraneko.Quests;
using Noraneko.Resource;
using Noraneko.Resource.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Noraneko.Levels.Editor
{
    public sealed partial class LevelEditorWindow : SceneView
    {
        private enum Kind { Level, Spawn, Group, Node, Quest }
        private static readonly Target Spawn = new(Kind.Spawn);

        private readonly struct Target : IEquatable<Target>
        {
            internal readonly Kind Type;
            internal readonly int Group;
            internal readonly int Id;
            internal Target(Kind type, int group = 0, int id = 0) { Type = type; Group = group; Id = id; }
            public bool Equals(Target other) => Type == other.Type && Group == other.Group && Id == other.Id;
            public override bool Equals(object value) => value is Target other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Type, Group, Id);
        }

        [SerializeField] private LevelEditSession session;
        // The on-disk baseline must survive undo of an edit made before the last save.
        [SerializeField] private string originalContent;
        [SerializeField] private string originalMaps;
        [SerializeField] private bool randomPage, paintMode;
        [SerializeField] private int seenRevision;
        [SerializeField] private int selectedIndex, activeGroup;
        [SerializeField] private bool dirty;
        private LevelRecord Current => session && selectedIndex >= 0 && selectedIndex < session.levels.Count
            ? session.levels[selectedIndex] : null;
        private LevelGroupConfig Group(int id) => Current?.groups.Find(group => group.Id == id);
        private readonly Dictionary<string, string> maps = new();
        private readonly Dictionary<int, QuestDataRow> quests = new();
        private Dictionary<int, ChatDataRow> chats = new();
        private readonly HashSet<int> hidden = new(), locked = new(), folded = new();
        private readonly List<IMGUIContainer> panels = new();
        private Target selected;
        private string loadError, referenceError, mapError;
        private Vector2 detailScroll;
        private bool switching, restoring;

        [MenuItem("Tools/Level Editor")]
        private static void Open()
        {
            var window = GetWindow<LevelEditorWindow>();
            window.titleContent = new GUIContent("Level Editor");
            window.Show();
            window.Focus();
        }

        protected override bool SupportsStageHandling() => false;

        public override void OnEnable()
        {
            base.OnEnable();
            titleContent = new GUIContent("Level Editor");
            minSize = new Vector2(960, 480);
            saveChangesMessage = "关卡有未保存的修改。";
            in2DMode = true;
            wantsMouseMove = true;
            RefreshReferences();
            if (!session)
            {
                session = CreateInstance<LevelEditSession>();
                session.hideFlags = HideFlags.HideAndDontSave;
                ReadLevels();
            }
            else if (!dirty) ReadLevels();
            else if (string.IsNullOrEmpty(originalMaps) && (session.paintedMaps == null || session.paintedMaps.Count == 0))
            {
                // A domain reload can upgrade an already open level draft.
                try { originalMaps = session.ReadMaps(); }
                catch (Exception ex) { loadError = ex.Message; }
            }
            hasUnsavedChanges = dirty;
            AddPanel("LevelToolbar", DrawToolbar, 6, 6, 32, 26);
            AddPanel("LevelLibrary", DrawLeft, 40, null, 62, null, 232);
            AddPanel("LevelProperties", DrawRight, null, 6, 62, null, 285);
            Selection.selectionChanged += SelectedInScene;
            Undo.undoRedoPerformed += UndoPerformed;
            EditorApplication.projectChanged += RefreshReferences;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorApplication.delayCall += OpenMap;
            beforeSceneGui += BeforeScene;
            duringSceneGui += DuringScene;
        }

        public override void OnDisable()
        {
            Selection.selectionChanged -= SelectedInScene;
            Undo.undoRedoPerformed -= UndoPerformed;
            EditorApplication.projectChanged -= RefreshReferences;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            EditorApplication.delayCall -= OpenMap;
            EditorApplication.delayCall -= RestoreDraft;
            restoring = false;
            beforeSceneGui -= BeforeScene;
            duringSceneGui -= DuringScene;
            foreach (var panel in panels) panel.RemoveFromHierarchy();
            panels.Clear();
            CloseMap();
            base.OnDisable();
        }

        public new void OnDestroy()
        {
            if (session) { Undo.ClearUndo(session); DestroyImmediate(session); }
            base.OnDestroy();
        }

        private void AddPanel(string panelName, Action draw, int? left, int? right, int top, int? height, int width = 0)
        {
            var panel = new IMGUIContainer(() =>
            {
                var label = EditorGUIUtility.labelWidth;
                try
                {
                    EditorGUIUtility.labelWidth = 86;
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
                    using var box = new EditorGUILayout.VerticalScope(GUILayout.ExpandHeight(true));
                    draw();
                }
                finally { EditorGUIUtility.labelWidth = label; }
            }) { name = panelName };
            var style = panel.style;
            style.position = Position.Absolute;
            style.top = top;
            if (height.HasValue) style.height = height.Value;
            else style.bottom = 22;
            if (left.HasValue) style.left = left.Value;
            if (right.HasValue) style.right = right.Value;
            if (width > 0) style.width = width;
            style.backgroundColor = EditorGUIUtility.isProSkin ? new Color(.17f, .17f, .17f, .98f)
                : new Color(.8f, .8f, .8f, .98f);
            style.paddingLeft = style.paddingRight = 4;
            style.paddingTop = style.paddingBottom = 3;
            rootVisualElement.Add(panel);
            panels.Add(panel);
        }

        private void ReadLevels()
        {
            try
            {
                originalContent = session.Read(out originalMaps);
                seenRevision = session.revision;
                loadError = null;
                selectedIndex = Mathf.Clamp(selectedIndex, 0, Math.Max(0, session.levels.Count - 1));
                dirty = hasUnsavedChanges = session.Migrated;
            }
            catch (Exception e) { loadError = e.Message; }
        }

        private void RefreshReferences()
        {
            maps.Clear();
            quests.Clear();
            chats.Clear();
            referenceError = null;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<SubSceneCatalog>(SubSceneCatalog.AssetName);
                if (!catalog) throw new InvalidDataException("找不到子场景目录。");
                using var serialized = new SerializedObject(catalog);
                var entries = serialized.FindProperty("scenes");
                for (var i = 0; i < entries.arraySize; i++)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    var id = entry.FindPropertyRelative("id").stringValue;
                    if (id == EntityPrefabRuntimeSetup.SceneId || !catalog.TryGetScene(id, out _)) continue;
                    maps.Add(id, AssetDatabase.GUIDToAssetPath(SubSceneBuildRegistration.ReadSceneGuid(entry)));
                }
                if (File.Exists(ChatDataRow.AssetName))
                    chats = ChatDataRow.ReadTable(File.ReadAllText(ChatDataRow.AssetName));
                if (File.Exists(QuestDataRow.AssetName))
                {
                    foreach (var line in File.ReadLines(QuestDataRow.AssetName))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        if (!QuestDataRow.TryParse(line, out var quest, out var error))
                            throw new InvalidDataException($"任务表读取失败。{error}");
                        if (!quests.TryAdd(quest.Id, quest)) throw new InvalidDataException($"重复的任务 ID {quest.Id}。");
                    }
                }
            }
            catch (Exception e) { referenceError = e.Message; }
            Repaint();
            foreach (var panel in panels) panel.MarkDirtyRepaint();
        }


        private void SwitchLevel(int index)
        {
            ResetMapSelection();
            selectedIndex = index;
            selected = default;
            activeGroup = Current?.groups.FirstOrDefault()?.Id ?? 0;
            hidden.Clear();
            locked.Clear();
            folded.Clear();
            detailScroll = default;
            OpenMap();
        }

        private void DrawToolbar()
        {
            if (!session) return;
            using var row = new EditorGUILayout.HorizontalScope(EditorStyles.toolbar);
            if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) &&
                (!dirty || EditorUtility.DisplayDialog("重新读取", "放弃未保存的关卡修改？", "重新读取", "取消")))
            {
                RefreshReferences();
                ReadLevels();
                SwitchLevel(selectedIndex);
                GUIUtility.ExitGUI();
            }
            if (loadError != null) return;
            var page = GUILayout.Toolbar(randomPage ? 1 : 0, new[] { "预制关卡", "随机关卡" },
                EditorStyles.toolbarButton, GUILayout.Width(148));
            if ((page == 1) != randomPage)
            {
                SyncTransforms();
                randomPage = page == 1;
                SwitchLevel(selectedIndex);
                GUIUtility.ExitGUI();
            }
            if (randomPage)
            {
                GUILayout.Label("随机内容配置暂未开放", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using var inactive = new EditorGUI.DisabledScope(!dirty);
                if (GUILayout.Button("保存预制关卡", EditorStyles.toolbarButton)) SaveChanges();
                return;
            }
            var index = EditorGUILayout.Popup(selectedIndex, session.levels.Select(l => $"#{l.id}   {l.sceneId}").ToArray(),
                EditorStyles.toolbarPopup, GUILayout.Width(126));
            if (index >= 0 && index != selectedIndex)
            {
                SyncTransforms();
                SwitchLevel(index);
            }
            if (GUILayout.Button("新建关卡", EditorStyles.toolbarButton))
            {
                Record("新建关卡");
                var catalog = AssetDatabase.LoadAssetAtPath<SubSceneCatalog>(SubSceneCatalog.AssetName);
                session.levels.Add(new LevelRecord
                {
                    id = NextId(session.levels.Select(l => l.id)),
                    sceneId = catalog ? catalog.InitialSceneId : maps.Keys.FirstOrDefault(),
                    spawnPosition = default
                });
                MarkDirty();
                SwitchLevel(session.levels.Count - 1);
                GUIUtility.ExitGUI();
            }
            using (new EditorGUI.DisabledScope(!dirty))
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();
            var mode = GUILayout.Toolbar(paintMode ? 1 : 0, new[] { "摆放对象", "绘制地图" },
                EditorStyles.toolbarButton, GUILayout.Width(140));
            if ((mode == 1) != paintMode)
            {
                SetPaintMode(mode == 1);
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("关卡配置", EditorStyles.toolbarButton))
            {
                if (paintMode) SetPaintMode(false);
                Select(default);
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button("定位地图", EditorStyles.toolbarButton)) FrameMap();
            GUILayout.FlexibleSpace();
            if (!paintMode)
            {
                var group = Group(activeGroup);
                if (position.width > 1100)
                    GUILayout.Label(group == null ? "放置时自动建组" : $"放置到   {group.Name}  #{group.Id}", EditorStyles.miniLabel);
                labels = GUILayout.Toggle(labels, "名称", EditorStyles.toolbarButton);
            }
            GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
        }

        private static int NextId(IEnumerable<int> ids) => checked(ids.DefaultIfEmpty(0).Max() + 1);

        internal void Record(string action)
        {
            if (session) Undo.RecordObject(session, "Level · " + action);
        }

        internal void MarkDirty()
        {
            seenRevision = ++session.revision;
            dirty = hasUnsavedChanges = true;
            Repaint();
            foreach (var panel in panels) panel.MarkDirtyRepaint();
        }

        private void UndoPerformed()
        {
            if (!session || restoring || session.revision == seenRevision || EditorApplication.isPlayingOrWillChangePlaymode) return;
            restoring = true;
            EditorApplication.delayCall += RestoreDraft;
        }

        private void RestoreDraft()
        {
            CancelMapStroke();
            restoring = false;
            if (!this || !session || !panels.Any()) return;
            selectedIndex = Mathf.Clamp(selectedIndex, 0, Math.Max(0, session.levels.Count - 1));
            if (Group(activeGroup) == null) activeGroup = Current?.groups.FirstOrDefault()?.Id ?? 0;
            if (!TargetExists(selected)) selected = default;
            if (!preview.IsValid() || preview.path != MapPath) OpenMap();
            else RebuildPreview();
            seenRevision = session.revision;
            dirty = hasUnsavedChanges = true;
            Repaint();
        }

        private bool TargetExists(Target target) => target.Type switch
        {
            Kind.Level => true,
            Kind.Quest => Current?.questIds.Contains(target.Id) == true,
            Kind.Spawn => Current != null,
            Kind.Group => Group(target.Group) != null,
            _ => Group(target.Group)?.FindObject(target.Id) != null
        };

        public override void SaveChanges()
        {
            if (!session || loadError != null) return;
            try
            {
                SyncTransforms();
                RefreshReferences();
                if (referenceError != null) throw new InvalidDataException(referenceError);
                originalContent = session.Write(originalContent, ref originalMaps, maps, quests.Keys, chats.Keys);
                dirty = false;
                base.SaveChanges();
                ShowNotification(new GUIContent("关卡已保存"));
            }
            catch (Exception e) { EditorUtility.DisplayDialog("无法保存关卡", e.Message, "确定"); }
        }

        public override void DiscardChanges()
        {
            ReadLevels();
            SwitchLevel(selectedIndex);
            base.DiscardChanges();
        }

        internal LevelGroupConfig ResolveGroup(int groupId) => Group(groupId);
        internal LevelRecord EditingLevel => Current;
    }
}
