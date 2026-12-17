using System;
using System.Collections.Generic;
using Noraneko.ECS.ComponentAccess;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.Variables
{
    public struct SharedVariableReference : IBufferElementData
    {
        public FixedString64Bytes Name;
        public Entity Owner;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(SharedVariableReferenceAuthoring))]
    public sealed class SharedVariableReferenceAuthoring : MonoBehaviour
    {
        [Serializable]
        private struct Reference
        {
            public string name;
            public SharedVariableOwnerAuthoring owner;
        }

        [SerializeField] private Reference[] references = Array.Empty<Reference>();

        [ComponentGet("variable.shared", "variable.shared")]
        public static bool Get(in ComponentAccessTarget target, FixedString64Bytes reference,
            FixedString64Bytes key, out float value) =>
            SharedVariableUtility.TryGet(in target, reference, key, out value);

        [ComponentSet("variable.shared", "variable.shared")]
        public static bool Set(ref ComponentAccessTarget target, float value, FixedString64Bytes reference,
            FixedString64Bytes key, VariableOperation operation) =>
            SharedVariableUtility.Set(in target, reference, key, value, operation);

        private sealed class Baker : Baker<SharedVariableReferenceAuthoring>
        {
            public override void Bake(SharedVariableReferenceAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);
                var buffer = AddBuffer<SharedVariableReference>(entity);
                if (authoring.references == null) return;
                var seen = new HashSet<FixedString64Bytes>();
                foreach (var entry in authoring.references)
                {
                    if (entry.owner == null || !UnitVariableUtility.TryCreateKey(entry.name, out var name) ||
                        !seen.Add(name))
                    {
                        Debug.LogError($"共享变量引用「{entry.name}」缺少拥有者、名称无效或重复。", authoring);
                        continue;
                    }
                    buffer.Add(new SharedVariableReference
                    {
                        Name = name,
                        Owner = GetEntity(entry.owner, TransformUsageFlags.None)
                    });
                }
            }
        }
    }
}
