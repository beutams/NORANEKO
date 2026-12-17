using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Properties;

namespace Noraneko.Levels
{
    public enum LevelGroupShapeKind { None, Circle, Box }
    public enum LevelTriggerRepeatMode { Once, Repeat }

    [Serializable, GeneratePropertyBag]
    public struct LevelGroupShape
    {
        public LevelGroupShapeKind kind;
        public float radius;
        public float2 size;

        internal bool IsValid(bool optional)
        {
            return kind switch
            {
                LevelGroupShapeKind.None => optional,
                LevelGroupShapeKind.Circle => math.isfinite(radius) && radius > 0f,
                LevelGroupShapeKind.Box => math.all(math.isfinite(size)) && math.all(size > 0f),
                _ => false
            };
        }
    }

    [Serializable, GeneratePropertyBag]
    public abstract class LevelGroupNodeConfig
    {
        public int id;
        public string type;
        public string name;
        public float3 position;
        public float rotationDegrees;

        public abstract LevelEntryKind Kind { get; }

        protected LevelGroupNodeConfig(string type) => this.type = type;

        public static LevelGroupNodeConfig Create(LevelEntryKind kind)
        {
            return kind switch
            {
                LevelEntryKind.Npc => new NpcNodeConfig(),
                LevelEntryKind.Monster => new MonsterNodeConfig(),
                LevelEntryKind.Mechanism => new MechanismNodeConfig(),
                LevelEntryKind.Trigger => new TriggerNodeConfig(),
                LevelEntryKind.Area => new AreaNodeConfig(),
                LevelEntryKind.Obstacle => new ObstacleNodeConfig(),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
        }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class NpcNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "npc";
        public int npcDefinitionId;
        public int previewPrefabId;
        public List<int> chatIds = new();
        public override LevelEntryKind Kind => LevelEntryKind.Npc;
        public NpcNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class MonsterNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "monster";
        [UnityEngine.Serialization.FormerlySerializedAs("monsterDefinitionId")]
        public int prefabId;
        public override LevelEntryKind Kind => LevelEntryKind.Monster;
        public MonsterNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class MechanismNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "mechanism";
        public int mechanismDefinitionId;
        public int previewPrefabId;
        public override LevelEntryKind Kind => LevelEntryKind.Mechanism;
        public MechanismNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class TriggerNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "trigger";
        public LevelGroupShape shape;
        public string triggerEvent;
        public string targetFilter;
        public LevelTriggerRepeatMode repeatMode;
        public TriggerLogicGraph logic;
        public override LevelEntryKind Kind => LevelEntryKind.Trigger;
        public TriggerNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class AreaNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "area";
        public string areaType;
        public LevelGroupShape shape = new() { kind = LevelGroupShapeKind.Box, size = new float2(1f, 1f), radius = 0.5f };
        public List<int> triggerNodeIds = new();
        public override LevelEntryKind Kind => LevelEntryKind.Area;
        public AreaNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class ObstacleNodeConfig : LevelGroupNodeConfig
    {
        public const string TypeId = "obstacle";
        public int obstacleDefinitionId;
        public int previewPrefabId;
        public bool initiallyEnabled = true;
        public override LevelEntryKind Kind => LevelEntryKind.Obstacle;
        public ObstacleNodeConfig() : base(TypeId) { }
    }
}
