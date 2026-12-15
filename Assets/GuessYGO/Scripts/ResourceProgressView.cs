using System;
using QFramework;
using UnityEngine;
using UnityEngine.UI;

namespace GuessYGO
{
    internal sealed class ResourceProgressView : IController
    {
        public IArchitecture GetArchitecture() => GameArchitecture.Interface;
        private readonly IUnRegister binding;
        private readonly RectTransform root;
        private readonly RectTransform panel;
        private readonly Image backdrop;
        private readonly Text status;
        private readonly RectTransform fill;
        private readonly Button retry;

        public ResourceProgressView(Transform parent, Font font, Action onRetry)
        {
            root = TableCanvas.Place(parent, "Resource download", 0, 0, 0, 0);
            TableCanvas.Fill(root);
            backdrop = TableCanvas.Rule(parent.parent, 0, 0, 0, 0, TableCanvas.Deep);
            TableCanvas.Fill(backdrop.rectTransform);
            backdrop.transform.SetAsFirstSibling();
            panel = TableCanvas.Place(root, "Progress", 0, 0, 460, 210);
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
            panel.anchoredPosition = Vector2.zero;

            Label(panel, font, "游戏王猜卡局", 0, 42, 30);
            status = Label(panel, font, "", 58, 40, 19);
            var track = TableCanvas.Rule(panel, 0, 110, 460, 8, TableCanvas.Line);
            fill = TableCanvas.Rule(track.transform, 0, 0, 460, 8, TableCanvas.Gold).rectTransform;

            var target = TableCanvas.Rule(panel, 156, 145, 148, 46, TableCanvas.Surface);
            target.raycastTarget = true;
            retry = target.gameObject.AddComponent<Button>();
            retry.targetGraphic = target;
            retry.onClick.AddListener(() => onRetry());
            Label(target.transform, font, "尝试加载", 0, 46, 18).rectTransform.sizeDelta = new Vector2(148, 46);
            binding = this.GetModel<GameUIModel>().Startup.Register(state =>
            {
                if (state.Label == null)
                    Failed();
                else
                    Show(state.Label, state.Progress);
            });
        }

        private static Text Label(Transform parent, Font font, string value, int top, int height, int size)
        {
            var label = TableCanvas.Place(parent, "Label", 0, top, 460, height).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.alignment = TextAnchor.MiddleCenter;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.color = TableCanvas.Ink;
            label.raycastTarget = false;
            label.text = value;
            return label;
        }

        private void Show(string message, float progress)
        {
            retry.gameObject.SetActive(false);
            status.text = message == "下载中" ? message + "  " + Mathf.FloorToInt(progress * 100) + "%" : message;
            fill.localScale = new Vector3(Mathf.Clamp01(progress), 1, 1);
        }

        private void Failed()
        {
            status.text = "无法加载游戏内容";
            retry.gameObject.SetActive(true);
        }

        public void Resize(GameViewport viewport) =>
            panel.localScale = Vector3.one * viewport.OverlayScale(panel.sizeDelta);

        public void Close()
        {
            binding.UnRegister();
            UnityEngine.Object.Destroy(root.gameObject);
            UnityEngine.Object.Destroy(backdrop.gameObject);
        }
    }
}
