using Unity.Entities;

namespace Noraneko.ECS.Variables
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial struct WorldVariableInitializationSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            var owner = state.EntityManager.CreateEntity(typeof(WorldVariableOwner), typeof(WorldVariable));
            state.EntityManager.SetName(owner, "World Variables");
            state.Enabled = false;
        }
    }
}
