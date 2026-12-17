using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Levels
{
    public enum MapGround : byte { Empty, Grass, Dirt, Water, Planks, Rock }
    public enum MapProp : byte { None, Pine, Boulder, Tent, Fence, Campfire, Flowers }
    [Flags]
    public enum MapFlags : byte { None = 0, Blocked = 1, Occluder = 2, Cliff = 4, Steps = 8 }

    // One word per painted square. Derived cliffs and transitions are never painted over the source.
    public static class MapTile
    {
        public const int MaxHeight = 8;
        public const int Steps = 1 << 12, Blocked = 1 << 13, Occluder = 1 << 14;
        public static MapGround Ground(int value) => (MapGround)(value & 15);
        public static int Height(int value) => (value >> 4) & 15;
        public static MapProp Prop(int value) => (MapProp)((value >> 8) & 15);
        public static int SetGround(int value, MapGround ground) => ground == MapGround.Empty ? 0 : (value & ~15) | (int)ground;
        public static int SetHeight(int value, int height) => (value & ~240) | (height << 4);
        public static int SetProp(int value, MapProp prop) => (value & ~3840) | ((int)prop << 8);
        public static bool Solid(MapProp prop) => prop is MapProp.Pine or MapProp.Boulder or MapProp.Tent or MapProp.Fence;
    }

    [Serializable]
    public sealed class MapLayer
    {
        public string name;
        public int[] cells;
    }

    [Serializable]
    public sealed class MapRecord
    {
        public const int MaxSide = 512, MaxLayers = 8;
        public int id;
        public string name;
        public bool fragment;
        public int width, height;
        public float cellSize = 1;
        public Vector2 origin;
        public List<MapLayer> layers = new();

        public static MapRecord Create(int id, string name, int width, int height, float cellSize, Vector2 center)
        {
            var map = new MapRecord
            {
                id = id, name = name, width = width, height = height, cellSize = cellSize,
                origin = center - new Vector2(width, height) * (.5f * cellSize)
            };
            map.layers.Add(new MapLayer { name = "地面", cells = new int[width * height] });
            return map;
        }

        public bool Contains(int x, int y) => (uint)x < width && (uint)y < height;
        public int At(int layer, int x, int y) => Contains(x, y) ? layers[layer].cells[y * width + x] : 0;

        public void Validate()
        {
            if (id < 1 || string.IsNullOrWhiteSpace(name) || width < 1 || height < 1 ||
                width > MaxSide || height > MaxSide || !float.IsFinite(cellSize) || cellSize <= 0 ||
                !float.IsFinite(origin.x) || !float.IsFinite(origin.y) || layers == null ||
                layers.Count is < 1 or > MaxLayers || (fragment && layers.Count != 1))
                throw new InvalidDataException($"地图 #{id} 的名称、范围或图层数不合法。");
            foreach (var layer in layers)
            {
                if (layer?.cells == null || layer.cells.Length != width * height || string.IsNullOrWhiteSpace(layer.name))
                    throw new InvalidDataException($"地图 #{id} 的图层名称或格子数量错误。");
                foreach (var cell in layer.cells)
                    if ((uint)cell >= 32768 || (cell != 0 && MapTile.Ground(cell) == MapGround.Empty) ||
                        MapTile.Ground(cell) > MapGround.Rock || MapTile.Height(cell) > MapTile.MaxHeight ||
                        MapTile.Prop(cell) > MapProp.Flowers)
                        throw new InvalidDataException($"地图 #{id} 的图层 {layer.name} 包含无效格子 {cell}。");
            }
        }

        public string ToJson()
        {
            Validate();
            return JsonUtility.ToJson(this);
        }

        public static MapRecord Parse(string line)
        {
            var record = JsonUtility.FromJson<MapRecord>(line) ?? throw new InvalidDataException("手绘地图为空。");
            record.Validate();
            return record;
        }

        // A height difference consumes rows south of the rim. Logical XY and drawn XY stay identical.
        public int CliffDepth(int layer, int x, int y)
        {
            var baseCell = At(layer, x, y);
            if (baseCell == 0) return 0;
            var floor = MapTile.Height(baseCell);
            for (var d = 1; d <= MapTile.MaxHeight - floor; d++)
            {
                var above = At(layer, x, y + d);
                if (above == 0) break;
                if (MapTile.Height(above) - floor >= d) return d;
            }
            return 0;
        }

        public bool HasLanding(int layer, int x, int rim)
        {
            if (rim <= 0 || rim >= height || CliffDepth(layer, x, rim) != 0) return false;
            var crest = At(layer, x, rim);
            if (crest == 0 || (crest & MapTile.Blocked) != 0 || MapTile.Solid(MapTile.Prop(crest)) ||
                MapTile.Ground(crest) is MapGround.Water or MapGround.Rock) return false;
            for (var d = 1; d <= MapTile.MaxHeight + 1; d++)
            {
                var cell = At(layer, x, rim - d);
                if (cell == 0) return false;
                var depth = CliffDepth(layer, x, rim - d);
                if (depth == 0) return d > 1 && MapTile.Ground(cell) is not (MapGround.Rock or MapGround.Water)
                    && (cell & MapTile.Blocked) == 0 && !MapTile.Solid(MapTile.Prop(cell));
                if (depth != d) return false;
            }
            return false;
        }

        public MapCell Resolve(int layer, int x, int y)
        {
            var value = At(layer, x, y);
            if (value == 0) return default;
            var ground = MapTile.Ground(value);
            var prop = MapTile.Prop(value);
            int depth = CliffDepth(layer, x, y);
            var heightHere = MapTile.Height(value);
            var flags = MapFlags.None;
            if (depth > 0)
            {
                int top = At(layer, x, y + depth);
                prop = MapProp.None;
                heightHere = MapTile.Height(top) - depth;
                if ((top & MapTile.Steps) != 0 && HasLanding(layer, x, y + depth))
                    flags = MapFlags.Steps;
                else flags = MapFlags.Cliff | MapFlags.Blocked | MapFlags.Occluder;
            }
            else
            {
                if (ground is MapGround.Rock or MapGround.Water || MapTile.Solid(prop)) flags |= MapFlags.Blocked;
                if (ground == MapGround.Rock || prop is MapProp.Pine or MapProp.Tent || layer > 0 || heightHere > 0)
                    flags |= MapFlags.Occluder;
            }
            if ((value & MapTile.Blocked) != 0) flags |= MapFlags.Blocked;
            if ((value & MapTile.Occluder) != 0) flags |= MapFlags.Occluder;
            return new MapCell { Ground = ground, Prop = prop, Height = (byte)heightHere, Flags = flags, Depth = (byte)depth };
        }
    }

    public sealed class MapDataRow : DataRowBase
    {
        public const string AssetName = "Assets/Settings/Maps.txt";
        public MapRecord Record { get; private set; }
        public override int Id => Record.id;
        public override bool ParseDataRow(string dataRowString, object userData)
        {
            try { Record = MapRecord.Parse(dataRowString); return true; }
            catch (Exception e) { Debug.LogError($"预制地图读取失败。{e.Message}"); return false; }
        }
    }
}
