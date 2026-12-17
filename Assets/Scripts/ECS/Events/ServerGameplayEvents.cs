using Unity.Entities;

namespace Noraneko.ECS
{
    public static class ServerGameplayEvents
    {
        public static void Publish(EntityManager manager, Entity stream, EnemyKilled value) =>
            manager.GetBuffer<EnemyKilled>(stream).Add(value);

        public static void Publish(EntityManager manager, Entity stream, QuestNodeCompleted value) =>
            manager.GetBuffer<QuestNodeCompleted>(stream).Add(value);

        public static DynamicBuffer<EnemyKilled> ReadEnemyKills(EntityManager manager, Entity stream) =>
            manager.GetBuffer<EnemyKilled>(stream, true);

        public static DynamicBuffer<QuestNodeCompleted> ReadQuestNodeCompletions(EntityManager manager, Entity stream) =>
            manager.GetBuffer<QuestNodeCompleted>(stream, true);
    }
}
