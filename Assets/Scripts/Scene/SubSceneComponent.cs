using System;
using System.Collections.Generic;
using GameFramework.Resource;
using Noraneko.Resource;
using Unity.Entities;
using Unity.Entities.Serialization;
using Unity.Scenes;
using UnityEngine;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;

namespace Noraneko.SceneManagement
{
    public enum SubSceneStatus
    {
        NotLoaded,
        Preloading,
        Preloaded,
        Loading,
        Loaded,
        Failed
    }

    [DisallowMultipleComponent]
    public sealed class SubSceneComponent : GameFrameworkComponent
    {
        private sealed class SceneEntry
        {
            public EntitySceneReference Reference;
            public Entity SceneEntity;
            public bool OpenRequested;
            public bool KeepOpen;
        }

        private sealed class WorldScenes
        {
            public readonly Dictionary<string, SceneEntry> Entries = new(StringComparer.Ordinal);
            public string CurrentSceneId;
            public string PendingSceneId;
        }

        private readonly Dictionary<World, WorldScenes> scenesByWorld = new();
        private readonly List<World> disposedWorlds = new();
        private ResourceComponent resources;
        private SubSceneCatalog catalog;
        private bool initializing;

        public bool IsReady => catalog != null;
        public string InitialSceneId => catalog != null ? catalog.InitialSceneId : null;
        public Camera MainCamera => Camera.main;

        public void Initialize()
        {
            if (initializing || IsReady) return;

            var gameFramework = GameEntry.GetComponent<BaseComponent>();
            resources = GameEntry.GetComponent<ResourceComponent>();
            if (gameFramework == null || resources == null)
            {
                Debug.LogError("加载子场景目录需要已注册的 GF Base 和 Resource 组件。", this);
                return;
            }

            initializing = true;
            if (!gameFramework.EditorResourceMode && resources.ResourceMode == ResourceMode.Package)
                resources.InitResources(LoadCatalog);
            else
                LoadCatalog();
        }

        private void LoadCatalog()
        {
            if (this == null || resources == null) return;

            resources.LoadAsset(SubSceneCatalog.AssetName, typeof(SubSceneCatalog), new LoadAssetCallbacks(
                (assetName, asset, duration, userData) =>
                {
                    initializing = false;
                    if (this != null && asset is SubSceneCatalog loaded && loaded.TryGetScene(loaded.InitialSceneId, out _))
                    {
                        catalog = loaded;
                        return;
                    }

                    if (resources != null && asset != null) resources.UnloadAsset(asset);
                    if (this != null) Debug.LogError($"子场景目录 {assetName} 缺少有效的初始场景。", this);
                },
                (assetName, status, message, userData) =>
                {
                    initializing = false;
                    if (this != null) Debug.LogError($"加载子场景目录 {assetName} 失败。{message}", this);
                }));
        }

        public bool PreloadScene(World world, string sceneId)
        {
            return RequestScene(world, sceneId, false, out _);
        }

        public bool OpenScene(World world, string sceneId)
        {
            if (!RequestScene(world, sceneId, true, out var entry)) return false;

            entry.KeepOpen = true;
            return true;
        }

        public bool SwitchScene(World world, string sceneId)
        {
            if (world != null && scenesByWorld.TryGetValue(world, out var existing) &&
                existing.PendingSceneId != null && existing.PendingSceneId != sceneId)
                return false;

            if (!RequestScene(world, sceneId, true, out _)) return false;

            scenesByWorld[world].PendingSceneId = sceneId;
            return true;
        }

        public string GetCurrentSceneId(World world)
        {
            return world != null && world.IsCreated && scenesByWorld.TryGetValue(world, out var scenes)
                ? scenes.CurrentSceneId
                : null;
        }

        public SubSceneStatus GetSceneStatus(World world, string sceneId)
        {
            if (world == null || !world.IsCreated || sceneId == null ||
                !scenesByWorld.TryGetValue(world, out var scenes) || !scenes.Entries.TryGetValue(sceneId, out var entry))
                return SubSceneStatus.NotLoaded;

            return ReadStatus(world, entry);
        }

        internal bool CommitLoadedScenePair(World client, World server, string sceneId)
        {
            if (!CanCommitScene(client, sceneId, out var clientScenes) ||
                !CanCommitScene(server, sceneId, out var serverScenes)) return false;

            clientScenes.CurrentSceneId = sceneId;
            serverScenes.CurrentSceneId = sceneId;
            return true;
        }

        private bool CanCommitScene(World world, string sceneId, out WorldScenes scenes)
        {
            scenes = null;
            return GetSceneStatus(world, sceneId) == SubSceneStatus.Loaded &&
                   scenesByWorld.TryGetValue(world, out scenes) && scenes.PendingSceneId == null;
        }

