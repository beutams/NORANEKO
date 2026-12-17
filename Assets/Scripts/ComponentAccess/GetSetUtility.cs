using System.Runtime.InteropServices;
using Noraneko.Expressions;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.ComponentAccess
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public unsafe delegate byte GetSetGetDelegate(void* component, out ExpressionValue value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public unsafe delegate byte GetSetSetDelegate(void* component, ref ExpressionValue value);

    public struct GetSetEntry
    {
        public long ComponentTypeHash;
        public int ComponentSlot;
        public ExpressionValueKind ValueType;
        public FunctionPointer<GetSetGetDelegate> Getter;
        public FunctionPointer<GetSetSetDelegate> Setter;
    }

    // The map is allocated once per World. Only its owning initialization system disposes it.
    public struct GetSetRegistrySingleton : IComponentData
    {
        public NativeHashMap<FixedString128Bytes, GetSetEntry> Entries;
    }

    public static class GetSetUtility
    {
        public static NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly AsReadOnly(
            in GetSetRegistrySingleton singleton) => singleton.Entries.AsReadOnly();

        public static bool TryResolve(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, out GetSetEntry entry) => entries.TryGetValue(id, out entry);

        // A compiled expression can retain the entry and pass its current entity's component data here.
        public static unsafe bool TryGet(
            in GetSetEntry entry, long componentTypeHash, void* component, bool hasComponent,
            out ExpressionValue value)
        {
            value = default;
            if (entry.ComponentTypeHash != componentTypeHash) return false;
            return hasComponent && component != null && entry.Getter.IsCreated &&
                entry.Getter.Invoke(component, out value) != 0 && value.IsValid && value.Kind == entry.ValueType;
        }

        public static unsafe bool TrySet(
            in GetSetEntry entry, long componentTypeHash, void* component, ExpressionValue value)
        {
            return entry.ComponentTypeHash == componentTypeHash &&
                component != null && entry.Setter.IsCreated && value.IsValid && value.Kind == entry.ValueType &&
                entry.Setter.Invoke(component, ref value) != 0;
        }

        public static bool TryGet<T>(
            in GetSetRegistrySingleton singleton, EntityManager manager, Entity entity,
            FixedString128Bytes id, out ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            value = default;
            if (!manager.Exists(entity)) return false;
            var entries = singleton.Entries.AsReadOnly();
            if (!entries.TryGetValue(id, out var entry) ||
                entry.ComponentTypeHash != BurstRuntime.GetHashCode64<T>()) return false;
            if (!manager.HasComponent<T>(entity)) return false;
            var component = manager.GetComponentData<T>(entity);
            unsafe
            {
                return TryGet(entry, BurstRuntime.GetHashCode64<T>(), &component, true, out value);
            }
        }

        public static bool TrySet<T>(
            in GetSetRegistrySingleton singleton, EntityManager manager, Entity entity,
            FixedString128Bytes id, ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            if (!manager.Exists(entity) || !manager.HasComponent<T>(entity)) return false;
            var component = manager.GetComponentData<T>(entity);
            var entries = singleton.Entries.AsReadOnly();
            if (!TrySet(entries, id, ref component, value)) return false;
            manager.SetComponentData(entity, component);
            return true;
        }

        public static bool TryGet<T>(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, in T component, out ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            value = default;
            if (!entries.TryGetValue(id, out var entry) ||
                entry.ComponentTypeHash != BurstRuntime.GetHashCode64<T>())
                return false;

            unsafe
            {
                var copy = component;
                return TryGet(entry, BurstRuntime.GetHashCode64<T>(), &copy, true, out value);
            }
        }

        public static bool TryGet<T>(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, ComponentLookup<T> lookup, Entity entity, out ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            value = default;
            return entries.TryGetValue(id, out var entry) &&
                TryGet(in entry, lookup, entity, out value);
        }

        public static bool TryGet<T>(
            in GetSetEntry entry, ComponentLookup<T> lookup, Entity entity, out ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            value = default;
            if (entity == Entity.Null || entry.ComponentTypeHash != BurstRuntime.GetHashCode64<T>())
                return false;

            if (!lookup.TryGetComponent(entity, out var component)) return false;
            unsafe
            {
                return TryGet(in entry, BurstRuntime.GetHashCode64<T>(), &component, true, out value);
            }
        }

        public static bool TrySet<T>(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, ref T component, ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            if (!entries.TryGetValue(id, out var entry) ||
                entry.ComponentTypeHash != BurstRuntime.GetHashCode64<T>())
                return false;

            unsafe
            {
                var copy = component;
                if (!TrySet(entry, BurstRuntime.GetHashCode64<T>(), &copy, value)) return false;
                component = copy;
                return true;
            }
        }

        public static bool TrySet<T>(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, ComponentLookup<T> lookup, Entity entity, ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            if (!entries.TryGetValue(id, out var entry)) return false;
            return TrySet(in entry, lookup, entity, value);
        }

        public static bool TrySet<T>(
            in GetSetEntry entry, ComponentLookup<T> lookup, Entity entity, ExpressionValue value)
            where T : unmanaged, IComponentData
        {
            if (entity == Entity.Null || !lookup.TryGetComponent(entity, out var component)) return false;
            unsafe
            {
                var copy = component;
                if (!TrySet(in entry, BurstRuntime.GetHashCode64<T>(), &copy, value)) return false;
                lookup[entity] = copy;
            }
            return true;
        }

        public static bool TrySetExpression<T, TContext>(
            in NativeHashMap<FixedString128Bytes, GetSetEntry>.ReadOnly entries,
            FixedString128Bytes id, ref T component, in NativeExpressionProgram expression,
            ref TContext context)
            where T : unmanaged, IComponentData
            where TContext : unmanaged, IExpressionContext
        {
            var result = ExpressionEvaluator.Evaluate(in expression, ref context);
            return result.Succeeded && TrySet(entries, id, ref component, result.Value);
        }

    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct GetSetRegistryInitializationSystem : ISystem
    {
        private NativeHashMap<FixedString128Bytes, GetSetEntry> entries;
        private Entity holder;

        public void OnCreate(ref SystemState state)
        {
            entries = new NativeHashMap<FixedString128Bytes, GetSetEntry>(
                GeneratedComponentAccessBindings.EntryCount, Allocator.Persistent);
            try
            {
                GeneratedComponentAccessBindings.RegisterNative(ref entries);
                holder = state.EntityManager.CreateEntity();
                state.EntityManager.SetName(holder, "Get/Set Registry");
                state.EntityManager.AddComponentData(holder, new GetSetRegistrySingleton { Entries = entries });
            }
            catch
            {
                if (holder != Entity.Null && state.EntityManager.Exists(holder))
                    state.EntityManager.DestroyEntity(holder);
                entries.Dispose();
                throw;
            }
        }

        public void OnUpdate(ref SystemState state) { }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (holder != Entity.Null && state.EntityManager.Exists(holder))
                state.EntityManager.DestroyEntity(holder);
            if (entries.IsCreated) entries.Dispose();
        }
    }
}
