using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    public struct LevelVariable : IBufferElementData
    {
        public FixedString64Bytes Key;
        public float Value;
    }
}
