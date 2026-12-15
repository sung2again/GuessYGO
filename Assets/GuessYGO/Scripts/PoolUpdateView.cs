using System;
using QFramework;
using UnityEngine;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed class PoolUpdateView : IController, IDisposable
    {
        private readonly RectTransform overlay;
        private readonly RectTransform progress;
        private readonly RectTransform fill;
        private readonly Text label;
        private readonly IUnRegister binding;
        private readonly IUnRegister completed;
        private readonly TableCanvas ui;
        private readonly TableMotion motion;
        private RectTransform toast;
        private float hideAt;

        public IArchitecture GetArchitecture() => GameArchitecture.Interface;

        public PoolUpdateView(Transform parent, TableCanvas ui, TableMotion motion)
        {
            this.ui = ui;
            this.motion = motion;
            overlay = Place(parent, "Daily pool updates", 0, 0, 328, 78);
            overlay.anchorMin = overlay.anchorMax = overlay.pivot = new Vector2(0.5f, 1);
            overlay.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            progress = Place(overlay, "Daily download", 80, 12, 168, 31);
            label = ui.Label(progress, "", 0, 0, 168, 22, 14, Muted, TextAnchor.MiddleCenter);
            Rule(progress, 0, 26, 168, 3, Line);
            fill = Rule(progress, 0, 26, 168, 3, Gold).rectTransform;
            binding = this.GetModel<GameUIModel>().Daily.RegisterWithInitValue(ShowProgress);
            completed = this.RegisterEvent<DailyPoolReady>(_ => ShowToast());
        }

        public void Resize(GameViewport viewport)
        {
            overlay.localScale = Vector3.one * (viewport.Compact ? 0.8f : 1);
            progress.anchoredPosition = new Vector2(80, viewport.Compact ? -12 : -36);
        }

        private void ShowProgress(DownloadState state)
        {
            progress.gameObject.SetActive(state.Label != null);
            label.text = state.Label;
            fill.localScale = new Vector3(state.Progress, 1, 1);
        }

        private void ShowToast()
        {
            overlay.SetAsLastSibling();
            if (toast != null)
                UnityEngine.Object.Destroy(toast.gameObject);
            toast = Place(overlay, "Daily cards ready", 0, 8, 328, 62);
            ui.Box(toast, "Shadow", 0, 3, 328, 62, new Color(0, 0, 0, 0.26f));
            ui.PanelBox(toast, "Notification", 0, 0, 328, 62, Panel, Line);
            ui.Box(toast, "Card stamp", 14, 11, 40, 40, Green);
            Rule(toast, 24, 30, 10, 3, Deep).rectTransform.localRotation = Quaternion.Euler(0, 0, -45);
            Rule(toast, 29, 36, 18, 3, Deep).rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
            ui.Label(toast, "今日卡池已更新", 68, 7, 235, 25, 17, Ink, bold: true);
            ui.Label(toast, $"{RoomGame.RoomPoolSize} 张卡牌及卡图已就绪", 68, 32, 238, 22, 14, Muted);
            motion.Enter(toast, Vector2.up * 84, 0.28f);
            hideAt = Time.unscaledTime + 3;
        }

        public void Tick()
        {
            if (toast == null || Time.unscaledTime < hideAt)
                return;
            motion.Exit(toast, Vector2.up * 84, 0.23f);
            toast = null;
        }

        public void Dispose()
        {
            binding.UnRegister();
            completed.UnRegister();
        }
    }
}
