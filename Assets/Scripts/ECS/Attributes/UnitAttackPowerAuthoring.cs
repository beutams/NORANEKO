using Noraneko.ECS.ComponentAccess;
using Noraneko.Units;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noraneko.ECS.Attributes
{
    public struct UnitAttackPower : IComponentData
    {
        public float BaseAttackPower;
        public float PercentMultiplier;
        public float FlatBonus;
        public float FinalAttackPower;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(UnitAttackPowerAuthoring))]
    [UnitConfig("攻击力组件")]
    public sealed class UnitAttackPowerAuthoring : MonoBehaviour
    {
        [UnitConfig("基础攻击力"), SerializeField, Min(0f)] private float baseAttackPower;

        [ComponentGet("attack.power", "最终攻击力")]
        public static float GetAttackPower(in UnitAttackPower attackPower) => attackPower.FinalAttackPower;

        private sealed class Baker : Baker<UnitAttackPowerAuthoring>
        {
            public override void Bake(UnitAttackPowerAuthoring authoring)
            {
                if (!math.isfinite(authoring.baseAttackPower) || authoring.baseAttackPower < 0f)
                {
                    Debug.LogError("基础攻击力必须为非负有限数值。", authoring);
                    return;
                }

                AddComponent(GetEntity(TransformUsageFlags.Dynamic), new UnitAttackPower
                {
                    BaseAttackPower = authoring.baseAttackPower,
                    PercentMultiplier = 1f,
                    FlatBonus = 0f,
                    FinalAttackPower = 0f
                });
            }
        }
    }
}
