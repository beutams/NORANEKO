#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Noraneko.ECS.ComponentAccess
{
    internal static class ComponentAccessDiscovery
    {
        private const string GeneratedPath = "Assets/Scripts/ComponentAccess/GeneratedComponentAccessBindings.cs";
        private static Binding[] bindings;

        internal static void Register(ComponentAccessRegistry registry)
        {
            foreach (var binding in GetBindings())
            {
                if (binding.Parameters != null)
                {
                    registry.AddBoundMethod(binding.Id, binding.Label, binding.AuthoringType, binding.ComponentType,
                        Enum.Parse<ExpressionValueKind>(ValueTypeName(binding.ValueType)),
                        binding.Writable, binding.Parameters);
                    continue;
                }
                var register = typeof(ComponentAccessRegistry)
                    .GetMethod(binding.Registration, BindingFlags.NonPublic | BindingFlags.Instance)
                    .MakeGenericMethod(binding.ComponentType);
                var args = new object[]
                {
                    binding.Id, binding.Label,
                    binding.Method.CreateDelegate(register.GetParameters()[2].ParameterType), binding.AuthoringType
                };
                register.Invoke(registry, args);
            }
        }

        private static Binding[] GetBindings() => bindings ??= Collect(
            TypeCache.GetMethodsWithAttribute<ComponentGetAttribute>(),
            TypeCache.GetMethodsWithAttribute<ComponentSetAttribute>());

        private static Binding[] Collect(IEnumerable<MethodInfo> getters, IEnumerable<MethodInfo> setters)
        {
            var result = new List<Binding>();
            foreach (var method in getters)
            {
                var attribute = method.GetCustomAttribute<ComponentGetAttribute>();
                result.Add(CreateBinding(method, attribute.Id, attribute.Label, writable: false));
            }

            foreach (var method in setters)
            {
                var attribute = method.GetCustomAttribute<ComponentSetAttribute>();
                result.Add(CreateBinding(method, attribute.Id, attribute.Label, writable: true));
            }

            var ids = new Dictionary<string, Binding>(StringComparer.Ordinal);
            var registrations = new HashSet<(string Id, string Registration)>();
            foreach (var binding in result)
            {
                if (Encoding.UTF8.GetByteCount(binding.Id) > FixedString128Bytes.UTF8MaxLengthInBytes)
                    throw new InvalidOperationException($"组件数据项 {binding.Id} 超过 FixedString128Bytes 的容量。");
                if (!registrations.Add((binding.Id, binding.Registration)))
                    throw new InvalidOperationException($"组件数据项 {binding.Id} 重复。");
                if (ids.TryAdd(binding.Id, binding)) continue;
                var previous = ids[binding.Id];
                if (previous.ComponentType != binding.ComponentType || previous.ValueType != binding.ValueType)
                    throw new InvalidOperationException($"组件数据项 {binding.Id} 重复，或 Get 和 Set 的类型不一致。");
            }

            // A shared Get/Set ID has one native slot, even when only one direction needs parameters.
            foreach (var group in result.GroupBy(binding => binding.Id))
                if (group.Any(binding => binding.Parameters != null))
                    foreach (var binding in group) binding.Parameters ??= Array.Empty<AccessParameter>();
            return result.OrderBy(binding => binding.Id, StringComparer.Ordinal)
                .ThenBy(binding => binding.Registration, StringComparer.Ordinal).ToArray();
        }

        private static Binding CreateBinding(MethodInfo method, string id, string label, bool writable)
        {
            var authoring = method.DeclaringType;
            var parameters = method.GetParameters();
            if (string.IsNullOrWhiteSpace(id) || !method.IsStatic || !method.IsPublic || method.IsGenericMethod ||
                authoring == null || !authoring.Name.EndsWith("Authoring", StringComparison.Ordinal) ||
                !typeof(MonoBehaviour).IsAssignableFrom(authoring) || !authoring.IsVisible ||
                authoring.IsGenericType || parameters.Length == 0)
                throw InvalidAccessor(method, writable);

            var componentType = parameters[0].ParameterType.GetElementType();
            if (componentType == typeof(ComponentAccessTarget))
                return CreateContextBinding(method, id, label, writable, parameters);
            if (parameters.Length < (writable ? 2 : 1)) throw InvalidAccessor(method, writable);
            var valueType = writable ? parameters[1].ParameterType : method.ReturnType;
            if (!parameters[0].ParameterType.IsByRef || parameters[0].IsOut || parameters[0].IsIn == writable ||
                !typeof(IComponentData).IsAssignableFrom(componentType) || !componentType.IsVisible ||
                componentType.IsGenericType || !IsUnmanaged(componentType) ||
                ValueTypeName(valueType) == null ||
                (writable && method.ReturnType != typeof(bool)))
                throw InvalidAccessor(method, writable);

            var registration = "Add" + ValueTypeName(valueType) + (writable ? "Setter" : "Getter");
            var binding = new Binding(id, label, componentType, valueType, authoring, registration, method);
            var skip = writable ? 2 : 1;
            if (parameters.Length > skip) binding.Parameters = Describe(method, parameters.Skip(skip));
            return binding;
        }

        // Context methods accept (in target, ...parameters, out result) or (ref target, value, ...parameters).
        private static Binding CreateContextBinding(MethodInfo method, string id, string label,
            bool writable, ParameterInfo[] args)
        {
            if (args.Length < 2 || !args[0].ParameterType.IsByRef || args[0].IsOut ||
                args[0].IsIn == writable || method.ReturnType != typeof(bool) || (!writable && !args[^1].IsOut))
                throw InvalidAccessor(method, writable);
            var valueType = writable ? args[1].ParameterType : args[^1].ParameterType.GetElementType();
            if (ValueTypeName(valueType) == null) throw InvalidAccessor(method, writable);
            var parameters = Describe(method, args.Skip(writable ? 2 : 1).Take(args.Length - 2));
            return new Binding(id, label, typeof(ComponentAccessTarget), valueType, method.DeclaringType,
                writable ? "ContextSetter" : "ContextGetter", method) { Parameters = parameters };
        }

        private static AccessParameter[] Describe(MethodInfo method, IEnumerable<ParameterInfo> args)
        {
            var parameters = args.Select(parameter =>
            {
                var type = parameter.ParameterType;
                string ignore = null;
                if (type.IsEnum && type.IsVisible)
                {
                    foreach (var value in Enum.GetValues(type)) Convert.ToInt32(value);
                    ignore = type.GetFields(BindingFlags.Public | BindingFlags.Static)
                        .SingleOrDefault(field => field.IsDefined(typeof(IgnoreAssignmentValueAttribute)))?.Name;
                }
                else if (type != typeof(FixedString64Bytes) && type != typeof(int) &&
                         type != typeof(float) && type != typeof(bool))
                    throw new InvalidOperationException($"{method} 的参数 {parameter.Name} 类型不受支持。");
                return new AccessParameter(parameter.Name, type, ignore);
            }).ToArray();
            var strings = parameters.Count(p => p.Type == typeof(FixedString64Bytes));
            if (strings > 2 || parameters.Length - strings > default(FixedList32Bytes<int>).Capacity)
                throw new InvalidOperationException($"{method} 的参数超出 AccessArguments 容量。");
            return parameters;
        }

        private static string ValueTypeName(Type type)
        {
            if (type == typeof(FixedString64Bytes)) return "String";
            if (type == typeof(float)) return "Float";
            if (type == typeof(bool)) return "Bool";
            if (type == typeof(int)) return "Int";
            if (type == typeof(float2)) return "Float2";
            if (type == typeof(float3)) return "Float3";
            if (type == typeof(float4)) return "Float4";
            return null;
        }

        private static bool IsUnmanaged(Type type)
        {
            if (type.IsPrimitive || type.IsEnum || type.IsPointer) return true;
            return type.IsValueType && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .All(field => IsUnmanaged(field.FieldType));
        }

        private static Exception InvalidAccessor(MethodInfo method, bool writable) =>
            new InvalidOperationException($"{method.DeclaringType}.{method.Name} 的访问器定义无效。"
                + (writable
                    ? "请在 Authoring 上声明 public static bool 方法，参数为 ref ECS 组件和支持的值类型。"
                    : "请在 Authoring 上声明返回支持的值类型的 public static 方法，参数为 in ECS 组件。"));

        [InitializeOnLoadMethod]
        private static void ScheduleGeneration() => EditorApplication.delayCall += Generate;

        private static void Generate()
        {
            try
            {
                var source = BuildSource(GetBindings());
                if (IsCurrent(source)) return;
                File.WriteAllText(GeneratedPath, source, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(GeneratedPath);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        internal static void ValidateGeneratedSource()
        {
            if (!IsCurrent(BuildSource(GetBindings())))
                throw new BuildFailedException("组件访问器绑定需要更新。请等待编辑器完成脚本生成和编译后重新构建。");
        }

        private static bool IsCurrent(string source) => File.Exists(GeneratedPath) &&
            File.ReadAllText(GeneratedPath).Replace("\r\n", "\n") == source;

        private static string BuildSource(IEnumerable<Binding> entries)
        {
            var bindings = entries.ToArray();
            var groups = bindings.GroupBy(binding => binding.Id, StringComparer.Ordinal).ToArray();
            var componentTypes = bindings.Where(binding => !binding.Contextual).Select(binding => binding.ComponentType).Distinct()
                .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
            var setterTypes = bindings.Where(binding => !binding.Contextual && binding.Writable)
                .Select(binding => binding.ComponentType).Distinct()
                .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
            var source = new StringBuilder();
            source.Append("// Generated by ComponentAccessDiscovery.\n")
                .Append("using Noraneko.Expressions;\nusing Unity.Burst;\nusing Unity.Collections;\nusing Unity.Entities;\n\n")
                .Append("namespace Noraneko.ECS.ComponentAccess\n{\n")
                .Append("    [BurstCompile]\n    internal static unsafe class GeneratedComponentAccessBindings\n    {\n")
                .Append("        internal const int EntryCount = ").Append(groups.Length).Append(";\n\n")
                .Append("        internal static void Register(ComponentAccessRegistry registry)\n        {\n");
            foreach (var binding in bindings)
            {
                if (binding.Parameters != null)
                {
                    source.Append("            registry.AddBoundMethod(").Append(Quote(binding.Id)).Append(", ")
                        .Append(Quote(binding.Label)).Append(", typeof(").Append(TypeName(binding.AuthoringType))
                        .Append("), typeof(").Append(TypeName(binding.ComponentType))
                        .Append("), ExpressionValueKind.").Append(ValueTypeName(binding.ValueType))
                        .Append(binding.Writable ? ", true" : ", false");
                    foreach (var parameter in binding.Parameters)
                    {
                        source.Append(", new AccessParameter(").Append(Quote(parameter.Name)).Append(", typeof(")
                            .Append(TypeName(parameter.Type)).Append(")");
                        if (parameter.IgnoreValueWhen != null) source.Append(", ").Append(Quote(parameter.IgnoreValueWhen));
                        source.Append(")");
                    }
                    source.Append(");\n");
                    continue;
                }
                source.Append("            registry.").Append(binding.Registration)
                    .Append('<').Append(TypeName(binding.ComponentType)).Append(">(")
                    .Append(Quote(binding.Id)).Append(", ").Append(Quote(binding.Label));
                source.Append(", ").Append(TypeName(binding.Method.DeclaringType)).Append(".@").Append(binding.Method.Name);
                source.Append(", typeof(").Append(TypeName(binding.AuthoringType)).Append("));\n");
            }
            source.Append("        }\n\n")
                .Append("        internal static void RegisterNative(ref NativeHashMap<FixedString128Bytes, GetSetEntry> entries)\n        {\n");
            for (var i = 0; i < groups.Length; i++)
            {
                var group = groups[i].ToArray();
                var getter = group.FirstOrDefault(binding => binding.Registration.Contains("Getter"));
                var setter = group.FirstOrDefault(binding => binding.Registration.Contains("Setter"));
                var first = group[0];
                source.Append("            entries.Add(new FixedString128Bytes(").Append(Quote(first.Id))
                    .Append("), new GetSetEntry\n            {\n")
                    .Append("                ComponentTypeHash = BurstRuntime.GetHashCode64<")
                    .Append(TypeName(first.ComponentType)).Append(">(),\n")
                    .Append("                ComponentSlot = ")
                    .Append(first.Parameters != null ? ~i : Array.IndexOf(componentTypes, first.ComponentType)).Append(",\n")
                    .Append("                ValueType = ExpressionValueKind.")
                    .Append(ValueTypeName(first.ValueType)).Append(",\n");
                if (getter != null && first.Parameters == null) source.Append("                Getter = BurstCompiler.CompileFunctionPointer<GetSetGetDelegate>(Get_")
                    .Append(i).Append("),\n");
                if (setter != null && first.Parameters == null) source.Append("                Setter = BurstCompiler.CompileFunctionPointer<GetSetSetDelegate>(Set_")
                    .Append(i).Append("),\n");
                source.Append("            });\n");
            }
            source.Append("        }\n");
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i].First().Parameters != null) continue;
                foreach (var binding in groups[i])
                {
                    var isGet = binding.Registration.Contains("Getter");
                    var method = TypeName(binding.Method.DeclaringType) + ".@" + binding.Method.Name;
                    var component = TypeName(binding.ComponentType);
                    if (isGet)
                    {
                        source.Append("\n        [BurstCompile]\n        private static byte Get_").Append(i)
                            .Append("(void* data, out ExpressionValue value)\n        {\n")
                            .Append("            var component = *(").Append(component).Append("*)data;\n")
                            .Append("            value = ExpressionValue.From")
                            .Append(ValueTypeName(binding.ValueType))
                            .Append('(').Append(method).Append("(in component));\n")
                            .Append("            return value.IsValid ? (byte)1 : (byte)0;\n        }\n");
                    }
                    else
                    {
                        source.Append("\n        [BurstCompile]\n        private static byte Set_").Append(i)
                            .Append("(void* data, ref ExpressionValue value)\n        {\n")
                            .Append("            if (value.Kind != ExpressionValueKind.")
                            .Append(ValueTypeName(binding.ValueType))
                            .Append(" || !value.IsValid) return 0;\n")
                            .Append("            var component = *(").Append(component).Append("*)data;\n")
                            .Append("            if (!").Append(method).Append("(ref component, value.")
                            .Append(ValueTypeName(binding.ValueType))
                            .Append(")) return 0;\n")
                            .Append("            *(").Append(component).Append("*)data = component;\n")
                            .Append("            return 1;\n        }\n");
                    }
                }
            }
            AppendContextCalls(source, groups, false);
            AppendContextCalls(source, groups, true);
            source.Append("    }\n\n")
                .Append("    // Generated typed lookups keep expression reads unmanaged in Burst jobs.\n")
                .Append("    public struct NativeComponentExpressionContext : IExpressionContext\n    {\n")
                .Append("        [ReadOnly] private NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries;\n")
                .Append("        private AccessReads buffers;\n")
                .Append("        [ReadOnly] private BufferLookup<global::Noraneko.ECS.Variables.UnitVariable> units;\n")
                .Append("        public Entity Entity;\n        public int SourceSlot;\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append("        [ReadOnly] private ComponentLookup<")
                    .Append(TypeName(componentTypes[i])).Append("> component")
                    .Append(i).Append(";\n");

            source.Append("\n        public static NativeComponentExpressionContext Create(ref SystemState state,\n")
                .Append("            in GetSetRegistrySingleton registry, int sourceSlot)\n        {\n")
                .Append("            return new NativeComponentExpressionContext\n            {\n")
                .Append("                buffers = AccessReads.Create(ref state),\n")
                .Append("                units = state.GetBufferLookup<global::Noraneko.ECS.Variables.UnitVariable>(true),\n")
                .Append("                entries = registry.Entries.AsReadOnly(),\n")
                .Append("                SourceSlot = sourceSlot,\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append("                component").Append(i)
                    .Append(" = state.GetComponentLookup<")
                    .Append(TypeName(componentTypes[i])).Append(">(true),\n");
            source.Append("            };\n        }\n\n")
                .Append("        public bool TryRead(in GetterBinding binding, out ExpressionValue value)\n        {\n")
                .Append("            value = default;\n")
                .Append("            if (Entity == global::Unity.Entities.Entity.Null || binding.SourceSlot != SourceSlot ||\n")
                .Append("                !entries.TryGetValue(binding.GetterId, out var entry)) return false;\n");
            AppendComponentCalls(source, groups, componentTypes, false);
            source.Append("            if (entry.ComponentSlot < 0)\n")
                .Append("                return GeneratedComponentAccessBindings.Read(entry.ComponentSlot, buffers.For(Entity, units), in binding.Parameters, out value);\n")
                .Append("            switch (entry.ComponentSlot)\n            {\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append("                case ").Append(i)
                    .Append(": return GetSetUtility.TryGet(in entry, component")
                    .Append(i).Append(", Entity, out value);\n");
            source.Append("                default: return false;\n            }\n        }\n\n")
                .Append("        public ExpressionResult Evaluate(in NativeExpressionProgram program) =>\n")
                .Append("            ExpressionEvaluator.Evaluate(in program, ref this);\n")
                .Append("    }\n\n")
                .Append("    // A single lookup per component lets a tree read its own writes in the same tick.\n")
                .Append("    public struct NativeComponentReadWriteContext : IExpressionContext\n    {\n")
                .Append("        [ReadOnly] private NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries;\n")
                .Append("        private AccessWrites buffers;\n")
                .Append("        public Entity Entity;\n        public int SourceSlot;\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append(setterTypes.Contains(componentTypes[i])
                        ? "        [NativeDisableParallelForRestriction] private ComponentLookup<"
                        : "        [ReadOnly] private ComponentLookup<")
                    .Append(TypeName(componentTypes[i])).Append("> component")
                    .Append(i).Append(";\n");
            // A job that also needs a writable component directly must share this lookup with Get/Set.
            foreach (var type in setterTypes)
                source.Append("\n        internal bool TryGetWritable(out RefRW<").Append(TypeName(type))
                    .Append("> data) =>\n            component").Append(Array.IndexOf(componentTypes, type))
                    .Append(".TryGetRefRW(Entity, out data);\n");
            source.Append("\n        public static NativeComponentReadWriteContext Create(ref SystemState state,\n")
                .Append("            in GetSetRegistrySingleton registry, int sourceSlot, EntityCommandBuffer.ParallelWriter commands)\n        {\n")
                .Append("            return new NativeComponentReadWriteContext\n            {\n")
                .Append("                buffers = AccessWrites.Create(ref state, commands),\n")
                .Append("                entries = registry.Entries.AsReadOnly(),\n")
                .Append("                SourceSlot = sourceSlot,\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append("                component").Append(i)
                    .Append(" = state.GetComponentLookup<")
                    .Append(TypeName(componentTypes[i])).Append(">(")
                    .Append(setterTypes.Contains(componentTypes[i]) ? "false" : "true")
                    .Append("),\n");
            source.Append("            };\n        }\n\n")
                .Append("        public bool TryRead(in GetterBinding binding, out ExpressionValue value)\n        {\n")
                .Append("            value = default;\n")
                .Append("            if (Entity == global::Unity.Entities.Entity.Null || binding.SourceSlot != SourceSlot ||\n")
                .Append("                !entries.TryGetValue(binding.GetterId, out var entry)) return false;\n");
            AppendComponentCalls(source, groups, componentTypes, false);
            source.Append("            if (entry.ComponentSlot < 0)\n")
                .Append("                return GeneratedComponentAccessBindings.Read(entry.ComponentSlot, buffers.For(Entity), in binding.Parameters, out value);\n")
                .Append("            switch (entry.ComponentSlot)\n            {\n");
            for (var i = 0; i < componentTypes.Length; i++)
                source.Append("                case ").Append(i)
                    .Append(": return GetSetUtility.TryGet(in entry, component")
                    .Append(i).Append(", Entity, out value);\n");
            source.Append("                default: return false;\n            }\n        }\n\n")
                .Append("        public bool TrySet(FixedString128Bytes id, ExpressionValue value, in AccessArguments parameters = default)\n        {\n")
                .Append("            if (Entity == global::Unity.Entities.Entity.Null || !entries.TryGetValue(id, out var entry)) return false;\n");
            AppendComponentCalls(source, groups, componentTypes, true);
            source.Append("            if (entry.ComponentSlot < 0)\n")
                .Append("                return GeneratedComponentAccessBindings.Write(entry.ComponentSlot, buffers.For(Entity), in parameters, value);\n")
                .Append("            switch (entry.ComponentSlot)\n            {\n");
            for (var i = 0; i < setterTypes.Length; i++)
                source.Append("                case ").Append(Array.IndexOf(componentTypes, setterTypes[i]))
                    .Append(": return GetSetUtility.TrySet(in entry, component")
                    .Append(Array.IndexOf(componentTypes, setterTypes[i])).Append(", Entity, value);\n");
            source.Append("                default: return false;\n            }\n        }\n")
                .Append("    }\n\n")
                .Append("    // Writable lookups are separate so read-only expression jobs stay read-only.\n")
                .Append("    public struct NativeComponentSetContext\n    {\n")
                .Append("        [ReadOnly] private NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries;\n")
                .Append("        private AccessWrites buffers;\n")
                .Append("        public Entity Entity;\n");
            for (var i = 0; i < setterTypes.Length; i++)
                source.Append("        private ComponentLookup<")
                    .Append(TypeName(setterTypes[i])).Append("> component")
                    .Append(i).Append(";\n");
            source.Append("\n        public static NativeComponentSetContext Create(ref SystemState state,\n")
                .Append("            in GetSetRegistrySingleton registry, EntityCommandBuffer.ParallelWriter commands)\n        {\n")
                .Append("            return new NativeComponentSetContext\n            {\n")
                .Append("                buffers = AccessWrites.Create(ref state, commands),\n")
                .Append("                entries = registry.Entries.AsReadOnly(),\n");
            for (var i = 0; i < setterTypes.Length; i++)
                source.Append("                component").Append(i)
                    .Append(" = state.GetComponentLookup<")
                    .Append(TypeName(setterTypes[i])).Append(">(false),\n");
            source.Append("            };\n        }\n\n")
                .Append("        public bool TrySet(FixedString128Bytes id, ExpressionValue value, in AccessArguments parameters = default)\n        {\n")
                .Append("            if (Entity == global::Unity.Entities.Entity.Null || !entries.TryGetValue(id, out var entry)) return false;\n");
            AppendComponentCalls(source, groups, setterTypes, true);
            source.Append("            if (entry.ComponentSlot < 0)\n")
                .Append("                return GeneratedComponentAccessBindings.Write(entry.ComponentSlot, buffers.For(Entity), in parameters, value);\n")
                .Append("            switch (entry.ComponentSlot)\n            {\n");
            for (var i = 0; i < setterTypes.Length; i++)
                source.Append("                case ").Append(Array.IndexOf(componentTypes, setterTypes[i]))
                    .Append(": return GetSetUtility.TrySet(in entry, component")
                    .Append(i).Append(", Entity, value);\n");
            source.Append("                default: return false;\n            }\n        }\n\n")
                .Append("        public bool TrySetExpression<TContext>(FixedString128Bytes id,\n")
                .Append("            in NativeExpressionProgram program, ref TContext context, in AccessArguments parameters = default)\n")
                .Append("            where TContext : unmanaged, IExpressionContext\n        {\n")
                .Append("            var result = ExpressionEvaluator.Evaluate(in program, ref context);\n")
                .Append("            return result.Succeeded && TrySet(id, result.Value, in parameters);\n")
                .Append("        }\n    }\n}\n");
            return source.ToString();
        }

        private static string ArgumentList(Binding binding, out int strings, out int scalars)
        {
            strings = 0;
            scalars = 0;
            var call = string.Empty;
            foreach (var parameter in binding.Parameters)
            {
                var type = parameter.Type;
                if (type == typeof(FixedString64Bytes)) call += ", args.Text" + strings++;
                else
                {
                    var field = "args.Scalars[" + scalars++ + "]";
                    call += ", " + (type.IsEnum ? "(" + TypeName(type) + ")" + field :
                        type == typeof(float) ? "Unity.Mathematics.math.asfloat(" + field + ")" :
                        type == typeof(bool) ? field + " != 0" : field);
                }
            }
            return call;
        }

        // Extra parameters on a normal component method keep the same in/ref component contract.
        // These calls use the typed lookup that already exists in the job.
        private static void AppendComponentCalls(StringBuilder source, IGrouping<string, Binding>[] groups,
            Type[] lookupTypes, bool write)
        {
            for (var i = 0; i < groups.Length; i++)
            {
                var binding = groups[i].FirstOrDefault(b => !b.Contextual && b.Parameters != null && b.Writable == write);
                if (binding == null) continue;
                var component = "component" + Array.IndexOf(lookupTypes, binding.ComponentType);
                var method = TypeName(binding.AuthoringType) + ".@" + binding.Method.Name;
                var kind = ValueTypeName(binding.ValueType);
                var arguments = ArgumentList(binding, out var strings, out var scalars);
                source.Append("            if (entry.ComponentSlot == ").Append(~i).Append(")\n            {\n")
                    .Append("                ref readonly var args = ref ").Append(write ? "parameters" : "binding.Parameters")
                    .Append(";\n                if (args.TextCount != ").Append(strings)
                    .Append(" || args.Scalars.Length != ").Append(scalars).Append(" ||\n                    !")
                    .Append(component).Append(".TryGetComponent(Entity, out var data)) return false;\n");
                if (write)
                    source.Append("                if (!value.IsValid || value.Kind != ExpressionValueKind.").Append(kind)
                        .Append(" || !").Append(method).Append("(ref data, value.").Append(kind).Append(arguments)
                        .Append(")) return false;\n                ").Append(component).Append("[Entity] = data;\n                return true;\n");
                else
                    source.Append("                value = ExpressionValue.From").Append(kind).Append("(")
                        .Append(method).Append("(in data").Append(arguments).Append("));\n                return value.IsValid;\n");
                source.Append("            }\n");
            }
        }

        private static void AppendContextCalls(StringBuilder source, IGrouping<string, Binding>[] groups, bool write)
        {
            source.Append("\n        internal static bool ").Append(write ? "Write" : "Read")
                .Append("(int slot, ComponentAccessTarget target, in AccessArguments args, ")
                .Append(write ? "" : "out ").Append("ExpressionValue value)\n        {\n");
            if (!write) source.Append("            value = default;\n");
            source.Append("            switch (slot)\n            {\n");
            for (var i = 0; i < groups.Length; i++)
            {
                var binding = groups[i].FirstOrDefault(b => b.Contextual && b.Writable == write);
                if (binding == null) continue;
                var kind = ValueTypeName(binding.ValueType);
                var call = TypeName(binding.AuthoringType) + ".@" + binding.Method.Name +
                    (write ? "(ref target, value." + kind : "(in target");
                call += ArgumentList(binding, out var strings, out var scalars);
                source.Append("                case ").Append(~i).Append(":\n")
                    .Append("                    if (args.TextCount != ").Append(strings)
                    .Append(" || args.Scalars.Length != ").Append(scalars).Append(") return false;\n");
                if (write)
                    source.Append("                    return value.IsValid && value.Kind == ExpressionValueKind.")
                        .Append(kind).Append(" && ").Append(call).Append(");\n");
                else
                    source.Append("                    if (!").Append(call).Append(", out var result").Append(i)
                        .Append(")) return false;\n                    value = ExpressionValue.From").Append(kind)
                        .Append("(result").Append(i).Append(");\n                    return value.IsValid;\n");
            }
            source.Append("                default: return false;\n            }\n        }\n");
        }

        private static string TypeName(Type type) =>
            "global::" + string.Join(".", type.FullName.Replace('+', '.').Split('.').Select(part => "@" + part));

        private static string Quote(string value)
        {
            var quoted = new StringBuilder("\"");
            foreach (var ch in value)
            {
                if (ch == '\\' || ch == '"') quoted.Append('\\').Append(ch);
                else if (char.IsControl(ch) || char.IsSurrogate(ch) || ch == '\u2028' || ch == '\u2029')
                    quoted.Append("\\u").Append(((int)ch).ToString("x4"));
                else quoted.Append(ch);
            }
            return quoted.Append('"').ToString();
        }

        private sealed class Binding
        {
            public readonly string Id;
            public readonly string Label;
            public readonly Type ComponentType;
            public readonly Type ValueType;
            public readonly Type AuthoringType;
            public readonly string Registration;
            public readonly MethodInfo Method;
            public AccessParameter[] Parameters;
            public bool Contextual => ComponentType == typeof(ComponentAccessTarget);
            public bool Writable => Registration.Contains("Setter");

            public Binding(string id, string label, Type componentType, Type valueType, Type authoringType,
                string registration, MethodInfo method)
            {
                Id = id;
                Label = string.IsNullOrWhiteSpace(label) ? id : label;
                ComponentType = componentType;
                ValueType = valueType;
                AuthoringType = authoringType;
                Registration = registration;
                Method = method;
            }
        }
    }

    internal sealed class ComponentAccessBuildValidation : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report) => ComponentAccessDiscovery.ValidateGeneratedSource();
    }
}
#endif
