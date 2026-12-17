using Noraneko.Expressions;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Skills;
using Noraneko.StateScripts;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.StateScripts
{
    public enum StateScriptFault : byte { None, PulseLimit, MissingGraph, InvalidSubgraph }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(StateScriptAuthoring))]
    public sealed class StateScriptAuthoring : MonoBehaviour
    {
        private sealed class Baker : Baker<StateScriptAuthoring>
        {
            public override void Bake(StateScriptAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);
                var guid = string.Empty;
#if UNITY_EDITOR
                var path = UnityEditor.AssetDatabase.GetAssetPath(authoring.gameObject);
                if (string.IsNullOrEmpty(path))
                    path = UnityEditor.PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(authoring.gameObject);
                if (string.IsNullOrEmpty(path))
                {
                    var source = UnityEditor.PrefabUtility.GetCorrespondingObjectFromSource(authoring.gameObject);
                    path = UnityEditor.AssetDatabase.GetAssetPath(source);
                }
                guid = UnityEditor.AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid))
                    Debug.LogError("StateScriptAuthoring 必须位于有资源 GUID 的单位 Prefab 上。", authoring);
                else guid = guid.ToLowerInvariant();
#endif
                AddComponent(entity, new StateScriptUnit
                {
                    PrefabGuid = new FixedString64Bytes(guid)
                });
                AddBuffer<StateScriptEntry>(entity);
                AddBuffer<StateScriptNodeState>(entity);
                AddBuffer<StateScriptSwitchRequest>(entity);
                AddBuffer<StateScriptPulse>(entity);
                AddComponent<SkillUseContext>(entity);
                AddBuffer<SkillUseRequest>(entity);
                AddBuffer<SkillCastCommand>(entity);
                AddBuffer<UnitEventListener>(entity);
                AddBuffer<StateScriptEvent>(entity);
            }
        }

        [ComponentGet("skill.use.pending", "技能待处理")]
        public static bool GetSkillUsePending(in SkillUseContext context) => context.Pending != 0;

        [ComponentSet("skill.use.pending", "技能待处理")]
        public static bool SetSkillUsePending(ref SkillUseContext context, bool pending)
        {
            context.Pending = pending ? (byte)1 : (byte)0;
            return true;
        }

        [ComponentGet("skill.use.subgraphId", "技能子图 ID")]
        public static int GetSkillSubgraphId(in SkillUseContext context) => context.SubgraphId;

        [ComponentGet("skill.use.skillId", "当前技能 ID")]
        public static int GetCurrentSkillId(in SkillUseContext context) => context.SkillId;
    }

    public struct StateScriptUnit : IComponentData
    {
        public FixedString64Bytes PrefabGuid;
        public byte Bound;
    }

    [InternalBufferCapacity(2)]
    public struct StateScriptEntry : IBufferElementData
    {
        public int GraphId;
        public byte Started;
        public byte Paused;
        public StateScriptFault Fault;
        public int BoundGraphId;
        public int StateOffset;
        public byte IsSubgraph;
        public byte Prepared;
        public byte Running;
        public FixedString64Bytes SubgraphSlot;
        public int CallerEntryIndex;
        public int CallerNodeIndex;
        internal BlobAssetReference<StateScriptGraphBlob> Graph;
    }

    [InternalBufferCapacity(2)]
    public struct StateScriptSwitchRequest : IBufferElementData
    {
        public CombatEventContext Event;
        public int CallerEntryIndex;
        public int CallerNodeIndex;
        public int GraphId;
        public FixedString64Bytes Slot;
    }

    [InternalBufferCapacity(0)]
    public struct StateScriptPulse : IBufferElementData
    {
        public int EntryIndex;
        public int TargetNodeIndex;
        public StateScriptPort Input;
        public CombatEventContext Event;
    }

    [InternalBufferCapacity(0)]
    public struct StateScriptEvent : IBufferElementData
    {
        public int EntryIndex;
        public int NodeIndex;
        public CombatEventContext Event;
    }

    [InternalBufferCapacity(8)]
    public struct StateScriptNodeState : IBufferElementData
    {
        public int EntryIndex;
        public int NodeId;
        public byte Active;
        public byte Registered;
        public byte HasValue;
        public byte LastValue;
        public float Elapsed;
        public int Step;
        public ExpressionValue Value;
#if UNITY_EDITOR
        public double LastExecutedRealtime;
        public uint ExecutionCount;
#endif
    }
}
