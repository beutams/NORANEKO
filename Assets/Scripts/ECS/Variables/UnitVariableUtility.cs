using Unity.Collections;
using Unity.Mathematics;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    public enum VariableOperation : byte
    {
        Set,
        Add,
        [Expressions.IgnoreAssignmentValue] Remove,
        Min,
        Max
    }

    public static class UnitVariableUtility
    {
        public static bool TryCreateKey(string text, out FixedString64Bytes key)
        {
            key = default;
            if (!string.IsNullOrEmpty(text) && key.CopyFrom(text) == CopyError.None) return true;

            key = default;
            return false;
        }

        public static bool TryGet(DynamicBuffer<UnitVariable> variables, in FixedString64Bytes key, out float value)
        {
            var index = variables.IsCreated && !key.IsEmpty ? FindIndex(variables, key) : -1;
            if (index >= 0)
            {
                value = variables[index].Value;
                return true;
            }

            value = default;
            return false;
        }

        public static bool TryGet(BufferLookup<UnitVariable> lookup, Entity unit, in FixedString64Bytes key, out float value)
        {
            if (lookup.TryGetBuffer(unit, out var variables))
                return TryGet(variables, key, out value);

            value = default;
            return false;
        }

        public static bool Set(DynamicBuffer<UnitVariable> variables, in FixedString64Bytes key, float value,
            VariableOperation operation = VariableOperation.Set)
        {
            if (!variables.IsCreated || key.IsEmpty || operation > VariableOperation.Max) return false;

            var index = FindIndex(variables, key);
            if (operation == VariableOperation.Remove)
            {
                if (index >= 0) variables.RemoveAtSwapBack(index);
                return true;
            }
            if (index >= 0)
            {
                var current = variables[index].Value;
                value = operation switch
                {
                    VariableOperation.Add => current + value,
                    VariableOperation.Min => math.min(current, value),
                    VariableOperation.Max => math.max(current, value),
                    _ => value
                };
            }
            var entry = new UnitVariable { Key = key, Value = value };
            if (index >= 0) variables[index] = entry;
            else variables.Add(entry);
            return true;
        }

        public static bool Set(BufferLookup<UnitVariable> writableLookup, Entity unit, in FixedString64Bytes key, float value,
            VariableOperation operation = VariableOperation.Set)
        {
            return writableLookup.TryGetBuffer(unit, out var variables) && Set(variables, key, value, operation);
        }

        private static int FindIndex(DynamicBuffer<UnitVariable> variables, in FixedString64Bytes key)
        {
            for (var i = 0; i < variables.Length; i++)
            {
                if (variables[i].Key.Equals(key)) return i;
            }
            return -1;
        }
    }
}
