using System.Collections.Generic;
using Noraneko.Animations.Editor;
using Noraneko.ECS.Animations;
using Noraneko.ECS.Collisions;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Units.Editor
{
    internal abstract class UnitConfigInspector : UnityEditor.Editor
    {
        private readonly List<UnitConfigField> fields = new();

        protected virtual void OnEnable()
        {
            fields.Clear();
            UnitConfigQuery.Collect(serializedObject, fields);
        }

        public override void OnInspectorGUI() => DrawFields(serializedObject, fields);

        internal static bool DrawFields(SerializedObject serialized, IReadOnlyList<UnitConfigField> fields)
        {
            serialized.Update();
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                if (!field.IsVisible(serialized)) continue;

                using var property = serialized.FindProperty(field.PropertyPath);
                var label = new GUIContent(field.Label, property.tooltip);
                if (field.Component is AnimationAuthoring) AnimationSelection.DrawProperty(property, label);
                else EditorGUILayout.PropertyField(property, label, true);
            }
            return serialized.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(ColliderAuthoring)), CanEditMultipleObjects]
    internal sealed class ColliderAuthoringInspector : UnitConfigInspector { }
}
