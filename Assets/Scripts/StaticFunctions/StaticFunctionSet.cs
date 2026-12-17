using System;
using System.Collections.Generic;

namespace Noraneko.StaticFunctions
{
    [AttributeUsage(AttributeTargets.Delegate)]
    public sealed class StaticFunctionSetAttribute : Attribute
    {
        public string Id { get; }
        public string BindingName { get; }
        public StaticFunctionSetAttribute(string id, string bindingName)
        {
            Id = id;
            BindingName = bindingName;
        }
    }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class StaticFunctionAttribute : Attribute
    {
        public string SetId { get; }
        public string Id { get; }
        public string MethodName { get; }
        public StaticFunctionAttribute(string setId, string id, string methodName)
        {
            SetId = setId;
            Id = id;
            MethodName = methodName;
        }
    }

    public sealed class StaticFunctionSet<T> where T : Delegate
    {
        private readonly Dictionary<string, int> indices = new(StringComparer.Ordinal);
        private readonly T[] functions;
        public string Id { get; }
        public int Count => functions.Length;

        public StaticFunctionSet(string id, params (string Id, T Function)[] entries)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("函数集 ID 不能为空。", nameof(id));
            Id = id;
            Array.Sort(entries, (a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
            functions = new T[entries.Length];
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (string.IsNullOrWhiteSpace(entry.Id) || entry.Function == null ||
                    !entry.Function.Method.IsStatic || entry.Function.GetInvocationList().Length != 1 ||
                    !indices.TryAdd(entry.Id, i))
                    throw new InvalidOperationException($"函数集 {id} 的函数 {entry.Id} 无效或重复。");
                functions[i] = entry.Function;
            }
        }

        public int IndexOf(string id) => indices.TryGetValue(id ?? string.Empty, out var index)
            ? index : throw new KeyNotFoundException($"函数集 {Id} 中没有函数 {id}。");

        public T Get(int index) => functions[index];
    }
}
