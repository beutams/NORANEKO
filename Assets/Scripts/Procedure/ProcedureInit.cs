using System.Threading;
using System.Threading.Tasks;
using Noraneko.Configuration;
using UnityEngine;
using GameFramework.Fsm;
using GameFramework.Procedure;
using Noraneko.Platform;
using Noraneko.SceneManagement;
using Noraneko.UI;
using UnityEngine.Scripting;
using UnityGameFramework.Runtime;

namespace Noraneko.Procedure
{
    [Preserve]
    public sealed class ProcedureInit : ProcedureBase
    {
        private SubSceneComponent scenes;
        private CancellationTokenSource lifetime;
        private Task configuration;

        protected override void OnEnter(IFsm<IProcedureManager> owner)
        {
            lifetime = new CancellationTokenSource();
            configuration = GlobalConfig.LoadAsync(lifetime.Token);
            scenes = GameEntry.GetComponent<SubSceneComponent>();
            if (scenes != null) scenes.Initialize();
            GameEntry.GetComponent<SdkComponent>()?.Initialize();
        }

        protected override void OnUpdate(IFsm<IProcedureManager> owner, float elapsedSeconds, float realElapsedSeconds)
        {
            if (configuration is not { IsCompleted: true } || UIManager.Instance == null ||
                scenes == null || !scenes.IsReady) return;
            if (configuration.IsFaulted) Debug.LogException(configuration.Exception.GetBaseException());

            ChangeState<ProcedureMenu>(owner);
        }

        protected override void OnLeave(IFsm<IProcedureManager> owner, bool isShutdown)
        {
            lifetime?.Cancel();
            lifetime?.Dispose();
            lifetime = null;
            configuration = null;
        }
    }
}
