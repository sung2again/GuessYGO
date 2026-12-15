using System;
using QFramework;
using UnityEngine;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed partial class GuessTable
    {
        private LanDiscovery browser;
        private RectTransform nearby;
        private Text hintText;
        private Button hintButton;
        private Text countdown;
        private double countdownEnd;
        private int displayedSeconds;

        private static string Duration(int seconds) => seconds == 0 ? "不限时" : seconds + " 秒";
        private static string Rules(int rounds, bool hints, int seconds) =>
            $"{rounds} 轮  ·  {(hints ? "提示模式" : "经典模式")}  ·  {Duration(seconds)}";

        private void Browse(Transform form)
        {
            ui.Label(form, "附近的房间", 31, 184, 240, 38, 17, Ink, bold: true);
            browser = LanDiscovery.Open(host: false);
            ui.Action(form, "刷新", 349, 184, 84, 38, () =>
            {
                if (browser == null)
                    browser = LanDiscovery.Open(host: false);
                browser?.Refresh();
                DrawNearby();
            });
            RectTransform clip = Place(form, "Nearby viewport", 31, 231, 402, 140);
            clip.gameObject.AddComponent<RectMask2D>();
            var scroll = clip.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = clip;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 48;
            nearby = Place(clip, "Nearby rooms", 0, 0, 402, 140);
            scroll.content = nearby;
            DrawNearby();
        }

        private void DrawNearby()
        {
            ClearChildren(nearby);
            int count = browser?.Rooms.Count ?? 0;
            nearby.sizeDelta = new Vector2(402, Mathf.Max(140, count * 72 - 4));
            if (count == 0)
            {
                ui.Box(nearby, "Empty list", 0, 0, 402, 140, Deep);
                ui.Label(nearby, browser == null ? "自动发现不可用，可手动输入地址" :
                    "正在查找可加入的房间…\n请确认房主已建房，且双方在同一局域网", 8, 0, 386, 140,
                    15, Muted, TextAnchor.MiddleCenter);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                LanDiscovery.Listing room = browser.Rooms[i];
                Button join = ui.Action(nearby, "Join nearby", 0, 72 * i, 402, 68, () =>
                {
                    ipEntry.text = room.Address;
                    EnterRoom();
                }, showCaption: false);
                Transform row = join.transform;
                Fit(ui.Label(row, room.host, 14, 4, 242, 32, 17, Ink, bold: true), 12);
                ui.Label(row, room.players + " / 8", 264, 4, 58, 32, 15, Green, TextAnchor.MiddleRight);
                ui.Label(row, Rules(room.rounds, room.hints, room.seconds), 14, 34, 310, 28, 14, Muted);
                ui.Label(row, "加入 →", 326, 0, 72, 68, 15, Gold, TextAnchor.MiddleCenter, true);
            }
        }

        private void StopBrowsing()
        {
            browser?.Dispose();
            browser = null;
            nearby = null;
        }

        private void LobbyOptions(Transform right, RoomView room, bool host)
        {
            DrawSideHeading(right, "房间设置");
            if (!host)
            {
                ui.Label(right, Rules(room.rounds, room.hints, room.seconds), 30, 94, InnerWidth, 47, 20, Gold, bold: true);
                ui.Label(right, room.hints ? "猜中得 3 分。查看一次提示后猜中得 2 分，查看两次或三次后猜中得 1 分。" :
                    "每轮猜中得 1 分。猜错或跳过不得分。", 30, 142, InnerWidth, 79, 16, Ink);
                ui.Label(right, room.seconds == 0 ? "所有人提交后，或房主提前翻牌时结算。" :
                    "时间到自动翻牌，未提交视为跳过。", 30, 223, InnerWidth, 52, 15, Muted);
                return;
            }

            var system = this.GetSystem<RoomSystem>();
            string ip = system.HostAddress;
            ui.Metric(right, ip, 31, 85, 185, 43, 24, Ink);
            ui.Action(right, "复制", 221, 86, 72, 41, () =>
            {
                GUIUtility.systemCopyBuffer = ip;
                ShowNotice("已复制 " + ip);
            });
            ui.Action(right, "切换", 299, 86, 72, 41, () => this.SendCommand<NextAddressCommand>())
                .interactable = system.HasMoreAddresses;
            DrawRoundButtons(right, room, 137);
            ui.Action(right, "经典 · 猜中 +1", 30, 189, 167, 43, () => Play("hints", 0), !room.hints);
            ui.Action(right, "提示 · 最高 +3", 204, 189, 167, 43, () => Play("hints", 1), room.hints);
            for (int i = 0; i < 4; i++)
            {
                int seconds = i * 30;
                ui.Action(right, Duration(seconds), 30 + 87 * i, 241, 80, 42, () => Play("timer", seconds),
                    room.seconds == seconds, size: 15);
            }
        }

        private void UpdateHint(RoomView room)
        {
            if (hintButton == null)
                return;
            int level = room.hintLevel;
            hintButton.interactable = level < 3;
            hintButton.GetComponentInChildren<Text>().text = level == 3 ? "提示已用完" :
                $"提示 {level + 1}  ·  用后 +{RoomGame.Points(level + 1)}";
            hintText.text = (level == 0 ? "未使用提示" : room.hint) + $"   猜中 +{RoomGame.Points(level)}";
        }

        private void UpdateCountdown()
        {
            if (countdown == null)
                return;
            int left = Math.Max(0, (int)Math.Ceiling(countdownEnd - Time.realtimeSinceStartupAsDouble));
            if (left == displayedSeconds)
                return;
            displayedSeconds = left;
            countdown.text = $"{left / 60:00}:{left % 60:00}";
            countdown.color = left <= 10 ? Red : Ink;
        }
    }
}
