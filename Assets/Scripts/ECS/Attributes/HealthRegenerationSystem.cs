using Noraneko.ECS.BehaviorTrees;
using Noraneko.Skills;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Attributes
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(HealthDefenseCalculationSystem))]
    [UpdateBefore(typeof(BehaviorTreeSystem))]
    [UpdateBefore(typeof(SkillSimulationSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct HealthRegenerationSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new RegenerateHealth
            {
                DeltaTime = SystemAPI.Time.DeltaTime
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct RegenerateHealth : IJobEntity
        {
            public float DeltaTime;

            private void Execute(ref UnitHealthDefense health)
            {
                if (health.IsDead != 0 || health.CurrentHealth <= 0f || health.CurrentHealth >= health.FinalMaxHealth ||
                    health.FinalRegenPerSecond <= 0f || DeltaTime <= 0f || !math.isfinite(DeltaTime)) return;

                health.CurrentHealth = math.min(health.FinalMaxHealth,
                    health.CurrentHealth + health.FinalRegenPerSecond * DeltaTime);
            }
        }
    }
}
