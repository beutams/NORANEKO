using Noraneko.Buffs;
using Unity.Entities;

namespace Noraneko.ECS.Buffs
{
    public struct BuffClock : IComponentData
    {
        public uint Tick;
        public int NextInstanceId;
    }

    public struct BuffInstance : IBufferElementData
    {
        public int InstanceId;
        public int BuffId;
        public int DefinitionIndex;
        public Entity Source;
        public int StackCount;
    }

    public struct BuffStackExpiry : IBufferElementData
    {
        public int InstanceId;
        public uint ExpiryTick;
        public ulong ChainId;
        public byte Depth;
        public bool CanTriggerEvent;
    }

    public struct BuffIntervalState : IBufferElementData
    {
        public int InstanceId;
        public int ModifyIndex;
        public uint NextTick;
    }

    public struct BuffAttributeContribution : IBufferElementData
    {
        public ulong AttributeId;
        public int BuffInstanceId;
        public int ModifyId;
        public int StackCount;
        public float PercentBonus;
        public float FlatBonus;
    }

    public enum BuffOperationKind : byte { Add, Remove, RemoveStacks }

    public struct BuffOperationRequest : IComponentData
    {
        public Entity Target;
        public Entity Source;
        public int BuffId;
        public BuffOperationKind Kind;
        public int Stacks;
        public bool CanTriggerEvent;
        public CombatEventContext Event;
    }

    public static class BuffRequestUtility
    {
        public static Entity Publish(EntityManager manager, in BuffOperationRequest request)
        {
            var entity = manager.CreateEntity(typeof(BuffOperationRequest));
            manager.SetComponentData(entity, request);
            return entity;
        }

        public static Entity Record(EntityCommandBuffer.ParallelWriter writer, int sortKey,
            in BuffOperationRequest request)
        {
            var entity = writer.CreateEntity(sortKey);
            writer.AddComponent(sortKey, entity, request);
            return entity;
        }
    }

    public static class BuffStateUtility
    {
        public static int Find(DynamicBuffer<BuffInstance> instances, int buffId, Entity source,
            bool anySource = false)
        {
            for (var i = 0; i < instances.Length; i++)
                if (instances[i].BuffId == buffId && (anySource || instances[i].Source == source))
                    return i;
            return -1;
        }

        public static uint RemainingTicks(DynamicBuffer<BuffStackExpiry> stacks, int instanceId, uint currentTick)
        {
            var latest = currentTick;
            foreach (var stack in stacks)
                if (stack.InstanceId == instanceId && stack.ExpiryTick > latest) latest = stack.ExpiryTick;
            return latest - currentTick;
        }
    }

    public static class BuffAttributeUtility
    {
        public static void Sum(DynamicBuffer<BuffAttributeContribution> contributions, ulong attributeId,
            out float percentBonus, out float flatBonus)
        {
            percentBonus = 0;
            flatBonus = 0;
            var low = 0;
            var high = contributions.Length;
            while (low < high)
            {
                var middle = (low + high) >> 1;
                if (contributions[middle].AttributeId < attributeId) low = middle + 1;
                else high = middle;
            }
            while (low < contributions.Length && contributions[low].AttributeId == attributeId)
            {
                var item = contributions[low++];
                percentBonus += item.PercentBonus * item.StackCount;
                flatBonus += item.FlatBonus * item.StackCount;
            }
        }
    }
}
