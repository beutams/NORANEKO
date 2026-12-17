using Noraneko.ECS.BehaviorTrees;
using Noraneko.Skills;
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
    [UpdateBefore(typeof(SkillSimulationSystem))]
    [UpdateAfter(typeof(BuffMaintenanceSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct AttackPowerCalculationSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AttributeLimits>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new CalculateAttackPower
            {
                Minimum = SystemAPI.GetSingleton<AttributeLimits>().AttackPowerMin,
                Maximum = SystemAPI.GetSingleton<AttributeLimits>().AttackPowerMax,
                Contributions = state.GetBufferLookup<BuffAttributeContribution>(true)
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct CalculateAttackPower : IJobEntity
        {
            public float Minimum;
            public float Maximum;
            [ReadOnly] public BufferLookup<BuffAttributeContribution> Contributions;

            private void Execute(Entity entity, ref UnitAttackPower attackPower)
            {
                var percent = 0f;
                var flat = 0f;
                if (Contributions.HasBuffer(entity))
                    BuffAttributeUtility.Sum(Contributions[entity], BuffAttributeIds.AttackPower, out percent, out flat);
                var raw = attackPower.BaseAttackPower * (attackPower.PercentMultiplier + percent) + attackPower.FlatBonus + flat;
                attackPower.FinalAttackPower = math.isnan(raw) ? Minimum : math.clamp(raw, Minimum, Maximum);
            }
        }
    }
}
