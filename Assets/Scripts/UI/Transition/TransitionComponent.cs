using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityGameFramework.Runtime;

namespace Noraneko.UI
{
    public sealed class TransitionSettings
    {
        public TransitionView OverlayPrefab { get; }
        public float FadeInSeconds { get; }
        public float FadeOutSeconds { get; }
        public Func<IDisposable> AcquireFadeInGate { get; }
        public Func<IDisposable> AcquireOperationGate { get; }
        public Func<IDisposable> AcquireFadeOutGate { get; }

        public TransitionSettings(float fadeInSeconds = 0.25f, float fadeOutSeconds = 0.25f,
            TransitionView overlayPrefab = null, Func<IDisposable> acquireFadeInGate = null,
            Func<IDisposable> acquireOperationGate = null, Func<IDisposable> acquireFadeOutGate = null)
        {
            FadeInSeconds = fadeInSeconds;
            FadeOutSeconds = fadeOutSeconds;
            OverlayPrefab = overlayPrefab;
            AcquireFadeInGate = acquireFadeInGate;
            AcquireOperationGate = acquireOperationGate;
            AcquireFadeOutGate = acquireFadeOutGate;
        }
    }

    [DisallowMultipleComponent]
    public sealed class TransitionComponent : GameFrameworkComponent
    {
        private UIManager activeUI;
        private UIWindow activeWindow;
        private IDisposable activeGate;

        public bool IsRunning { get; private set; }

        public async Task<bool> RunAsync(Func<CancellationToken, Task<bool>> operation,
            TransitionSettings settings = null, CancellationToken cancellationToken = default)
        {
            if (operation == null) throw new ArgumentNullException(nameof(operation));
            if (this == null) throw new ObjectDisposedException(nameof(TransitionComponent));
            if (IsRunning) throw new InvalidOperationException("已有转场正在进行。");

            settings ??= new TransitionSettings();
            ValidateDuration(settings.FadeInSeconds, nameof(settings.FadeInSeconds));
            ValidateDuration(settings.FadeOutSeconds, nameof(settings.FadeOutSeconds));
            var ui = UIManager.Instance;
            if (ui == null) throw new InvalidOperationException("转场需要已初始化的 UIManager。");

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken, cancellationToken);
            var cancellation = lifetime.Token;
            cancellation.ThrowIfCancellationRequested();
            IsRunning = true;
            activeUI = ui;
            UIWindow window = null;
            try
            {
                ReplaceGate(settings.AcquireFadeInGate);
                window = await ui.OpenTransitionOverlay(parent =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    return CreateOverlay(parent, settings.OverlayPrefab);
                });
                cancellation.ThrowIfCancellationRequested();
                activeWindow = window;
                var view = (TransitionView)window.View;
                if (!window.IsOpen || view == null) throw new OperationCanceledException("转场遮罩已关闭。");

                await FadeAsync(view, 0f, 1f, settings.FadeInSeconds, cancellation);
                // Give the fully opaque frame a chance to render before calling the loader.
                await Awaitable.NextFrameAsync(cancellation);
                if (!window.IsOpen || view == null) throw new OperationCanceledException("转场遮罩已关闭。");
                try
                {
                    ReplaceGate(settings.AcquireOperationGate);
                    var result = await operation(cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    return result;
                }
                finally
                {
                    if (!cancellation.IsCancellationRequested && window.IsOpen && view != null)
                    {
                        ReplaceGate(settings.AcquireFadeOutGate);
                        await FadeAsync(view, 1f, 0f, settings.FadeOutSeconds, cancellation);
                    }
                }
            }
            finally
            {
                EndTransition(ui, window);
            }
        }

        private static TransitionView CreateOverlay(Transform parent, TransitionView prefab)
        {
            if (prefab != null) return Instantiate(prefab, parent, false);

            var overlay = new GameObject("Black Transition", typeof(RectTransform), typeof(CanvasGroup),
                typeof(Image), typeof(TransitionView));
            var rect = (RectTransform)overlay.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            overlay.GetComponent<Image>().color = Color.black;
            return overlay.GetComponent<TransitionView>();
        }

        private static async Awaitable FadeAsync(TransitionView view, float from, float to, float seconds,
            CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            view.SetOpacity(from);
            for (var elapsed = 0f; elapsed < seconds;)
            {
                await Awaitable.NextFrameAsync(cancellation);
                if (view == null) throw new OperationCanceledException("转场遮罩已关闭。");
                elapsed += Time.unscaledDeltaTime;
                view.SetOpacity(Mathf.Lerp(from, to, elapsed / seconds));
            }
            view.SetOpacity(to);
        }

        private void ReplaceGate(Func<IDisposable> acquire)
        {
            var previous = activeGate;
            activeGate = acquire?.Invoke();
            previous?.Dispose();
        }

        private void EndTransition(UIManager ui, UIWindow window)
        {
            var gate = activeGate;
            activeGate = null;
            activeUI = null;
            activeWindow = null;
            try
            {
                if (ui != null && window?.IsOpen == true) ui.CloseUI(window);
            }
            finally
            {
                IsRunning = false;
                gate?.Dispose();
            }
        }

        private static void ValidateDuration(float seconds, string parameterName)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
                throw new ArgumentOutOfRangeException(parameterName, "转场时长必须是有限的非负数。");
        }

        private void OnDestroy() => EndTransition(activeUI, activeWindow);
    }
}
