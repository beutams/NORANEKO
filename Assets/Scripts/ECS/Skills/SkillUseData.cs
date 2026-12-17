using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.Skills
{
    [InternalBufferCapacity(2)]
    public struct SkillUseRequest : IBufferElementData
    {
        public int SkillId;
        public Entity Target;
        public float3 Direction;
    }

    public struct SkillUseContext : IComponentData
    {
        public int SkillId;
        public int SubgraphId;
        public Entity Target;
        public float3 Direction;
        public byte Pending;
    }

    [InternalBufferCapacity(0)]
    public struct SkillCastCommand : IBufferElementData
    {
        public int SkillId;
        public int Sequence;
        public ECS.CombatEventContext Event;
        public float3 Direction;
    }

    public static class SkillUseUtility
    {
        public static void Request(DynamicBuffer<SkillUseRequest> requests, int skillId,
            Entity target, float3 direction)
        {
            if (skillId <= 0) return;
            requests.Add(new SkillUseRequest { SkillId = skillId, Target = target, Direction = direction });
        }
    }
}
