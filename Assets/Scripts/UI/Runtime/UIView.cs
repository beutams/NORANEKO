using UnityEngine;

namespace Noraneko.UI
{
    public abstract class UIContent
    {
    }

    public enum UICoverBehavior
    {
        Hide,
        Pause,
        KeepVisible
    }

    [DisallowMultipleComponent]
    public abstract class UIView : MonoBehaviour
    {
        [SerializeField] private GameObject childUIRoot;
        [SerializeField] private bool trackPreviousOnJump = true;
        [SerializeField] private bool canBeTracked = true;
        [SerializeField] private bool trackInNavigation = true;
        [SerializeField] private UICoverBehavior whenCovered = UICoverBehavior.Hide;

        private CanvasGroup inputGroup;
        private bool inputPaused;
        private bool wasInteractable;
        private bool wasBlockingRaycasts;

        internal Transform ChildUIRoot => childUIRoot != null ? childUIRoot.transform : null;
        internal bool TrackPreviousOnJump => trackPreviousOnJump;
        internal bool CanBeTracked => canBeTracked;
        internal bool TrackInNavigation => trackInNavigation;
        internal UICoverBehavior WhenCovered => whenCovered;

        internal void Open(UIContent content) => OnOpen(content);
        internal void Pause(UIContent content) => OnPause(content);
        internal void Resume(UIContent content) => OnResume(content);
        internal void Close() => OnClose();

        internal void SetInputPaused(bool paused)
        {
            if (inputPaused == paused) return;
            inputPaused = paused;
            if (paused)
            {
                if (inputGroup == null && !TryGetComponent(out inputGroup))
                    inputGroup = gameObject.AddComponent<CanvasGroup>();

                wasInteractable = inputGroup.interactable;
                wasBlockingRaycasts = inputGroup.blocksRaycasts;
                inputGroup.interactable = false;
                inputGroup.blocksRaycasts = false;
            }
            else if (inputGroup != null)
            {
                inputGroup.interactable = wasInteractable;
                inputGroup.blocksRaycasts = wasBlockingRaycasts;
            }
        }

        protected abstract void OnOpen(UIContent content);

        protected virtual void OnPause(UIContent content)
        {
        }

        protected virtual void OnResume(UIContent content)
        {
        }

        protected virtual void OnClose()
        {
        }
    }
}
