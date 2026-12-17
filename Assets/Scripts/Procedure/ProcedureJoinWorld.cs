using System;
using System.Threading;
using System.Threading.Tasks;
using GameFramework.Fsm;
using GameFramework.Procedure;
using Noraneko.Multiplayer;
using Noraneko.Resource;
using Noraneko.UI;
using Noraneko.UI.Screens.Prefab_6cd8427fb3d34bd9846849143940fd15;
using Noraneko.Worlds;
using UnityEngine;
using UnityEngine.Scripting;
using UnityGameFramework.Runtime;

namespace Noraneko.Procedure
{
    [Preserve]
    public sealed class ProcedureJoinWorld : ProcedureBase
    {
        internal const string TargetKey = "Noraneko.TargetWorld";
        private WorldComponent worlds;
        private MatchmakingComponent session;
        private CancellationTokenSource lifetime;
        private Task joining;
        private Task<UIWindow> opening;
        private WorldConnectionUIModel status;
        private UIWindow window;
        private bool backRequested;

        protected override void OnEnter(IFsm<IProcedureManager> owner)
        {
            var id = owner.GetData<VarString>(TargetKey)?.Value;
            owner.RemoveData(TargetKey);
            worlds = GameEntry.GetComponent<WorldComponent>();
            session = GameEntry.GetComponent<MatchmakingComponent>();
            session?.Initialize();
            lifetime = new CancellationTokenSource();
            status = new WorldConnectionUIModel();
            backRequested = false;
            opening = UIManager.Instance.OpenResourceUIAsync(AssetPath.GetUI("WorldConnectionUI"), "Main",
                new WorldConnectionUIContent(status, () => backRequested = true));
            joining = JoinAsync(id, lifetime.Token);
        }

        private Task JoinAsync(string id, CancellationToken cancellation) =>
            worlds == null || session == null || string.IsNullOrEmpty(id)
                ? Task.FromException(new InvalidOperationException("无法获取目标世界或联机组件。"))
                : session.JoinWorldAsync(worlds, id, cancellation);

        protected override void OnUpdate(IFsm<IProcedureManager> owner, float elapsedSeconds, float realElapsedSeconds)
        {
            if (opening?.IsCompleted == true)
            {
                if (opening.IsCompletedSuccessfully) window = opening.Result;
                else
                {
                    if (opening.IsFaulted) Debug.LogException(opening.Exception.GetBaseException());
                    backRequested = true;
                }
                opening = null;
            }
            if (backRequested)
            {
                owner.SetData(ProcedureMenu.OpenSearchKey, (VarBoolean)true);
                ChangeState<ProcedureMenu>(owner);
                return;
            }
            if (joining == null) return;
            if (joining.IsFaulted)
            {
                status.Message = joining.Exception.GetBaseException().Message;
                joining = null;
                if (worlds != null) worlds.DisposeGameWorlds();
                return;
            }
            if (joining.IsCanceled)
            {
                backRequested = true;
                return;
            }
            status.Message = session != null ? session.Status ?? "正在连接…" : "正在连接…";
            if (joining.IsCompletedSuccessfully && session != null && !session.GuestConnected)
            {
                joining = null;
                if (worlds != null) worlds.DisposeGameWorlds();
            }
        }

        protected override void OnLeave(IFsm<IProcedureManager> owner, bool isShutdown)
        {
            lifetime?.Cancel();
            lifetime?.Dispose();
            lifetime = null;
            ProcedureMenu.CloseWindow(window, opening);
            window = null;
            opening = null;
            var unfinished = joining;
            joining = null;
            if (unfinished != null) ObserveCompletion(unfinished);
            try { if (session != null) session.CloseWorld(); }
            finally { if (worlds != null) worlds.DisposeGameWorlds(); }
        }

        private static async void ObserveCompletion(Task task)
        {
            try { await task; }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.LogWarning(ex.Message); }
        }
    }
}
