using System;
using System.Threading;
using System.Threading.Tasks;
using GameFramework.Resource;
using Noraneko.Resource;
using Unity.Entities;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Levels
{
    internal sealed class LevelMap : IDisposable
    {
        private ResourceComponent resources;
        private Material material;
        private GameObject root;
        private MapMeshView view;
        private BlobAssetReference<MapBlob> blob;
        public BlobAssetReference<MapBlob> Blob => blob;

        public async Task PrepareAsync(int mapId, float timeout, CancellationToken cancellation)
        {
            if (mapId == 0) return;
            var table = await DataTableLoader<MapDataRow>.LoadAsync(GameEntry.GetComponent<DataTableComponent>(),
                MapDataRow.AssetName, cancellation, timeout);
            var map = table.GetDataRow(mapId)?.Record;
            if (map == null || map.fragment) throw new InvalidOperationException($"找不到预制地图 #{mapId}。");
            resources = GameEntry.GetComponent<ResourceComponent>();
            if (resources == null) throw new InvalidOperationException("预制地图需要 GF Resource。");
            var result = new TaskCompletionSource<Material>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(timeout));
            using var cancel = deadline.Token.Register(() => result.TrySetCanceled());
            resources.LoadAsset(MapMeshView.MaterialPath, typeof(Material), new LoadAssetCallbacks(
                (path, asset, duration, userData) =>
                {
                    if (asset is Material value && value.mainTexture && result.TrySetResult(value)) return;
                    if (resources && asset != null) resources.UnloadAsset(asset);
                    result.TrySetException(new InvalidOperationException($"地图材质或图集无效。{path}"));
                },
                (path, status, message, userData) =>
                    result.TrySetException(new InvalidOperationException($"加载地图材质失败。{path} {message}"))));
            try { material = await result.Task; }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException("加载预制地图材质超时。");
            }
            cancellation.ThrowIfCancellationRequested();
            blob = MapBlob.Build(map);
            root = new GameObject($"Map #{map.id} · {map.name}");
            root.SetActive(false);
            view = new MapMeshView(map, material, root, CreateChunk);
            view.Build();
        }

        private static GameObject CreateChunk(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        public void Publish()
        {
            if (root) root.SetActive(true);
        }

        public void Dispose()
        {
            view?.Dispose();
            view = null;
            if (resources && material) resources.UnloadAsset(material);
            material = null;
            if (blob.IsCreated) blob.Dispose();
            blob = default;
        }
    }
}
