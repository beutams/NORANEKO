using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIGameFramework.Architecture;
using Noraneko.BehaviorTrees.Editor;
using Noraneko.Expressions;
using Noraneko.Levels.Editor;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.Chats.Editor
{
    public sealed class ChatGraphEditorWindow : FlowGraphEditorWindow<ChatNodeConfig, int>
    {
        private static readonly string[] Modes = { "Chat 列表", "节点目录" };
        [SerializeField] private List<ChatDataRow> chats = new();
        [SerializeField] private List<string> headers = new();
        [SerializeField] private int selectedChatId;
        [SerializeField] private string selectedNodeId;
        [SerializeField] private string sourceText;
        [SerializeField] private bool loaded, dirty, sourceExists;
        private string status;
        private ChatDataRow Current => chats.Find(row => row.Id == selectedChatId);
        protected override GraphMode AvailableModes => GraphMode.General | GraphMode.Directory;
        protected override string[] ModeLabels => Modes;
        protected override IReadOnlyList<ChatNodeConfig> GraphNodes => Current?.Nodes;
        protected override ChatNodeConfig SelectedNode
        {
            get => Current?.FindNode(selectedNodeId);
            set => selectedNodeId = value?.id;
        }

        [MenuItem("Tools/Chat Editor")]
        private static void Open() => OpenChat(0);

        internal static void OpenChat(int id)
        {
            var window = GetWindow<ChatGraphEditorWindow>("Chat Editor");
            window.minSize = new Vector2(960, 560);
            if (!window.dirty && (window.sourceText ?? "") != (ReadText() ?? "")) window.LoadTable();
            if (id <= 0) return;
            if (window.chats.Exists(c => c.Id == id)) window.SelectChat(id);
            else window.ShowNotification(new GUIContent($"找不到 Chat #{id}"));
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            saveChangesMessage = "Chat 图有未保存的修改。";
            if (!loaded) LoadTable();
            else RequestGraphFit();
            hasUnsavedChanges = dirty;
        }

        private void OnGUI() => DrawEditorLayout(status);

        [Shortcut("Chat Editor/Save", typeof(ChatGraphEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((ChatGraphEditorWindow)args.context).SaveChanges();

        private void SelectChat(int id)
        {
            selectedChatId = id;
            status = null;
            ResetGraphView();
        }

        protected override void DrawToolbarContents()
        {
            using (new EditorGUI.DisabledScope(!loaded || !dirty))
                if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();
            if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) &&
                (!dirty || EditorUtility.DisplayDialog("重新读取", "放弃全部未保存的 Chat 修改？", "重新读取", "取消")))
            {
                LoadTable();
                GUIUtility.ExitGUI();
            }
            using (new EditorGUI.DisabledScope(!loaded))
            {
                if (GUILayout.Button("新建 Chat", EditorStyles.toolbarButton))
                {
                    var max = chats.Count > 0 ? chats.Max(c => c.Id) : 0;
                    if (max == int.MaxValue) { status = "Chat 编号已达上限。"; return; }
                    var chat = new ChatDataRow(max + 1);
                    chats.Add(chat);
                    SelectChat(chat.Id);
                    MarkDirty();
                    GUIUtility.ExitGUI();
                }
            }
            if (Current is { } row)
            {
                if (GUILayout.Button("图配置", EditorStyles.toolbarButton)) SelectNode(null);
                if (GUILayout.Button("适应视图", EditorStyles.toolbarButton)) RequestGraphFit();
                GUILayout.Label($"#{row.Id}  {row.Name}", EditorStyles.miniLabel);
            }
            GUILayout.FlexibleSpace();
            if (loaded) GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
        }

        protected override void DrawTypes()
        {
            if (!loaded) return;
            if (Current != null)
            {
                GUILayout.Label("节点类型 · 拖入画布", EditorStyles.miniBoldLabel);
                DrawPaletteItem(ChatEndNodeConfig.TypeId, "结束", 0, false, _ => SelectNode(null));
                GUILayout.Space(10);
            }
            GUILayout.Label("Chat", EditorStyles.miniBoldLabel);
            foreach (var chat in chats)
            {
                var label = $"#{chat.Id}   {chat.Name}";
                if (!Matches(label) && !Matches(chat.Description)) continue;
                if (DrawDirectoryRow(label, 0, selectedChatId == chat.Id) != DirectoryRowAction.Select) continue;
                SelectChat(chat.Id);
                GUIUtility.ExitGUI();
            }
        }

        protected override void DrawDirectory()
        {
            var chat = Current;
            if (chat == null) return;
            if (DrawDirectoryRow($"#{chat.Id}  {chat.Name}", 0, SelectedNode == null && !SelectedEdge.HasValue) ==
                DirectoryRowAction.Select) ResetGraphView();
            foreach (var node in chat.Nodes)
            {
                var label = Title(node);
                if (!Matches(label) && !Matches(node.id)) continue;
                if (DrawDirectoryRow(label, 1, node.id == selectedNodeId, tooltip: node.id) != DirectoryRowAction.Select) continue;
                FocusNode(node);
                GUIUtility.ExitGUI();
            }
        }

        protected override void DrawDetails()
        {
            if (Current is not { } chat)
            {
                EditorGUILayout.HelpBox(loaded ? "点击「新建 Chat」创建第一张图。" : status,
                    loaded ? MessageType.Info : MessageType.Error);
                return;
            }
            if (SelectedNode is { } node)
            {
                EditorGUILayout.LabelField(KindLabel(node), EditorStyles.boldLabel);
                EditorGUILayout.LabelField("节点 ID", node.id);
                EditorGUI.BeginChangeCheck();
                node.name = EditorGUILayout.TextField("名称", node.name ?? "");
                if (EditorGUI.EndChangeCheck()) MarkDirty();
                return;
            }
            EditorGUILayout.LabelField("Chat 配置", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("ID", chat.Id.ToString());
            EditorGUI.BeginChangeCheck();
            chat.Name = EditorGUILayout.TextField("名称", chat.Name ?? "");
            EditorGUILayout.LabelField("备注");
            chat.Description = EditorGUILayout.TextArea(chat.Description ?? "", GUILayout.MinHeight(68));
            if (EditorGUI.EndChangeCheck()) MarkDirty();
            if (!chat.HasCondition) chat.condition = null;
            if (BehaviorTreeExpressionField.Draw(ref chat.condition, null, ExpressionValueKind.Bool, "显示条件",
                    ChatBindings.Expressions, ChatBindings.Schema)) MarkDirty();
            if (!chat.HasCondition) EditorGUILayout.LabelField("未配置条件，默认显示。", EditorStyles.miniLabel);
            if (chat.Edges.Count == 0) EditorGUILayout.HelpBox("可右键添加结束节点，再从入口拖线连接。未连接的图可保存为草稿。", MessageType.Info);
            EditorGUILayout.Space(18);
            if (GUILayout.Button("删除此 Chat") && EditorUtility.DisplayDialog("删除 Chat",
                $"删除 #{chat.Id}  {chat.Name}？保存后生效。", "删除", "取消"))
            {
                try
                {
                    LevelEditSession.CheckChatUnused(chat.Id);
                    chats.Remove(chat);
                    SelectChat(chats.FirstOrDefault()?.Id ?? 0);
                    MarkDirty();
                }
                catch (Exception e) { status = e.Message; }
                GUIUtility.ExitGUI();
            }
        }

        protected override Vector2 NodePosition(ChatNodeConfig node) => node.position;
        protected override void MoveNode(ChatNodeConfig node, Vector2 delta) => node.position += (Unity.Mathematics.float2)delta;
        private static string KindLabel(ChatNodeConfig node) => node is ChatEntryNodeConfig ? "入口" : "结束";
        private static string Title(ChatNodeConfig node) => string.IsNullOrWhiteSpace(node.name) ? KindLabel(node) : node.name;
        protected override (string Title, string Subtitle) NodeLabels(ChatNodeConfig node) =>
            (Title(node), Title(node) == KindLabel(node) ? "" : KindLabel(node));
        protected override bool HasPort(ChatNodeConfig node, bool output) =>
            (output ? node.Outputs : node.Inputs).Count > 0;

        protected override void HandleGraphCanvasInput(Rect bounds)
        {
            if (Current != null && HandlePaletteDrop(bounds, id => id == ChatEndNodeConfig.TypeId,
                    (_, point) => AddEnd(point))) return;
            base.HandleGraphCanvasInput(bounds);
        }

        protected override void BuildNodeMenu(GenericMenu menu, Vector2 position)
        {
            var chat = Current;
            menu.AddItem(new GUIContent("添加节点/结束"), false, () =>
            {
                if (Current == chat) AddEnd(position);
            });
        }

        private void AddEnd(Vector2 point)
        {
            SelectNode(Current.AddNode(ChatEndNodeConfig.TypeId, point));
            MarkDirty();
        }

        protected override bool TryConnect(ChatNodeConfig source, ChatNodeConfig target, out int edge)
        {
            edge = Current.Edges.Count;
            if (Current.TryConnect(new ChatEdgeConfig
                {
                    fromNodeId = source.id, fromPortId = source.Outputs[0],
                    toNodeId = target.id, toPortId = target.Inputs[0]
                })) return true;
            status = "该输出端口已有连接。请先选择旧连线并删除。";
            return false;
        }

        protected override void DeleteSelection()
        {
            if (SelectedEdge is int index) Current.RemoveEdgeAt(index);
            else if (!Current.RemoveNode(selectedNodeId))
            {
                status = "每张图保留一个入口。";
                return;
            }
            SelectNode(null);
            MarkDirty();
        }

        protected override IEnumerable<GraphConnection<int>> Connections()
        {
            var chat = Current;
            for (int i = 0; i < chat.Edges.Count; i++)
            {
                var edge = chat.Edges[i];
                yield return CreateNodeConnection(i, Card(chat.FindNode(edge.fromNodeId)), Card(chat.FindNode(edge.toNodeId)));
            }
        }

        private static string ReadText() => File.Exists(ChatDataRow.AssetName) ? File.ReadAllText(ChatDataRow.AssetName) : null;

        private void LoadTable()
        {
            try
            {
                var text = ReadText();
                var comments = new List<string>();
                var rows = ChatDataRow.ReadTable(text, comments);
                headers = comments;
                chats = rows.Values.ToList();
                sourceText = text;
                sourceExists = text != null;
                loaded = true;
                dirty = hasUnsavedChanges = false;
                SelectChat(Current?.Id ?? chats.FirstOrDefault()?.Id ?? 0);
            }
            catch (Exception e) { status = $"无法读取 Chat 表。{e.Message}"; }
        }

        protected override void MarkDirty()
        {
            dirty = hasUnsavedChanges = true;
            status = null;
            Repaint();
        }

        public override void SaveChanges()
        {
            if (!loaded || !dirty) return;
            var path = ChatDataRow.AssetName;
            var temp = Path.Combine(Path.GetDirectoryName(path), $".Chats.{Guid.NewGuid():N}.tmp");
            try
            {
                var lines = new List<string>(headers);
                lines.AddRange(chats.Select(row => row.ToJson()));
                var text = string.Join("\n", lines) + "\n";
                var saved = ChatDataRow.ReadTable(text);
                foreach (var id in ChatDataRow.ReadTable(sourceText).Keys)
                    if (!saved.ContainsKey(id)) LevelEditSession.CheckChatUnused(id);
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                var current = ReadText();
                if (sourceExists != (current != null) || sourceExists && current != sourceText)
                    throw new IOException("Chat 表已被其他工具修改，请重新读取后再保存。");
                if (sourceExists) File.Replace(temp, path, null);
                else File.Move(temp, path);
                sourceText = text;
                sourceExists = true;
                dirty = false;
                base.SaveChanges();
                AssetDatabase.ImportAsset(path);
                status = "Chat 图已保存。";
                Repaint();
            }
            catch (Exception e) { EditorUtility.DisplayDialog("无法保存 Chat", e.Message, "确定"); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public override void DiscardChanges()
        {
            LoadTable();
            base.DiscardChanges();
        }
    }
}
