using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.Skills
{
    public struct SkillCastRequest : IComponentData
    {
        public int SkillId;
        public int Sequence;
        public Entity Caster;
        public ECS.CombatEventContext Event;
        public float3 Direction;
        // Only committed death reactions may run after their owner has been recycled.
        public SkillTargetSnapshot DeathSnapshot;
    }

    // The two buffers on this singleton contain only the current skill tick's requests.
    public struct SkillEffectRequestStream : IComponentData { }

    [InternalBufferCapacity(0)]
    public struct ProjectileSpawnRequest : IBufferElementData
    {
        public int DefinitionId;
        public float3 Position;
        public float3 Direction;
        public float Speed;
        public float Radius;
        public float Lifetime;
        public SkillActionFrame OnHit;
        public int LevelInstanceId;
    }

    [InternalBufferCapacity(0)]
    public struct DamageRequest : IBufferElementData
    {
        public Entity Caster;
        public Entity Target;
        public float Amount;
        public bool CanTriggerEvent;
        public ECS.CombatEventContext Event;
        public int LevelInstanceId;
    }
}
