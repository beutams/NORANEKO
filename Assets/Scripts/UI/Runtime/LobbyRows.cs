using System;
using UnityEngine;
using UnityEngine.UI;

namespace Noraneko.UI
{
    internal sealed class LobbyRows
    {
        private static Font font;
        private readonly ScrollRect scroll;
        private readonly RectTransform content;

        public LobbyRows(RectTransform container)
        {
            var viewport = NewRect("Viewport", container);
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(8, 8);
            viewport.offsetMax = new Vector2(-8, -8);
            viewport.gameObject.AddComponent<RectMask2D>();
            content = NewRect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 5;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll = container.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25;
        }

        public static void ApplyFont(Transform root)
        {
            foreach (var text in root.GetComponentsInChildren<Text>(true)) text.font = GetFont();
        }

        public void Clear()
        {
            for (var index = content.childCount - 1; index >= 0; index--)
            {
                var child = content.GetChild(index).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        public void Add(string label, string action = null, Action clicked = null, bool enabled = true)
        {
            var row = NewRect("Row", content);
            var image = row.gameObject.AddComponent<Image>();
            image.color = new Color(0.08f, 0.13f, 0.19f);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 39;
            AddText(row, label, new Vector2(0.02f, 0), new Vector2(action == null ? 0.98f : 0.77f, 1),
                TextAnchor.MiddleLeft);
            if (action == null) return;

            var actionRoot = NewRect("Action", row);
            actionRoot.anchorMin = new Vector2(0.79f, 0.08f);
            actionRoot.anchorMax = new Vector2(0.98f, 0.92f);
            actionRoot.sizeDelta = Vector2.zero;
            var graphic = actionRoot.gameObject.AddComponent<Image>();
            graphic.color = new Color(0.17f, 0.39f, 0.54f);
            var button = actionRoot.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            button.interactable = enabled;
            button.onClick.AddListener(() => clicked?.Invoke());
            AddText(actionRoot, action, Vector2.zero, Vector2.one, TextAnchor.MiddleCenter);
        }

        public void ResetScroll()
        {
            scroll.StopMovement();
            content.anchoredPosition = Vector2.zero;
        }

        private static void AddText(Transform parent, string copy, Vector2 min, Vector2 max, TextAnchor alignment)
        {
            var label = NewRect("Label", parent);
            label.anchorMin = min;
            label.anchorMax = max;
            label.sizeDelta = Vector2.zero;
            var text = label.gameObject.AddComponent<Text>();
            text.font = GetFont();
            text.fontSize = 17;
            text.color = Color.white;
            text.alignment = alignment;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = copy;
        }

        private static Font GetFont()
        {
            if (font == null)
                font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Arial" }, 17);
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return font;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            return rect;
        }
    }
}
