using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Skills
{
    [Serializable, GeneratePropertyBag]
    public sealed class Skill : DataRowBase
    {
        public const string AssetName = "Assets/Settings/Skills.txt";
        private static readonly JsonSerializationParameters Json = new()
        {
            DisableSerializedReferences = true,
            UserDefinedAdapters = new List<IJsonAdapter> { new ActionJsonAdapter() }
        };

        public int skillId;
        public int stateScriptGraphId;
        public int entryActionId;
        [SerializeReference]
        public List<SkillAction> actions;

        public override int Id => skillId;

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            if (!JsonSerialization.TryFromJson<Skill>(dataRowString, out var row, out var result, Json) ||
                row == null)
            {
                Debug.LogError(result.Exceptions.Concat(result.Errors).FirstOrDefault().Payload?.ToString() ??
                    "技能 JSON 无法解析。");
                return false;
            }
            if (row.skillId <= 0 || row.stateScriptGraphId < 0 || row.entryActionId <= 0 ||
                row.actions == null || row.actions.Count == 0)
                return false;
            skillId = row.skillId;
            stateScriptGraphId = row.stateScriptGraphId;
            entryActionId = row.entryActionId;
            actions = row.actions;
            return true;
        }

        public string ToJson()
        {
            var encoded = (actions ?? new List<SkillAction>()).Select(action =>
            {
                if (action == null) throw new FormatException($"技能 {skillId} 包含空动作。");
                var body = JsonUtility.ToJson(action);
                return "{\"actionType\":\"" + action.ActionType + "\"," + body.Substring(1);
            });
            return "{\"skillId\":" + skillId + ",\"stateScriptGraphId\":" + stateScriptGraphId +
                   ",\"entryActionId\":" + entryActionId + ",\"actions\":[" +
                   string.Join(",", encoded) + "]}";
        }

        private sealed class ActionJsonAdapter : IJsonAdapter<SkillAction>
        {
            public void Serialize(in JsonSerializationContext<SkillAction> context, SkillAction value) =>
                context.Writer.WriteValueLiteral(JsonUtility.ToJson(value));

            public SkillAction Deserialize(in JsonDeserializationContext<SkillAction> context)
            {
                var view = context.SerializedValue;
                if (!view.AsObjectView().TryGetValueAsString("actionType", out var type))
                    throw new FormatException("SkillAction 缺少 actionType。");
                return SkillActionHandler.Find(type).Read(context);
            }
        }
    }
}
