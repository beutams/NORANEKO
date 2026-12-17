using Noraneko.ECS.ComponentAccess;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.Variables
{
    public struct UnitVariable : IBufferElementData
    {
        public FixedString64Bytes Key;
        public float Value;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(UnitVariableAuthoring))]
    public sealed class UnitVariableAuthoring : MonoBehaviour
    {
        [ComponentGet("variable.self", "variable.self")]
        public static bool Get(in ComponentAccessTarget target, FixedString64Bytes key, out float value) =>
            UnitVariableUtility.TryGet(target.Units, target.Entity, key, out value);

        [ComponentSet("variable.self", "variable.self")]
        public static bool Set(ref ComponentAccessTarget target, float value, FixedString64Bytes key,
            VariableOperation operation) =>
            UnitVariableUtility.Set(target.Units, target.Entity, key, value, operation);

        private sealed class Baker : Baker<UnitVariableAuthoring>
        {
            public override void Bake(UnitVariableAuthoring authoring)
            {
                AddBuffer<UnitVariable>(GetEntity(TransformUsageFlags.None));
            }
        }
    }
}
