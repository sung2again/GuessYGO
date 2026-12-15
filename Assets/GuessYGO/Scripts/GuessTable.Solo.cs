using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed partial class GuessTable
    {
        private SoloRoom solo;
        private Text speaker, speech;
        private ScrollRect chat;
        private readonly List<Text> outcomes = new List<Text>();
        private int suggestionPage;

        private void SoloHeader()
        {
            bool small = viewport.Compact;
            float right = viewport.Size.x - (small ? 10 : 48);
            float y = small ? 6 : 32;
            float left = small ? 15 : 285;
            float width = viewport.Size.x / 2 - left - (small ? 78 : 96);
            if (!small)
                Pill(chrome, "单人模式", 953, 38, 128, Green);
            var bubble = ui.Box(chrome, "Live guess", left, y, width, 44, Surface).transform;
            var tail = Rule(bubble, 24, 36, 13, 13, Surface).rectTransform;
            tail.localRotation = Quaternion.Euler(0, 0, -45);
            speaker = ui.Label(bubble, "", 13, 0, 87, 44, 15, Gold, bold: true);
            Rule(bubble, 99, 10, 1, 24, Line);
            speech = ui.Label(bubble, "", 111, 0, width - 122, 44, small ? 16 : 18, Ink);
            Fit(speech, 12);
            float button = small ? 96 : 132;
            ui.Action(chrome, "聊天记录", right - button * 2 - 8, y, button, 45, OpenChat, true);
            ui.Action(chrome, "离开对局", right - button, y, button, 45,
                () => Confirm("离开对局？", "离开后将清空本局聊天记录。", "离开", Leave));
            UpdateSpeech();
        }

        private void UpdateSpeech()
        {
            SoloRoom.Speech line = solo.Latest;
            speaker.text = line?.Speaker ?? "单人模式";
            speaker.color = line?.Player == RoomGame.HostId ? Gold : Green;
            speech.text = line?.Text ?? (solo.View.phase == RoomPhase.Lobby
                ? "7 位 AI 已入座，选好轮数就能开始。" : $"第 {solo.View.round} 轮，大家正在猜卡…");
            if (chat != null)
                UpdateChat();
        }

        private void SoloSettings(Transform side, RoomView room)
        {
            DrawSideHeading(side, "对局设置");
            ui.Label(side, "对局轮数", 30, 92, InnerWidth, 28, 17, Ink, bold: true);
            DrawRoundButtons(side, room, 131);
            ui.Action(side, "开始游戏  →", 30, 209, InnerWidth, 58, () => Play("start"), true, size: 20);
            Rule(side, 30, 292, InnerWidth, 1, Line);
            ui.Label(side, "单人猜卡", 30, 312, InnerWidth, 36, 20, Gold, bold: true);
            ui.Label(side, "你和 7 位 AI 各猜自己的牌。\n每人只知道自己卡名的字数，标点和空格不计。候选已排除桌面明牌和之前翻开的牌。\n\n每轮只能提交一次。全员提交后翻牌，猜中得 1 分。点击聊天记录可回看每轮猜测。", 30, 356, InnerWidth, 246, 17, Paper, TextAnchor.UpperLeft);
            notice = ui.Label(side, "", 30, 612, InnerWidth, 42, 15, Red);
        }

        private void DrawRoundButtons(Transform side, RoomView room, float y)
        {
            for (int i = RoomGame.MinRounds; i <= RoomGame.MaxRounds; i++)
            {
                int rounds = i;
                ui.Action(side, solo == null ? i + " 轮" : i.ToString(), 30 + (i - RoomGame.MinRounds) * 87, y, 80, 43,
                    () => Play("rounds", value: rounds), i == room.rounds);
            }
        }

        private void NextChoices()
        {
            suggestionPage = (suggestionPage + 1) % ((solo.Choices.Length + CardSearch.SuggestionCount - 1) / CardSearch.SuggestionCount);
            guessEntry.SetTextWithoutNotify("");
            SearchGuesses("");
        }

        private void OpenChat()
        {
            Transform panel = Dialog("", 440);
            ui.Label(panel, "聊天记录", 27, 8, 260, 63, 26, Deep, bold: true);
            ui.Action(panel, "关闭", 352, 16, 93, 45, DismissModal);
            RectTransform clip = Place(panel, "Chat viewport", 13, 82, 438, 343);
            clip.gameObject.AddComponent<RectMask2D>();
            clip.gameObject.AddComponent<Image>().color = Color.clear;
            chat = clip.gameObject.AddComponent<ScrollRect>();
            chat.viewport = clip;
            chat.horizontal = false;
            chat.movementType = ScrollRect.MovementType.Clamped;
            chat.scrollSensitivity = 48;
            chat.content = Place(clip, "Chat history", 0, 0, 438, 0);
            if (solo.History.Count == 0)
                ui.Label(clip, "开局后，这里会记录所有人的猜测。", 0, 110, 438, 70, 18, Muted, TextAnchor.MiddleCenter);
            UpdateChat();
        }

        private void UpdateChat()
        {
            RectTransform content = chat.content;
            bool follow = content.anchoredPosition.y >= content.sizeDelta.y - chat.viewport.sizeDelta.y - 4;
            var lines = solo.History;
            float top = content.sizeDelta.y;
            for (int i = outcomes.Count; i < lines.Count; i++)
            {
                SoloRoom.Speech line = lines[i];
                if (line.Player == 0)
                {
                    Fit(ui.Label(content, line.Text, 4, top, 430, 47, 17, Gold, TextAnchor.MiddleCenter, true), 12);
                    outcomes.Add(null);
                    top += 47;
                    continue;
                }
                bool mine = line.Player == RoomGame.HostId;
                var row = ui.Box(content, "Guess", mine ? 40 : 3, top, 394, 77, mine ? ColorFrom(0x20445A) : Surface).transform;
                ui.Label(row, line.Speaker, 14, 2, 220, 28, 15, mine ? Gold : Green, bold: true);
                outcomes.Add(ui.Label(row, "", 251, 2, 128, 28, 15, Muted, TextAnchor.MiddleRight));
                Fit(ui.Label(row, line.Text, 14, 26, 366, 47, 18, Ink), 13);
                top += 84;
            }
            for (int i = outcomes.Count - 1; i >= 0; i--)
            {
                if (outcomes[i] == null)
                    continue;
                outcomes[i].text = lines[i].Outcome ?? "已提交";
                outcomes[i].color = lines[i].Outcome == "猜中 +1" ? Green : Muted;
            }
            content.sizeDelta = new Vector2(438, top);
            if (follow)
                content.anchoredPosition = new Vector2(0, Mathf.Max(0, top - chat.viewport.sizeDelta.y));
        }

        private void ClearChat()
        {
            chat = null;
            outcomes.Clear();
        }
    }
}
