using System;
using System.Threading;
using System.Threading.Tasks;
using GameFramework.Resource;
using Noraneko.Animations;
using Noraneko.Resource;
using Unity.Entities;
using DataTableComponent = UnityGameFramework.Runtime.DataTableComponent;
using ResourceComponent = UnityGameFramework.Runtime.ResourceComponent;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.Animations
{
    // Unity object ownership stays outside the unmanaged playback data.
    internal sealed class AnimationResources : IComponentData
    {
        public ResourceComponent Resources;
        public AnimationFrameLibrary Library;
    }

    internal static class AnimationRuntimeSetup
    {
        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            var table = await DataTableLoader<AnimationSetData>.LoadAsync(
                GameEntry.GetComponent<DataTableComponent>(), AnimationSetData.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!world.IsCreated) throw new OperationCanceledException();
            var manager = world.EntityManager;
            Entity holder;
            using (var lookup = manager.CreateEntityQuery(ComponentType.ReadOnly<AnimationResources>()))
                holder = lookup.GetSingletonEntity();
            var resources = manager.GetComponentObject<AnimationResources>(holder);
            if (resources.Library != null) return;

            var gf = GameEntry.GetComponent<ResourceComponent>();
            if (gf == null) throw new InvalidOperationException("动画帧库需要 GF Resource。");
            var loaded = new TaskCompletionSource<AnimationFrameLibrary>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var registration = timeout.Token.Register(() => loaded.TrySetCanceled());
            gf.LoadAsset(AnimationFrameLibrary.AssetName, typeof(AnimationFrameLibrary), new LoadAssetCallbacks(
                (path, asset, duration, userData) =>
                {
                    if (asset is AnimationFrameLibrary library && loaded.TrySetResult(library)) return;
                    if (asset != null && gf != null) gf.UnloadAsset(asset);
                    loaded.TrySetException(new InvalidOperationException($"动画帧库类型不匹配。{path}"));
                },
                (path, status, message, userData) =>
                    loaded.TrySetException(new InvalidOperationException($"加载动画帧库失败。{path} {message}"))));

            var frames = await loaded.Task;
            var database = default(AnimationDatabase);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (!world.IsCreated) throw new OperationCanceledException();
                if (resources.Library != null) return;
                database = AnimationDatabase.Build(table.GetAllDataRows(), frames);
                manager.AddComponentData(holder, database);
                resources.Resources = gf;
                resources.Library = frames;
                frames = null;
                database = default;
            }
            finally
            {
                database.Dispose();
                if (frames != null && gf != null) gf.UnloadAsset(frames);
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class AnimationInitializationSystem : SystemBase
    {
        private Entity holder;
        private EntityQuery missingSamples;
        private AnimationResources resources;

        protected override void OnCreate()
        {
            holder = EntityManager.CreateEntity();
            EntityManager.SetName(holder, "Animation Resources");
            resources = new AnimationResources();
            EntityManager.AddComponentObject(holder, resources);
            missingSamples = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<AnimationComponent>() },
                None = new[] { ComponentType.ReadOnly<AnimationSampleComponent>() }
            });
            RequireForUpdate(missingSamples);
        }

        protected override void OnUpdate() => EntityManager.AddComponent<AnimationSampleComponent>(missingSamples);

        protected override void OnDestroy()
        {
            if (EntityManager.Exists(holder) && EntityManager.HasComponent<AnimationDatabase>(holder))
            {
                // The sampling job holds a read-only view of the index, not a component lookup.
                EntityManager.CompleteDependencyBeforeRW<AnimationSampleComponent>();
                EntityManager.CompleteDependencyBeforeRW<AnimationDatabase>();
                EntityManager.GetComponentData<AnimationDatabase>(holder).Dispose();
                EntityManager.RemoveComponent<AnimationDatabase>(holder);
            }
            if (resources?.Resources != null && resources.Library != null)
                resources.Resources.UnloadAsset(resources.Library);
        }
    }
}
