using System;
using Noraneko.StaticFunctions;
using AOT;
using Unity.Burst;
using Unity.Entities;
using Noraneko.Expressions;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine.Scripting;

namespace Noraneko.Skills
{
    public enum DamageTargetSource : byte { ActionTarget, EventSource, EventTarget, Self }

    [Serializable, GeneratePropertyBag, Preserve, BurstCompile, SkillActionType(TypeId)]
    [StaticFunction("skill.execute", TypeId, "Execute")]
    public sealed class DamageSkillAction : SkillAction
    {
        public const string TypeId = "damage";
        private const int AmountIndex = 0;
        public float amount;
        public ExpressionConfig amountExpression;
        public DamageTargetSource targetSource;
        public bool canTriggerEvent = true;
        public override string ActionType => TypeId;

        [Preserve]
        public static SkillAction Read(in JsonDeserializationContext<SkillAction> context) =>
            context.DeserializeValue<DamageSkillAction>(context.SerializedValue);

        internal override SkillActionParameters Compile()
        {
            if (!Enum.IsDefined(typeof(DamageTargetSource), targetSource))
                throw new FormatException($"伤害动作 {actionId} 的目标类型无效。");
            if (!float.IsFinite(amount) || amount < 0)
                throw new FormatException($"伤害动作 {actionId} 的伤害数值无效。");

            var parameters = new SkillActionParameters();
            parameters.Scalars.Add(amount);
            parameters.Integers.Add((int)targetSource);
            parameters.Integers.Add(canTriggerEvent ? 1 : 0);
            return parameters;
        }

        [Preserve, BurstCompile, MonoPInvokeCallback(typeof(SkillActionExecute))]
        public static unsafe void Execute(ref SkillActionParameters parameters, ref SkillActionFrame frame,
            SkillActionRuntime* runtime)
        {
            var target = (DamageTargetSource)parameters.Integers[0] switch
            {
                DamageTargetSource.EventSource => frame.Event.Source,
                DamageTargetSource.EventTarget => frame.Event.Target,
                DamageTargetSource.Self => frame.Caster,
                _ => frame.Target
            };
            if (target != Entity.Null && parameters.Scalars[AmountIndex] > 0 &&
                runtime->TryGetTarget(target, out var snapshot) && snapshot.CurrentHealth > 0f)
                runtime->Damage->Add(new DamageRequest
                {
                    Caster = frame.Caster,
                    Target = target,
                    CanTriggerEvent = parameters.Integers[1] != 0,
                    Event = frame.Event,
                    Amount = parameters.Scalars[AmountIndex],
                    LevelInstanceId = runtime->LevelInstanceId
                });
        }
    }
}
