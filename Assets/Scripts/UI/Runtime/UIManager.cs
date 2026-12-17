using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameFramework.Resource;
using UnityEngine;
using UnityEngine.UI;
using UnityGameFramework.Runtime;

namespace Noraneko.UI
{
    [DisallowMultipleComponent]
    public sealed class UIManager : GameFrameworkComponent
    {
        [SerializeField] private Canvas uiRoot;
        [SerializeField] private UIGroupDefinition[] groups = { new UIGroupDefinition() };
        [SerializeField] private UIView initialWindow;
        [SerializeField] private string initialGroup = "Main";
        [SerializeField] private bool openInitialWindowOnStart = true;

        private readonly Dictionary<string, UIGroup> groupsByName = new Dictionary<string, UIGroup>(StringComparer.Ordinal);
        private readonly List<UIWindow> openWindows = new List<UIWindow>();
        private readonly UINavigationManager navigation = new UINavigationManager();
        private readonly UIJumpManager jumps = new UIJumpManager();
        private readonly Queue<(int Frame, string Group, UIWindow Parent, Func<UIWindow> Open,
            TaskCompletionSource<UIWindow> Completion)> pendingOpens = new();
        private Transform stagingRoot;
        private Canvas createdRoot;
        private bool shuttingDown;
        private bool refreshingPresentation;
        private bool presentationDirty;

        public static UIManager Instance => GameEntry.GetComponent<UIManager>();
        public UIWindow CurrentWindow => navigation.CurrentWindow;

        protected override void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                Destroy(this);
                return;
            }

