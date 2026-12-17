using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Unity.Collections;

namespace Noraneko.Expressions
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate ExpressionStatus ExpressionFunction(ref FixedList512Bytes<ExpressionValue> arguments,
        ref ExpressionValue result);

    internal enum ExpressionEvaluationMode : byte { Eager, And, Or }

    public sealed class ExpressionFunctionDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public IReadOnlyList<ExpressionValueKind> ParameterTypes { get; }
        public ExpressionValueKind ReturnType { get; }
        internal ExpressionFunction Execute { get; }
        internal ExpressionEvaluationMode Mode { get; }

        internal ExpressionFunctionDefinition(string id, string label, ExpressionValueKind returnType,
            ExpressionFunction execute, ExpressionEvaluationMode mode, ExpressionValueKind[] parameters)
        {
            Id = id;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            ReturnType = returnType;
            Execute = execute;
            Mode = mode;
            ParameterTypes = Array.AsReadOnly((ExpressionValueKind[])parameters.Clone());
        }
    }

    public sealed class ExpressionGetterDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public string SourceType { get; }
        public ExpressionValueKind ReturnType { get; }
        public int Index { get; }

        public AccessParameter[] Parameters { get; internal set; } = Array.Empty<AccessParameter>();

        internal ExpressionGetterDefinition(string id, string label, string sourceType,
            ExpressionValueKind returnType, int index)
        {
            Id = id;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            SourceType = sourceType;
            ReturnType = returnType;
            Index = index;
        }
    }

    public sealed class ExpressionRegistry
    {
        private readonly Dictionary<string, ExpressionFunctionDefinition> functions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ExpressionGetterDefinition> getters = new(StringComparer.Ordinal);

        public static ExpressionRegistry CreateDefault()
        {
            var registry = new ExpressionRegistry();
            ExpressionFunctions.RegisterDefaults(registry);
            return registry;
        }

        public void RegisterFunction(string id, string label, ExpressionValueKind returnType,
            ExpressionFunction execute, params ExpressionValueKind[] parameters) =>
            RegisterFunction(id, label, returnType, execute, ExpressionEvaluationMode.Eager, parameters);

        internal void RegisterFunction(string id, string label, ExpressionValueKind returnType,
            ExpressionFunction execute, ExpressionEvaluationMode mode, params ExpressionValueKind[] parameters)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("需要函数 ID。", nameof(id));
            if (!IsSupported(returnType)) throw new ArgumentOutOfRangeException(nameof(returnType));
            if (execute == null || !execute.Method.IsStatic || execute.GetInvocationList().Length != 1)
                throw new ArgumentException("表达式函数需要一个静态执行入口。", nameof(execute));

            if (parameters == null || parameters.Length > default(FixedList512Bytes<ExpressionValue>).Capacity ||
                Array.Exists(parameters, type => !IsSupported(type)))
                throw new ArgumentException("表达式函数的参数数量或类型无效。", nameof(parameters));
            if (mode != ExpressionEvaluationMode.Eager &&
                (returnType != ExpressionValueKind.Bool || parameters.Length != 2 ||
                 parameters[0] != ExpressionValueKind.Bool || parameters[1] != ExpressionValueKind.Bool))
                throw new ArgumentException("短路函数需要两个布尔参数和布尔返回值。", nameof(parameters));

            var definition = new ExpressionFunctionDefinition(id, label, returnType, execute, mode, parameters);
            if (!functions.TryAdd(id, definition)) throw new ArgumentException($"表达式函数 {id} 已登记。", nameof(id));
        }

        public ExpressionGetterDefinition RegisterGetter(string id, string label, string sourceType,
            ExpressionValueKind returnType)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("需要 Getter ID。", nameof(id));
            if (Encoding.UTF8.GetByteCount(id) > FixedString128Bytes.UTF8MaxLengthInBytes)
                throw new ArgumentException("Getter ID 超出 FixedString128Bytes 容量。", nameof(id));
            if (string.IsNullOrWhiteSpace(sourceType)) throw new ArgumentException("需要 Getter 的数据源类型。", nameof(sourceType));
            if (!IsSupported(returnType)) throw new ArgumentOutOfRangeException(nameof(returnType));

            var definition = new ExpressionGetterDefinition(id, label, sourceType, returnType, getters.Count);
            if (!getters.TryAdd(id, definition)) throw new ArgumentException($"Getter {id} 已登记。", nameof(id));
            return definition;
        }

        public bool TryGetFunction(string id, out ExpressionFunctionDefinition definition) =>
            functions.TryGetValue(id ?? string.Empty, out definition);

        public bool TryGetGetter(string id, out ExpressionGetterDefinition definition) =>
            getters.TryGetValue(id ?? string.Empty, out definition);

        public IEnumerable<ExpressionFunctionDefinition> GetFunctions(ExpressionValueKind returnType)
        {
            foreach (var function in functions.Values)
                if (function.ReturnType == returnType) yield return function;
        }

        public IEnumerable<ExpressionGetterDefinition> GetGetters(ExpressionValueKind returnType, string sourceType)
        {
            foreach (var getter in getters.Values)
                if (getter.ReturnType == returnType && getter.SourceType == sourceType) yield return getter;
        }

        internal static bool IsSupported(ExpressionValueKind type) =>
            type is ExpressionValueKind.Float or ExpressionValueKind.Bool or ExpressionValueKind.Int or
                ExpressionValueKind.Float2 or ExpressionValueKind.Float3 or ExpressionValueKind.Float4 or ExpressionValueKind.String;
    }
}
