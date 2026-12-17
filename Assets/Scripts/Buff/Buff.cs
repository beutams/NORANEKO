using System;
using Noraneko.Expressions;
using System.Collections.Generic;
using System.Linq;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Buffs
{
    [GeneratePropertyBag]
    public sealed class Buff : DataRowBase
    {
        public const string AssetName = "Assets/Settings/Buffs.txt";
        private static readonly JsonSerializationParameters Json = new()
        {
            DisableSerializedReferences = true,
            UserDefinedAdapters = new List<IJsonAdapter> { new ModifyAdapter() }
        };

        public int buffId;
        public int durationTicks;
        public int maxStacks;
        public string stackRule;
        public List<BuffModify> modifies;
        public override int Id => buffId;

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            if (!JsonSerialization.TryFromJson<Buff>(dataRowString, out var row, out var result, Json) || row == null)
            {
                Debug.LogError(result.Exceptions.Concat(result.Errors).FirstOrDefault().Payload?.ToString() ?? "Buff JSON 无法解析。");
                return false;
            }
            if (row.buffId <= 0 || row.durationTicks <= 0 || row.maxStacks <= 0 ||
                row.modifies == null || !Enum.TryParse<BuffStackRule>(row.stackRule, true, out _)) return false;
            buffId = row.buffId;
            durationTicks = row.durationTicks;
            maxStacks = row.maxStacks;
            stackRule = row.stackRule;
            modifies = row.modifies;
            return true;
        }

        private sealed class ModifyAdapter : IJsonAdapter<BuffModify>
        {
            public void Serialize(in JsonSerializationContext<BuffModify> context, BuffModify value) =>
                context.Writer.WriteValueLiteral(JsonUtility.ToJson(value));

            public BuffModify Deserialize(in JsonDeserializationContext<BuffModify> context)
            {
                var view = context.SerializedValue.AsObjectView();
                if (!view.TryGetValueAsString("modifyType", out var type))
                    throw new FormatException("BuffModify 缺少 modifyType。");
                return type switch
                {
                    "attribute" => context.DeserializeValue<AttributeModify>(context.SerializedValue),
                    "intervalEvent" => context.DeserializeValue<IntervalEventModify>(context.SerializedValue),
                    "eventReaction" => context.DeserializeValue<EventReactionModify>(context.SerializedValue),
                    _ => throw new FormatException($"未知 BuffModify 类型：{type}。")
                };
            }
        }
    }

    public enum BuffStackRule : byte { Refresh = 0, Independent = 1, Replace = 2 }

    [Serializable, GeneratePropertyBag]
    public abstract class BuffModify
    {
        public int modifyId;
        public string modifyType;
    }

    [Serializable, GeneratePropertyBag]
    public sealed class AttributeModify : BuffModify
    {
        public string attribute;
        public float percentBonus;
        public float flatBonus;
    }

    [Serializable, GeneratePropertyBag]
    public sealed class IntervalEventModify : BuffModify
    {
        public int intervalTicks;
        public int skillId;
    }

    [Serializable, GeneratePropertyBag]
    public sealed class EventReactionModify : BuffModify
    {
        public string eventType;
        public string ownerRole;
        public ExpressionConfig condition;
        public float probability = 1f;
        public int cooldownTicks;
        public int maxTriggerCount;
        public int skillId;
    }
}
