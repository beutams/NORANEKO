using Noraneko.ECS.Variables;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.ECS.ComponentAccess
{
    // Created locally for a call. The job exposes read-only and writable lookups separately.
    public struct ComponentAccessTarget
    {
        public Entity Entity;
        internal BufferLookup<UnitVariable> Units;
        internal BufferLookup<SharedVariableReference> References;
        internal BufferLookup<SharedVariable> Shared;
        internal BufferLookup<SharedVariableWriteRequest> Requests;
        internal EntityCommandBuffer.ParallelWriter Commands;
        internal bool CanSubmit;
    }

    internal struct AccessReads
    {
        [ReadOnly] public BufferLookup<SharedVariableReference> References;
        [ReadOnly] public BufferLookup<SharedVariable> Shared;

        public static AccessReads Create(ref SystemState state) => new()
        {
            References = state.GetBufferLookup<SharedVariableReference>(true),
            Shared = state.GetBufferLookup<SharedVariable>(true)
        };

        public ComponentAccessTarget For(Entity entity, BufferLookup<UnitVariable> units) => new()
        {
            Entity = entity, Units = units, References = References, Shared = Shared
        };
    }

    public struct AccessWrites
    {
        // Only self may be mutated in place. All other entities go through the ECB.
        [NativeDisableParallelForRestriction] internal BufferLookup<UnitVariable> Units;
        [ReadOnly] internal BufferLookup<SharedVariableWriteRequest> Requests;
        internal AccessReads Reads;
        internal EntityCommandBuffer.ParallelWriter Commands;
        internal bool CanSubmit;

        public static AccessWrites Create(ref SystemState state, EntityCommandBuffer.ParallelWriter commands) => new()
        {
            Units = state.GetBufferLookup<UnitVariable>(false),
            Requests = state.GetBufferLookup<SharedVariableWriteRequest>(true),
            Reads = AccessReads.Create(ref state),
            Commands = commands,
            CanSubmit = (state.WorldUnmanaged.Flags & WorldFlags.GameServer) == WorldFlags.GameServer
        };

        public ComponentAccessTarget For(Entity entity)
        {
            var target = Reads.For(entity, Units);
            target.Commands = Commands;
            target.Requests = Requests;
            target.CanSubmit = CanSubmit;
            return target;
        }
    }
}
