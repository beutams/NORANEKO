using System;
using Noraneko.ECS.UnitQuery;
using Noraneko.StaticFunctions;
using AOT;
using Unity.Burst;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine.Scripting;

namespace Noraneko.Skills
{
    [Serializable, GeneratePropertyBag, Preserve, BurstCompile, SkillActionType(TypeId)]
    [StaticFunction("skill.execute", TypeId, "Execute")]
    public sealed class AreaSearchSkillAction : SkillAction
    {
        public const string TypeId = "areaSearch";
        private const int FilterIndex = 0;
        private const int RadiusIndex = 0;

        public float radius;
        public int targetFilter;
        public int perTargetActionId;
        public override string ActionType => TypeId;

        [Preserve]
        public static SkillAction Read(in JsonDeserializationContext<SkillAction> context) =>
            context.DeserializeValue<AreaSearchSkillAction>(context.SerializedValue);

        internal override SkillActionParameters Compile()
        {
            if (!float.IsFinite(radius) || radius <= 0 || perTargetActionId <= 0 ||
                targetFilter < (int)SkillTargetFilter.Any || targetFilter > (int)SkillTargetFilter.Ally)
                throw new FormatException($"范围搜索动作 {actionId} 的参数无效。");

            var parameters = new SkillActionParameters { NextAction = perTargetActionId };
            parameters.Integers.Add(targetFilter);
            parameters.Scalars.Add(radius);
            return parameters;
        }

        [Preserve, BurstCompile, MonoPInvokeCallback(typeof(SkillActionExecute))]
        public static unsafe void Execute(ref SkillActionParameters parameters, ref SkillActionFrame frame,
            SkillActionRuntime* runtime)
        {
            if (parameters.NextAction < 0 || !math.all(math.isfinite(frame.Position))) return;

            UnitQueryUtility.QueryCircleRaw(in runtime->Units, UnitQuerySet.All,
                frame.Position.xy, parameters.Scalars[RadiusIndex], runtime->SearchResults);
            var filter = (SkillTargetFilter)parameters.Integers[FilterIndex];
            for (var i = 0; i < runtime->SearchResults->Length; i++)
            {
                var unit = (*runtime->SearchResults)[i];
                if (!runtime->TryGetTarget(unit, out var target) || target.CurrentHealth <= 0 ||
                    !MatchesFilter(filter, frame.CasterKind, target.Kind)) continue;

                var next = frame;
                next.ActionIndex = parameters.NextAction;
                next.Target = unit;
                next.Position = target.Position;
                runtime->EnqueueNext(in next);
                if (runtime->Overflow != 0) return;
            }
        }

        private static bool MatchesFilter(SkillTargetFilter filter, UnitIdentityKind caster, UnitIdentityKind candidate)
        {
            if (filter == SkillTargetFilter.Any) return true;
            if (caster == UnitIdentityKind.Normal || candidate == UnitIdentityKind.Normal) return false;

            // Player and Friend share a side. Enemy is relative to the caster.
            var opposed = (caster == UnitIdentityKind.Enemy) != (candidate == UnitIdentityKind.Enemy);
            return filter == SkillTargetFilter.Enemy ? opposed : !opposed;
        }
    }
}
