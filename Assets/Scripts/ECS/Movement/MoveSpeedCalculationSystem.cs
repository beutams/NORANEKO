using Noraneko.ECS.Attributes;
using Noraneko.ECS.BehaviorTrees;
using Noraneko.ECS.Buffs;
using Noraneko.Buffs;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Movement
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateBefore(typeof(BehaviorTreeSystem))]
    [UpdateBefore(typeof(UnitMovementSystem))]
    [UpdateAfter(typeof(BuffMaintenanceSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct MoveSpeedCalculationSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AttributeLimits>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new CalculateMoveSpeed
            {
                Limits = SystemAPI.GetSingleton<AttributeLimits>(),
                Contributions = state.GetBufferLookup<BuffAttributeContribution>(true)
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct CalculateMoveSpeed : IJobEntity
        {
            public AttributeLimits Limits;
            [ReadOnly] public BufferLookup<BuffAttributeContribution> Contributions;

            private void Execute(Entity entity, ref MoveSpeed speed)
            {
                var percent = 0f;
                var flat = 0f;
                if (Contributions.HasBuffer(entity))
                    BuffAttributeUtility.Sum(Contributions[entity], BuffAttributeIds.MoveSpeed, out percent, out flat);
                var raw = speed.BaseUnitsPerSecond * (speed.PercentMultiplier + percent) + speed.FlatBonus + flat;
                speed.FinalUnitsPerSecond = math.isnan(raw)
                    ? Limits.MoveSpeedMin
                    : math.clamp(raw, Limits.MoveSpeedMin, Limits.MoveSpeedMax);
            }
        }
    }
}
