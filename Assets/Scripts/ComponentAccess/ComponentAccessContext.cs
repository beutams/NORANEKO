using System;
using System.Collections.Generic;
using Noraneko.Expressions;
using Unity.Entities;

namespace Noraneko.ECS.ComponentAccess
{
    // Call from the owning system on the main thread. Invalidate at each update and after structural changes.
    public sealed class ComponentAccessContext
    {
        private readonly SystemBase owner;
        private readonly Dictionary<Type, object> lookups = new();
        private ulong revision = 1;

        public ComponentAccessContext(SystemBase owner) =>
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));

        public void Invalidate() => revision++;

        public bool TryRead(ComponentAccessDefinition accessor, Entity entity, out ExpressionValue value)
        {
            value = default;
            return accessor != null && accessor.CanRead && accessor.TryRead(this, entity, out value);
        }

        public bool TryWrite(ComponentAccessDefinition accessor, Entity entity, ExpressionValue value) =>
            accessor != null && accessor.CanWrite && accessor.ValueType == value.Kind && value.IsValid
            && accessor.TryWrite(this, entity, value);

        internal ref ComponentLookup<T> GetLookup<T>(bool readOnly) where T : unmanaged, IComponentData
        {
            if (!lookups.TryGetValue(typeof(T), out var cached))
            {
                cached = new LookupPair<T>();
                lookups.Add(typeof(T), cached);
            }

            var pair = (LookupPair<T>)cached;
            ref var lookup = ref (readOnly ? ref pair.Read : ref pair.Write);
            ref var lastRevision = ref (readOnly ? ref pair.ReadRevision : ref pair.WriteRevision);
            if (lastRevision != revision)
            {
                if (readOnly) owner.EntityManager.CompleteDependencyBeforeRO<T>();
                else owner.EntityManager.CompleteDependencyBeforeRW<T>();

                if (lastRevision == 0) lookup = owner.GetComponentLookup<T>(readOnly);
                else lookup.Update(owner);
                lastRevision = revision;
            }

            return ref lookup;
        }

        private sealed class LookupPair<T> where T : unmanaged, IComponentData
        {
            public ComponentLookup<T> Read;
            public ComponentLookup<T> Write;
            public ulong ReadRevision;
            public ulong WriteRevision;
        }
    }
}
