using System;
using UnityEngine;

namespace Noraneko.Quests
{
    [Serializable]
    public class QuestNodeConfig
    {
        public const string BasicType = "basic";
        public const string BasicInputPort = "in";
        public const string BasicOutputPort = "out";

        public string id;
        public string type;
        public string title;
        public string note;
        public Vector2 position;
        public int enemyKillCount;
        [UnityEngine.Serialization.FormerlySerializedAs("monsterDefinitionId")]
        public int prefabId;
        public int levelGroupId;

        public virtual bool HasInputPort(string portId) => portId == BasicInputPort;
        public virtual bool HasOutputPort(string portId) => portId == BasicOutputPort;
    }
}
