using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Noraneko.UI
{
    [Serializable]
    internal sealed class UIGroupDefinition
    {
        public string name = "Main";
        public int sortingOrder;
    }

    internal sealed class UIGroup
    {
        private readonly List<UIWindow> windows = new List<UIWindow>();

        public string Name { get; }
        public Transform Container { get; }
        public Canvas SortingCanvas { get; }
        public bool OwnsContainer { get; }
        public IReadOnlyList<UIWindow> Windows => windows;

        public UIGroup(string name, Transform container, Canvas sortingCanvas)
        {
            Name = name;
            Container = container;
            SortingCanvas = sortingCanvas;
        }

        public UIGroup(Transform root, UIGroupDefinition definition)
        {
            Name = definition.name;
            var group = new GameObject(Name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            group.layer = root.gameObject.layer;

            var rect = (RectTransform)group.transform;
            rect.SetParent(root, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            Container = rect;
            OwnsContainer = true;

            SortingCanvas = group.GetComponent<Canvas>();
            SortingCanvas.overrideSorting = true;
            SortingCanvas.sortingOrder = definition.sortingOrder;
        }

        public void Attach(UIWindow window, int index)
        {
            windows.Insert(index, window);
            window.View.transform.SetParent(Container, false);
            PlaceWindow(window, index);
        }

        public bool Move(UIWindow window, int index)
        {
            var previous = windows.IndexOf(window);
            if (previous < 0 || previous == index) return false;
            windows.RemoveAt(previous);
            windows.Insert(index, window);
            PlaceWindow(window, index);
            return true;
        }

        private void PlaceWindow(UIWindow window, int index)
        {
            if (window.View == null) return;
            var transform = window.View.transform;
            for (var next = index + 1; next < windows.Count; next++)
            {
                var nextView = windows[next].View;
                if (nextView == null) continue;
                var siblingIndex = nextView.transform.GetSiblingIndex();
                if (transform.GetSiblingIndex() < siblingIndex) siblingIndex--;
                transform.SetSiblingIndex(siblingIndex);
                return;
            }
            transform.SetAsLastSibling();
        }

        public void Remove(UIWindow window, Transform staging)
        {
            if (windows.Remove(window) && window.View != null)
                window.View.transform.SetParent(staging, false);
        }

        public void CollectPresentation(Dictionary<UIWindow, UIPresentation> result)
        {
            var covered = false;
            for (var index = windows.Count - 1; index >= 0; index--)
            {
                var window = windows[index];
                if (window.View == null || window.JumpHiddenBy != null)
                {
                    result[window] = UIPresentation.Hidden;
                    continue;
                }

                result[window] = covered ? window.View.WhenCovered switch
                {
                    UICoverBehavior.Hide => UIPresentation.Hidden,
                    UICoverBehavior.Pause => UIPresentation.Paused,
                    _ => UIPresentation.Visible
                } : UIPresentation.Visible;
                if (window.CoversBelow) covered = true;
            }
        }
    }
}
