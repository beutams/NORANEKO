using System;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.Variables
{
    // Same element layout as UnitVariable, so both scopes use the same operations.
    public struct SharedVariable : IBufferElementData
    {
        public FixedString64Bytes Key;
        public float Value;
    }

    [InternalBufferCapacity(0)]
    public struct SharedVariableWriteRequest : IBufferElementData
    {
        public FixedString64Bytes Key;
        public float Value;
        public VariableOperation Operation;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(SharedVariableOwnerAuthoring))]
    public sealed class SharedVariableOwnerAuthoring : MonoBehaviour
    {
        [Serializable]
        private struct InitialVariable
        {
            public string key;
            public float value;
        }

        [SerializeField] private InitialVariable[] initialVariables = Array.Empty<InitialVariable>();

        private sealed class Baker : Baker<SharedVariableOwnerAuthoring>
        {
            public override void Bake(SharedVariableOwnerAuthoring authoring)
            {
                var owner = GetEntity(TransformUsageFlags.None);
                var values = AddBuffer<SharedVariable>(owner).Reinterpret<UnitVariable>();
                AddBuffer<SharedVariableWriteRequest>(owner);
                if (authoring.initialVariables == null) return;
                foreach (var entry in authoring.initialVariables)
                {
                    if (!UnitVariableUtility.TryCreateKey(entry.key, out var key) ||
                        UnitVariableUtility.TryGet(values, key, out _))
                    {
                        Debug.LogError($"共享变量键「{entry.key}」为空、过长或重复。", authoring);
                        continue;
                    }
                    UnitVariableUtility.Set(values, key, entry.value);
                }
            }
        }
    }
}
