using Noraneko.ECS.BehaviorTrees;
using Noraneko.ECS.Buffs;
using Noraneko.Buffs;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Attributes
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateBefore(typeof(BehaviorTreeSystem))]
    [UpdateAfter(typeof(BuffMaintenanceSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct HealthDefenseCalculationSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AttributeLimits>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new CalculateHealthDefense
            {
                Limits = SystemAPI.GetSingleton<AttributeLimits>(),
                Contributions = state.GetBufferLookup<BuffAttributeContribution>(true)
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct CalculateHealthDefense : IJobEntity
        {
            public AttributeLimits Limits;
            [ReadOnly] public BufferLookup<BuffAttributeContribution> Contributions;

            private void Execute(Entity entity, ref UnitHealthDefense health)
            {
                var maxPercent = 0f;
                var maxFlat = 0f;
                var defensePercent = 0f;
                var defenseFlat = 0f;
                var regenPercent = 0f;
                var regenFlat = 0f;
                if (Contributions.HasBuffer(entity))
                {
                    var buffs = Contributions[entity];
                    BuffAttributeUtility.Sum(buffs, BuffAttributeIds.MaxHealth, out maxPercent, out maxFlat);
                    BuffAttributeUtility.Sum(buffs, BuffAttributeIds.Defense, out defensePercent, out defenseFlat);
                    BuffAttributeUtility.Sum(buffs, BuffAttributeIds.HealthRegen, out regenPercent, out regenFlat);
                }
                health.FinalMaxHealth = Calculate(health.BaseMaxHealth,
                    health.MaxHealthPercentMultiplier + maxPercent, health.MaxHealthFlatBonus + maxFlat,
                    Limits.MaxHealthMin, Limits.MaxHealthMax);
                health.FinalDefense = Calculate(health.BaseDefense,
                    health.DefensePercentMultiplier + defensePercent, health.DefenseFlatBonus + defenseFlat,
                    Limits.DefenseMin, Limits.DefenseMax);
                health.FinalRegenPerSecond = Calculate(health.BaseRegenPerSecond,
                    health.RegenPercentMultiplier + regenPercent, health.RegenFlatBonus + regenFlat,
                    Limits.HealthRegenMin, Limits.HealthRegenMax);

                if (health.InitializeFullHealth != 0)
                {
                    health.CurrentHealth = health.FinalMaxHealth;
                    health.InitializeFullHealth = 0;
                }
                else
                {
                    health.CurrentHealth = math.isnan(health.CurrentHealth)
                        ? 0f : math.clamp(health.CurrentHealth, 0f, health.FinalMaxHealth);
                }
            }

            private static float Calculate(float baseValue, float percent, float flat,
                float minimum, float maximum)
            {
                var raw = baseValue * percent + flat;
                return math.isnan(raw) ? minimum : math.clamp(raw, minimum, maximum);
            }
        }
    }
}
