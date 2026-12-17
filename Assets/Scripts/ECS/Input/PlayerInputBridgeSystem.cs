using Noraneko.Gates;
using Noraneko.Inputs;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.Inputs
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(GhostInputSystemGroup), OrderFirst = true)]
    public sealed partial class PlayerInputBridgeSystem : SystemBase
    {
        private InputCollector collector;
        private GateComponent gate;
        private Entity inputEntity;
        private bool inputWasBlocked;

        protected override void OnCreate()
        {
            inputEntity = EntityManager.CreateSingleton<InputComponent>("Local Player Input");
        }

        protected override void OnUpdate()
        {
            if (gate == null) gate = GameEntry.GetComponent<GateComponent>();
            if (gate == null || !gate.IsOpen(GateChannel.GameplayInput))
            {
                inputWasBlocked = true;
                EntityManager.SetComponentData(inputEntity, default(InputComponent));
                return;
            }

            if (collector == null) collector = GameEntry.GetComponent<InputCollector>();
            var snapshot = collector == null ? default : collector.ReadInput();
            // Skip button transitions from the input update that may have reopened the gate.
            var mask = inputWasBlocked ? InputButtonState.Held :
                InputButtonState.Held | InputButtonState.Pressed | InputButtonState.Released;
            inputWasBlocked = false;

            EntityManager.SetComponentData(inputEntity, new InputComponent
            {
                Move = new float2(snapshot.Move.x, snapshot.Move.y),
                LeftButton = snapshot.LeftButton & mask,
                RightButton = snapshot.RightButton & mask
            });
        }

        protected override void OnDestroy()
        {
            if (EntityManager.Exists(inputEntity)) EntityManager.DestroyEntity(inputEntity);
        }
    }
}
