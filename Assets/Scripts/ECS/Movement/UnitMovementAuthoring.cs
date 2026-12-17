using Noraneko.ECS.ComponentAccess;
using Noraneko.Units;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Serialization;

namespace Noraneko.ECS.Movement
{
    public struct MoveIntent : IComponentData
    {
        // XY direction in the same coordinate space as LocalTransform.Position.
        public float2 Direction;
        public bool CanTriggerEvent;
    }

    public struct MoveSpeed : IComponentData
    {
        public float BaseUnitsPerSecond;
        public float PercentMultiplier;
        public float FlatBonus;
        public float FinalUnitsPerSecond;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(UnitMovementAuthoring))]
    [UnitConfig("移动组件")]
    public sealed class UnitMovementAuthoring : MonoBehaviour
    {
        [UnitConfig("基础移速"), FormerlySerializedAs("speed"), SerializeField, Min(0f)] private float baseSpeed = 4f;

        [UnitConfig("触发移动事件"), SerializeField] private bool canTriggerEvent = true;

        [ComponentGet("movement.speed", "移动速度")]
        public static float GetMoveSpeed(in MoveSpeed speed) => speed.FinalUnitsPerSecond;

        [ComponentGet("movement.direction", "移动方向")]
        public static float2 GetMoveDirection(in MoveIntent intent) => intent.Direction;

        [ComponentSet("movement.direction", "移动方向")]
        public static bool SetMoveDirection(ref MoveIntent intent, float2 direction)
        {
            if (!math.all(math.isfinite(direction))) return false;
            intent.Direction = direction;
            return true;
        }

        private sealed class Baker : Baker<UnitMovementAuthoring>
        {
            public override void Bake(UnitMovementAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.Dynamic);
                if (!math.isfinite(authoring.baseSpeed))
                {
                    Debug.LogError("移动速度配置必须是有限数值。", authoring);
                    return;
                }

                AddComponent(entity, new MoveSpeed
                {
                    BaseUnitsPerSecond = math.max(0f, authoring.baseSpeed),
                    PercentMultiplier = 1f,
                    FlatBonus = 0f,
                    FinalUnitsPerSecond = 0f
                });
                AddComponent(entity, new MoveIntent { CanTriggerEvent = authoring.canTriggerEvent });
            }
        }
    }
}
