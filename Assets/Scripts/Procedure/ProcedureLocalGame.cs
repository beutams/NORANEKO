using System;
using System.Threading;
using System.Threading.Tasks;
using GameFramework.Fsm;
using GameFramework.Procedure;
using Noraneko.ECS.BehaviorTrees;
using Noraneko.ECS.Buffs;
using Noraneko.ECS.Prefabs;
using Noraneko.ECS.Quests;
using Noraneko.Levels;
using Noraneko.Skills;
using Noraneko.ECS.StateScripts;
using Noraneko.StateScripts;
using Noraneko.Multiplayer;
using Noraneko.Resource;
using Noraneko.UI;
using Noraneko.UI.Screens.Prefab_a068b417f3c3361e24cdeafb64b71f34;
using Noraneko.Worlds;
using UnityEngine;
using UnityEngine.Scripting;
using UnityGameFramework.Runtime;

namespace Noraneko.Procedure
{
    [Preserve]
    public sealed class ProcedureLocalGame : ProcedureBase
    {
        private LevelComponent levels;
        private WorldComponent worlds;
        private MatchmakingComponent session;
        private CancellationTokenSource lifetime;
        private Task<UIWindow> entering;
        private UIWindow worldPanel;
        private bool returnRequested;

        protected override void OnEnter(IFsm<IProcedureManager> owner)
        {
            levels = GameEntry.GetComponent<LevelComponent>();
            worlds = GameEntry.GetComponent<WorldComponent>();
            session = GameEntry.GetComponent<MatchmakingComponent>();
            session?.Initialize();
            lifetime = new CancellationTokenSource();
            returnRequested = false;
            entering = StartWorldAsync(lifetime.Token);
        }

        private async Task<UIWindow> StartWorldAsync(CancellationToken cancellation)
        {
            if (levels == null || worlds == null || session == null || !worlds.CreateGameWorlds())
                throw new InvalidOperationException("无法创建本地游戏的组件或 World。");
            await Task.WhenAll(
                EntityPrefabRuntimeSetup.InitializeAsync(worlds.ServerWorld, cancellation),
                EntityPrefabRuntimeSetup.InitializeAsync(worlds.ClientWorld, cancellation),
                Noraneko.ECS.Animations.AnimationRuntimeSetup.InitializeAsync(worlds.ClientWorld, cancellation),
                SkillRuntimeSetup.InitializeAsync(worlds.ServerWorld, cancellation),
                SkillRuntimeSetup.InitializeAsync(worlds.ClientWorld, cancellation),
                QuestRuntimeUtility.InitializeAsync(worlds.ServerWorld, cancellation),
                BehaviorTreeRuntimeSetup.InitializeAsync(worlds.ServerWorld, cancellation),
                StateScriptRuntimeSetup.InitializeAsync(worlds.ServerWorld, StateScriptSide.Server, cancellation),
                StateScriptRuntimeSetup.InitializeAsync(worlds.ClientWorld, StateScriptSide.Client, cancellation));
            await BuffRuntimeSetup.InitializeAsync(worlds.ServerWorld, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var port = GameConnection.Listen(worlds.ServerWorld);
            var connection = GameConnection.Connect(worlds.ClientWorld, port);
            await GameConnection.WaitForHandshakeAsync(worlds.ClientWorld, connection, cancellation);
            if (!await levels.EnterInitialLevelAsync())
                throw new InvalidOperationException("无法加载初始关卡。");
            cancellation.ThrowIfCancellationRequested();
            GameConnection.EnterLocalPlay(worlds.ClientWorld, worlds.ServerWorld, connection);
            return await UIManager.Instance.OpenResourceUIAsync(AssetPath.GetUI("LobbyRoomUI"), "Main",
                new LobbyRoomUIContent(session, port, () => returnRequested = true));
        }

        protected override void OnUpdate(IFsm<IProcedureManager> owner, float elapsedSeconds, float realElapsedSeconds)
        {
            if (entering?.IsCompleted == true)
            {
                var completed = entering;
                entering = null;
                if (completed.IsCompletedSuccessfully) worldPanel = completed.Result;
                else
                {
                    if (completed.IsFaulted) Debug.LogException(completed.Exception.GetBaseException());
                    returnRequested = true;
                }
            }
            if (returnRequested) ChangeState<ProcedureMenu>(owner);
        }

        protected override void OnLeave(IFsm<IProcedureManager> owner, bool isShutdown)
        {
            lifetime?.Cancel();
            lifetime?.Dispose();
            lifetime = null;
            ProcedureMenu.CloseWindow(worldPanel, entering);
            worldPanel = null;
            entering = null;
            try
            {
                if (session != null) session.CloseWorld();
            }
            finally
            {
                try { if (levels != null) levels.LeaveGame(); }
                finally { if (worlds != null) worlds.DisposeGameWorlds(); }
            }
        }
    }
}
