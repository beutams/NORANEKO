using Noraneko.Animations;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Units;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noraneko.ECS.Animations
{
    [DisallowMultipleComponent, RequireComponent(typeof(SpriteRenderer))]
    [AddComponentMenu("Noraneko/Authoring/AnimationAuthoring")]
    [UnitConfig("动画组件")]
    public sealed class AnimationAuthoring : MonoBehaviour
    {
        [UnitConfig("动画集"), Min(1)] public int AnimationSetId = 1;
        [UnitConfig("自动播放")] public bool AutoPlay = true;
        [UnitConfig("默认动画", nameof(AutoPlay), true)] public string DefaultAnimation;
        [UnitConfig("默认朝向")] public Vector2 DefaultFacing = Vector2.down;

        private sealed class Baker : Baker<AnimationAuthoring>
        {
            public override void Bake(AnimationAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.Dynamic);
                FixedString64Bytes initial = default;
                if (authoring.AnimationSetId <= 0 || authoring.AutoPlay &&
                    (string.IsNullOrWhiteSpace(authoring.DefaultAnimation) ||
                     initial.CopyFrom(authoring.DefaultAnimation) != CopyError.None))
                {
                    Debug.LogError("动画集 ID 或自动播放的动画名无效。", authoring);
                    return;
                }
                float2 facing = authoring.DefaultFacing;
                AddComponent(entity, new AnimationComponent
                {
                    AnimationSetId = authoring.AnimationSetId,
                    AnimationName = initial,
                    Sequence = authoring.AutoPlay ? 1u : 0u,
                    Facing = math.normalizesafe(facing, new float2(0, -1)),
                    LastTwoDirectionFacing = facing.x < 0 ? AnimationFacing.Left : AnimationFacing.Right
                });
            }
        }

        [ComponentGet("animation.facing", "animation.facing")]
        public static float2 GetFacing(in AnimationComponent animation) => animation.Facing;

        [ComponentSet("animation.facing", "animation.facing")]
        public static bool SetFacing(ref AnimationComponent animation, float2 value)
        {
            if (!math.all(math.isfinite(value))) return false;
            animation.Facing = math.normalizesafe(value, animation.Facing);
            return true;
        }

        [ComponentGet("animation.name", "animation.name")]
        public static FixedString64Bytes GetName(in AnimationComponent animation) => animation.AnimationName;

        [ComponentGet("animation.time", "animation.time")]
        public static float GetTime(in AnimationComponent animation) => animation.ElapsedSeconds;

        [ComponentGet("animation.length", "animation.length")]
        public static float GetLength(in AnimationComponent animation) => animation.CurrentClipLength;

        [ComponentGet("animation.finished", "animation.finished")]
        public static bool IsFinished(in AnimationComponent animation) => animation.Finished != 0;

        [ComponentSet("animation.setName", "animation.setName")]
        public static bool SetName(ref AnimationComponent animation, FixedString64Bytes value) =>
            !value.IsEmpty && (animation.AnimationName.Equals(value) || Play(ref animation, value));

        [ComponentSet("animation.play", "animation.play")]
        public static bool Play(ref AnimationComponent animation, FixedString64Bytes value)
        {
            if (value.IsEmpty) return false;
            animation.AnimationName = value;
            if (++animation.Sequence == 0) animation.Sequence = 1;
            animation.ElapsedSeconds = 0;
            animation.CurrentClipLength = 0;
            animation.Finished = 0;
            return true;
        }
    }

    public struct AnimationComponent : IComponentData
    {
        public int AnimationSetId;
        public float2 Facing;
        public FixedString64Bytes AnimationName;
        public uint Sequence;
        public FixedString64Bytes PlayingAnimationName;
        public uint PlayingSequence;
        public float ElapsedSeconds;
        public float CurrentClipLength;
        public AnimationFacing LastTwoDirectionFacing;
        public byte Finished;
    }

    public struct AnimationSampleComponent : IComponentData
    {
        public int TrackId;
        public int SpriteIndex;
        public byte FlipX;
        public uint Revision;
        public uint AppliedRevision;
        public int AppliedSortingOrder;
    }
}
