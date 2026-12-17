using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.Configuration;
using Noraneko.ECS.Variables;
using Noraneko.Gates;
using Noraneko.Resource;
using Noraneko.SceneManagement;
using Noraneko.UI;
using Noraneko.Worlds;
using Unity.Entities;
using UnityEngine;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;

namespace Noraneko.Levels
{
    public readonly struct LevelSwitchContext
    {
        public int LevelId { get; }
        public LevelSwitchContext(int levelId)
        {
            LevelId = levelId;
        }
    }

    [DisallowMultipleComponent]
    public sealed class LevelComponent : GameFrameworkComponent
    {
        private const string LevelsAsset = "Assets/Settings/Levels.txt";

        [SerializeField] private int initialLevelId = 1;
        [SerializeField, Min(1f)] private float loadTimeoutSeconds = 30f;

        private CancellationTokenSource switching;
        private LevelInstance currentLevel;
        private int lastInstanceId;

        public bool IsSwitching => switching != null;
        public LevelDefinitionRow CurrentLevel => currentLevel?.Definition;
        public LevelData CurrentData => currentLevel?.Data;

        public Task<bool> EnterInitialLevelAsync() =>
            SwitchLevelAsync(new LevelSwitchContext(GlobalConfig.GetInitialLevel(initialLevelId)));

        public async Task<bool> SwitchLevelAsync(LevelSwitchContext context)
        {
            if (IsSwitching || this == null) return false;

            var scenes = GameEntry.GetComponent<SubSceneComponent>();
            var worlds = GameEntry.GetComponent<WorldComponent>();
            var gate = GameEntry.GetComponent<GateComponent>();
            var transition = GameEntry.GetComponent<TransitionComponent>();
            var tables = GameEntry.GetComponent<DataTableComponent>();
            if (scenes == null || !scenes.IsReady || worlds == null || !worlds.IsReady ||
                gate == null || transition == null || tables == null)
                throw new InvalidOperationException("关卡切换需要已就绪的场景、双 World、门控、转场和数据表组件。");

            using var request = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            switching = request;
            var cancellation = request.Token;
            try
            {
                var definitions = await DataTableLoader<LevelDefinitionRow>.LoadAsync(tables, LevelsAsset,
                    cancellation, loadTimeoutSeconds);
                var definition = definitions?.GetDataRow(context.LevelId);
                if (definition == null)
                    throw new InvalidOperationException($"找不到关卡 {context.LevelId}。");

                cancellation.ThrowIfCancellationRequested();
                var next = new LevelInstance(definition, ++lastInstanceId,
                    worlds.ClientWorld, worlds.ServerWorld);
                using var pause = gate.Acquire(GateChannel.GameplayClock);
                return await transition.RunAsync(token => PrepareLevelAsync(scenes, next, token),
                    cancellationToken: cancellation);
            }
            finally
            {
                switching = null;
            }
        }

        internal void LeaveGame()
        {
            switching?.Cancel();
            var previous = currentLevel;
            currentLevel = null;
            if (previous != null) previous.Release(GameEntry.GetComponent<SubSceneComponent>(), keepScenes: false);
        }

        private async Task<bool> PrepareLevelAsync(SubSceneComponent scenes, LevelInstance next,
            CancellationToken cancellation)
        {
            var sceneId = next.Definition.SceneId;
            try
            {
                OpenTarget(scenes, next.Server, sceneId, ref next.OwnsServerScene);
                OpenTarget(scenes, next.Client, sceneId, ref next.OwnsClientScene);
                var deadline = Time.realtimeSinceStartupAsDouble + loadTimeoutSeconds;
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var serverStatus = scenes.GetSceneStatus(next.Server, sceneId);
                    var clientStatus = scenes.GetSceneStatus(next.Client, sceneId);
                    if (serverStatus == SubSceneStatus.Loaded && clientStatus == SubSceneStatus.Loaded) break;
                    if (IsUnavailable(serverStatus) || IsUnavailable(clientStatus))
                        throw new InvalidOperationException($"关卡场景 {sceneId} 在客户端或服务器加载失败。");
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                        throw new TimeoutException($"关卡场景 {sceneId} 加载超时。");
                    await Awaitable.NextFrameAsync(cancellation);
                }

                await next.Map.PrepareAsync(next.Definition.MapId, loadTimeoutSeconds, cancellation);
                cancellation.ThrowIfCancellationRequested();
                next.PrepareWorldState();
                cancellation.ThrowIfCancellationRequested();
                CommitLevel(scenes, next);
                return true;
            }
            finally
            {
                if (currentLevel != next) next.Release(scenes, keepScenes: false);
            }
        }

