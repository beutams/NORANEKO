using System;
using Noraneko.ECS;
using Noraneko.Expressions;
using Noraneko.Skills;
using Unity.Burst;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.Buffs
{
    public enum BuffModifyKind : byte { Attribute, IntervalEvent, EventReaction }

    public struct BuffDatabaseBlob
    {
        public BlobArray<BuffDefinitionBlob> Buffs;
        public BlobArray<BuffModifyBlob> Modifies;
        internal BlobArray<ExpressionProgramBlob> Conditions;
    }

    public struct BuffDefinitionBlob
    {
        public int BuffId;
        public int DurationTicks;
        public int MaxStacks;
        public BuffStackRule StackRule;
        public int ModifyStart;
        public int ModifyCount;
    }

    public struct BuffModifyBlob
    {
        public int ModifyId;
        public BuffModifyKind Kind;
        public ulong AttributeId;
        public float PercentBonus;
        public float FlatBonus;
        public int IntervalTicks;
        public int SkillId;
        public CombatEventType EventType;
        public CombatEventRole Role;
        public int Condition;
        public float Probability;
        public int CooldownTicks;
        public int MaxTriggerCount;
    }

    public struct BuffStaticData : IComponentData
    {
        public BlobAssetReference<BuffDatabaseBlob> Database;
        public NativeArray<FunctionPointer<ExpressionFunction>> Functions;
    }

    public static class BuffKey
    {
        public static ulong Hash(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Buff 属性或事件键不能为空。");
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            var hash = offset;
            foreach (var b in Encoding.UTF8.GetBytes(text)) hash = (hash ^ b) * prime;
            return hash;
        }
    }

    public static class BuffAttributeIds
    {
        public const ulong MoveSpeed = 2231113346494781525UL;
        public const ulong AttackPower = 9372916083591704330UL;
        public const ulong MaxHealth = 17198185754884738275UL;
        public const ulong Defense = 15090819196961219932UL;
        public const ulong HealthRegen = 6420936937891833308UL;
    }

    public static class BuffDatabase
    {
        public static BlobAssetReference<BuffDatabaseBlob> Build(IEnumerable<Buff> rows,
            ref SkillDatabaseBlob skills, CombatExpressionBuilder expressions)
        {
            var definitions = rows.OrderBy(row => row.Id).ToArray();
            var records = new List<BuffModifyBlob>();
            var keys = new Dictionary<ulong, string>();
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<BuffDatabaseBlob>();
            var entries = builder.Allocate(ref root.Buffs, definitions.Length);
            for (var i = 0; i < definitions.Length; i++)
            {
                var row = definitions[i];
                if (i > 0 && definitions[i - 1].Id == row.Id) throw new FormatException($"Buff ID 重复：{row.Id}。");
                if (!Enum.TryParse<BuffStackRule>(row.stackRule, true, out var rule)) throw new FormatException($"Buff {row.Id} 的叠层规则无效。");
                var usedIds = new HashSet<int>();
                entries[i] = new BuffDefinitionBlob
                {
                    BuffId = row.Id, DurationTicks = row.durationTicks, MaxStacks = row.maxStacks,
                    StackRule = rule, ModifyStart = records.Count, ModifyCount = row.modifies.Count
                };
                foreach (var modify in row.modifies)
                {
                    if (modify == null || modify.modifyId <= 0 || !usedIds.Add(modify.modifyId))
                        throw new FormatException($"Buff {row.Id} 的 Modify ID 无效或重复。");
                    var record = new BuffModifyBlob { ModifyId = modify.modifyId };
                    switch (modify)
                    {
                        case AttributeModify attribute:
                            record.Kind = BuffModifyKind.Attribute;
                            record.AttributeId = Register(attribute.attribute, keys);
                            if (!math.isfinite(attribute.percentBonus) || !math.isfinite(attribute.flatBonus))
                                throw new FormatException($"Buff {row.Id} 的属性加成必须是有限数值。");
                            record.PercentBonus = attribute.percentBonus;
                            record.FlatBonus = attribute.flatBonus;
                            break;
                        case IntervalEventModify interval:
                            if (interval.intervalTicks <= 0)
                                throw new FormatException($"Buff {row.Id} 的触发间隔必须大于零。");
                            record.Kind = BuffModifyKind.IntervalEvent;
                            record.SkillId = interval.skillId;
                            record.IntervalTicks = interval.intervalTicks;
                            record.Condition = -1;
                            record.Probability = 1f;
                            break;
                        case EventReactionModify reaction:
                            record.Kind = BuffModifyKind.EventReaction;
                            record.SkillId = reaction.skillId;
                            if (!Enum.TryParse(reaction.eventType, true, out record.EventType) ||
                                !Enum.IsDefined(typeof(CombatEventType), record.EventType) ||
                                record.EventType == CombatEventType.None)
                                throw new FormatException($"Buff {row.Id} 的事件类型无效。");
                            if (record.EventType == CombatEventType.Move) record.Role = CombatEventRole.Source;
                            else if (!Enum.TryParse(reaction.ownerRole, true, out record.Role) ||
                                     !Enum.IsDefined(typeof(CombatEventRole), record.Role))
                                throw new FormatException($"Buff {row.Id} 的监听身份无效。");
                            if (!math.isfinite(reaction.probability) || reaction.probability < 0 ||
                                reaction.probability > 1 || reaction.cooldownTicks < 0 || reaction.maxTriggerCount < 0)
                                throw new FormatException($"Buff {row.Id} 的概率、冷却或次数无效。");
                            record.Condition = expressions.Append(reaction.condition, ExpressionValueKind.Bool);
                            record.Probability = reaction.probability;
                            record.CooldownTicks = reaction.cooldownTicks;
                            record.MaxTriggerCount = reaction.maxTriggerCount;
                            break;
                        default: throw new FormatException($"Buff {row.Id} 含有未知 Modify 类型。");
                    }
                    if (record.Kind != BuffModifyKind.Attribute &&
                        !SkillDatabase.TryFind(ref skills, record.SkillId, out _))
                        throw new FormatException($"Buff {row.Id} 的 Modify {record.ModifyId} 引用无效 Skill {record.SkillId}。");
                    records.Add(record);
                }
            }
            var output = builder.Allocate(ref root.Modifies, records.Count);
            for (var i = 0; i < records.Count; i++) output[i] = records[i];
            expressions.Write(builder, ref root.Conditions);
            return builder.CreateBlobAssetReference<BuffDatabaseBlob>(Allocator.Persistent);
        }

        private static ulong Register(string key, Dictionary<ulong, string> known)
        {
            var hash = BuffKey.Hash(key);
            if (known.TryGetValue(hash, out var previous) && previous != key)
                throw new FormatException($"Buff 键哈希碰撞：{previous} / {key}。");
            known[hash] = key;
            return hash;
        }

        public static int Find(ref BuffDatabaseBlob database, int buffId)
        {
            var low = 0;
            var high = database.Buffs.Length - 1;
            while (low <= high)
            {
                var middle = (low + high) >> 1;
                var found = database.Buffs[middle].BuffId;
                if (found == buffId) return middle;
                if (found < buffId) low = middle + 1;
                else high = middle - 1;
            }
            return -1;
        }
    }
}
