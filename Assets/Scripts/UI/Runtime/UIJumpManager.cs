using System.Collections.Generic;

namespace Noraneko.UI
{
    internal sealed class UIJumpManager
    {
        private sealed class JumpSnapshot
        {
            public UIWindow CurrentWindow;
            public readonly List<UIWindow> ElseWindows = new List<UIWindow>();
        }

        private readonly Dictionary<UIWindow, JumpSnapshot> snapshots = new Dictionary<UIWindow, JumpSnapshot>();
        private readonly List<UIWindow> trackableWindows = new List<UIWindow>();
        private readonly List<UIWindow> closeOnJump = new List<UIWindow>();

        public void RecordOpen(UIWindow window)
        {
            var windows = window.View.CanBeTracked ? trackableWindows : closeOnJump;
            windows.Add(window);
        }

        public (List<UIWindow> Tracked, List<UIWindow> Closing) Capture(UIWindow destination, UIWindow currentWindow)
        {
            var tracked = new List<UIWindow>();
            var closing = new List<UIWindow>(closeOnJump);
            var snapshot = new JumpSnapshot();
            foreach (var window in trackableWindows)
            {
                if (window.JumpHiddenBy != null || window.View == null) continue;
                if (!destination.View.TrackPreviousOnJump)
                {
                    closing.Add(window);
                    continue;
                }

                tracked.Add(window);
                if (window == currentWindow) snapshot.CurrentWindow = window;
                else snapshot.ElseWindows.Add(window);
            }

            if (tracked.Count != 0) snapshots.Add(destination, snapshot);
            return (tracked, closing);
        }

        public List<UIWindow> TakeRestoreOrder(UIWindow destination)
        {
            var order = new List<UIWindow>();
            if (!snapshots.Remove(destination, out var snapshot)) return order;

            if (snapshot.CurrentWindow != null) order.Add(snapshot.CurrentWindow);
            order.AddRange(snapshot.ElseWindows);
            return order;
        }

        public void Forget(UIWindow window)
        {
            trackableWindows.Remove(window);
            closeOnJump.Remove(window);
            foreach (var snapshot in snapshots.Values)
            {
                if (snapshot.CurrentWindow == window) snapshot.CurrentWindow = null;
                snapshot.ElseWindows.Remove(window);
            }
        }
    }
}