        private void CommitLevel(SubSceneComponent scenes, LevelInstance next)
        {
            var previous = currentLevel;
            var reuseScenes = previous != null && previous.Definition.SceneId == next.Definition.SceneId &&
                              previous.Client == next.Client && previous.Server == next.Server;
            next.Publish();
            if (!scenes.CommitLoadedScenePair(next.Client, next.Server, next.Definition.SceneId))
                throw new InvalidOperationException("双端关卡场景无法提交。");

            if (reuseScenes)
            {
                next.OwnsClientScene |= previous.OwnsClientScene;
                next.OwnsServerScene |= previous.OwnsServerScene;
            }
            currentLevel = next;
            previous?.Release(scenes, reuseScenes);
        }

        private static void OpenTarget(SubSceneComponent scenes, World world, string sceneId, ref bool owned)
        {
            var status = scenes.GetSceneStatus(world, sceneId);
            if (!scenes.OpenScene(world, sceneId))
                throw new InvalidOperationException($"无法在 {world?.Name} 打开关卡场景 {sceneId}。");
            owned = IsUnavailable(status);
        }

        private static bool IsUnavailable(SubSceneStatus status) =>
            status == SubSceneStatus.NotLoaded || status == SubSceneStatus.Failed;

        private void OnDestroy() => LeaveGame();

        private sealed class LevelInstance
        {
            private readonly Dictionary<int, BlobAssetReference<LevelGroupBlob>> blobs = new();
            private Entity clientState;
            private Entity serverState;

            public readonly LevelDefinitionRow Definition;
            public readonly LevelMap Map = new();
            public readonly LevelData Data;
            public readonly World Client;
            public readonly World Server;
            public bool OwnsClientScene;
            public bool OwnsServerScene;

            public LevelInstance(LevelDefinitionRow definition, int instanceId,
                World client, World server)
            {
                Definition = definition;
                Data = new LevelData(instanceId);
                Client = client;
                Server = server;
            }

            public void PrepareWorldState()
            {
                foreach (var group in Definition.Groups)
                    blobs.Add(group.Id, group.BuildBlob());

                PrepareWorldState(Server, ref serverState);
                PrepareWorldState(Client, ref clientState);
                Server.EntityManager.AddComponentData(serverState, new LevelRuntimeState
                {
                    LevelId = Definition.Id,
                    InstanceId = Data.LevelInstanceId,
                    Phase = LevelPhase.Active,
                    RemainingSeconds = Definition.Config.durationSeconds > 0 ? Definition.Config.durationSeconds : -1
                });
                Server.EntityManager.AddBuffer<LevelVariable>(serverState);
            }

            private void PrepareWorldState(World world, ref Entity state)
            {
                var manager = world.EntityManager;
                state = manager.CreateEntity(typeof(LevelWorldState), typeof(LevelGroupState), typeof(Disabled));
                manager.SetComponentData(state, new LevelWorldState
                {
                    Map = Map.Blob,
                    LevelId = Definition.Id,
                    InstanceId = Data.LevelInstanceId,
                    SpawnPosition = Definition.SpawnPosition,
                    SceneTime = Definition.Config.sceneTime,
                    EnvironmentPresetId = Definition.Config.environmentPresetId
                });
                var groups = manager.GetBuffer<LevelGroupState>(state);
                foreach (var placement in Definition.Groups)
                    groups.Add(new LevelGroupState
                    {
                        GroupId = placement.Id,
                        Offset = placement.Position,
                        Definition = blobs[placement.Id]
                    });
            }

            public void Publish()
            {
                Map.Publish();
                Server.EntityManager.RemoveComponent<Disabled>(serverState);
                Client.EntityManager.RemoveComponent<Disabled>(clientState);
            }

            public void Release(SubSceneComponent scenes, bool keepScenes)
            {
                DestroyState(Server, serverState);
                DestroyState(Client, clientState);
                Map.Dispose();
                foreach (var blob in blobs.Values) blob.Dispose();
                blobs.Clear();
                if (keepScenes || scenes == null) return;
                if (OwnsServerScene) scenes.CloseScene(Server, Definition.SceneId);
                if (OwnsClientScene) scenes.CloseScene(Client, Definition.SceneId);
            }

            private static void DestroyState(World world, Entity state)
            {
                if (world != null && world.IsCreated && state != Entity.Null && world.EntityManager.Exists(state))
                    world.EntityManager.DestroyEntity(state);
            }
        }
    }
}
