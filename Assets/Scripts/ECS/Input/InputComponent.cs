using Noraneko.Inputs;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Inputs
{
    public struct InputComponent : IComponentData
    {
        public float2 Move;
        public InputButtonState LeftButton;
        public InputButtonState RightButton;
    }
}
