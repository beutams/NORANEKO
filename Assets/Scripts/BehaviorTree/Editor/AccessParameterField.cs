using System;
using System.Globalization;
using Noraneko.Expressions;
using UnityEditor;
using UnityEngine;

namespace Noraneko.BehaviorTrees.Editor
{
    internal static class AccessParameterField
    {
        // Return a replacement array so expression drafts never mutate the saved node before undo.
        public static bool Draw(AccessParameter[] signature, ref string[] values, out bool ignoreValue,
            bool showError = true)
        {
            ignoreValue = false;
            if (signature.Length == 0) return false;
            var changed = false;
            var draft = new string[signature.Length];
            for (var i = 0; i < signature.Length; i++)
            {
                var parameter = signature[i];
                var previous = i < (values?.Length ?? 0) ? values[i] ?? parameter.Default : parameter.Default;
                var label = ObjectNames.NicifyVariableName(parameter.Name);
                EditorGUI.BeginChangeCheck();
                var current = DrawValue(label, parameter.Type, previous);
                draft[i] = EditorGUI.EndChangeCheck() ? current : previous;
                changed |= draft[i] != previous;
                if (draft[i] == parameter.IgnoreValueWhen) ignoreValue = true;
            }
            if (changed) values = draft;
            if (showError && !AccessParameter.TryBind(signature, values, out _, out var error))
                EditorGUILayout.HelpBox(error, MessageType.Error);
            return changed;
        }

        private static string DrawValue(string label, Type type, string text)
        {
            if (type.IsEnum)
            {
                var names = Enum.GetNames(type);
                var index = EditorGUILayout.Popup(label, Array.IndexOf(names, text), names);
                return index < 0 ? text : names[index];
            }
            if (type == typeof(bool))
                return EditorGUILayout.Toggle(label, bool.TryParse(text, out var flag) && flag).ToString();
            if (type == typeof(int))
            {
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
                return EditorGUILayout.IntField(label, number).ToString(CultureInfo.InvariantCulture);
            }
            if (type == typeof(float))
            {
                float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number);
                return EditorGUILayout.FloatField(label, number).ToString("R", CultureInfo.InvariantCulture);
            }
            return EditorGUILayout.TextField(label, text);
        }
    }
}
