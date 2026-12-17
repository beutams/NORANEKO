using Noraneko.ECS.Quests;
using Noraneko.Levels;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(QuestSimulationSystem))]
    public partial struct LevelRuntimeSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<LevelRuntimeState>();
            state.RequireForUpdate<ServerGameplayEventStream>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var stream = SystemAPI.GetSingletonEntity<ServerGameplayEventStream>();
            var kills = ServerGameplayEvents.ReadEnemyKills(state.EntityManager, stream);
            var completions = ServerGameplayEvents.ReadQuestNodeCompletions(state.EntityManager, stream);
            ref var level = ref SystemAPI.GetSingletonRW<LevelRuntimeState>().ValueRW;
            foreach (var kill in kills)
                if (kill.LevelInstanceId == level.InstanceId && level.EnemyKillCount < int.MaxValue)
                    level.EnemyKillCount++;
            level.QuestNodeCompletionCount += math.min(completions.Length, int.MaxValue - level.QuestNodeCompletionCount);
            if (level.Phase != LevelPhase.Active || level.RemainingSeconds < 0) return;
            level.RemainingSeconds = math.max(0f, level.RemainingSeconds - SystemAPI.Time.DeltaTime);
            if (level.RemainingSeconds == 0) level.Phase = LevelPhase.Expired;
        }
    }
}
