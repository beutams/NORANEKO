using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Spawning
{
    [InternalBufferCapacity(0)]
    public struct UnitSpawnRequest : IBufferElementData
    {
        public int PrefabId;
        public float3 Position;
        public float2 Facing;
    }

    public readonly struct UnitSpawnWriter
    {
        internal readonly Entity Stream;
        internal readonly EntityCommandBuffer.ParallelWriter Commands;

        internal UnitSpawnWriter(Entity stream, EntityCommandBuffer.ParallelWriter commands)
        {
            Stream = stream;
            Commands = commands;
        }
    }

    public static class UnitSpawnUtility
    {
        // Submission only checks the arguments. The server resolves the prefab when consuming the batch.
        public static bool Request(DynamicBuffer<UnitSpawnRequest> requests, int prefabId, float3 position,
            float2 facing = default)
        {
            if (!requests.IsCreated || !IsValid(prefabId, position, facing)) return false;
            requests.Add(new UnitSpawnRequest { PrefabId = prefabId, Position = position, Facing = facing });
            return true;
        }

        public static bool Request(in UnitSpawnWriter writer, int sortKey, int prefabId, float3 position,
            float2 facing = default)
        {
            if (writer.Stream == Entity.Null || !IsValid(prefabId, position, facing)) return false;
            writer.Commands.AppendToBuffer(sortKey, writer.Stream,
                new UnitSpawnRequest { PrefabId = prefabId, Position = position, Facing = facing });
            return true;
        }

        private static bool IsValid(int prefabId, float3 position, float2 facing) =>
            prefabId > 0 && math.all(math.isfinite(position)) && math.all(math.isfinite(facing));
    }
}
