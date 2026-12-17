using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.Levels
{
    public enum LevelPhase : byte { Active, Expired }

    public struct LevelRuntimeState : IComponentData
    {
        public int LevelId;
        public int InstanceId;
        public LevelPhase Phase;
        public float RemainingSeconds;
        public int EnemyKillCount;
        public int QuestNodeCompletionCount;
    }

    public struct LevelWorldState : IComponentData
    {
        public BlobAssetReference<MapBlob> Map;
        public int LevelId;
        public int InstanceId;
        public float3 SpawnPosition;
        public float SceneTime;
        public int EnvironmentPresetId;
    }

    public struct LevelGroupState : IBufferElementData
    {
        public int GroupId;
        public float3 Offset;
        public BlobAssetReference<LevelGroupBlob> Definition;
    }
}
