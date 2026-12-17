using Noraneko.Units;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.UnitQuery
{
    public enum UnitIdentityKind : byte
    {
        Player,
        Friend,
        Enemy,
        Normal
    }

    public struct UnitIdentity : IComponentData
    {
        public UnitIdentityKind Kind;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(UnitIdentityAuthoring))]
    [UnitConfig("单位身份组件")]
    public sealed class UnitIdentityAuthoring : MonoBehaviour
    {
        [UnitConfig("单位身份"), SerializeField] private UnitIdentityKind kind = UnitIdentityKind.Normal;

        private sealed class Baker : Baker<UnitIdentityAuthoring>
        {
            public override void Bake(UnitIdentityAuthoring authoring)
            {
                AddComponent(GetEntity(TransformUsageFlags.Dynamic), new UnitIdentity
                {
                    Kind = authoring.kind
                });
            }
        }
    }
}
