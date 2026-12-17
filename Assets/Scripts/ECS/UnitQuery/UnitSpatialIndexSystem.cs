using System.Collections.Generic;
using Noraneko.ECS.Movement;
using Noraneko.ECS.Attributes;
using Noraneko.Skills;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace Noraneko.ECS.UnitQuery
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(UnitMovementSystem))]
    [UpdateBefore(typeof(SkillSimulationSystem))]
    public partial struct UnitSpatialIndexSystem : ISystem
    {
        private const int MaxDepth = 8;
        private const int LeafCapacity = 16;
        private const int CellsPerAxis = 1 << MaxDepth;

        private EntityQuery units;
        private Entity indexEntity;

        public void OnCreate(ref SystemState state)
        {
            units = state.GetEntityQuery(ComponentType.ReadOnly<UnitIdentity>(),
                ComponentType.ReadOnly<LocalTransform>());
            indexEntity = state.EntityManager.CreateEntity(typeof(UnitSpatialIndex),
                typeof(UnitQuadNode), typeof(UnitSpatialEntry));
            state.EntityManager.SetComponentData(indexEntity, new UnitSpatialIndex
            {
                AllRoot = -1,
                FriendRoot = -1,
                EnemyRoot = -1,
                NormalRoot = -1
            });
            state.EntityManager.SetName(indexEntity, "Unit Spatial Index");
        }

        public void OnUpdate(ref SystemState state)
        {
            state.EntityManager.CompleteDependencyBeforeRW<UnitQuadNode>();
            state.EntityManager.CompleteDependencyBeforeRW<UnitSpatialEntry>();
            var capacity = units.CalculateEntityCount();
            using var gathered = new NativeList<UnitSpatialEntry>(capacity, Allocator.TempJob);
            using var scratch = new NativeArray<UnitSpatialEntry>(capacity, Allocator.TempJob);
            using var stack = new NativeArray<BuildFrame>(MaxDepth + 1, Allocator.TempJob);
            using var builtIndex = new NativeArray<UnitSpatialIndex>(1, Allocator.TempJob);

            var gatherHandle = new GatherUnitsJob
            {
                Writer = gathered.AsParallelWriter(),
                Health = state.GetComponentLookup<UnitHealthDefense>(true)
            }.ScheduleParallel(units, state.Dependency);

            var version = state.EntityManager.GetComponentData<UnitSpatialIndex>(indexEntity).Version;
            var buildHandle = new BuildIndexJob
            {
                Gathered = gathered,
                Scratch = scratch,
                Stack = stack,
                Nodes = state.EntityManager.GetBuffer<UnitQuadNode>(indexEntity),
                Entries = state.EntityManager.GetBuffer<UnitSpatialEntry>(indexEntity),
                Version = version == uint.MaxValue ? 1u : version + 1u,
                BuiltIndex = builtIndex
            }.Schedule(gatherHandle);

            // The index is published before later gameplay systems query it in this tick.
            buildHandle.Complete();
            state.Dependency = buildHandle;
            state.EntityManager.SetComponentData(indexEntity, builtIndex[0]);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (state.EntityManager.Exists(indexEntity))
                state.EntityManager.DestroyEntity(indexEntity);
        }

        [BurstCompile]
        private partial struct GatherUnitsJob : IJobEntity
        {
            public NativeList<UnitSpatialEntry>.ParallelWriter Writer;
            [ReadOnly] public ComponentLookup<UnitHealthDefense> Health;

            private void Execute(Entity entity, in UnitIdentity identity, in LocalTransform transform)
            {
                if ((byte)identity.Kind > (byte)UnitIdentityKind.Normal ||
                    (Health.HasComponent(entity) && Health[entity].IsDead != 0) ||
                    !math.all(math.isfinite(transform.Position.xy))) return;
                Writer.AddNoResize(new UnitSpatialEntry
                {
                    Unit = entity,
                    Position = transform.Position.xy,
                    Kind = identity.Kind
                });
            }
        }

        private struct BuildFrame
        {
            public float2 Min;
            public float2 Max;
            public int Start;
            public int End;
            public int Cursor;
            public int NodeIndex;
            public int Depth;
            public int NextQuadrant;
            public byte Initialized;
        }

        private struct EntryComparer : IComparer<UnitSpatialEntry>
        {
            public int Compare(UnitSpatialEntry left, UnitSpatialEntry right)
            {
                if (left.MortonKey < right.MortonKey) return -1;
                if (left.MortonKey > right.MortonKey) return 1;
                if (left.Unit.Index < right.Unit.Index) return -1;
                if (left.Unit.Index > right.Unit.Index) return 1;
                if (left.Unit.Version < right.Unit.Version) return -1;
                if (left.Unit.Version > right.Unit.Version) return 1;
                return 0;
            }
        }

        [BurstCompile]
        private struct BuildIndexJob : IJob
        {
            [ReadOnly] public NativeList<UnitSpatialEntry> Gathered;
            public NativeArray<UnitSpatialEntry> Scratch;
            public NativeArray<BuildFrame> Stack;
            public DynamicBuffer<UnitQuadNode> Nodes;
            public DynamicBuffer<UnitSpatialEntry> Entries;
            public uint Version;
            [WriteOnly] public NativeArray<UnitSpatialIndex> BuiltIndex;

            public void Execute()
            {
                Nodes.Clear();
                Entries.Clear();

                var result = new UnitSpatialIndex
                {
                    AllRoot = -1,
                    FriendRoot = -1,
                    EnemyRoot = -1,
                    NormalRoot = -1,
                    Version = Version
                };
                if (Gathered.Length == 0)
                {
                    BuiltIndex[0] = result;
                    return;
                }

                var min = Gathered[0].Position;
                var max = min;
                for (var i = 1; i < Gathered.Length; i++)
                {
                    min = math.min(min, Gathered[i].Position);
                    max = math.max(max, Gathered[i].Position);
                }

                var center = min + (max - min) * 0.5f;
                var halfExtent = math.max(1f, math.cmax(max - min)) * 0.5f + 0.001f;
                result.Min = center - halfExtent;
                result.Max = center + halfExtent;
                result.AllRoot = BuildTree(-1, result.Min, result.Max);
                result.FriendRoot = BuildTree((int)UnitIdentityKind.Friend, result.Min, result.Max);
                result.EnemyRoot = BuildTree((int)UnitIdentityKind.Enemy, result.Min, result.Max);
                result.NormalRoot = BuildTree((int)UnitIdentityKind.Normal, result.Min, result.Max);
                BuiltIndex[0] = result;
            }

            private int BuildTree(int kind, float2 min, float2 max)
            {
                var count = 0;
                for (var i = 0; i < Gathered.Length; i++)
                {
                    var entry = Gathered[i];
                    if (kind >= 0 && (int)entry.Kind != kind) continue;
                    entry.MortonKey = MortonKey(entry.Position, min, max);
                    Scratch[count++] = entry;
                }
                if (count == 0) return -1;

                Scratch.GetSubArray(0, count).Sort(new EntryComparer());
                var root = Nodes.Length;
                Stack[0] = new BuildFrame { Start = 0, End = count, Min = min, Max = max };
                var top = 0;
                while (top >= 0)
                {
                    var frame = Stack[top];
                    if (frame.Initialized == 0)
                    {
                        frame.Initialized = 1;
                        frame.NodeIndex = Nodes.Length;
                        frame.Cursor = frame.Start;
                        Nodes.Add(new UnitQuadNode
                        {
                            Min = frame.Min,
                            Max = frame.Max,
                            EntryStart = -1
                        });

                        if (frame.End - frame.Start <= LeafCapacity || frame.Depth == MaxDepth)
                        {
                            var leaf = Nodes[frame.NodeIndex];
                            leaf.EntryStart = Entries.Length;
                            leaf.EntryCount = frame.End - frame.Start;
                            for (var i = frame.Start; i < frame.End; i++)
                                Entries.Add(Scratch[i]);
                            leaf.SubtreeEnd = Nodes.Length;
                            Nodes[frame.NodeIndex] = leaf;
                            top--;
                            continue;
                        }
                        Stack[top] = frame;
                    }

                    if (frame.NextQuadrant == 4)
                    {
                        var completed = Nodes[frame.NodeIndex];
                        completed.SubtreeEnd = Nodes.Length;
                        Nodes[frame.NodeIndex] = completed;
                        top--;
                        continue;
                    }

                    var quadrant = frame.NextQuadrant++;
                    var start = frame.Cursor;
                    while (frame.Cursor < frame.End &&
                           Quadrant(Scratch[frame.Cursor].MortonKey, frame.Depth) == quadrant)
                        frame.Cursor++;
                    Stack[top] = frame;
                    if (start == frame.Cursor) continue;

                    var midpoint = frame.Min + (frame.Max - frame.Min) * 0.5f;
                    var childMin = new float2((quadrant & 1) == 0 ? frame.Min.x : midpoint.x,
                        (quadrant & 2) == 0 ? frame.Min.y : midpoint.y);
                    var childMax = new float2((quadrant & 1) == 0 ? midpoint.x : frame.Max.x,
                        (quadrant & 2) == 0 ? midpoint.y : frame.Max.y);
                    top++;
                    Stack[top] = new BuildFrame
                    {
                        Min = childMin,
                        Max = childMax,
                        Start = start,
                        End = frame.Cursor,
                        Depth = frame.Depth + 1
                    };
                }
                return root;
            }

            private static int Quadrant(uint mortonKey, int depth) =>
                (int)((mortonKey >> (2 * (MaxDepth - depth - 1))) & 3u);

            private static uint MortonKey(float2 position, float2 min, float2 max)
            {
                var normalized = math.saturate((position - min) / (max - min));
                var x = math.clamp((int)(normalized.x * CellsPerAxis), 0, CellsPerAxis - 1);
                var y = math.clamp((int)(normalized.y * CellsPerAxis), 0, CellsPerAxis - 1);
                uint key = 0;
                for (var bit = MaxDepth - 1; bit >= 0; bit--)
                    key = (key << 2) | (uint)(((x >> bit) & 1) | (((y >> bit) & 1) << 1));
                return key;
            }
        }
    }
}
