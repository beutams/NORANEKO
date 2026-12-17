using Noraneko.ECS.ComponentAccess;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    public static class SharedVariableUtility
    {
        private static bool TryResolve(in ComponentAccessTarget target, in FixedString64Bytes reference,
            out Entity owner)
        {
            owner = Entity.Null;
            if (reference.IsEmpty || !target.References.TryGetBuffer(target.Entity, out var references))
                return false;
            for (var i = 0; i < references.Length; i++)
            {
                var item = references[i];
                if (!item.Name.Equals(reference)) continue;
                owner = item.Owner;
                return owner != Entity.Null;
            }
            return false;
        }

        public static bool TryGet(in ComponentAccessTarget target, in FixedString64Bytes reference,
            in FixedString64Bytes key, out float value)
        {
            value = default;
            return TryResolve(in target, reference, out var owner) &&
                target.Shared.TryGetBuffer(owner, out var values) &&
                UnitVariableUtility.TryGet(values.Reinterpret<UnitVariable>(), key, out value);
        }

        public static bool Set(in ComponentAccessTarget target, in FixedString64Bytes reference,
            in FixedString64Bytes key, float value, VariableOperation operation = VariableOperation.Set)
        {
            if (!target.CanSubmit || key.IsEmpty || operation > VariableOperation.Max ||
                !TryResolve(in target, reference, out var owner) ||
                !target.Shared.HasBuffer(owner) || !target.Requests.HasBuffer(owner)) return false;
            target.Commands.AppendToBuffer(target.Entity.Index, owner,
                new SharedVariableWriteRequest { Key = key, Value = value, Operation = operation });
            return true;
        }
    }
}
