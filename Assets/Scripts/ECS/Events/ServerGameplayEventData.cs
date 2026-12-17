using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS
{
    public struct EnemyKilled : IBufferElementData
    {
        public int LevelInstanceId;
        public int GroupId;
        public int PrefabId;
        public Entity Killer;
    }

    public struct QuestNodeCompleted : IBufferElementData
    {
        public int QuestId;
        public FixedString64Bytes NodeId;
    }

    public struct ServerGameplayEventStream : IComponentData { }
}
