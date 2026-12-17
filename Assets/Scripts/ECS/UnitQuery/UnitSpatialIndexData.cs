using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.UnitQuery
{
    // One instance exists per Server World. The two buffers on the same entity own the tree storage.
    public struct UnitSpatialIndex : IComponentData
    {
        public int AllRoot;
        public int FriendRoot;
        public int EnemyRoot;
        public int NormalRoot;
        public float2 Min;
        public float2 Max;
        public uint Version;
    }

    // Nodes are stored in preorder. SubtreeEnd is the exclusive index after this node's descendants.
    [InternalBufferCapacity(0)]
    public struct UnitQuadNode : IBufferElementData
    {
        public float2 Min;
        public float2 Max;
        public int EntryStart;
        public int EntryCount;
        public int SubtreeEnd;
    }

    [InternalBufferCapacity(0)]
    public struct UnitSpatialEntry : IBufferElementData
    {
        public Entity Unit;
        public float2 Position;
        public UnitIdentityKind Kind;
        public uint MortonKey;
    }
}
