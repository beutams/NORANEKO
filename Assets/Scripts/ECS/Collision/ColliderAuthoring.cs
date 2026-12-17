using System;
using Noraneko.Units;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noraneko.ECS.Collisions
{
    public enum ColliderShape : byte
    {
        Circle,
        Box,
        Capsule
    }

    [Flags]
    public enum CollisionLayer : uint
    {
        None = 0,
        Unit = 1 << 0,
        Projectile = 1 << 1,
        Obstacle = 1 << 2,
        Trigger = 1 << 3,
        Item = 1 << 4
    }

    public struct ColliderComponent : IComponentData
    {
        public ColliderShape Shape;
        public float2 Offset;
        public float2 Size;
        public float Radius;
        public uint Layer;
        public uint Mask;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(ColliderAuthoring))]
    [UnitConfig("碰撞组件")]
    public sealed class ColliderAuthoring : MonoBehaviour
    {
        [UnitConfig("形状"), SerializeField] private ColliderShape shape = ColliderShape.Circle;
        [UnitConfig("局部偏移"), SerializeField] private Vector2 offset;
        [Tooltip("局部空间的完整宽高。胶囊沿长边延伸，半径为短边的一半。")]
        [UnitConfig("宽高", nameof(shape), ColliderShape.Box, ColliderShape.Capsule), SerializeField]
        private Vector2 size = Vector2.one;
        [UnitConfig("半径", nameof(shape), ColliderShape.Circle), SerializeField, Min(0f)]
        private float radius = 0.4f;
        [UnitConfig("所属碰撞层"), SerializeField] private CollisionLayer layer = CollisionLayer.Unit;
        [UnitConfig("检测掩码"), SerializeField] private CollisionLayer mask =
            CollisionLayer.Unit | CollisionLayer.Projectile | CollisionLayer.Obstacle | CollisionLayer.Trigger;

        private sealed class Baker : Baker<ColliderAuthoring>
        {
            public override void Bake(ColliderAuthoring authoring)
            {
                float2 offset = authoring.offset;
                float2 size = authoring.size;
                if (!math.all(math.isfinite(offset)) || authoring.shape > ColliderShape.Capsule)
                {
                    Debug.LogError("碰撞形状或局部偏移无效。", authoring);
                    return;
                }

                var circle = authoring.shape == ColliderShape.Circle;
                if (circle && (!math.isfinite(authoring.radius) || authoring.radius <= 0f))
                {
                    Debug.LogError("圆形碰撞半径必须为有限正数。", authoring);
                    return;
                }
                if (!circle && (!math.all(math.isfinite(size)) || math.any(size <= 0f)))
                {
                    Debug.LogError("矩形和胶囊的宽高必须为有限正数。", authoring);
                    return;
                }

                AddComponent(GetEntity(TransformUsageFlags.Dynamic), new ColliderComponent
                {
                    Shape = authoring.shape,
                    Offset = offset,
                    Size = circle ? float2.zero : size,
                    Radius = authoring.shape switch
                    {
                        ColliderShape.Circle => authoring.radius,
                        ColliderShape.Capsule => math.cmin(size) * 0.5f,
                        _ => 0f
                    },
                    Layer = (uint)authoring.layer,
                    Mask = (uint)authoring.mask
                });
            }
        }
    }
}
