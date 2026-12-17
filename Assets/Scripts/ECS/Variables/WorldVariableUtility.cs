using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    public static class WorldVariableUtility
    {
        public static bool TryCreateKey(string text, out FixedString64Bytes key)
        {
            key = default;
            if (!string.IsNullOrEmpty(text) && key.CopyFrom(text) == CopyError.None) return true;

            key = default;
            return false;
        }

        public static bool TryGet(DynamicBuffer<WorldVariable> variables, in FixedString64Bytes key, out float value)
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

        public static bool TryGet(BufferLookup<WorldVariable> lookup, Entity owner,
            in FixedString64Bytes key, out float value)
        {
            if (lookup.TryGetBuffer(owner, out var variables)) return TryGet(variables, key, out value);

            value = default;
            return false;
        }

        public static bool Set(DynamicBuffer<WorldVariable> variables, in FixedString64Bytes key, float value)
        {
            if (!variables.IsCreated || key.IsEmpty) return false;

            var index = FindIndex(variables, key);
            var entry = new WorldVariable { Key = key, Value = value };
            if (index >= 0) variables[index] = entry;
            else variables.Add(entry);
            return true;
        }

        public static bool Set(BufferLookup<WorldVariable> writableLookup, Entity owner,
            in FixedString64Bytes key, float value) =>
            writableLookup.TryGetBuffer(owner, out var variables) && Set(variables, key, value);

        private static int FindIndex(DynamicBuffer<WorldVariable> variables, in FixedString64Bytes key)
        {
            for (var i = 0; i < variables.Length; i++)
                if (variables[i].Key.Equals(key)) return i;
            return -1;
        }
    }
}
