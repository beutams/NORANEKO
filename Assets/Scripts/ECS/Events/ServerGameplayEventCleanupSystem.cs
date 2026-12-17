using Unity.Entities;

namespace Noraneko.ECS
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(LevelRuntimeSystem))]
    [UpdateBefore(typeof(GameplayPostProcessingSystemGroup))]
    public partial struct ServerGameplayEventCleanupSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            var stream = state.EntityManager.CreateEntity(typeof(ServerGameplayEventStream),
                typeof(EnemyKilled), typeof(QuestNodeCompleted));
            state.EntityManager.SetName(stream, "Server Gameplay Events");
        }

        public void OnUpdate(ref SystemState state)
        {
            var stream = SystemAPI.GetSingletonEntity<ServerGameplayEventStream>();
            state.EntityManager.GetBuffer<EnemyKilled>(stream).Clear();
            state.EntityManager.GetBuffer<QuestNodeCompleted>(stream).Clear();
        }
    }
}
