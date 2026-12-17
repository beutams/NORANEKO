using UnityEngine;

namespace Noraneko.UI
{
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class TransitionView : UIView
    {
        private CanvasGroup canvasGroup;

        protected override void OnOpen(UIContent content)
        {
            canvasGroup = GetComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = true;
        }

        internal void SetOpacity(float opacity) => canvasGroup.alpha = opacity;
    }
}
