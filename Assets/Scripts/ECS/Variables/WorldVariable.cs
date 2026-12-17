using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    public struct WorldVariableOwner : IComponentData { }

    public struct WorldVariable : IBufferElementData
    {
        public FixedString64Bytes Key;
        public float Value;
    }
}
