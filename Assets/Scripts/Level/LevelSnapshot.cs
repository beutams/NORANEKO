using Noraneko.Multiplayer;
using Noraneko.Worlds;
using Unity.Entities;
using Unity.NetCode;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.Levels
{
    public readonly struct LevelSnapshot
    {
        public readonly int LevelId;
        public readonly int InstanceId;
        public readonly LevelPhase Phase;
        public readonly int RemainingTime;

        internal LevelSnapshot(LevelSnapshotRpc state)
        {
            LevelId = state.LevelId;
            InstanceId = state.InstanceId;
            Phase = (LevelPhase)state.Phase;
            RemainingTime = state.RemainingTime;
        }

        public static bool TryGetCurrent(out LevelSnapshot snapshot)
        {
            snapshot = default;
            var world = GameEntry.GetComponent<WorldComponent>()?.ClientWorld;
            if (world is not { IsCreated: true }) return false;
            var state = world.GetExistingSystemManaged<ClientLevelSnapshotSystem>()?.Current;
            if (!state.HasValue) return false;
            snapshot = state.Value;
            return true;
        }
    }

    internal struct LevelSnapshotRpc : IRpcCommand
    {
        public ulong Sequence;
        public int LevelId;
        public int InstanceId;
        public byte Phase;
        public int RemainingTime;
    }
}
