using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AIGameFramework.Architecture;
using Noraneko.Prefabs.Editor;
using Noraneko.Utilities.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.Units.Editor
{
    public sealed class UnitConfigEditorWindow : ListEditorWindow
    {
        private const string UnitFolder = "Assets/Prefab/Unit";

        private sealed class Group : IDisposable
        {
            public readonly SerializedObject Serialized;
            public readonly UnitConfigField[] Fields;
            public bool Expanded = true;

            public Group(IGrouping<MonoBehaviour, UnitConfigField> fields)
            {
                Serialized = new SerializedObject(fields.Key);
                Fields = fields.ToArray();
            }

            public void Dispose() => Serialized.Dispose();
        }

        [SerializeField] private string selectedGuid;
        [SerializeField] private string sourceHash;
        [SerializeField] private GameObject draft;
        [SerializeField] private bool dirty;
        [SerializeField] private string[] savedValues;
        private IReadOnlyList<PrefabComponentMatch<Transform>> units;
        private readonly List<Group> groups = new();
        private readonly HashSet<string> collapsedFolders = new();
        private bool refresh;
        private string error;

        [MenuItem("Tools/Unit Config Editor")]
        private static void Open() =>
            GetWindow<UnitConfigEditorWindow>("单位配置编辑器").minSize = new Vector2(660, 380);

        [Shortcut("NORANEKO/Save Unit Config", typeof(UnitConfigEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((UnitConfigEditorWindow)args.context).SaveChanges();

        private void OnEnable()
        {
            saveChangesMessage = "当前单位的配置尚未保存。";
            hasUnsavedChanges = dirty;
            refresh = true;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            ClearGroups();
        }

        // Keep the isolated prefab scene through a script reload. Close it when the window is destroyed.
        private void OnDestroy() => ReleaseDraft();
        private void OnProjectChange() => refresh = true;

        private void ClearGroups()
        {
            foreach (var group in groups) group.Dispose();
            groups.Clear();
        }

        private void ReleaseDraft()
        {
            ClearGroups();
            if (draft != null) PrefabUtility.UnloadPrefabContents(draft);
            draft = null;
        }

        private void BuildGroups()
        {
            ClearGroups();
            foreach (var fields in UnitConfigQuery.Collect(draft).GroupBy(f => f.Component))
                groups.Add(new Group(fields));
        }

        private string[] Snapshot() =>
            groups.Select(group => EditorJsonUtility.ToJson(group.Serialized.targetObject)).ToArray();

        private void OnUndoRedo()
        {
            if (draft == null || savedValues == null || groups.Count == 0) return;
            dirty = hasUnsavedChanges = !savedValues.SequenceEqual(Snapshot());
            Repaint();
        }

        private void RefreshUnits()
        {
            refresh = false;
            // Every unit prefab has a Transform, even before a UnitIdentityAuthoring is added.
            units = PrefabComponentQuery.Find<Transform>(UnitFolder);
            var selected = units.FirstOrDefault(unit => unit.Guid == selectedGuid);
            if (draft != null && (dirty || selected.Prefab != null && Hash(selected.AssetPath) == sourceHash))
            {
                if (groups.Count == 0) BuildGroups();
                return;
            }
            Load(selected.Prefab != null ? selected : units.FirstOrDefault());
        }

        private static string Hash(string path) => AssetDatabase.GetAssetDependencyHash(path).ToString();

        private void Load(PrefabComponentMatch<Transform> unit)
        {
            ReleaseDraft();
            selectedGuid = unit.Guid;
            error = null;
            dirty = hasUnsavedChanges = false;
            ResetDetailsScroll();
            if (unit.Prefab == null) return;
            try
            {
                sourceHash = Hash(unit.AssetPath);
                draft = PrefabUtility.LoadPrefabContents(unit.AssetPath);
                BuildGroups();
                savedValues = Snapshot();
            }
            catch (Exception ex)
            {
                ReleaseDraft();
                error = $"无法读取单位 {unit.AssetPath}。{ex.Message}";
            }
        }

        public override void SaveChanges()
        {
            if (!dirty || draft == null) return;
            try
            {
                var path = AssetDatabase.GUIDToAssetPath(selectedGuid);
                if (!path.StartsWith(UnitFolder + "/", StringComparison.Ordinal) || !File.Exists(path) ||
                    Hash(path) != sourceHash)
                    throw new InvalidOperationException("单位资源已移动、删除或在外部变更，请重新读取后再编辑。");
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null && stage.assetPath == path && stage.scene.isDirty)
                    throw new InvalidOperationException("此单位在 Prefab 模式中有未保存的修改，请先处理该修改。");
                PrefabUtility.SaveAsPrefabAsset(draft, path, out var saved);
                if (!saved) throw new IOException($"无法保存 {path}。");
                sourceHash = Hash(path);
                savedValues = Snapshot();
                dirty = hasUnsavedChanges = false;
                error = null;
                base.SaveChanges();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                ShowNotification(new GUIContent("单位配置保存失败"));
            }
            Repaint();
        }

        public override void DiscardChanges()
        {
            ReleaseDraft();
            dirty = hasUnsavedChanges = false;
            refresh = true;
            base.DiscardChanges();
        }

        private bool CanSwitch()
        {
            if (!dirty) return true;
            var choice = EditorUtility.DisplayDialogComplex("切换单位", $"保存 {draft.name} 的配置修改？",
                "保存", "取消", "放弃修改");
            if (choice == 0) SaveChanges();
            return choice == 2 || !dirty;
        }

        private void OnGUI()
        {
            if (units == null || refresh && Event.current.type == EventType.Layout) RefreshUnits();
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(!dirty))
                    if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(55))) SaveChanges();
                if (GUILayout.Button("重新读取", EditorStyles.toolbarButton, GUILayout.Width(78)) &&
                    (!dirty || EditorUtility.DisplayDialog("重新读取", "放弃当前单位的未保存修改？", "读取", "取消")))
                {
                    DiscardChanges();
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
            }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            DrawListEditor();
        }

        protected override void DrawListHeader() =>
            EditorGUILayout.LabelField($"单位列表（{units.Count}）", EditorStyles.boldLabel);

        protected override void DrawList()
        {
            foreach (var folder in units.GroupBy(unit => Path.GetDirectoryName(unit.AssetPath)?.Replace('\\', '/')))
            {
                var label = folder.Key == UnitFolder ? "Unit" : folder.Key.Substring(UnitFolder.Length + 1);
                var expanded = !collapsedFolders.Contains(folder.Key);
                if (!EditorGUILayout.Foldout(expanded, label, true))
                {
                    collapsedFolders.Add(folder.Key);
                    continue;
                }
                collapsedFolders.Remove(folder.Key);
                foreach (var unit in folder)
                {
                    var selected = unit.Guid == selectedGuid;
                    if (!DrawListItem(Path.GetFileNameWithoutExtension(unit.AssetPath), selected) || selected) continue;
                    GUI.FocusControl(null);
                    if (CanSwitch()) Load(unit);
                    GUIUtility.ExitGUI();
                }
            }
        }

        protected override void DrawDetails()
        {
            if (draft == null)
            {
                EditorGUILayout.LabelField("请在 Assets/Prefab/Unit 下创建或选择单位。");
                return;
            }
            EditorGUILayout.LabelField(draft.name, EditorStyles.boldLabel);
            var prefabId = EntityPrefabCollector.FindId(selectedGuid);
            EditorGUILayout.LabelField("PrefabId", prefabId > 0 ? prefabId.ToString() : "未登记");
            if (groups.Count == 0)
                EditorGUILayout.HelpBox("此单位根节点没有标记 [UnitConfig] 的配置字段。", MessageType.Info);
            foreach (var group in groups)
            {
                using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                group.Expanded = EditorGUILayout.Foldout(group.Expanded, group.Fields[0].Group, true);
                if (!group.Expanded) continue;
                using var indent = new EditorGUI.IndentLevelScope();
                if (UnitConfigInspector.DrawFields(group.Serialized, group.Fields))
                    dirty = hasUnsavedChanges = true;
            }
        }
    }
}