        public bool CloseScene(World world, string sceneId)
        {
            if (world == null || !world.IsCreated || sceneId == null ||
                !scenesByWorld.TryGetValue(world, out var scenes) || !scenes.Entries.Remove(sceneId, out var entry))
                return false;

            Unload(world, entry);
            if (scenes.CurrentSceneId == sceneId) scenes.CurrentSceneId = null;
            if (scenes.PendingSceneId == sceneId) scenes.PendingSceneId = null;
            return true;
        }

        private bool RequestScene(World world, string sceneId, bool open, out SceneEntry entry)
        {
            entry = null;
            if (!IsReady || world == null || !world.IsCreated || world.GetExistingSystem<SceneSystem>() == default ||
                !catalog.TryGetScene(sceneId, out var reference))
                return false;

            if (!scenesByWorld.TryGetValue(world, out var scenes))
            {
                scenes = new WorldScenes();
                scenesByWorld.Add(world, scenes);
            }

            if (scenes.Entries.TryGetValue(sceneId, out entry))
            {
                if (ReadStatus(world, entry) != SubSceneStatus.Failed)
                {
                    if (open && !entry.OpenRequested)
                    {
                        SceneSystem.LoadSceneAsync(world.Unmanaged, entry.SceneEntity);
                        entry.OpenRequested = true;
                    }

                    return true;
                }

                CloseScene(world, sceneId);
            }

            foreach (var existing in scenes.Entries.Values)
            {
                if (existing.Reference.Equals(reference)) return false;
            }

            var parameters = new SceneSystem.LoadParameters { AutoLoad = open };
            var sceneEntity = SceneSystem.LoadSceneAsync(world.Unmanaged, reference, parameters);
            if (sceneEntity == Entity.Null) return false;

            entry = new SceneEntry { Reference = reference, SceneEntity = sceneEntity, OpenRequested = open };
            scenes.Entries.Add(sceneId, entry);
            return true;
        }

        private static SubSceneStatus ReadStatus(World world, SceneEntry entry)
        {
            if (!world.EntityManager.Exists(entry.SceneEntity)) return SubSceneStatus.Failed;

            switch (SceneSystem.GetSceneStreamingState(world.Unmanaged, entry.SceneEntity))
            {
                case SceneSystem.SceneStreamingState.LoadedSectionEntities:
                    return entry.OpenRequested ? SubSceneStatus.Loading : SubSceneStatus.Preloaded;
                case SceneSystem.SceneStreamingState.LoadedSuccessfully:
                    return SubSceneStatus.Loaded;
                case SceneSystem.SceneStreamingState.Unloaded:
                case SceneSystem.SceneStreamingState.FailedLoadingSceneHeader:
                case SceneSystem.SceneStreamingState.LoadedWithSectionErrors:
                    return SubSceneStatus.Failed;
                default:
                    return entry.OpenRequested ? SubSceneStatus.Loading : SubSceneStatus.Preloading;
            }
        }

        private void Update()
        {
            foreach (var pair in scenesByWorld)
            {
                var world = pair.Key;
                var scenes = pair.Value;
                if (!world.IsCreated)
                {
                    disposedWorlds.Add(world);
                    continue;
                }

                var target = scenes.PendingSceneId;
                if (target == null) continue;

                var status = ReadStatus(world, scenes.Entries[target]);
                if (status == SubSceneStatus.Failed)
                {
                    scenes.PendingSceneId = null;
                    continue;
                }

                if (status != SubSceneStatus.Loaded) continue;

                var previous = scenes.CurrentSceneId;
                scenes.CurrentSceneId = target;
                scenes.PendingSceneId = null;
                if (previous != null && previous != target && !scenes.Entries[previous].KeepOpen)
                    CloseScene(world, previous);
            }

            foreach (var world in disposedWorlds) scenesByWorld.Remove(world);
            disposedWorlds.Clear();
        }

        private static void Unload(World world, SceneEntry entry)
        {
            if (world.EntityManager.Exists(entry.SceneEntity))
                SceneSystem.UnloadScene(world.Unmanaged, entry.SceneEntity, SceneSystem.UnloadParameters.DestroyMetaEntities);
        }

        private void OnDestroy()
        {
            foreach (var pair in scenesByWorld)
            {
                if (!pair.Key.IsCreated) continue;

                foreach (var entry in pair.Value.Entries.Values) Unload(pair.Key, entry);
            }

            scenesByWorld.Clear();
            if (catalog != null && resources != null) resources.UnloadAsset(catalog);
        }
    }
}
