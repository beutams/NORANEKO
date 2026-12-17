using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Noraneko.BehaviorTrees.Editor
{
    public sealed partial class BehaviorTreeEditorWindow
    {
        [SerializeField] private List<string> comments = new();
        [SerializeField] private string sourceText;
        [SerializeField] private bool sourceExists;
        [SerializeField] private bool loaded;
        [SerializeField] private bool dirty;
        private string loadError;
        private string status;

        private void LoadTable()
        {
            try
            {
                var text = ReadTableText();
                using var reader = new StringReader(text ?? string.Empty);
                var nextTrees = new List<BehaviorTreeDataRow>();
                var nextComments = new List<string>();
                var ids = new HashSet<int>();
                var lineNumber = 0;
                while (reader.ReadLine() is string line)
                {
                    lineNumber++;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("#", StringComparison.Ordinal))
                    {
                        nextComments.Add(line);
                        continue;
                    }

                    if (!BehaviorTreeDataRow.TryParse(line, out var tree, out var error))
                        throw new InvalidDataException($"第 {lineNumber} 行无法读取。{error}");
                    if (!ids.Add(tree.Id)) throw new InvalidDataException($"行为树 ID {tree.Id} 重复。");
                    var nodeIds = new HashSet<int>();
                    foreach (var node in tree.nodes)
                    {
                        if (node == null || node.id <= 0 || !nodeIds.Add(node.id) ||
                            !Enum.IsDefined(typeof(BehaviorNodeKind), node.kind))
                            throw new InvalidDataException($"行为树 {tree.Id} 有无效的节点 ID 或类型。");
                        node.children ??= new List<int>();
                    }
                    nextTrees.Add(tree);
                }
                if (text == null) nextComments.Add("# One GF DataTable row per tree.");

                trees = nextTrees;
                comments = nextComments;
                sourceText = text;
                sourceExists = text != null;
                loaded = true;
                dirty = hasUnsavedChanges = false;
                loadError = status = null;
                ResetTreeView();
            }
            catch (Exception exception)
            {
                if (loaded) EditorUtility.DisplayDialog("无法读取行为树表", exception.Message, "确定");
                else loadError = exception.Message;
            }
        }

        public override void SaveChanges()
        {
            if (!loaded || !dirty) return;
            var path = BehaviorTreeDataRow.AssetName;
            var temp = Path.Combine(Path.GetDirectoryName(path), $".BehaviorTrees.{Guid.NewGuid():N}.tmp");
            try
            {
                var lines = new List<string>(comments);
                foreach (var row in trees)
                {
                    _ = BehaviorTreeCompiler.Compile(row, BehaviorTreeBindings.Actions,
                        BehaviorTreeBindings.Expressions, BehaviorTreeBindings.Schema);
                    lines.Add(JsonUtility.ToJson(row));
                }

                var text = string.Join("\n", lines) + "\n";
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                var current = ReadTableText();
                if (sourceExists != (current != null) || (sourceExists && current != sourceText))
                    throw new IOException("行为树表已被其他工具修改，请重新读取后再保存。");
                if (sourceExists) File.Replace(temp, path, null);
                else File.Move(temp, path);

                sourceText = text;
                sourceExists = true;
                dirty = false;
                status = "行为树表已保存。";
                base.SaveChanges();
                AssetDatabase.ImportAsset(path);
                Repaint();
            }
            catch (Exception exception)
            {
                EditorUtility.DisplayDialog("无法保存行为树表", exception.Message, "确定");
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public override void DiscardChanges()
        {
            LoadTable();
            base.DiscardChanges();
        }

        private static string ReadTableText()
        {
            var path = BehaviorTreeDataRow.AssetName;
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }

        protected override void MarkDirty()
        {
            dirty = hasUnsavedChanges = true;
            status = null;
            Repaint();
        }
    }
}
