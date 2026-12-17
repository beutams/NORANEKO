using System;
using System.Collections.Generic;
using UnityEngine;

namespace Noraneko.Levels.Editor
{
    internal enum MapTool { Paint, Rectangle, Polygon, Fill, Path, Scatter, Stamp, Extract, Pick, Erase }
    internal enum MapChannel { Ground, Height, Prop, Steps, Blocked, Occluder }

    internal sealed class MapBrush
    {
        internal MapTool Tool;
        internal MapChannel Channel;
        internal MapGround Ground = MapGround.Grass;
        internal MapProp Prop = MapProp.Pine;
        internal int Radius, Height = 2, Density = 45, Rotation;
        internal int HeightMode, Delta = 1;
        internal bool Square, Remove, Mirror;
        internal int FragmentId;
        internal readonly HashSet<Vector2Int> Points = new();
        internal readonly List<Vector2Int> Corners = new();

        internal void Clear()
        {
            Points.Clear();
            Corners.Clear();
        }

        internal void Line(MapRecord map, Vector2Int start, Vector2Int end)
        {
            var delta = end - start;
            var count = Math.Max(1, Math.Max(Math.Abs(delta.x), Math.Abs(delta.y)));
            for (var n = 0; n <= count; n++)
            {
                var center = start + Vector2Int.RoundToInt((Vector2)delta * ((float)n / count));
                for (var y = -Radius; y <= Radius; y++)
                for (var x = -Radius; x <= Radius; x++)
                {
                    if (!Square && x * x + y * y > Radius * Radius) continue;
                    var point = center + new Vector2Int(x, y);
                    if (map.Contains(point.x, point.y)) Points.Add(point);
                }
            }
        }

        internal static RectInt Bounds(Vector2Int a, Vector2Int b)
        {
            var min = Vector2Int.Min(a, b);
            return new RectInt(min, Vector2Int.Max(a, b) - min + Vector2Int.one);
        }

        internal void Rectangle(Vector2Int start, Vector2Int end)
        {
            foreach (var point in Bounds(start, end).allPositionsWithin) Points.Add(point);
        }

        internal void Polygon(MapRecord map)
        {
            if (Corners.Count < 3) return;
            var min = Corners[0];
            var max = min;
            foreach (var p in Corners) { min = Vector2Int.Min(min, p); max = Vector2Int.Max(max, p); }
            foreach (var p in Bounds(min, max).allPositionsWithin)
            {
                bool inside = false;
                for (int i = 0, j = Corners.Count - 1; i < Corners.Count; j = i++)
                {
                    var a = Corners[i];
                    var b = Corners[j];
                    if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (b.x - a.x) * (float)(p.y - a.y) / (b.y - a.y))
                        inside = !inside;
                }
                if (inside) Points.Add(p);
            }
            var old = Radius;
            Radius = 0;
            for (int i = 0; i < Corners.Count; i++) Line(map, Corners[i], Corners[(i + 1) % Corners.Count]);
            Radius = old;
        }

        internal void Fill(MapRecord map, int layer, Vector2Int start)
        {
            // Keep flood fill on the same surface, including when it meets a cliff.
            var key = map.At(layer, start.x, start.y) & 255;
            var stack = new Stack<Vector2Int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                if (!map.Contains(p.x, p.y) || (map.At(layer, p.x, p.y) & 255) != key || !Points.Add(p)) continue;
                stack.Push(p + Vector2Int.up);
                stack.Push(p + Vector2Int.down);
                stack.Push(p + Vector2Int.left);
                stack.Push(p + Vector2Int.right);
            }
        }

        internal RectInt StampArea(MapRecord fragment, Vector2Int center)
        {
            var size = (Rotation & 1) == 0 ? new Vector2Int(fragment.width, fragment.height)
                : new Vector2Int(fragment.height, fragment.width);
            return new RectInt(center - size / 2, size);
        }

        internal static MapRecord Extract(MapRecord map, int layer, RectInt area, int id, string name)
        {
            var fragment = MapRecord.Create(id, name, area.width, area.height, map.cellSize, Vector2.zero);
            fragment.fragment = true;
            for (int y = 0; y < area.height; y++)
                Array.Copy(map.layers[layer].cells, (area.y + y) * map.width + area.x,
                    fragment.layers[0].cells, y * area.width, area.width);
            return fragment;
        }

        internal void Stamp(MapRecord map, int layer, MapRecord fragment, RectInt area)
        {
            for (int y = 0; y < fragment.height; y++)
            for (int x = 0; x < fragment.width; x++)
            {
                var value = fragment.At(0, x, y);
                if (value == 0) continue;
                var u = Mirror ? fragment.width - 1 - x : x;
                var p = Rotation switch
                {
                    1 => new Vector2Int(y, fragment.width - 1 - u),
                    2 => new Vector2Int(fragment.width - 1 - u, fragment.height - 1 - y),
                    3 => new Vector2Int(fragment.height - 1 - y, u),
                    _ => new Vector2Int(u, y)
                };
                p += area.position;
                map.layers[layer].cells[p.y * map.width + p.x] = value;
            }
        }

        internal bool Apply(MapRecord map, int layer, out RectInt area)
        {
            var min = new Vector2Int(map.width, map.height);
            var max = new Vector2Int(-1, -1);
            var cells = map.layers[layer].cells;
            foreach (var point in Points)
            {
                var p = point;
                if (Channel == MapChannel.Steps && Tool != MapTool.Erase)
                    p.y += map.CliffDepth(layer, p.x, p.y);
                var index = p.y * map.width + p.x;
                var old = cells[index];
                int next = old;
                if (Tool == MapTool.Erase) next = 0;
                else if (Channel == MapChannel.Ground)
                {
                    next = MapTile.SetGround(old, Ground);
                    if (old == 0 && layer > 0) next = MapTile.SetHeight(next, Height);
                }
                else if (Channel == MapChannel.Height)
                {
                    if (HeightMode == 2 && old == 0) continue;
                    var target = HeightMode == 0 ? Height
                        : Mathf.Clamp(MapTile.Height(old) + (HeightMode == 1 ? Delta : -Delta), 0, MapTile.MaxHeight);
                    next = MapTile.SetHeight(old == 0 ? (int)MapGround.Grass : old, target);
                }
                else if (old != 0)
                {
                    switch (Channel)
                    {
                        case MapChannel.Prop:
                            if (Tool == MapTool.Scatter && (MapTile.Ground(old) != MapGround.Grass ||
                                MapTile.Prop(old) != MapProp.None || MapMeshView.Hash(p.x, p.y) % 100 >= Density)) continue;
                            if (Prop != MapProp.None && map.CliffDepth(layer, p.x, p.y) != 0) continue;
                            next = MapTile.SetProp(old, Prop);
                            break;
                        case MapChannel.Steps:
                            if (!Remove && (!map.HasLanding(layer, p.x, p.y) || !map.Resolve(layer, p.x, p.y).Walkable)) continue;
                            next = Remove ? old & ~MapTile.Steps : old | MapTile.Steps;
                            break;
                        case MapChannel.Blocked:
                            next = Remove ? old & ~MapTile.Blocked : old | MapTile.Blocked;
                            break;
                        case MapChannel.Occluder:
                            next = Remove ? old & ~MapTile.Occluder : old | MapTile.Occluder;
                            break;
                    }
                }
                if (next == old) continue;
                cells[index] = next;
                min = Vector2Int.Min(min, p);
                max = Vector2Int.Max(max, p);
            }
            area = Bounds(min, max);
            return max.x >= 0;
        }
    }
}
