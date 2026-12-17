using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIGameFramework.Architecture;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Noraneko.Animations.Editor
{
    public sealed class AnimationSetEditorWindow : ListEditorWindow
    {
        [SerializeField] private List<AnimationSetData> sets = new();
        [SerializeField] private int selectedId;
        [SerializeField] private int nextId = 1;
        [SerializeField] private string source;
        [SerializeField] private bool dirty;
        private string error;
        private AnimationSetData Selected => sets.Find(set => set.Id == selectedId);

        [MenuItem("Tools/Animation Set Editor")]
        private static void Open() =>
            GetWindow<AnimationSetEditorWindow>("动画集编辑器").minSize = new Vector2(710, 380);

        private void OnEnable()
        {
            saveChangesMessage = "动画集有未保存的修改。";
            if (!dirty) Reload();
            hasUnsavedChanges = dirty;
        }

        private void Reload()
        {
            try
            {
                var text = AnimationSetTable.Read();
                var loaded = AnimationSetTable.Parse(text, out var next);
                sets = loaded;
                nextId = next;
                source = text;
                if (Selected == null) selectedId = sets.FirstOrDefault()?.Id ?? 0;
                dirty = hasUnsavedChanges = false;
                error = null;
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private void Changed()
        {
            dirty = hasUnsavedChanges = true;
            error = null;
        }

        [Shortcut("NORANEKO/Save Animation Sets", typeof(AnimationSetEditorWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void SaveShortcut(ShortcutArguments args) => ((AnimationSetEditorWindow)args.context).SaveChanges();

        public override void SaveChanges()
        {
            try
            {
                if (AnimationSetTable.Read() != source)
                    throw new IOException("动画集表已在外部修改，请重新读取后再编辑。");
                var tracks = AnimationFrameLibraryBuilder.Collect(sets);
                var text = AnimationSetTable.Serialize(sets, nextId);
                File.WriteAllText(AnimationSetData.AssetName, text, new UTF8Encoding(false));
                source = text;
                AssetDatabase.ImportAsset(AnimationSetData.AssetName);
                AnimationFrameLibraryBuilder.Write(tracks);
                AnimationSelection.Invalidate();
                dirty = hasUnsavedChanges = false;
                error = null;
                base.SaveChanges();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                ShowNotification(new GUIContent("保存失败，请检查配置"));
                Repaint();
            }
        }

        public override void DiscardChanges()
        {
            Reload();
            base.DiscardChanges();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(!dirty))
                    if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();
                if (GUILayout.Button("重新读取", EditorStyles.toolbarButton) &&
                    (!dirty || EditorUtility.DisplayDialog("重新读取", "放弃未保存的修改？", "读取", "取消"))) Reload();
                GUILayout.FlexibleSpace();
                GUILayout.Label(dirty ? "未保存" : "已保存", EditorStyles.miniLabel);
            }
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (source != null) DrawListEditor();
        }

        protected override void DrawListHeader()
        {
            if (!GUILayout.Button("新增动画集")) return;
            var set = new AnimationSetData(nextId++, "新动画集");
            sets.Add(set);
            selectedId = set.Id;
            Changed();
            ResetDetailsScroll();
            GUIUtility.ExitGUI();
        }

        protected override void DrawList()
        {
            foreach (var set in sets)
            {
                if (!DrawListItem($"#{set.Id}  {set.title}", selectedId == set.Id)) continue;
                selectedId = set.Id;
                GUI.FocusControl(null);
                ResetDetailsScroll();
                GUIUtility.ExitGUI();
            }
        }

        protected override void DrawDetails()
        {
            var set = Selected;
            if (set == null) { EditorGUILayout.LabelField("请创建或选择动画集"); return; }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"动画集 #{set.Id}", EditorStyles.boldLabel);
                if (GUILayout.Button("删除动画集", GUILayout.Width(100)) &&
                    EditorUtility.DisplayDialog("删除动画集", $"删除 {set.title} 后，引用该 ID 的对象将无法播放。", "删除", "取消"))
                {
                    sets.Remove(set);
                    selectedId = sets.FirstOrDefault()?.Id ?? 0;
                    Changed();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUI.BeginChangeCheck();
            set.title = EditorGUILayout.TextField("名称", set.title);
            set.animations ??= new List<AnimationEntry>();
            for (var i = 0; i < set.animations.Count; i++)
            {
                var entry = set.animations[i] ??= new AnimationEntry();
                using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    entry.name = EditorGUILayout.TextField("动画名", entry.name);
                    if (GUILayout.Button("移除", GUILayout.Width(58)))
                    {
                        set.animations.RemoveAt(i);
                        Changed();
                        GUIUtility.ExitGUI();
                    }
                }
                entry.mode = (AnimationDirectionMode)EditorGUILayout.Popup("方向", (int)entry.mode,
                    new[] { "无方向", "两方向（左右）", "四方向（上下左右）" });
                if (entry.mode == AnimationDirectionMode.None) DrawClip("Clip", ref entry.clip);
                else
                {
                    DrawClip("Left", ref entry.left);
                    DrawClip("Right", ref entry.right);
                    if (entry.mode != AnimationDirectionMode.FourDirections) continue;
                    DrawClip("Down / Front", ref entry.front);
                    DrawClip("Up / Back", ref entry.back);
                }
            }
            if (EditorGUI.EndChangeCheck()) Changed();
            if (!GUILayout.Button("新增动画")) return;
            set.animations.Add(new AnimationEntry { name = "Animation" + (set.animations.Count + 1) });
            Changed();
        }

        private void DrawClip(string label, ref string path)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            var next = (AnimationClip)EditorGUILayout.ObjectField(label, current, typeof(AnimationClip), false);
            if (next != current) path = next == null ? string.Empty : AssetDatabase.GetAssetPath(next);
            if (!GUILayout.Button("新建", GUILayout.Width(58))) return;
            var destination = EditorUtility.SaveFilePanelInProject("新建动画片段", "Animation", "anim", "选择保存位置");
            if (string.IsNullOrEmpty(destination) || File.Exists(destination)) return;
            var clip = new AnimationClip { frameRate = 12 };
            AssetDatabase.CreateAsset(clip, destination);
            path = destination;
            Changed();
            EditorGUIUtility.PingObject(clip);
        }
    }
}
