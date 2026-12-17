using System;
using Noraneko.Expressions;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.Skills
{
    public struct SkillDatabaseBlob
    {
        public BlobArray<SkillEntry> Skills;
        public BlobArray<SkillActionRecord> Actions;
        internal BlobArray<ExpressionProgramBlob> Expressions;
    }

    public struct SkillEntry
    {
        public int SkillId;
        public int StateScriptGraphId;
        public int EntryAction;
    }

    public struct SkillActionRecord
    {
        public int HandlerId;
        public int AmountExpression;
        public SkillActionParameters Parameters;
    }

    public static class SkillDatabase
    {
        public static BlobAssetReference<SkillDatabaseBlob> Build(IEnumerable<Skill> definitions,
            CombatExpressionBuilder expressions = null)
        {
            expressions ??= new CombatExpressionBuilder();
            var skills = definitions.OrderBy(skill => skill.Id).ToArray();
            var records = new List<SkillActionRecord>();
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<SkillDatabaseBlob>();
            var entries = builder.Allocate(ref root.Skills, skills.Length);

            for (var skillIndex = 0; skillIndex < skills.Length; skillIndex++)
            {
                var skill = skills[skillIndex];
                if (skillIndex > 0 && skills[skillIndex - 1].Id == skill.Id)
                    throw new FormatException($"技能 ID 重复：{skill.Id}。");
                var actions = skill.actions;
                var localIndices = new Dictionary<int, int>();
                for (var i = 0; i < actions.Count; i++)
                {
                    var action = actions[i];
                    if (action == null || action.actionId <= 0 || !localIndices.TryAdd(action.actionId, i))
                        throw new FormatException($"技能 {skill.Id} 的动作 ID 无效或重复。");
                }

                var offset = records.Count;
                int Resolve(int id)
                {
                    if (!localIndices.TryGetValue(id, out var index))
                        throw new FormatException($"技能 {skill.Id} 引用了不存在的动作 {id}。");
                    return offset + index;
                }

                entries[skillIndex] = new SkillEntry
                {
                    SkillId = skill.Id,
                    StateScriptGraphId = skill.stateScriptGraphId,
                    EntryAction = Resolve(skill.entryActionId)
                };
                foreach (var action in actions)
                {
                    var parameters = action.Compile();
                    parameters.NextAction = parameters.NextAction > 0 ? Resolve(parameters.NextAction) : -1;
                    records.Add(new SkillActionRecord
                    {
                        HandlerId = SkillActionHandler.Find(action.ActionType).Index,
                        AmountExpression = action is DamageSkillAction damage
                            ? expressions.Append(damage.amountExpression, ExpressionValueKind.Float) : -1,
                        Parameters = parameters
                    });
                }

                ValidateChains(records, offset, actions.Count, skill.Id);
            }

            var output = builder.Allocate(ref root.Actions, records.Count);
            for (var i = 0; i < records.Count; i++) output[i] = records[i];
            expressions.Write(builder, ref root.Expressions);
            return builder.CreateBlobAssetReference<SkillDatabaseBlob>(Allocator.Persistent);
        }

        private static void ValidateChains(List<SkillActionRecord> records, int offset, int count, int skillId)
        {
            var visited = new byte[count];
            for (var i = offset; i < offset + count; i++)
            {
                var cursor = i;
                while (cursor >= 0 && visited[cursor - offset] == 0)
                {
                    visited[cursor - offset] = 1;
                    cursor = records[cursor].Parameters.NextAction;
                }
                if (cursor >= 0 && visited[cursor - offset] == 1)
                    throw new FormatException($"技能 {skillId} 含有循环动作引用。");
                cursor = i;
                while (cursor >= 0 && visited[cursor - offset] == 1)
                {
                    visited[cursor - offset] = 2;
                    cursor = records[cursor].Parameters.NextAction;
                }
            }
        }

        public static bool TryFind(ref SkillDatabaseBlob database, int skillId, out int entryAction)
        {
            var min = 0;
            var max = database.Skills.Length - 1;
            while (min <= max)
            {
                var middle = min + (max - min) / 2;
                var entry = database.Skills[middle];
                if (entry.SkillId == skillId)
                {
                    entryAction = entry.EntryAction;
                    return true;
                }
                if (entry.SkillId < skillId) min = middle + 1;
                else max = middle - 1;
            }
            entryAction = -1;
            return false;
        }

        public static bool TryFindSubgraph(ref SkillDatabaseBlob database, int skillId, out int graphId)
        {
            var min = 0;
            var max = database.Skills.Length - 1;
            while (min <= max)
            {
                var middle = min + (max - min) / 2;
                var entry = database.Skills[middle];
                if (entry.SkillId == skillId)
                {
                    graphId = entry.StateScriptGraphId;
                    return graphId > 0;
                }
                if (entry.SkillId < skillId) min = middle + 1;
                else max = middle - 1;
            }
            graphId = 0;
            return false;
        }
    }
}
