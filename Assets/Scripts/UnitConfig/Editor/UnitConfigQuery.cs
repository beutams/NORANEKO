using System;
using System.Collections.Generic;
using System.Reflection;
using Noraneko.Utilities.Editor;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Units.Editor
{
    public readonly struct UnitConfigField
    {
        private readonly UnitConfigAttribute marker;

        public MonoBehaviour Component { get; }
        public string Group { get; }
        public string PropertyPath { get; }
        public string Label { get; }

        internal UnitConfigField(MonoBehaviour component, string group, SerializedProperty property,
            UnitConfigAttribute marker)
        {
            Component = component;
            Group = group;
            PropertyPath = property.propertyPath;
            Label = marker.Label ?? property.displayName;
            this.marker = marker;
        }

        public bool IsVisible(SerializedObject serialized)
        {
            if (string.IsNullOrEmpty(marker.When)) return true;

            // Read the pending edit, including changes made earlier in this GUI pass.
            using var condition = serialized.FindProperty(marker.When);
            if (condition == null || condition.hasMultipleDifferentValues) return false;
            return condition.propertyType switch
            {
                SerializedPropertyType.Boolean => marker.Matches(condition.boolValue ? 1 : 0),
                SerializedPropertyType.Enum or SerializedPropertyType.Integer => marker.Matches(condition.intValue),
                _ => false
            };
        }
    }

    public static class UnitConfigQuery
    {
        public static IReadOnlyList<UnitConfigField> Collect(GameObject prefab)
        {
            var fields = new List<UnitConfigField>();
            foreach (var component in PrefabComponentQuery.GetComponents<MonoBehaviour>(prefab))
            {
                using var serialized = new SerializedObject(component);
                Collect(serialized, fields);
            }
            return fields;
        }

        internal static void Collect(SerializedObject serialized, List<UnitConfigField> fields)
        {
            var component = (MonoBehaviour)serialized.targetObject;
            var type = component.GetType();
            var group = type.GetCustomAttribute<UnitConfigAttribute>()?.Label ??
                        ObjectNames.NicifyVariableName(type.Name);
            using var property = serialized.GetIterator();
            // Collect all roots once. Only drawing depends on the current selection.
            for (var more = property.Next(true); more; more = property.Next(false))
            {
                var marker = GetMarker(type, property.name);
                if (marker != null) fields.Add(new UnitConfigField(component, group, property, marker));
            }
        }

        private static UnitConfigAttribute GetMarker(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.DeclaredOnly |
                                       BindingFlags.Public | BindingFlags.NonPublic;
            for (; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            {
                var field = type.GetField(name, flags);
                if (field != null) return field.GetCustomAttribute<UnitConfigAttribute>();
            }
            return null;
        }
    }
}
