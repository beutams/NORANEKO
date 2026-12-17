using System;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.SceneManagement;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.Prefabs
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class EntityPrefabInitializationSystem : SystemBase
    {
        private NativeHashMap<int, Entity> index;
        private Entity holder;
        internal bool IsReady { get; private set; }
        internal Exception Error { get; private set; }

        protected override void OnCreate()
        {
            RequireForUpdate<BakedEntityPrefab>();
        }

        protected override void OnUpdate()
        {
            Enabled = false;
            try
            {
                var entries = SystemAPI.GetSingletonBuffer<BakedEntityPrefab>(true);
                index = new NativeHashMap<int, Entity>(Math.Max(1, entries.Length), Allocator.Persistent);
                foreach (var entry in entries)
                {
                    if (entry.PrefabId <= 0 || !EntityManager.HasComponent<Prefab>(entry.Prefab) ||
                        !EntityManager.HasComponent<EntityPrefabId>(entry.Prefab) ||
                        EntityManager.GetComponentData<EntityPrefabId>(entry.Prefab).Value != entry.PrefabId ||
                        !index.TryAdd(entry.PrefabId, entry.Prefab))
                        throw new InvalidOperationException($"预制实体编号 {entry.PrefabId} 重复或与烘焙结果不一致。");
                }

                // Only publish the read-only view once the complete catalog is valid.
                holder = EntityManager.CreateEntity();
                EntityManager.SetName(holder, "Entity Prefab Registry");
                EntityManager.AddComponentData(holder, new EntityPrefabRegistry { Prefabs = index.AsReadOnly() });
                IsReady = true;
            }
            catch (Exception error)
            {
                if (index.IsCreated) index.Dispose();
                Error = error;
            }
        }

        protected override void OnDestroy()
        {
            if (EntityManager.Exists(holder))
            {
                EntityManager.CompleteDependencyBeforeRW<EntityPrefabRegistry>();
                EntityManager.DestroyEntity(holder);
            }
            if (index.IsCreated) index.Dispose();
        }
    }

    public static class EntityPrefabRuntimeSetup
    {
        public const string SceneId = "EntityPrefabs";

        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (world == null || !world.IsCreated) throw new InvalidOperationException("游戏 World 尚未创建。");
            var system = world.GetExistingSystemManaged<EntityPrefabInitializationSystem>();
            if (system == null) throw new InvalidOperationException($"{world.Name} 缺少实体预制初始化系统。");
            var scenes = GameEntry.GetComponent<SubSceneComponent>();
            if (scenes == null || !scenes.IsReady || !scenes.OpenScene(world, SceneId))
                throw new InvalidOperationException($"{world.Name} 无法打开 {SceneId} 子场景。");

            var deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (world.IsCreated)
            {
                cancellation.ThrowIfCancellationRequested();
                if (system.Error != null)
                    throw new InvalidOperationException($"{world.Name} 实体预制注册失败。", system.Error);
                var status = scenes.GetSceneStatus(world, SceneId);
                if (status == SubSceneStatus.Loaded && system.IsReady) return;
                if (status == SubSceneStatus.Failed || status == SubSceneStatus.NotLoaded)
                    throw new InvalidOperationException($"{world.Name} 加载 {SceneId} 失败。");
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    throw new TimeoutException($"{world.Name} 等待 {SceneId} 和预制实体注册表超时。");
                await Awaitable.NextFrameAsync(cancellation);
            }
            throw new OperationCanceledException("实体预制初始化期间 World 已销毁。", cancellation);
        }
    }
}
