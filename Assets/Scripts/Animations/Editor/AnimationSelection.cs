using System;
using System.IO;
using System.Linq;
using Noraneko.ECS.Animations;
using Noraneko.Units.Editor;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Animations.Editor
{
    internal static class AnimationSelection
    {
        private static AnimationSetData[] sets = Array.Empty<AnimationSetData>();
        private static long stamp = -1;

        internal static void Invalidate() => stamp = -1;

        internal static AnimationSetData[] Sets
        {
            get
            {
                var write = File.GetLastWriteTimeUtc(AnimationSetData.AssetName).Ticks;
                if (stamp == write) return sets;
                stamp = write;
                try { sets = AnimationSetTable.Parse(AnimationSetTable.Read(), out _).ToArray(); }
                catch (Exception ex)
                {
                    sets = Array.Empty<AnimationSetData>();
                    Debug.LogError($"读取动画集失败。{ex.Message}");
                }
                return sets;
            }
        }

        public static string[] Names(int id) => Sets.FirstOrDefault(s => s.Id == id)?.animations?
            .Where(entry => entry != null && !string.IsNullOrEmpty(entry.name))
            .Select(entry => entry.name).ToArray() ?? Array.Empty<string>();

        public static string[] ForAssignment(GameObject prefab, string setter)
        {
            if (prefab == null || (setter != "animation.setName" && setter != "animation.play") ||
                !prefab.TryGetComponent<AnimationAuthoring>(out var authoring)) return null;
            return Names(authoring.AnimationSetId);
        }

        public static string DrawName(string label, string text, string[] choices)
        {
            if (choices == null) return EditorGUILayout.TextField(label, text ?? string.Empty);
            if (choices.Length == 0)
            {
                EditorGUILayout.HelpBox("当前动画集没有可用动画，请检查动画集配置。", MessageType.Warning);
                return text;
            }
            var index = Array.IndexOf(choices, text);
            if (index >= 0) return choices[EditorGUILayout.Popup(label, index, choices)];
            var placeholder = string.IsNullOrEmpty(text) ? "请选择动画" : text + "（当前不可用）";
            var selected = EditorGUILayout.Popup(label, 0, new[] { placeholder }.Concat(choices).ToArray());
            return selected > 0 ? choices[selected - 1] : text;
        }

        public static void DrawProperty(SerializedProperty property, GUIContent label)
        {
            switch (property.propertyPath)
            {
                case nameof(AnimationAuthoring.AnimationSetId):
                    var available = Sets;
                    var current = Array.FindIndex(available, s => s.Id == property.intValue);
                    var labels = available.Select(s => $"#{s.Id}  {s.title}").ToArray();
                    if (current < 0) labels = new[] { $"#{property.intValue}（不可用）" }.Concat(labels).ToArray();
                    var next = EditorGUILayout.Popup(label.text, Math.Max(0, current), labels) - (current < 0 ? 1 : 0);
                    if (next >= 0 && next != current) property.intValue = available[next].Id;
                    break;
                case nameof(AnimationAuthoring.DefaultAnimation):
                    var id = property.serializedObject.FindProperty(nameof(AnimationAuthoring.AnimationSetId));
                    var name = DrawName(label.text, property.stringValue, Names(id.intValue));
                    if (name != property.stringValue) property.stringValue = name;
                    break;
                default:
                    EditorGUILayout.PropertyField(property, label, true);
                    break;
            }
        }
    }

    [CustomEditor(typeof(AnimationAuthoring))]
    internal sealed class AnimationAuthoringInspector : UnitConfigInspector { }
}
