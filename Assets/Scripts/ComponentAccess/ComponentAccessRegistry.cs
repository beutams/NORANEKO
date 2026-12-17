using System;
using System.Collections.Generic;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.ComponentAccess
{
    public struct SetterBinding
    {
        public FixedString128Bytes Id;
        public AccessArguments Parameters;
        public ExpressionValueKind ValueType;

        public static bool TryBind(string id, string[] inputs, out SetterBinding binding, out string error)
        {
            binding = default;
            if (!ComponentAccessRegistry.Default.TryGet(id, out var target) || !target.CanWrite)
            {
                error = "赋值目标必须是已登记的可写组件数据项。";
                return false;
            }
            if (!AccessParameter.TryBind(target.SetterParameters, inputs, out binding.Parameters, out error))
                return false;
            binding.Id = new FixedString128Bytes(id);
            binding.ValueType = target.ValueType;
            return true;
        }
    }

    public abstract class ComponentAccessDefinition
    {
        public string Id { get; }
        public string Label { get; internal set; }
        public Type ComponentType { get; }
        public ExpressionValueKind ValueType { get; }
        public abstract bool CanRead { get; }
        public abstract bool CanWrite { get; }
        public AccessParameter[] GetterParameters { get; protected set; } = Array.Empty<AccessParameter>();
        public AccessParameter[] SetterParameters { get; protected set; } = Array.Empty<AccessParameter>();
        public Type GetterAuthoringType { get; protected set; }
        public Type SetterAuthoringType { get; protected set; }

        internal ComponentAccessDefinition(string id, string label, Type componentType, ExpressionValueKind valueType)
        {
            Id = id;
            Label = label;
            ComponentType = componentType;
            ValueType = valueType;
        }

        internal virtual bool TryRead(ComponentAccessContext context, Entity entity, out ExpressionValue value)
        {
            value = default;
            return false;
        }

        internal virtual bool TryWrite(ComponentAccessContext context, Entity entity, ExpressionValue value) => false;
    }

    public sealed class ComponentAccessRegistry
    {
        private readonly Dictionary<string, ComponentAccessDefinition> definitions = new(StringComparer.Ordinal);

        public static ComponentAccessRegistry Default { get; } = CreateDefault();
        public IEnumerable<ComponentAccessDefinition> Definitions => definitions.Values;

        private ComponentAccessRegistry() { }

        private static ComponentAccessRegistry CreateDefault()
        {
            var registry = new ComponentAccessRegistry();
#if UNITY_EDITOR
            ComponentAccessDiscovery.Register(registry);
#else
            GeneratedComponentAccessBindings.Register(registry);
#endif
            return registry;
        }

        public bool TryGet(string id, out ComponentAccessDefinition accessor) =>
            definitions.TryGetValue(id ?? string.Empty, out accessor);

        public IEnumerable<ComponentAccessDefinition> Query(ExpressionValueKind valueType, bool writable) =>
            Query(valueType, writable, authoringTypes: null);

        public IEnumerable<ComponentAccessDefinition> Query(ExpressionValueKind? valueType, bool writable,
            IReadOnlyCollection<Type> authoringTypes)
        {
            foreach (var accessor in definitions.Values)
            {
                if (valueType.HasValue && accessor.ValueType != valueType.Value) continue;
                if (writable ? !accessor.CanWrite : !accessor.CanRead) continue;
                var declaringType = writable ? accessor.SetterAuthoringType : accessor.GetterAuthoringType;
                if (authoringTypes == null || HasAuthoringType(authoringTypes, declaringType)) yield return accessor;
            }
        }

        private static bool HasAuthoringType(IEnumerable<Type> authoringTypes, Type declaringType)
        {
            foreach (var authoringType in authoringTypes)
                if (declaringType.IsAssignableFrom(authoringType)) return true;
            return false;
        }

        public IReadOnlyDictionary<int, ComponentAccessDefinition> RegisterGetters(ExpressionRegistry expressions, string sourceType)
        {
            var bindings = new Dictionary<int, ComponentAccessDefinition>();
            foreach (var accessor in definitions.Values)
            {
                if (!accessor.CanRead) continue;
                var getter = expressions.RegisterGetter(accessor.Id, accessor.Id, sourceType, accessor.ValueType);
                getter.Parameters = accessor.GetterParameters;
                bindings.Add(getter.Index, accessor);
            }
            return bindings;
        }

        internal void AddBoundMethod(string id, string label, Type authoring, Type componentType, ExpressionValueKind kind,
            bool writable, params AccessParameter[] parameters)
        {
            if (!definitions.TryGetValue(id, out var definition))
                definitions.Add(id, definition = new BoundAccessor(id, label, componentType, kind));
            ((BoundAccessor)definition).Bind(authoring, writable, parameters);
        }

        private sealed class BoundAccessor : ComponentAccessDefinition
        {
            public override bool CanRead => GetterAuthoringType != null;
            public override bool CanWrite => SetterAuthoringType != null;

            public BoundAccessor(string id, string label, Type componentType, ExpressionValueKind kind)
                : base(id, label, componentType, kind) { }

            public void Bind(Type authoring, bool writable, AccessParameter[] parameters)
            {
                if (writable)
                {
                    SetterAuthoringType = authoring;
                    SetterParameters = parameters;
                }
                else
                {
                    GetterAuthoringType = authoring;
                    GetterParameters = parameters;
                }
            }
        }

        internal void AddStringGetter<T>(string id, string label, ComponentGetter<T, FixedString64Bytes> getter, Type authoringType)
            where T : unmanaged, IComponentData => String<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddStringSetter<T>(string id, string label, ComponentSetter<T, FixedString64Bytes> setter, Type authoringType)
            where T : unmanaged, IComponentData => String<T>(id, label).SetSetter(setter, authoringType);

        private Accessor<T, FixedString64Bytes> String<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, FixedString64Bytes>(id, label, ExpressionValueKind.String, ExpressionValue.FromString, value => value.String);

        internal void AddFloatGetter<T>(string id, string label, ComponentGetter<T, float> getter, Type authoringType)
            where T : unmanaged, IComponentData => Float<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddBoolGetter<T>(string id, string label, ComponentGetter<T, bool> getter, Type authoringType)
            where T : unmanaged, IComponentData => Bool<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddIntGetter<T>(string id, string label, ComponentGetter<T, int> getter, Type authoringType)
            where T : unmanaged, IComponentData => Int<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddFloat2Getter<T>(string id, string label, ComponentGetter<T, float2> getter, Type authoringType)
            where T : unmanaged, IComponentData => Float2<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddFloat3Getter<T>(string id, string label, ComponentGetter<T, float3> getter, Type authoringType)
            where T : unmanaged, IComponentData => Float3<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddFloat4Getter<T>(string id, string label, ComponentGetter<T, float4> getter, Type authoringType)
            where T : unmanaged, IComponentData => Float4<T>(id, label).SetGetter(label, getter, authoringType);

        internal void AddFloatSetter<T>(string id, string label, ComponentSetter<T, float> setter, Type authoringType)
            where T : unmanaged, IComponentData => Float<T>(id, label).SetSetter(setter, authoringType);

        internal void AddBoolSetter<T>(string id, string label, ComponentSetter<T, bool> setter, Type authoringType)
            where T : unmanaged, IComponentData => Bool<T>(id, label).SetSetter(setter, authoringType);

        internal void AddIntSetter<T>(string id, string label, ComponentSetter<T, int> setter, Type authoringType)
            where T : unmanaged, IComponentData => Int<T>(id, label).SetSetter(setter, authoringType);

        internal void AddFloat2Setter<T>(string id, string label, ComponentSetter<T, float2> setter, Type authoringType)
            where T : unmanaged, IComponentData => Float2<T>(id, label).SetSetter(setter, authoringType);

        internal void AddFloat3Setter<T>(string id, string label, ComponentSetter<T, float3> setter, Type authoringType)
            where T : unmanaged, IComponentData => Float3<T>(id, label).SetSetter(setter, authoringType);

        internal void AddFloat4Setter<T>(string id, string label, ComponentSetter<T, float4> setter, Type authoringType)
            where T : unmanaged, IComponentData => Float4<T>(id, label).SetSetter(setter, authoringType);

        private Accessor<T, float> Float<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, float>(id, label, ExpressionValueKind.Float, ExpressionValue.FromFloat, value => value.Float);

        private Accessor<T, bool> Bool<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, bool>(id, label, ExpressionValueKind.Bool, ExpressionValue.FromBool, value => value.Bool);

        private Accessor<T, int> Int<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, int>(id, label, ExpressionValueKind.Int, ExpressionValue.FromInt, value => value.Int);

        private Accessor<T, float2> Float2<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, float2>(id, label, ExpressionValueKind.Float2, ExpressionValue.FromFloat2, value => value.Float2);

        private Accessor<T, float3> Float3<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, float3>(id, label, ExpressionValueKind.Float3, ExpressionValue.FromFloat3, value => value.Float3);

        private Accessor<T, float4> Float4<T>(string id, string label) where T : unmanaged, IComponentData =>
            GetOrAdd<T, float4>(id, label, ExpressionValueKind.Float4, ExpressionValue.FromFloat4, value => value.Float4);

        private Accessor<T, TValue> GetOrAdd<T, TValue>(string id, string label, ExpressionValueKind kind,
            Func<TValue, ExpressionValue> wrap, Func<ExpressionValue, TValue> unwrap)
            where T : unmanaged, IComponentData
        {
            if (definitions.TryGetValue(id, out var existing)) return (Accessor<T, TValue>)existing;
            var accessor = new Accessor<T, TValue>(id, label, kind, wrap, unwrap);
            definitions.Add(id, accessor);
            return accessor;
        }

        private sealed class Accessor<T, TValue> : ComponentAccessDefinition where T : unmanaged, IComponentData
        {
            private readonly Func<TValue, ExpressionValue> wrap;
            private readonly Func<ExpressionValue, TValue> unwrap;
            private ComponentGetter<T, TValue> getter;
            internal ComponentSetter<T, TValue> Setter;
            public override bool CanRead => getter != null;
            public override bool CanWrite => Setter != null;

            internal Accessor(string id, string label, ExpressionValueKind kind,
                Func<TValue, ExpressionValue> wrap, Func<ExpressionValue, TValue> unwrap)
                : base(id, label, typeof(T), kind)
            {
                this.wrap = wrap;
                this.unwrap = unwrap;
            }

            internal void SetGetter(string label, ComponentGetter<T, TValue> read, Type authoringType)
            {
                Label = label;
                getter = read;
                GetterAuthoringType = authoringType;
            }

            internal void SetSetter(ComponentSetter<T, TValue> write, Type authoringType)
            {
                Setter = write;
                SetterAuthoringType = authoringType;
            }

            internal override bool TryRead(ComponentAccessContext context, Entity entity, out ExpressionValue value)
            {
                value = default;
                if (!context.GetLookup<T>(readOnly: true).TryGetRefRO(entity, out var data)) return false;
                T tag = default;
                value = wrap(data.IsValid ? getter(in data.ValueRO) : getter(in tag));
                return value.IsValid;
            }

            internal override bool TryWrite(ComponentAccessContext context, Entity entity, ExpressionValue value)
            {
                if (Setter == null || value.Kind != ValueType || !value.IsValid) return false;
                ref var lookup = ref context.GetLookup<T>(readOnly: false);
                if (!lookup.TryGetComponent(entity, out var data) || !Setter(ref data, unwrap(value))) return false;
                lookup[entity] = data;
                return true;
            }
        }

    }
}
