using Noraneko.BehaviorTrees;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Noraneko.ECS.BehaviorTrees
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(BehaviorTreeAgentAuthoring))]
    public sealed class BehaviorTreeAgentAuthoring : MonoBehaviour
    {
        [SerializeField, Min(1), Tooltip("行为树配置表中的树 ID。")] private int treeId = 1;
        [SerializeField, Tooltip("烘焙后启用该单位的行为树。")] private bool active = true;

        public int TreeId => treeId;

        private sealed class Baker : Baker<BehaviorTreeAgentAuthoring>
        {
            public override void Bake(BehaviorTreeAgentAuthoring authoring)
            {
                var entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new BehaviorTreeAgent
                {
                    TreeId = authoring.treeId,
                    Active = authoring.active,
                    Status = BehaviorTreeStatus.Idle
                });
                AddComponent(entity, new RunningBehaviorTree { TreeId = -1 });
                AddBuffer<BehaviorTreePathFrame>(entity);
                AddBuffer<BehaviorTreeExpressionValue>(entity);
            }
        }
    }

    public struct BehaviorTreeAgent : IComponentData
    {
        public int TreeId;
        public bool Active;
        public BehaviorTreeStatus Status;
    }

    internal struct RunningBehaviorTree : ICleanupComponentData
    {
        public int TreeId;
    }

    [InternalBufferCapacity(4)]
    internal struct BehaviorTreePathFrame : ICleanupBufferElementData
    {
        public BehaviorTreeFrame Value;
    }

    [InternalBufferCapacity(4)]
    public struct BehaviorTreeExpressionValue : IBufferElementData
    {
        public int SourceSlot;
        public FixedString128Bytes GetterId;
        public ExpressionValue Value;
    }
}
