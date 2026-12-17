using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Noraneko.UI
{
    public sealed class UINode
    {
        public GameObject GameObject { get; }
        public Transform Transform { get; }
        public RectTransform RectTransform { get; }
        public Button Button { get; }
        public Image Image { get; }
        public RawImage RawImage { get; }
        public Text Text { get; }
        public TMP_Text TextMeshPro { get; }
        public Toggle Toggle { get; }
        public Slider Slider { get; }
        public ScrollRect ScrollRect { get; }
        public InputField InputField { get; }
        public TMP_InputField TextMeshProInput { get; }
        public Dropdown Dropdown { get; }
        public CanvasGroup CanvasGroup { get; }

        public UINode(Transform transform)
        {
            if (transform == null) throw new ArgumentNullException(nameof(transform));

            Transform = transform;
            GameObject = transform.gameObject;
            RectTransform = transform as RectTransform;
            Button = transform.GetComponent<Button>();
            Image = transform.GetComponent<Image>();
            RawImage = transform.GetComponent<RawImage>();
            Text = transform.GetComponent<Text>();
            TextMeshPro = transform.GetComponent<TMP_Text>();
            Toggle = transform.GetComponent<Toggle>();
            Slider = transform.GetComponent<Slider>();
            ScrollRect = transform.GetComponent<ScrollRect>();
            InputField = transform.GetComponent<InputField>();
            TextMeshProInput = transform.GetComponent<TMP_InputField>();
            Dropdown = transform.GetComponent<Dropdown>();
            CanvasGroup = transform.GetComponent<CanvasGroup>();
        }

        public UINode BindChild(int siblingIndex, string expectedName)
        {
            if (siblingIndex < Transform.childCount)
            {
                var child = Transform.GetChild(siblingIndex);
                if (child.name == expectedName) return new UINode(child);
            }

            throw new InvalidOperationException(
                $"UIData 与预制体不一致：{Transform.name} 下找不到位置 {siblingIndex} 的 {expectedName}。请重新生成 UIData。");
        }
    }
}
