using Unity.Entities;

namespace Noraneko.ECS
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup), OrderLast = true)]
    public sealed partial class GameplayPostProcessingSystemGroup : ComponentSystemGroup
    {
    }
}
