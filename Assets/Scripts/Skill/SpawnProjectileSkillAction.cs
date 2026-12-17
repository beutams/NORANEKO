using System;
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
    public sealed class SpawnProjectileSkillAction : SkillAction
    {
        public const string TypeId = "spawnProjectile";
        private const int DefinitionIndex = 0;
        private const int SpeedIndex = 0;
        private const int RadiusIndex = 1;
        private const int LifetimeIndex = 2;

        public int projectileDefinitionId;
        public int onHitActionId;
        public float speed = 12;
        public float radius = 0.15f;
        public float lifetime = 4;
        public override string ActionType => TypeId;

        [Preserve]
        public static SkillAction Read(in JsonDeserializationContext<SkillAction> context) =>
            context.DeserializeValue<SpawnProjectileSkillAction>(context.SerializedValue);

        internal override SkillActionParameters Compile()
        {
            if (projectileDefinitionId <= 0 || onHitActionId <= 0 || !float.IsFinite(speed) || speed <= 0 ||
                !float.IsFinite(radius) || radius < 0 || !float.IsFinite(lifetime) || lifetime <= 0)
                throw new FormatException($"投射物动作 {actionId} 的参数无效。");

            var parameters = new SkillActionParameters { NextAction = onHitActionId };
            parameters.Integers.Add(projectileDefinitionId);
            parameters.Scalars.Add(speed);
            parameters.Scalars.Add(radius);
            parameters.Scalars.Add(lifetime);
            return parameters;
        }

        [Preserve, BurstCompile, MonoPInvokeCallback(typeof(SkillActionExecute))]
        public static unsafe void Execute(ref SkillActionParameters parameters, ref SkillActionFrame frame,
            SkillActionRuntime* runtime)
        {
            if (math.lengthsq(frame.Direction) <= 0) return;
            var onHit = frame;
            onHit.ActionIndex = parameters.NextAction;
            runtime->Projectiles->Add(new ProjectileSpawnRequest
            {
                DefinitionId = parameters.Integers[DefinitionIndex],
                Position = frame.Position,
                Direction = frame.Direction,
                Speed = parameters.Scalars[SpeedIndex],
                Radius = parameters.Scalars[RadiusIndex],
                Lifetime = parameters.Scalars[LifetimeIndex],
                OnHit = onHit,
                LevelInstanceId = runtime->LevelInstanceId
            });
        }
    }
}
