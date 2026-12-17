using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.UnitQuery
{
    public enum UnitQuerySet : byte
    {
        All,
        Player,
        Friend,
        Enemy,
        Normal
    }

    // Obtain this view from the current World after UnitSpatialIndexSystem has updated.
    // It remains valid only until the index buffers are rebuilt.
    public readonly struct UnitQueryView
    {
        internal readonly UnitSpatialIndex Index;
        internal readonly NativeArray<UnitQuadNode> Nodes;
        internal readonly NativeArray<UnitSpatialEntry> Entries;

        internal UnitQueryView(in UnitSpatialIndex index, NativeArray<UnitQuadNode> nodes,
            NativeArray<UnitSpatialEntry> entries)
        {
            Index = index;
            Nodes = nodes;
            Entries = entries;
        }

        public bool IsCreated => Index.Version != 0 && Nodes.IsCreated && Entries.IsCreated;
        public uint Version => Index.Version;
    }

    // The owning Job must also hold the NativeArrays used to create this raw view.
    public unsafe struct UnitQueryRawView
    {
        public UnitSpatialIndex Index;
        [NativeDisableUnsafePtrRestriction] public UnitQuadNode* Nodes;
        public int NodeCount;
        [NativeDisableUnsafePtrRestriction] public UnitSpatialEntry* Entries;
        public int EntryCount;

        public bool IsCreated => Index.Version != 0 && Nodes != null && Entries != null;
    }

    public static class UnitQueryUtility
    {
        public static UnitQueryView CreateView(in UnitSpatialIndex index,
            DynamicBuffer<UnitQuadNode> nodes, DynamicBuffer<UnitSpatialEntry> entries) =>
            new(index, nodes.AsNativeArray(), entries.AsNativeArray());

        public static unsafe UnitQueryRawView CreateRawView(in UnitQueryView view)
        {
            if (!view.IsCreated) return default;
            return new UnitQueryRawView
            {
                Index = view.Index,
                Nodes = (UnitQuadNode*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(view.Nodes),
                NodeCount = view.Nodes.Length,
                Entries = (UnitSpatialEntry*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(view.Entries),
                EntryCount = view.Entries.Length
            };
        }

        public static unsafe int QueryCircleRaw(in UnitQueryRawView view, UnitQuerySet set,
            float2 center, float radius, UnsafeList<Entity>* results)
        {
            results->Clear();
            if (!view.IsCreated || !math.all(math.isfinite(center)) || !math.isfinite(radius) || radius < 0f)
                return 0;

            var root = GetRoot(in view.Index, set);
            if (root < 0 || root >= view.NodeCount) return 0;
            var radiusSquared = radius * radius;
            var end = view.Nodes[root].SubtreeEnd;
            for (var cursor = root; cursor < end;)
            {
                var node = view.Nodes[cursor];
                if (DistanceSquaredToBounds(center, node.Min, node.Max) > radiusSquared)
                {
                    cursor = node.SubtreeEnd;
                    continue;
                }

                if (node.EntryStart >= 0)
                {
                    var last = node.EntryStart + node.EntryCount;
                    for (var i = node.EntryStart; i < last; i++)
                    {
                        var entry = view.Entries[i];
                        if (Matches(set, entry.Kind) &&
                            math.distancesq(center, entry.Position) <= radiusSquared)
                            results->Add(entry.Unit);
                    }
                }
                cursor++;
            }
            return results->Length;
        }

        public static int QueryCircle(in UnitQueryView view, UnitQuerySet set, float2 center, float radius,
            ref NativeList<Entity> results)
        {
            results.Clear();
            if (!view.IsCreated || !math.all(math.isfinite(center)) || !math.isfinite(radius) || radius < 0f)
                return 0;

            var root = GetRoot(in view.Index, set);
            if (root < 0) return 0;
            var radiusSquared = radius * radius;
            var end = view.Nodes[root].SubtreeEnd;
            for (var cursor = root; cursor < end;)
            {
                var node = view.Nodes[cursor];
                if (DistanceSquaredToBounds(center, node.Min, node.Max) > radiusSquared)
                {
                    cursor = node.SubtreeEnd;
                    continue;
                }

                if (node.EntryStart >= 0)
                {
                    var last = node.EntryStart + node.EntryCount;
                    for (var i = node.EntryStart; i < last; i++)
                    {
                        var entry = view.Entries[i];
                        if (Matches(set, entry.Kind) &&
                            math.distancesq(center, entry.Position) <= radiusSquared)
                            results.Add(entry.Unit);
                    }
                }
                cursor++;
            }
            return results.Length;
        }

        public static int QueryAabb(in UnitQueryView view, UnitQuerySet set, float2 min, float2 max,
            ref NativeList<Entity> results)
        {
            results.Clear();
            if (!view.IsCreated || !math.all(math.isfinite(min)) || !math.all(math.isfinite(max)) ||
                math.any(min > max))
                return 0;

            var root = GetRoot(in view.Index, set);
            if (root < 0) return 0;
            var end = view.Nodes[root].SubtreeEnd;
            for (var cursor = root; cursor < end;)
            {
                var node = view.Nodes[cursor];
                if (math.any(node.Max < min) || math.any(node.Min > max))
                {
                    cursor = node.SubtreeEnd;
                    continue;
                }

                if (node.EntryStart >= 0)
                {
                    var last = node.EntryStart + node.EntryCount;
                    for (var i = node.EntryStart; i < last; i++)
                    {
                        var entry = view.Entries[i];
                        if (Matches(set, entry.Kind) &&
                            math.all(entry.Position >= min) && math.all(entry.Position <= max))
                            results.Add(entry.Unit);
                    }
                }
                cursor++;
            }
            return results.Length;
        }

        public static bool TryFindNearest(in UnitQueryView view, UnitQuerySet set, float2 position,
            float maxDistance, out Entity result)
        {
            result = Entity.Null;
            if (!view.IsCreated || !math.all(math.isfinite(position)) ||
                math.isnan(maxDistance) || maxDistance < 0f)
                return false;

            var root = GetRoot(in view.Index, set);
            if (root < 0) return false;
            var bestSquared = maxDistance * maxDistance;
            var end = view.Nodes[root].SubtreeEnd;
            for (var cursor = root; cursor < end;)
            {
                var node = view.Nodes[cursor];
                if (DistanceSquaredToBounds(position, node.Min, node.Max) > bestSquared)
                {
                    cursor = node.SubtreeEnd;
                    continue;
                }

                if (node.EntryStart >= 0)
                {
                    var last = node.EntryStart + node.EntryCount;
                    for (var i = node.EntryStart; i < last; i++)
                    {
                        var entry = view.Entries[i];
                        if (!Matches(set, entry.Kind)) continue;
                        var distanceSquared = math.distancesq(position, entry.Position);
                        if (distanceSquared > bestSquared ||
                            (distanceSquared == bestSquared && !Earlier(entry.Unit, result))) continue;
                        bestSquared = distanceSquared;
                        result = entry.Unit;
                    }
                }
                cursor++;
            }
            return result != Entity.Null;
        }

        private static int GetRoot(in UnitSpatialIndex index, UnitQuerySet set)
        {
            switch (set)
            {
                case UnitQuerySet.All:
                case UnitQuerySet.Player:
                    return index.AllRoot;
                case UnitQuerySet.Friend:
                    return index.FriendRoot;
                case UnitQuerySet.Enemy:
                    return index.EnemyRoot;
                case UnitQuerySet.Normal:
                    return index.NormalRoot;
                default:
                    return -1;
            }
        }

        private static bool Matches(UnitQuerySet set, UnitIdentityKind kind) =>
            set == UnitQuerySet.All ||
            (set == UnitQuerySet.Player && kind == UnitIdentityKind.Player) ||
            (set == UnitQuerySet.Friend && kind == UnitIdentityKind.Friend) ||
            (set == UnitQuerySet.Enemy && kind == UnitIdentityKind.Enemy) ||
            (set == UnitQuerySet.Normal && kind == UnitIdentityKind.Normal);

        private static float DistanceSquaredToBounds(float2 point, float2 min, float2 max) =>
            math.lengthsq(point - math.clamp(point, min, max));

        private static bool Earlier(Entity candidate, Entity current) =>
            current == Entity.Null || candidate.Index < current.Index ||
            (candidate.Index == current.Index && candidate.Version < current.Version);
    }
}
