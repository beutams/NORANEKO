using Noraneko.Gates;
using Noraneko.ECS.StateScripts;
using Unity.Entities;
using Unity.NetCode;
using UnityGameFramework.Runtime;

namespace Noraneko.ECS
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateAfter(typeof(StateScriptSystem))]
    public sealed partial class GameplaySimulationSystemGroup : ComponentSystemGroup
    {
        private GateComponent gate;

        protected override void OnUpdate()
        {
            if (gate == null) gate = GameEntry.GetComponent<GateComponent>();
            if (gate != null && gate.IsOpen(GateChannel.GameplayClock)) base.OnUpdate();
        }
    }
}