            base.Awake();
        }

        private async void Start()
        {
            if (initialWindow == null) return;
            if (initialWindow.gameObject.scene.IsValid()) initialWindow.gameObject.SetActive(false);
            if (!openInitialWindowOnStart) return;

            try
            {
                await OpenInitialUI();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (this != null) Debug.LogException(exception, this);
            }
        }

        public Task<UIWindow> OpenInitialUI(UIContent content = null)
        {
            if (initialWindow == null)
                return Task.FromException<UIWindow>(new InvalidOperationException("尚未配置初始界面。"));

            if (initialWindow.gameObject.scene.IsValid())
                return EnqueueOpen(initialGroup, () => OpenInitialWindow(content));

            return OpenUI(initialWindow, initialGroup, content);
        }

        private UIWindow OpenInitialWindow(UIContent content)
        {
            var group = FindGroup(initialGroup);
            var window = AttachWindow(initialWindow, group, content, null, true);
            FinishOpen(window, true);
            return window;
        }

        public Task<UIWindow> OpenUI(UIView prefab, string groupName, UIContent content = null,
            bool recordInHistory = true, bool coverPrevious = true)
        {
            return EnqueueOpen(groupName, () => OpenAt(prefab, groupName, null, content, recordInHistory, coverPrevious));
        }

        internal Task<UIWindow> OpenTransitionOverlay(Func<Transform, UIView> createView)
        {
            const string groupName = "Transition";
            return EnqueueOpen(groupName, () =>
            {
                var group = FindGroup(groupName);
                if (groupsByName.Values.Any(other => other != group &&
                    other.SortingCanvas.sortingOrder >= group.SortingCanvas.sortingOrder))
                    throw new InvalidOperationException("Transition 必须是排序最高的 UI 组。");

                var window = AttachWindow(createView(stagingRoot), group, null, null, false);
                RefreshPresentation();
                return window;
            });
        }

        // Index zero is the bottom of this group's stack.
        public Task<UIWindow> InsertUI(UIView prefab, string groupName, int index, UIContent content = null,
            bool recordInHistory = true, bool coverPrevious = true)
        {
            return EnqueueOpen(groupName, () => OpenAt(prefab, groupName, index, content, recordInHistory, coverPrevious));
        }

        public Task<UIWindow> OpenChildUI(UIWindow parent, UIView prefab, UIContent content = null,
            int? index = null, bool coverPrevious = true)
        {
            return EnqueueOpen(parent?.GroupName, () =>
            {
                var group = FindChildGroup(parent);
                var window = CreateWindow(prefab, group, content, parent, coverPrevious, index);
                RefreshPresentation();
                return window;
            }, parent);
        }

        private Task<UIWindow> EnqueueOpen(string groupName, Func<UIWindow> open, UIWindow parent = null)
        {
            if (this == null || shuttingDown)
                return Task.FromException<UIWindow>(new ObjectDisposedException(nameof(UIManager)));

            var completion = new TaskCompletionSource<UIWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingOpens.Enqueue((Time.frameCount, groupName, parent, open, completion));
            return completion.Task;
        }

        private void Update()
        {
            // A request made by a lifecycle callback is also deferred, even while draining the queue.
            while (pendingOpens.TryPeek(out var request) && request.Frame != Time.frameCount)
            {
                pendingOpens.Dequeue();
                try
                {
                    request.Completion.SetResult(request.Open());
                }
                catch (Exception exception)
                {
                    request.Completion.SetException(exception);
                }
            }
        }

        private void CancelPendingOpens(string groupName = null, UIWindow parent = null)
        {
            var count = pendingOpens.Count;
            for (var index = 0; index < count; index++)
            {
                var request = pendingOpens.Dequeue();
                if ((groupName == null || request.Group == groupName) && (parent == null || request.Parent == parent))
                    request.Completion.SetCanceled();
                else pendingOpens.Enqueue(request);
            }
        }

        private UIWindow OpenAt(UIView prefab, string groupName, int? index, UIContent content,
            bool recordInHistory, bool coverPrevious)
        {
            var owner = recordInHistory ? null : navigation.CurrentWindow;
            var window = CreateWindow(prefab, FindGroup(groupName), content, owner, recordInHistory && coverPrevious, index);
            FinishOpen(window, recordInHistory, index.HasValue);
            return window;
        }

        private void FinishOpen(UIWindow window, bool recordInHistory, bool inserted = false)
        {
            jumps.RecordOpen(window);
            if (recordInHistory && window.View.TrackInNavigation)
            {
                navigation.RecordOpen(window);
                if (inserted) navigation.SyncGroupOrder(window.Group);
            }
            RefreshPresentation();
        }

        public async Task<UIWindow> OpenResourceUIAsync(string assetName, string groupName, UIContent content = null,
            bool recordInHistory = true, bool coverPrevious = true)
        {
            if (this == null || shuttingDown) throw new ObjectDisposedException(nameof(UIManager));
            if (string.IsNullOrEmpty(assetName) || !assetName.StartsWith("Assets/", StringComparison.Ordinal))
                throw new ArgumentException("界面资源必须使用 Assets/ 下的资源路径。", nameof(assetName));

            var resources = GameEntry.GetComponent<ResourceComponent>();
            if (resources == null)
                throw new InvalidOperationException("加载资源界面需要已初始化的 Game Framework ResourceComponent。");

            var loaded = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            resources.LoadAsset(assetName, typeof(GameObject), new LoadAssetCallbacks(
                (_, asset, _, _) => loaded.TrySetResult(asset),
                (_, _, message, _) => loaded.TrySetException(new InvalidOperationException(message))));

            var asset = await loaded.Task;
            var retained = false;
            try
            {
                var prefab = asset as GameObject;
                var view = prefab != null ? prefab.GetComponent<UIView>() : null;
                if (view == null) throw new InvalidOperationException($"界面资源 {assetName} 缺少 UIView。");

                var window = await OpenUI(view, groupName, content, recordInHistory, coverPrevious);
                if (window.IsOpen)
                {
                    window.ReleaseAsset = () => { if (resources != null) resources.UnloadAsset(asset); };
                    retained = true;
                }
                return window;
            }
            finally
            {
                if (!retained && resources != null) resources.UnloadAsset(asset);
            }
        }

        public Task<UIWindow> JumpTo(UIView prefab, string groupName, UIContent content = null)
        {
            return EnqueueOpen(groupName, () => ExecuteJump(prefab, groupName, content));
        }

        private UIWindow ExecuteJump(UIView prefab, string groupName, UIContent content)
        {
            var previous = navigation.CurrentWindow;
            var destination = CreateWindow(prefab, FindGroup(groupName), content, null, true);
            if (destination.View.TrackInNavigation) navigation.RecordOpen(destination);

            var (tracked, closing) = jumps.Capture(destination, previous);
            jumps.RecordOpen(destination);
            foreach (var window in tracked)
            {
                if (window.Owner != null && closing.Contains(window.Owner)) window.Owner = null;
                window.JumpHiddenBy = destination;
            }

            foreach (var window in closing) CloseWindow(window, destination);

            RefreshPresentation();
            return destination;
        }

        public bool CloseUI(UIWindow window)
        {
            if (shuttingDown || window == null || !openWindows.Contains(window)) return false;
            CloseWindow(window);
            RefreshPresentation();
            return true;
        }

        public void ClearUI(string groupName = null)
        {
            if (shuttingDown) return;
            var windows = groupName == null ? openWindows.ToArray() : FindGroup(groupName).Windows.ToArray();
            CancelPendingOpens(groupName);
            for (var index = windows.Length - 1; index >= 0; index--)
                CloseWindow(windows[index]);
            RefreshPresentation();
        }

        public bool SetUIOrder(UIWindow window, int index)
        {
            if (shuttingDown || window == null || !openWindows.Contains(window)) return false;
            if (index < 0 || index >= window.Group.Windows.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (!window.Group.Move(window, index)) return false;
            navigation.SyncGroupOrder(window.Group);
            RefreshPresentation();
            return true;
        }

        public IReadOnlyList<UIWindow> GetUIOrder(string groupName) => FindGroup(groupName).Windows.ToArray();

        public IReadOnlyList<UIWindow> GetChildUIOrder(UIWindow parent)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            return parent.ChildGroup?.Windows.ToArray() ?? Array.Empty<UIWindow>();
        }

        public bool ReturnToPrevious()
        {
            var current = navigation.CurrentWindow;
            if (current == null) return false;
            if (!navigation.HasPreviousWindow && !openWindows.Any(window => window.JumpHiddenBy == current))
                return false;
            return CloseUI(current);
        }

        private UIWindow CreateWindow(UIView prefab, UIGroup group, UIContent content, UIWindow owner,
            bool coversBelow, int? index = null)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            if (index.HasValue && (index.Value < 0 || index.Value > group.Windows.Count))
                throw new ArgumentOutOfRangeException(nameof(index));

            var view = Instantiate(prefab, stagingRoot, false);
            return AttachWindow(view, group, content, owner, coversBelow, index);
        }

        private UIWindow AttachWindow(UIView view, UIGroup group, UIContent content, UIWindow owner,
            bool coversBelow, int? index = null)
        {
            view.gameObject.SetActive(false);
            var window = new UIWindow(view, content, group, owner, coversBelow);
            try
            {
                view.Open(content);
                group.Attach(window, Mathf.Min(index ?? group.Windows.Count, group.Windows.Count));
                if (owner != null && owner.ChildGroup == group && !owner.IsOpen)
                    throw new InvalidOperationException("打开子界面时，父界面已关闭。");
                openWindows.Add(window);
                return window;
            }
            catch
            {
                group.Remove(window, stagingRoot);
                DisposeWindow(window);
                throw;
            }
        }

        private UIGroup FindGroup(string groupName)
        {
            if (shuttingDown) throw new ObjectDisposedException(nameof(UIManager));
            if (string.IsNullOrWhiteSpace(groupName)) throw new ArgumentException("需要指定界面组。", nameof(groupName));
            EnsureGroups();
            if (!groupsByName.TryGetValue(groupName, out var group))
                throw new ArgumentException($"未配置界面组 {groupName}。", nameof(groupName));
            return group;
        }

        private UIGroup FindChildGroup(UIWindow parent)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            if (!openWindows.Contains(parent) || parent.View == null)
                throw new InvalidOperationException("父界面必须已由当前 UIManager 打开。");

            var root = parent.View.ChildUIRoot;
            if (root == null || (root != parent.View.transform && !root.IsChildOf(parent.View.transform)))
                throw new InvalidOperationException("请将 Child UI Root 设为父界面自身或其子节点。");

            return parent.ChildGroup ??= new UIGroup(parent.GroupName, root, parent.Group.SortingCanvas);
        }

        private void EnsureGroups()
        {
            if (stagingRoot != null) return;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var definition in groups)
            {
                if (definition == null || string.IsNullOrWhiteSpace(definition.name) || !names.Add(definition.name))
                    throw new InvalidOperationException("界面组必须配置唯一的非空名称。");
            }

            var root = uiRoot;
            if (root == null)
            {
                var rootObject = new GameObject("UI Root", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
                rootObject.transform.SetParent(transform, false);
                createdRoot = rootObject.GetComponent<Canvas>();
                createdRoot.renderMode = RenderMode.ScreenSpaceOverlay;
                rootObject.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                root = createdRoot;
            }
            var staging = new GameObject("UI Staging");
            staging.SetActive(false);
            staging.transform.SetParent(transform, false);
            stagingRoot = staging.transform;

            foreach (var definition in groups)
                groupsByName.Add(definition.name, new UIGroup(root.transform, definition));
        }

        private void RefreshPresentation()
        {
            presentationDirty = true;
            if (refreshingPresentation) return;

            refreshingPresentation = true;
            try
            {
                while (presentationDirty && !shuttingDown)
                {
                    presentationDirty = false;
                    var states = new Dictionary<UIWindow, UIPresentation>(openWindows.Count);
                    foreach (var group in groupsByName.Values) group.CollectPresentation(states);
                    foreach (var window in openWindows) window.ChildGroup?.CollectPresentation(states);
                    foreach (var window in openWindows.ToArray())
                    {
                        if (presentationDirty) break;
                        var state = states[window];
                        if (window.Owner != null && states.TryGetValue(window.Owner, out var ownerState))
                        {
                            if (ownerState == UIPresentation.Hidden) state = UIPresentation.Hidden;
                            else if (ownerState == UIPresentation.Paused && state == UIPresentation.Visible)
                                state = UIPresentation.Paused;
                        }
                        states[window] = state;
                        ApplyPresentation(window, state);
                    }
                }
            }
            finally
            {
                refreshingPresentation = false;
            }
        }

        private void ApplyPresentation(UIWindow window, UIPresentation state)
        {
            var view = window.View;
            var previous = window.Presentation;
            if (!window.IsOpen || view == null || previous == state) return;

            window.Presentation = state;
            try
            {
                if (state == UIPresentation.Hidden)
                {
                    view.gameObject.SetActive(false);
                    view.SetInputPaused(false);
                    return;
                }
                view.SetInputPaused(state == UIPresentation.Paused);
                view.gameObject.SetActive(true);
                if (!window.IsOpen) return;
                if (previous == UIPresentation.Pending || previous == UIPresentation.Hidden)
                {
                    var groupCanvas = window.Group.SortingCanvas;
                    foreach (var canvas in view.GetComponentsInChildren<Canvas>(true))
                    {
                        // GraphicRaycaster compares these too, even when the Canvas inherits draw order.
                        canvas.sortingLayerID = groupCanvas.sortingLayerID;
                        canvas.sortingOrder = groupCanvas.sortingOrder;
                        canvas.overrideSorting = false;
                    }
                }
                if (state == UIPresentation.Paused) view.Pause(window.Content);
                else if (previous == UIPresentation.Hidden || previous == UIPresentation.Paused)
                    view.Resume(window.Content);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        private void CloseWindow(UIWindow window, UIWindow replacementCover = null)
        {
            if (!openWindows.Remove(window)) return;
            CancelPendingOpens(parent: window);
            var cover = replacementCover ?? window.JumpHiddenBy;
            navigation.RecordClose(window);
            var restore = jumps.TakeRestoreOrder(window);
            jumps.Forget(window);

            foreach (var dependent in openWindows.ToArray())
                if (dependent.Owner == window) CloseWindow(dependent, cover ?? window);

            foreach (var hidden in openWindows)
                if (hidden.JumpHiddenBy == window && !restore.Contains(hidden)) restore.Add(hidden);

            window.Group.Remove(window, stagingRoot);
            DisposeWindow(window);
            foreach (var hidden in restore)
            {
                if (hidden.IsOpen && hidden.JumpHiddenBy == window) hidden.JumpHiddenBy = cover;
            }
        }

        private void DisposeWindow(UIWindow window)
        {
            window.IsOpen = false;
            try
            {
                if (window.View != null)
                {
                    window.View.gameObject.SetActive(false);
                    window.View.Close();
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
            finally
            {
                if (window.View != null) DestroyObject(window.View.gameObject);
                window.ReleaseAsset?.Invoke();
                window.ReleaseAsset = null;
            }
        }

        private void OnDestroy()
        {
            shuttingDown = true;
            CancelPendingOpens();
            for (var index = openWindows.Count - 1; index >= 0; index--) DisposeWindow(openWindows[index]);
            openWindows.Clear();
            foreach (var group in groupsByName.Values)
                if (group.OwnsContainer && group.Container != null) DestroyObject(group.Container.gameObject);
            if (stagingRoot != null) DestroyObject(stagingRoot.gameObject);
            if (createdRoot != null) DestroyObject(createdRoot.gameObject);
        }

        private static void DestroyObject(GameObject instance)
        {
            if (Application.isPlaying) Destroy(instance);
            else DestroyImmediate(instance);
        }
    }
}
