using System.Collections.Generic;

namespace Noraneko.UI
{
    internal sealed class UINavigationManager
    {
        private readonly List<UIWindow> historyList = new List<UIWindow>();

        public UIWindow CurrentWindow => historyList.FindLast(window => window.IsVisible && !window.IsPaused);
        public bool HasPreviousWindow => historyList.Count > 1;

        public void RecordOpen(UIWindow window) => historyList.Add(window);
        public void RecordClose(UIWindow window) => historyList.Remove(window);

        public void SyncGroupOrder(UIGroup group)
        {
            var inGroup = new List<UIWindow>();
            foreach (var window in group.Windows)
                if (historyList.Contains(window)) inGroup.Add(window);

            var next = 0;
            for (var index = 0; index < historyList.Count; index++)
                if (historyList[index].Group == group) historyList[index] = inGroup[next++];
        }
    }
}
