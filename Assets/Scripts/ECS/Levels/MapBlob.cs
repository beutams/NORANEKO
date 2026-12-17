using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.Levels
{
    public struct MapCell
    {
        public MapGround Ground;
        public MapProp Prop;
        public MapFlags Flags;
        public byte Height, Depth;
        public bool Walkable => Ground != MapGround.Empty && (Flags & MapFlags.Blocked) == 0;
    }

    public struct MapBlob
    {
        public int Id, Width, Height, LayerCount;
        public float CellSize;
        public float2 Origin;
        public BlobArray<MapCell> Cells;

        public static BlobAssetReference<MapBlob> Build(MapRecord map)
        {
            map.Validate();
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<MapBlob>();
            root.Id = map.id;
            root.Width = map.width;
            root.Height = map.height;
            root.LayerCount = map.layers.Count;
            root.CellSize = map.cellSize;
            root.Origin = new float2(map.origin.x, map.origin.y);
            var cells = builder.Allocate(ref root.Cells, map.width * map.height * map.layers.Count);
            int index = 0;
            for (int l = 0; l < map.layers.Count; l++)
            for (int y = 0; y < map.height; y++)
            for (int x = 0; x < map.width; x++)
                cells[index++] = map.Resolve(l, x, y);
            return builder.CreateBlobAssetReference<MapBlob>(Allocator.Persistent);
        }

        public MapCell At(int layer, int x, int y)
        {
            if ((uint)layer >= LayerCount || (uint)x >= Width || (uint)y >= Height) return default;
            return Cells[(layer * Height + y) * Width + x];
        }
    }
}
