using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIGameFramework.Architecture;
using Noraneko.Prefabs.Editor;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.Quests.Editor
{
    public sealed partial class QuestGraphEditorWindow : FlowGraphEditorWindow<QuestNodeConfig, int>
    {
        private static readonly string[] QuestModeLabels = { "任务列表", "节点目录" };
        [SerializeField] private List<QuestDataRow> quests = new();
        [SerializeField] private List<string> comments = new();
        [SerializeField] private string sourceText;
        [SerializeField] private bool sourceExists;
        [SerializeField] private bool loaded;
        [SerializeField] private bool dirty;
        [SerializeField] private int selectedQuestId;
        [SerializeField] private string selectedNodeId;
        private string loadError;
        private string status;

        private QuestDataRow CurrentQuest => quests.Find(quest => quest.Id == selectedQuestId);
        protected override GraphMode AvailableModes => GraphMode.General | GraphMode.Directory;
        protected override string[] ModeLabels => QuestModeLabels;

        [MenuItem("Tools/Quest Editor")]
        private static void Open()
        {
            OpenQuest(0);
        }

        internal static void OpenQuest(int questId)
        {
            var window = GetWindow<QuestGraphEditorWindow>("Quest Editor");
            window.minSize = new Vector2(980, 620);
            if (questId <= 0) return;
            if (!window.dirty && window.sourceText != ReadTableText()) window.LoadTable();
            if (window.quests.Exists(quest => quest.Id == questId)) window.SelectQuest(questId);
            else window.ShowNotification(new GUIContent($"当前任务表中找不到任务 #{questId}"));
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            saveChangesMessage = "任务表有未保存的修改。";
            if (!loaded) LoadTable();
            else RequestGraphFit();
            hasUnsavedChanges = dirty;
        }

        private void OnGUI() => DrawEditorLayout(status);

        [Shortcut("Quest Editor/Save", typeof(QuestGraphEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args)
        {
            ((QuestGraphEditorWindow)args.context).SaveChanges();
        }

        protected override void DrawToolbarContents()
        {
            using (new EditorGUI.DisabledScope(!loaded || !dirty))
            {
                if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(55))) SaveChanges();
            }
            if (GUILayout.Button("重新读取", EditorStyles.toolbarButton, GUILayout.Width(72)))
            {
                if (!dirty || EditorUtility.DisplayDialog("重新读取任务表", "放弃未保存的修改？", "重新读取", "取消"))
                {
                    LoadTable();
                    GUIUtility.ExitGUI();
                }
            }

            using (new EditorGUI.DisabledScope(!loaded))
            {
                if (GUILayout.Button("新建任务", EditorStyles.toolbarButton, GUILayout.Width(72)))
                {
                    AddQuest();
                    GUIUtility.ExitGUI();
                }
            }

            if (CurrentQuest is { } quest)
            {
                if (GUILayout.Button("适应视图", EditorStyles.toolbarButton, GUILayout.Width(72))) RequestGraphFit();
                GUILayout.Label(QuestLabel(quest), EditorStyles.miniLabel);
            }

            GUILayout.FlexibleSpace();
            if (loaded) GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
        }

        protected override void DrawTypes()
        {
            if (!loaded) return;
            if (CurrentQuest != null)
            {
                GUILayout.Label("节点类型 · 拖入画布", EditorStyles.miniBoldLabel);
                DrawPaletteItem(QuestNodeConfig.BasicType, "基础节点", 0, false, _ => SelectNode(null));
                GUILayout.Space(10);
            }

            GUILayout.Label("任务", EditorStyles.miniBoldLabel);
            var found = false;
            foreach (var quest in quests)
            {
                var label = QuestLabel(quest);
                if (!Matches(label)) continue;
                found = true;
                if (DrawDirectoryRow(label, 0, quest.Id == selectedQuestId) != DirectoryRowAction.Select) continue;
                SelectQuest(quest.Id);
                GUIUtility.ExitGUI();
            }
            if (!found) GUILayout.Label(quests.Count == 0 ? "暂无任务" : "没有匹配的任务", EditorStyles.miniLabel);
        }

        protected override void DrawDirectory()
        {
            var quest = CurrentQuest;
            if (quest == null)
            {
                GUILayout.Label("请先选择或新建任务", EditorStyles.miniLabel);
                return;
            }

            if (DrawDirectoryRow(QuestLabel(quest), 0, SelectedNode == null && !SelectedEdge.HasValue)
                == DirectoryRowAction.Select)
            {
                ResetGraphView();
                GUIUtility.ExitGUI();
            }

            // A quest can have multiple incoming edges or cycles. List each configured node once.
            var found = false;
            for (var i = 0; i < quest.Nodes.Count; i++)
            {
                var node = quest.Nodes[i];
                var label = $"{i + 1}. {NodeLabel(node)}";
                if (!Matches(label) && !Matches(node.id) && !Matches(node.note)) continue;
                found = true;
                if (DrawDirectoryRow(label, 1, node.id == selectedNodeId, tooltip: node.id)
                    != DirectoryRowAction.Select) continue;
                FocusNode(node);
                GUIUtility.ExitGUI();
            }
            if (!found) GUILayout.Label(quest.Nodes.Count == 0 ? "暂无节点" : "没有匹配的节点", EditorStyles.miniLabel);
        }

        protected override void DrawDetails()
        {
            if (loadError != null)
            {
                EditorGUILayout.HelpBox(loadError, MessageType.Error);
                return;
            }

            var quest = CurrentQuest;
            if (quest == null)
            {
                EditorGUILayout.HelpBox("点击工具栏的「新建任务」创建任务图。", MessageType.Info);
                return;
            }

            var node = SelectedNode;
            if (node != null)
            {
                EditorGUILayout.LabelField("基础节点", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("节点 ID", node.id);
                EditorGUI.BeginChangeCheck();
                node.title = EditorGUILayout.TextField("标题", node.title ?? string.Empty);
                EditorGUILayout.LabelField("备注");
                node.note = EditorGUILayout.TextArea(node.note ?? string.Empty, GUILayout.MinHeight(85));
                node.enemyKillCount = Mathf.Max(0, EditorGUILayout.IntField("击杀数量", node.enemyKillCount));
                if (node.enemyKillCount > 0)
                {
                    node.prefabId = EntityPrefabCollector.DrawUnitPopup("敌人 Prefab", node.prefabId, true);
                    node.levelGroupId = Mathf.Max(0, EditorGUILayout.IntField("Group ID（0 为任意）", node.levelGroupId));
                }
                if (EditorGUI.EndChangeCheck()) MarkDirty();
                return;
            }

            EditorGUILayout.LabelField("任务配置", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("任务 ID", quest.Id.ToString());
            EditorGUI.BeginChangeCheck();
            quest.Title = EditorGUILayout.TextField("标题", quest.Title ?? string.Empty);
            if (EditorGUI.EndChangeCheck()) MarkDirty();
        }

        private void SelectQuest(int id)
        {
            selectedQuestId = id;
            status = null;
            ResetGraphView();
        }

        private void AddQuest()
        {
            var maxId = quests.Count == 0 ? 0 : quests.Max(quest => quest.Id);
            if (maxId == int.MaxValue)
            {
                status = "任务 ID 已达上限。";
                Repaint();
                return;
            }
            var id = maxId + 1;
            quests.Add(new QuestDataRow(id, "新任务"));
            SelectQuest(id);
            MarkDirty();
        }

        private void LoadTable()
        {
            try
            {
                var text = ReadTableText();
                var loadedQuests = new List<QuestDataRow>();
                var loadedComments = new List<string>();
                var questIds = new HashSet<int>();
                using var reader = new StringReader(text ?? string.Empty);
                var lineNumber = 0;
                while (reader.ReadLine() is string line)
                {
                    lineNumber++;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("#", StringComparison.Ordinal))
                    {
                        loadedComments.Add(line);
                        continue;
                    }
                    if (!QuestDataRow.TryParse(line, out var quest, out var error))
                        throw new InvalidDataException($"第 {lineNumber} 行的任务图无法读取。{error}");
                    if (!questIds.Add(quest.Id))
                        throw new InvalidDataException($"第 {lineNumber} 行的任务 ID {quest.Id} 重复。");
                    loadedQuests.Add(quest);
                }

                if (text == null) loadedComments.Add("# 每行是一条 QuestDataRow JSON 记录。");
                quests = loadedQuests;
                comments = loadedComments;
                sourceText = text;
                sourceExists = text != null;
                loaded = true;
                dirty = false;
                hasUnsavedChanges = false;
                loadError = null;
                status = null;
                var current = quests.FirstOrDefault(quest => quest.Id == selectedQuestId) ?? quests.FirstOrDefault();
                SelectQuest(current?.Id ?? 0);
            }
            catch (Exception exception)
            {
                loadError = $"读取任务表失败。{exception.Message}";
                if (!loaded) status = loadError;
                else EditorUtility.DisplayDialog("无法读取任务表", loadError, "确定");
                loadError = loaded ? null : loadError;
            }
        }

        public override void SaveChanges()
        {
            if (!dirty || !loaded) return;
            var assetName = QuestDataRow.AssetName;
            var temporaryPath = Path.Combine(Path.GetDirectoryName(assetName), $".Quests.{Guid.NewGuid():N}.tmp");
            try
            {
                var lines = new List<string>(comments);
                var ids = new HashSet<int>();
                foreach (var quest in quests)
                {
                    if (!ids.Add(quest.Id)) throw new InvalidDataException($"任务 ID {quest.Id} 重复。");
                    var json = JsonUtility.ToJson(quest);
                    if (!QuestDataRow.TryParse(json, out _, out var error))
                        throw new InvalidDataException($"任务 {quest.Id} 不能保存。{error}");
                    lines.Add(json);
                }

                var text = string.Join("\n", lines) + "\n";
                File.WriteAllText(temporaryPath, text, new UTF8Encoding(false));
                var currentText = ReadTableText();
                if (sourceExists != (currentText != null) || (sourceExists && currentText != sourceText))
                    throw new IOException("任务表已被其他工具修改，请重新读取后再保存。");
                if (sourceExists) File.Replace(temporaryPath, assetName, null);
                else File.Move(temporaryPath, assetName);

                sourceText = text;
                sourceExists = true;
                dirty = false;
                status = "任务表已保存。";
                base.SaveChanges();
                AssetDatabase.ImportAsset(assetName);
                Repaint();
            }
            catch (Exception exception)
            {
                EditorUtility.DisplayDialog("无法保存任务表", exception.Message, "确定");
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        public override void DiscardChanges()
        {
            dirty = false;
            LoadTable();
            base.DiscardChanges();
        }

        private static string ReadTableText()
        {
            var path = QuestDataRow.AssetName;
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }

        private static string QuestLabel(QuestDataRow quest) => $"#{quest.Id}  {quest.Title}";

        private static string NodeLabel(QuestNodeConfig node)
        {
            return string.IsNullOrWhiteSpace(node?.title) ? "基础节点" : node.title;
        }

        protected override void MarkDirty()
        {
            dirty = true;
            hasUnsavedChanges = true;
            status = null;
            Repaint();
        }
    }
}
