using System;
using System.Threading.Tasks;
using GameFramework.Fsm;
using GameFramework.Procedure;
using Noraneko.Multiplayer;
using Noraneko.Resource;
using Noraneko.UI;
using Noraneko.UI.Screens.Prefab_0b7ca0bb2a2a1c90f3e715581d0cf1cf;
using Noraneko.UI.Screens.Prefab_49d47e355e8ad0d44b04ac0e2a8bbbef;
using UnityEngine;
using UnityEngine.Scripting;
using UnityGameFramework.Runtime;

namespace Noraneko.Procedure
{
    [Preserve]
    public sealed class ProcedureMenu : ProcedureBase
    {
        internal const string OpenSearchKey = "Noraneko.OpenWorldSearch";
        private Task<UIWindow> openingMenu;
        private Task<UIWindow> openingSearch;
        private MatchmakingComponent session;
        private UIWindow menuWindow;
        private UIWindow searchWindow;
        private bool startRequested;
        private bool showSearch;
        private string pendingWorld;

        protected override void OnEnter(IFsm<IProcedureManager> owner)
        {
            startRequested = false;
            showSearch = owner.GetData<VarBoolean>(OpenSearchKey)?.Value == true;
            owner.RemoveData(OpenSearchKey);
            pendingWorld = null;
            session = GameEntry.GetComponent<MatchmakingComponent>();
            session?.Initialize();
            openingMenu = UIManager.Instance.OpenInitialUI(
                new MainUIContent(() => startRequested = true, session != null ? RequestSearch : null));
        }

        protected override void OnUpdate(IFsm<IProcedureManager> owner, float elapsedSeconds, float realElapsedSeconds)
        {
            if (openingMenu?.IsCompleted == true)
            {
                if (openingMenu.IsCompletedSuccessfully) menuWindow = openingMenu.Result;
                else if (openingMenu.IsFaulted) Debug.LogException(openingMenu.Exception.GetBaseException());
                openingMenu = null;
            }

            if (menuWindow?.IsOpen != true) return;
            if (startRequested && !showSearch)
            {
                ChangeState<ProcedureLocalGame>(owner);
                return;
            }
            if (session == null) return;
            if (session.TryTakeInvite(out var invited)) pendingWorld = invited;
            if (!string.IsNullOrEmpty(pendingWorld) && !session.IsBusy)
            {
                owner.SetData(ProcedureJoinWorld.TargetKey, (VarString)pendingWorld);
                ChangeState<ProcedureJoinWorld>(owner);
                return;
            }
            UpdateSearchWindow();
        }

        private void RequestSearch()
        {
            startRequested = false;
            showSearch = true;
        }

        private void UpdateSearchWindow()
        {
            if (openingSearch != null)
            {
                if (!openingSearch.IsCompleted) return;
                if (openingSearch.IsCompletedSuccessfully) searchWindow = openingSearch.Result;
                else
                {
                    if (openingSearch.IsFaulted) Debug.LogException(openingSearch.Exception.GetBaseException());
                    showSearch = false;
                }
                openingSearch = null;
            }

            if (!showSearch)
            {
                if (searchWindow != null) UIManager.Instance.CloseUI(searchWindow);
                searchWindow = null;
                return;
            }
            if (searchWindow?.IsOpen == true) return;
            openingSearch = UIManager.Instance.OpenResourceUIAsync(AssetPath.GetUI("LobbySearchUI"), menuWindow.GroupName,
                new LobbySearchUIContent(session, () => showSearch = false, id => pendingWorld = id));
        }

        protected override void OnLeave(IFsm<IProcedureManager> owner, bool isShutdown)
        {
            if (session != null) session.ClearSearch();
            CloseWindow(searchWindow, openingSearch);
            CloseWindow(menuWindow, openingMenu);
            searchWindow = null;
            openingSearch = null;
            menuWindow = null;
            openingMenu = null;
            pendingWorld = null;
            session = null;
        }

        internal static async void CloseWindow(UIWindow window, Task<UIWindow> pending = null)
        {
            try
            {
                if (window == null && pending != null) window = await pending;
                var ui = UIManager.Instance;
                if (ui != null && window?.IsOpen == true) ui.CloseUI(window);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.LogException(ex); }
        }
    }
}
