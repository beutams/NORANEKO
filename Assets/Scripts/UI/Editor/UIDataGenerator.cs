using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Noraneko.UI.Editor
{
    public static class UIDataGenerator
    {
        private const string MenuPath = "Assets/UIGenerate/GenerateAll";
        private const string OutputRoot = "Assets/Scripts/UI";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private sealed class Binding
        {
            public Transform Transform;
            public string FieldName;
            public string ParentField;
            public int SiblingIndex;
        }

        [MenuItem(MenuPath, true)]
        private static bool CanGenerateSelection() => TryGetPrefabPath(Selection.activeObject, out _);

        [MenuItem(MenuPath)]
        private static void GenerateSelection()
        {
            if (!TryGetPrefabPath(Selection.activeObject, out var path)) return;

            try
            {
                var output = GenerateAll(path);
                Debug.Log($"已生成 {output}。后续生成会更新 UIData，并保留已有的 MVVM 文件。");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        public static string GenerateAll(string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!TryGetPrefabPath(prefab, out var path))
                throw new ArgumentException("请选择 Assets 目录下、根物体带 RectTransform 的 UI Prefab。", nameof(prefabPath));

            var fileName = Path.GetFileNameWithoutExtension(path);
            if (string.Equals(fileName, "Editor", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, "Runtime", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{fileName} 是 UI 脚本的目录名，请为 Prefab 使用其他名称。", nameof(prefabPath));

            var folder = OutputRoot + "/" + fileName;
            if (GenerateFiles(prefab, fileName, AssetDatabase.AssetPathToGUID(path), folder)) AssetDatabase.Refresh();
            return folder;
        }

        private static bool GenerateFiles(GameObject prefab, string fileName, string guid, string folder)
        {
            var name = Identifier(fileName);
            var dataName = name.EndsWith("UI", StringComparison.Ordinal) ? name + "Data" : name + "UIData";
            var namespaceName = "Noraneko.UI.Screens.Prefab_" + guid;
            var bindings = new List<Binding>();
            var usedFields = new HashSet<string>(StringComparer.Ordinal) { "Root", dataName };
            CollectNodes(prefab.transform, "Root", bindings, usedFields);

            var sources = new (string FileName, string Body, bool Overwrite)[]
            {
                (dataName, BuildData(namespaceName, dataName, bindings), true),
                (name + "View", BuildView(namespaceName, name, dataName), false),
                (name + "ViewModel", BuildViewModel(namespaceName, name), false),
                (name + "Model", InNamespace(namespaceName, $"    public sealed class {name}Model\n    {{\n    }}\n"), false),
                (name + "Content", InNamespace(namespaceName, $"    public sealed class {name}Content : UIContent\n    {{\n    }}\n"), false)
            };

            foreach (var source in sources)
            {
                var existingPath = Path.Combine(folder, source.FileName + ".cs");
                if (File.Exists(existingPath) &&
                    !File.ReadAllText(existingPath).Contains("namespace " + namespaceName, StringComparison.Ordinal))
                    throw new InvalidOperationException($"无法确认 {existingPath} 属于此 Prefab。请为同名 Prefab 使用不同的名称。");
            }

            Directory.CreateDirectory(folder);
            var changed = false;
            foreach (var source in sources)
                changed |= WriteSource(folder, source.FileName, source.Body, source.Overwrite);
            return changed;
        }

        private static bool TryGetPrefabPath(UnityEngine.Object asset, out string path)
        {
            path = AssetDatabase.GetAssetPath(asset);
            return asset is GameObject prefab && prefab.transform is RectTransform &&
                path.StartsWith("Assets/", StringComparison.Ordinal) &&
                path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                AssetDatabase.IsMainAsset(prefab);
        }

        private static void CollectNodes(Transform parent, string parentField, List<Binding> bindings,
            HashSet<string> usedFields)
        {
            for (var index = 0; index < parent.childCount; index++)
            {
                var child = parent.GetChild(index);
                var baseName = Identifier(child.name);
                var fieldName = baseName;
                for (var suffix = 2; !usedFields.Add(fieldName); suffix++)
                    fieldName = baseName + "_" + suffix;

                bindings.Add(new Binding
                {
                    Transform = child,
                    FieldName = fieldName,
                    ParentField = parentField,
                    SiblingIndex = index
                });
                CollectNodes(child, fieldName, bindings, usedFields);
            }
        }

        private static string BuildData(string namespaceName, string className, IReadOnlyList<Binding> bindings)
        {
            var source = new StringBuilder();
            source.AppendLine($"    public sealed class {className}");
            source.AppendLine("    {");
            source.AppendLine("        public readonly UINode Root;");
            foreach (var binding in bindings) source.AppendLine($"        public readonly UINode {binding.FieldName};");
            source.AppendLine();
            source.AppendLine($"        public {className}(UnityEngine.Transform root)");
            source.AppendLine("        {");
            source.AppendLine("            Root = new UINode(root);");
            foreach (var binding in bindings)
            {
                var childName = Quote(binding.Transform.name);
                source.AppendLine($"            {binding.FieldName} = {binding.ParentField}.BindChild({binding.SiblingIndex}, {childName});");
            }
            source.AppendLine("        }");
            source.AppendLine("    }");
            return InNamespace(namespaceName, source.ToString(), "// <auto-generated by UIGenerate/GenerateAll />\n");
        }

        private static string BuildView(string namespaceName, string name, string dataName)
        {
            return InNamespace(namespaceName, $@"    public sealed class {name}View : UIView
    {{
        public {dataName} Data {{ get; private set; }}
        public {name}ViewModel ViewModel {{ get; private set; }}

        protected override void OnOpen(UIContent content)
        {{
            if (content != null && !(content is {name}Content))
                throw new System.ArgumentException(""Expected {name}Content."", nameof(content));

            Data = new {dataName}(transform);
            ViewModel = new {name}ViewModel(new {name}Model(), (content as {name}Content) ?? new {name}Content());
        }}

        protected override void OnClose()
        {{
            ViewModel = null;
            Data = null;
        }}
    }}
");
        }

        private static string BuildViewModel(string namespaceName, string name)
        {
            return InNamespace(namespaceName, $@"    public sealed class {name}ViewModel
    {{
        public {name}Model Model {{ get; }}
        public {name}Content Content {{ get; }}

        public {name}ViewModel({name}Model model, {name}Content content)
        {{
            Model = model;
            Content = content;
        }}
    }}
");
        }

        private static string InNamespace(string namespaceName, string body, string header = "")
        {
            return (header + "namespace " + namespaceName + "\n{\n" + body + "}\n").Replace("\r\n", "\n");
        }

        private static string Identifier(string value)
        {
            var result = new StringBuilder();
            foreach (var character in value)
            {
                if (char.IsLetterOrDigit(character) || character == '_') result.Append(character);
                else if (result.Length > 0 && result[result.Length - 1] != '_') result.Append('_');
            }
            if (result.Length == 0) return "Node";
            if (char.IsDigit(result[0])) result.Insert(0, '_');
            result[0] = char.ToUpperInvariant(result[0]);
            return result.ToString();
        }

        private static string Quote(string value)
        {
            var output = new StringBuilder("\"");
            foreach (var character in value)
            {
                if (character == '"' || character == '\\') output.Append('\\').Append(character);
                else if (char.IsControl(character) || character == '\u2028' || character == '\u2029')
                    output.Append("\\u").Append(((int)character).ToString("x4"));
                else output.Append(character);
            }
            return output.Append('"').ToString();
        }

        private static bool WriteSource(string folder, string className, string source, bool overwrite)
        {
            var path = folder + "/" + className + ".cs";
            if (File.Exists(path) && (!overwrite || File.ReadAllText(path) == source)) return false;

            File.WriteAllText(path, source, Utf8);
            return true;
        }
    }
}
