using System;
using System.Diagnostics;

namespace Noraneko.Units
{
    // Class labels are optional. Only explicitly marked serialized fields are editable.
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Field, Inherited = false)]
    public sealed class UnitConfigAttribute : Attribute
    {
        private readonly int[] allowedValues;

        public string Label { get; }
        public string When { get; }

        public UnitConfigAttribute(string label) => Label = label;

        public UnitConfigAttribute(string label, string when, params object[] values) : this(label)
        {
            When = when;
            allowedValues = Array.ConvertAll(values, Convert.ToInt32);
        }

        public bool Matches(int value) => allowedValues == null || Array.IndexOf(allowedValues, value) >= 0;
    }
}
