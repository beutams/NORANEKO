using Unity.Burst;
using Noraneko.Expressions;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Serialization;

namespace Noraneko.Skills
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(SkillStaticDataAuthoring))]
    public sealed class SkillStaticDataAuthoring : MonoBehaviour
    {
        [FormerlySerializedAs("MaxDispatchesPerTick")]
        [Min(1)] public int MaxActionsPerCast = 1024;

        private sealed class Baker : Baker<SkillStaticDataAuthoring>
        {
            public override void Bake(SkillStaticDataAuthoring authoring)
            {
                AddComponent(GetEntity(TransformUsageFlags.None), new SkillDispatchBudget
                {
                    MaxActionsPerCast = Mathf.Max(1, authoring.MaxActionsPerCast)
                });
            }
        }
    }

    public struct SkillStaticData : IComponentData
    {
        public BlobAssetReference<SkillDatabaseBlob> Database;
        public NativeArray<FunctionPointer<ExpressionFunction>> Functions;
    }

    public struct SkillHandlerPointer : IBufferElementData
    {
        public FunctionPointer<SkillActionExecute> Value;
    }

    internal struct SkillDispatchBudget : IComponentData
    {
        public int MaxActionsPerCast;
    }
}
