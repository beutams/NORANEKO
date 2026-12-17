using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Noraneko.Levels
{
    // Editor and client use the same atlas coordinates, edge masks and chunk builder.
    public sealed class MapMeshView : IDisposable
    {
        public const string MaterialPath = "Assets/Sprites/Maps/Meadow.mat";
        public const int ChunkSize = 32;
        private readonly MapRecord map;
        private readonly Material material;
        private readonly GameObject root;
        private readonly Func<string, Transform, GameObject> create;
        private readonly Dictionary<Vector3Int, Mesh> chunks = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uv = new();
        private readonly List<int> indices = new();

        public MapMeshView(MapRecord map, Material material, GameObject root,
            Func<string, Transform, GameObject> create)
        {
            this.map = map;
            this.material = material;
            this.root = root;
            this.create = create;
            root.transform.position = new Vector3(map.origin.x, map.origin.y, -.1f);
            root.transform.localScale = new Vector3(map.cellSize, map.cellSize, 1);
        }

        public void Build(int onlyLayer = -1, bool props = true)
        {
            for (int l = 0; l < map.layers.Count; l++)
                if (onlyLayer < 0 || l == onlyLayer)
                    Refresh(l, new RectInt(0, 0, map.width, map.height), props);
        }

        public void Refresh(int layer, RectInt area, bool props)
        {
            // Include neighboring corners and every row a modified rim can cover.
            var left = Math.Max(0, area.xMin - 1) / ChunkSize * ChunkSize;
            var bottom = Math.Max(0, area.yMin - MapTile.MaxHeight - 1) / ChunkSize * ChunkSize;
            for (var y = bottom; y < Math.Min(map.height, area.yMax + MapTile.MaxHeight + 1); y += ChunkSize)
            for (var x = left; x < Math.Min(map.width, area.xMax + 1); x += ChunkSize)
            {
                DrawChunk(layer, x, y, false);
                if (props) DrawChunk(layer, x, y, true);
            }
        }

        private void DrawChunk(int layer, int x0, int y0, bool objects)
        {
            vertices.Clear();
            uv.Clear();
            indices.Clear();
            var endX = Math.Min(x0 + ChunkSize, map.width);
            for (int y = Math.Min(y0 + ChunkSize, map.height) - 1; y >= y0; y--)
            for (int x = x0; x < endX; x++)
            {
                var tile = map.Resolve(layer, x, y);
                if (tile.Ground == MapGround.Empty) continue;
                if (objects) DrawProp(x, y, tile.Prop);
                else DrawSurface(layer, x, y, tile);
            }
            var key = new Vector3Int(x0, y0, layer * 2 + (objects ? 1 : 0));
            if (!chunks.TryGetValue(key, out var mesh))
            {
                if (vertices.Count == 0) return;
                var go = create($"{(objects ? "物件" : "地面")} · {layer} ({x0}, {y0})", root.transform);
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.sortingOrder = -32000 + layer * 64 + (objects ? 32 - y0 / ChunkSize : 0);
                mesh = new Mesh { name = go.name, hideFlags = HideFlags.DontSave };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                chunks.Add(key, mesh);
            }
            mesh.Clear();
            if (vertices.Count == 0) return;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
        }

        private void DrawSurface(int layer, int x, int y, MapCell cell)
        {
            var variant = (int)(Hash(x, y) & 3);
            if ((cell.Flags & MapFlags.Steps) != 0)
            {
                int sides = (map.Resolve(layer, x - 1, y).Flags & MapFlags.Steps) == 0 ? 1 : 0;
                if ((map.Resolve(layer, x + 1, y).Flags & MapFlags.Steps) == 0) sides |= 2;
                Quad(x, y, 12 + sides, 0);
                return;
            }
            if (cell.Depth > 0)
            {
                var bottom = map.CliffDepth(layer, x, y - 1) == 0;
                var tier = cell.Depth == 1 ? (bottom ? 3 : 0) : (bottom ? 2 : 1);
                Quad(x, y, 4 * tier + variant, 3);
                return;
            }
            var raw = map.At(layer, x, y);
            int north = map.At(layer, x, y + 1), east = map.At(layer, x + 1, y);
            int south = map.At(layer, x, y - 1), west = map.At(layer, x - 1, y);
            bool Other(int value) => (value & 255) != (raw & 255);
            if (cell.Ground is MapGround.Dirt or MapGround.Water)
            {
                int mask = (Other(north) ? 1 : 0) | (Other(east) ? 2 : 0) |
                    (Other(south) ? 4 : 0) | (Other(west) ? 8 : 0);
                var water = cell.Ground == MapGround.Water;
                Quad(x, y, mask, water ? 2 : 1);
                int col = water ? 4 : 0;
                if ((mask & 9) == 0 && Other(map.At(layer, x - 1, y + 1))) Quad(x, y, col, 7);
                if ((mask & 3) == 0 && Other(map.At(layer, x + 1, y + 1))) Quad(x, y, col + 1, 7);
                if ((mask & 6) == 0 && Other(map.At(layer, x + 1, y - 1))) Quad(x, y, col + 2, 7);
                if ((mask & 12) == 0 && Other(map.At(layer, x - 1, y - 1))) Quad(x, y, col + 3, 7);
            }
            else if (cell.Ground == MapGround.Planks) Quad(x, y, 8 + variant % 2, 0);
            else if (cell.Ground == MapGround.Rock) Quad(x, y, 10 + variant % 2, 0);
            else Quad(x, y, (cell.Height > 0 ? 4 : 0) + variant, 0);
            if (cell.Height == 0 || cell.Ground == MapGround.Planks) return;
            int edge = (MapTile.Height(north) < cell.Height ? 1 : 0) | (MapTile.Height(east) < cell.Height ? 2 : 0)
                | (MapTile.Height(south) < cell.Height ? 4 : 0) | (MapTile.Height(west) < cell.Height ? 8 : 0);
            if (edge != 0) Quad(x, y, edge, 4);
        }

        public static uint Hash(int x, int y)
        {
            uint h = unchecked((uint)(x * 73856093 ^ y * 19349663 ^ 987713));
            h = unchecked((h ^ (h >> 16)) * 0x7feb352d);
            return h ^ (h >> 15);
        }

        public static RectInt PropRect(MapProp prop) => prop switch
        {
            MapProp.Pine => new RectInt(0, 5, 2, 2),
            MapProp.Boulder => new RectInt(2, 5, 2, 2),
            MapProp.Tent => new RectInt(4, 5, 3, 2),
            MapProp.Fence => new RectInt(7, 5, 1, 1),
            MapProp.Campfire => new RectInt(8, 5, 1, 1),
            _ => new RectInt(9, 5, 1, 1)
        };

        private void DrawProp(int x, int y, MapProp prop)
        {
            if (prop == MapProp.None) return;
            var rect = PropRect(prop);
            Quad(x + (1 - rect.width) * .5f, y, rect.x, rect.y, rect.width, rect.height);
        }

        private void Quad(float x, float y, int tx, int ty, int w = 1, int h = 1)
        {
            var i = vertices.Count;
            vertices.Add(new Vector3(x, y));
            vertices.Add(new Vector3(x, y + h));
            vertices.Add(new Vector3(x + w, y + h));
            vertices.Add(new Vector3(x + w, y));
            float left = tx / 16f, right = (tx + w) / 16f, top = 1 - ty / 8f, bottom = 1 - (ty + h) / 8f;
            uv.Add(new Vector2(left, bottom));
            uv.Add(new Vector2(left, top));
            uv.Add(new Vector2(right, top));
            uv.Add(new Vector2(right, bottom));
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
        }

        public void Dispose()
        {
            if (root) { root.SetActive(false); Release(root); }
            foreach (var mesh in chunks.Values) Release(mesh);
            chunks.Clear();
        }

        private static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
