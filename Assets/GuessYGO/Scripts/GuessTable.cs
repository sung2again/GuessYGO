using System;
using System.Collections.Generic;
using QFramework;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed partial class GuessTable : IController, IUnRegisterList, IDisposable
    {
        private enum ScreenPage { None, Home, Lobby, Hand, Results }

        private const int TableWidth = 915;
        private const int PanelWidth = 401;
        private const int ContentHeight = 686;
        private const int InnerWidth = 341;
        private const string NicknamePreference = "GuessYGO.LastNickname";
        private const string AddressPreference = "GuessYGO.LastJoinAddress";
        private static readonly Vector2[][] Opponents =
        {
            Array.Empty<Vector2>(),
            new[] { new Vector2(457, 91) },
            new[] { new Vector2(293, 105), new Vector2(621, 105) },
            new[] { new Vector2(155, 245), new Vector2(457, 91), new Vector2(759, 245) },
            new[] { new Vector2(134, 268), new Vector2(304, 107), new Vector2(610, 107), new Vector2(780, 268) },
            new[] { new Vector2(130, 277), new Vector2(253, 120), new Vector2(457, 89),
                new Vector2(661, 120), new Vector2(784, 277) },
            new[] { new Vector2(119, 296), new Vector2(238, 117), new Vector2(457, 88),
                new Vector2(676, 117), new Vector2(795, 296), new Vector2(665, 466) },
            new[] { new Vector2(119, 296), new Vector2(233, 117), new Vector2(457, 88),
                new Vector2(681, 117), new Vector2(795, 296), new Vector2(665, 466), new Vector2(249, 466) }
        };
        private static readonly Vector2[] LobbySeats =
        {
            new Vector2(457, 535), new Vector2(156, 468), new Vector2(102, 316), new Vector2(228, 172),
            new Vector2(457, 144), new Vector2(686, 172), new Vector2(812, 316), new Vector2(758, 468)
        };

        private readonly TableCanvas ui;
        private readonly TableMotion motion = new TableMotion();
        private readonly CardArt art;
        public IArchitecture GetArchitecture() => GameArchitecture.Interface;
        public List<IUnRegister> UnregisterList { get; } = new List<IUnRegister>();
        private readonly PoolUpdateView updates;
        private readonly RectTransform frame;
        private readonly RectTransform homeCards;
        private RectTransform chrome;
        private RectTransform pageRoot;
        private RectTransform outgoingPage;
        private RectTransform page;
        private ScreenPage screen;
        private RectTransform pageWipe;
        private RectTransform handCards;
        private RectTransform handStatus;
        private RectTransform handSidebar;
        private RectTransform scores;
        private RectTransform modal;
        private Text notice;
        private InputField nameEntry;
        private InputField ipEntry;
        private InputField guessEntry;
        private Button guessSubmit;
        private RectTransform guessSuggestions;
        private CardSearch guessSearch = new CardSearch(Array.Empty<Card>());
        private Card[] guessMatches = Array.Empty<Card>();
        private string guessHeading;
        private int highlightedGuess = -1;
        private int focusSubmitFrame = -1;
        private Card selectedGuess;
        private bool joinMode;
        private bool entryFormVisible;
        private bool connecting;
        private string nickname;
        private string address;
        private RoomView lastRoom;
        private bool canGuess;

        public GuessTable(Transform canvas, GameResources resources, Font startupFont)
        {
            ui = new TableCanvas(resources, startupFont);
            art = new CardArt();
            nickname = PlayerPrefs.GetString(NicknamePreference, "");
            address = PlayerPrefs.GetString(AddressPreference, "");
            ui.Backdrop(canvas.parent);
            frame = Place(canvas, "Game layout", 0, 0, 1440, 900);
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = Vector2.zero;
            homeCards = ui.HomeCards(frame);
            homeCards.gameObject.SetActive(false);
            updates = new PoolUpdateView(canvas, ui, motion);
        }

        public void Bind()
        {
            var model = this.GetModel<GameUIModel>();
            model.Catalog.RegisterWithInitValue(SetSearchCards).AddToUnregisterList(this);
            this.RegisterEvent<CardArtwork>(item => art.Add(item.Id, item.Bytes)).AddToUnregisterList(this);
            this.RegisterEvent<TableNotice>(item => ShowNotice(item.Message)).AddToUnregisterList(this);
            model.Table.RegisterWithInitValue(Render).AddToUnregisterList(this);
        }

        private void Render(TableState state)
        {
            solo = state.Solo;
            if (state.Room == null)
            {
                entryFormVisible = state.Connecting || connecting || state.Message != null;
                connecting = state.Connecting;
                art.ClearRoom();
                Home(state.Message);
                return;
            }

            if (lastRoom == null && solo == null)
                RememberConnection(state.Room);
            ShowRoom(state.Room);
        }

        private void Play(string action, int value = 0) =>
            this.SendCommand(new PlayCommand { Action = new RoomCommand { action = action, value = value } });

        private void Leave() => this.SendCommand<LeaveRoomCommand>();

        public void Tick()
        {
            motion.Tick();
            updates.Tick();
            if (browser != null && browser.Pump(host: false))
                DrawNearby();
            UpdateCountdown();
            if (focusSubmitFrame >= 0 && Time.frameCount >= focusSubmitFrame)
            {
                focusSubmitFrame = -1;
                guessSubmit?.Select();
            }
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return;
            if (modal != null)
            {
                if (keyboard.escapeKey.wasPressedThisFrame)
                    DismissModal();
                return;
            }
            if (connecting && keyboard.escapeKey.wasPressedThisFrame)
                Leave();
            if (guessEntry == null || !guessEntry.isFocused || guessMatches.Length == 0)
                return;
            if (keyboard.downArrowKey.wasPressedThisFrame)
                HighlightGuess(1);
            else if (keyboard.upArrowKey.wasPressedThisFrame)
                HighlightGuess(-1);
        }

        private void RememberConnection(RoomView view)
        {
            SeatView player = Array.Find(view.seats, seat => seat.id == view.self);
            if (player == null)
                return;
            PlayerPrefs.SetString(NicknamePreference, player.name);
            if (view.self != view.host && !string.IsNullOrWhiteSpace(address))
                PlayerPrefs.SetString(AddressPreference, address.Trim());
            PlayerPrefs.Save();
        }

        private void SetSearchCards(Card[] cards)
        {
            guessSearch = new CardSearch(cards);
            if (guessEntry != null)
                SearchGuesses(guessEntry.text);
        }

        private void Home(string message = null)
        {
            lastRoom = null;
            bool entering = ResetPage(ScreenPage.Home);
            homeMenu = Place(page, "Home menu", 0, 0, 540, 500);
            LayoutHome();
            ui.Heading(homeMenu, "游戏王", 0, 0, 270, 103, 84, Ink, TextAnchor.MiddleRight);
            ui.Heading(homeMenu, "猜卡局", 270, 0, 270, 103, 84, Gold);
            ui.Label(homeMenu, "看别人的牌，猜自己的那张。", 0, 111, 540, 46, 28, Paper, TextAnchor.MiddleCenter);

            HomeTile("单人模式", "AI", 0, 201, 540, Gold, () => this.SendCommand<PlaySoloCommand>(), entering);
            HomeTile("创建房间", "＋", 0, 319, 262, Paper, () => OpenHomeForm(false), entering);
            HomeTile("加入房间", "→", 278, 319, 262, Paper, () => OpenHomeForm(true), entering);
            Button rules = ui.Action(homeMenu, "玩法说明", 130, 420, 280, 80, ShowRules, showCaption: false);
            rules.targetGraphic.color = Color.clear;
            ui.Label(rules.transform, "玩法说明", 0, 0, 280, 80, 26, Ink, TextAnchor.MiddleCenter);
            CenterPivot((RectTransform)rules.transform);
            rules.gameObject.AddComponent<MenuTileFeedback>();
            Rule(homeMenu, 66, 460, 110, 2, Line);
            Rule(homeMenu, 364, 460, 110, 2, Line);

            if (entryFormVisible)
                BuildHomeForm(message);
        }

        private void HomeTile(string title, string icon, float x, float y, float width, Color color, Action clicked, bool animate)
        {
            RectTransform tile = Place(homeMenu, title + " tile", x, y, width, 98);
            ui.Box(tile, "Tile shadow", 0, 6, width, 98, new Color(0, 0, 0, 0.32f));
            Button control = ui.Action(tile, title, 0, 0, width, 98, clicked, showCaption: false);
            control.targetGraphic.color = color;
            if (color == Gold)
            {
                ui.Metric(control.transform, icon, 22, 0, 74, 98, 47, Deep, TextAnchor.MiddleCenter);
                Rule(control.transform, 112, 24, 2, 50, new Color(0.10f, 0.24f, 0.34f, 0.22f));
                ui.Label(control.transform, title, 122, -2, 296, 98, 38, Deep, TextAnchor.MiddleCenter, true);
                ui.Stripes(control.transform, 462, 36, 47, 26, new Color(0.10f, 0.24f, 0.34f, 0.30f));
            }
            else
            {
                ui.Label(control.transform, icon, 12, -2, 64, 98, 35, Deep, TextAnchor.MiddleCenter, true);
                ui.Heading(control.transform, title, 71, 0, 176, 98, 33, Deep, TextAnchor.MiddleCenter);
            }
            CenterPivot((RectTransform)control.transform);
            control.gameObject.AddComponent<MenuTileFeedback>();
            if (animate)
                motion.Enter(tile, new Vector2(36, 0), 0.27f, color == Gold ? 0.08f : 0.13f);
        }

        private static void CenterPivot(RectTransform tile)
        {
            Vector2 half = tile.sizeDelta * 0.5f;
            tile.pivot = new Vector2(0.5f, 0.5f);
            tile.anchoredPosition += new Vector2(half.x, -half.y);
        }

        private void OpenHomeForm(bool joining)
        {
            joinMode = joining;
            entryFormVisible = true;
            BuildHomeForm(null);
        }

        private void BuildHomeForm(string message)
        {
            bool search = joinMode && !connecting;
            int offset = search ? 191 : 0;
            Transform form = Dialog(joinMode ? "加入房间" : "创建房间", 477 + offset);
            if (search)
                Browse(form);
            ui.Label(form, "你的昵称", 31, 82, 402, 30, 16, Ink, bold: true);
            nameEntry = ui.Entry(form, "Nickname", "输入 1–16 字的昵称", nickname, 31, 118, 402, 52, 16);
            nameEntry.onValueChanged.AddListener(value => nickname = value);
            nameEntry.onSubmit.AddListener(_ => SubmitNickname());
            nameEntry.interactable = !connecting;
            if (joinMode)
            {
                ui.Label(form, "手动输入房主地址", 31, 195 + offset, 402, 30, 16, Ink, bold: true);
                ipEntry = ui.Entry(form, "Host address", "例如 192.168.1.20", address, 31, 231 + offset, 402, 52, 120);
                ipEntry.onValueChanged.AddListener(value => address = value);
                ipEntry.onSubmit.AddListener(_ => EnterRoom());
                ipEntry.interactable = !connecting;
            }
            else
            {
                ui.Label(form, "创建后可选择轮数、计分模式和每轮时长。", 31, 201, 402, 73, 16, Muted);
            }

            notice = ui.Label(form, message ?? "同一 Wi-Fi 或有线局域网均可加入。", 31, 299 + offset, 402, 44,
                15, message == null ? Muted : Red);
            ui.Action(form, connecting ? "取消连接" : "返回", 31, 374 + offset, 120, 53, DismissModal);
            ui.Action(form, connecting ? "正在连接…" : joinMode ? "加入房间  →" : "创建房间  →",
                162, 374 + offset, 271, 53, EnterRoom, true, size: 18).interactable = !connecting;
        }

        private void ShowRules()
        {
            Transform panel = Dialog("玩法说明", 497);
            ui.Label(panel, "每轮查看其他玩家的卡牌，猜出自己的那张。\n搜索卡名或别名，选定答案后提交。\n全员提交后翻牌。经典模式猜中得 1 分。\n\n联机提示模式中，不看提示猜中得 3 分。依次查看卡种、详细信息、部分卡名后，猜中分别得 2、1、1 分。限时局到点自动翻牌，未提交视为跳过。\n\n单人模式有 7 位 AI 同桌。根据卡名字数猜卡，点击聊天记录回看大家的猜测。",
                31, 85, 402, 312, 17, Ink);
            ui.Action(panel, "返回", 31, 417, 402, 47, DismissModal, true);
        }

        private void ShowRoom(RoomView room)
        {
            entryFormVisible = false;
            connecting = false;
            SeatView self = Array.Find(room.seats, player => player.id == room.self);
            if (self == null)
                return;
            RoomView previous = lastRoom;
            bool able = room.phase == RoomPhase.Guessing && !self.submitted;
            bool controlsChanged = previous == null || previous.phase != room.phase || canGuess != able;
            lastRoom = room;
            canGuess = able;

            if (room.phase == RoomPhase.Lobby)
                Lobby(room, self);
            else if (room.phase == RoomPhase.Results)
                Results(room);
            else
            {
                bool newHand = handCards == null || previous == null || previous.turn != room.turn;
                if (newHand)
                    BuildHand(room);
                if (newHand || controlsChanged)
                    BuildHandControls(room, self);
                RefreshHand(room, self, previous);
                if (solo != null && (newHand || controlsChanged))
                    ScrollTo(room.phase == RoomPhase.Reveal ? ContentHeight : 0);
            }
            if (solo != null)
                UpdateSpeech();
        }

        private void ShowNotice(string message)
        {
            if (screen == ScreenPage.Home && !entryFormVisible)
            {
                if (notice != null)
                    Remove(notice.transform);
                notice = ui.Label(homeMenu, message, 0, 158, 540, 38, 18, Gold, TextAnchor.MiddleCenter);
                UnityEngine.Object.Destroy(notice.gameObject, 4);
                return;
            }
            if (notice != null)
            {
                notice.text = message;
                if (screen == ScreenPage.Home)
                    notice.color = string.IsNullOrEmpty(message) ? Muted : Red;
            }
        }

        private bool ResetPage(ScreenPage next)
        {
            ScreenPage previous = screen;
            bool entering = previous != next;
            scrollOffset = !entering && roomScroll != null ? roomScroll.content.anchoredPosition.y : 0;
            roomScroll = null;
            homeMenu = null;
            screen = next;
            CloseModal();
            if (!entering)
                Remove(page);
            ResetGuessControls();
            handCards = handStatus = handSidebar = null;
            nameEntry = ipEntry = null;
            if (entering)
            {
                Remove(outgoingPage);
                outgoingPage = pageRoot;
                Remove(pageWipe);
                pageRoot = Place(frame, next.ToString(), 0, 0, viewport.Size.x, viewport.Size.y);
                bool inRoom = next != ScreenPage.Home;
                if (chrome == null || (previous != ScreenPage.Home) != inRoom)
                {
                    BuildChrome(inRoom);
                }
                bool forward = next > previous;
                if (outgoingPage != null)
                    motion.Exit(outgoingPage, new Vector2(forward ? -20 : 20, 0), 0.19f);
                if (previous != ScreenPage.None)
                    OpenPageWipe(forward);
                if (next != ScreenPage.Home)
                    motion.Enter(pageRoot, new Vector2(forward ? 30 : -30, 0), 0.23f, 0.07f);
                motion.FadeVisibility(homeCards, next == ScreenPage.Home, 0.26f);
                chrome.SetAsLastSibling();
            }
            page = Place(pageRoot, "Screen content", 0, 0, viewport.Size.x, viewport.Size.y);
            return entering;
        }

        private void DrawPageChrome(Transform header, bool inRoom)
        {
            ui.Box(header, "Brand mark", 48, 33, 49, 49, Paper);
            ui.Label(header, "◇", 48, 30, 49, 49, 36, Deep, TextAnchor.MiddleCenter, true);
            ui.Label(header, "◆", 48, 31, 49, 49, 14, Deep, TextAnchor.MiddleCenter, true);
            ui.Metric(header, "GUESS YGO", 113, inRoom ? 30 : 36, 300, 38, 31, Ink);
            if (inRoom)
            {
                ui.Label(header, "游戏王猜卡局", 114, 66, 320, 19, 13, Muted);
                if (solo != null)
                    SoloHeader();
                else
                {
                    Pill(header, "局域网房间", 1101, 40, 137, Green);
                    ui.Action(header, "离开房间", 1254, 37, 138, 42, LeaveRoom);
                }
            }
            if (inRoom)
                Rule(header, 48, 103, 1344, 1, Line);
            Rule(header, 48, 103, 72, 2, Gold);
            if (inRoom)
            {
                Rule(header, 48, 838, 1344, 1, Line);
                ui.Label(header, "热门卡排名 · YGOPRODeck   /   卡名与卡图 · 百鸽", 48, 850, 775, 29, 14, Muted);
            }
            else
            {
                ui.Label(header, "AI 单人模式   /   2–8 人联机", 1060, 33, 332, 49, 21, Green, TextAnchor.MiddleRight);
                ui.Label(header, $"每房间 {RoomGame.RoomPoolSize} 张热门卡", 48, 841, 380, 33, 17, Muted);
                ui.Label(header, "卡牌资料与卡图 · 百鸽", 1010, 841, 382, 33, 16, Muted, TextAnchor.MiddleRight);
            }
        }

        private void ResetGuessControls()
        {
            notice = null;
            scores = null;
            hintText = countdown = null;
            hintButton = null;
            guessEntry = null;
            guessSubmit = null;
            guessSuggestions = null;
            guessMatches = Array.Empty<Card>();
            highlightedGuess = -1;
            focusSubmitFrame = -1;
            selectedGuess = null;
        }

        private void OpenPageWipe(bool forward)
        {
            Image shade = Rule(frame, 0, 0, viewport.Size.x, viewport.Size.y, Deep);
            pageWipe = shade.rectTransform;
            RectTransform bars = Place(pageWipe, "Page transition stripes", forward ? -160 : viewport.Size.x + 320, viewport.Size.y / 2, 160, viewport.Size.y + 400);
            bars.pivot = new Vector2(0.5f, 0.5f);
            bars.localRotation = Quaternion.Euler(0, 0, -17);
            Rule(bars, 0, 0, 150, 1300, new Color(0.43f, 0.53f, 0.64f, 0.13f));
            Color edge = Gold;
            edge.a = 0.75f;
            Rule(bars, 148, 0, 4, 1300, edge);
            motion.Wipe(shade, bars, bars.anchoredPosition, new Vector2(forward ? viewport.Size.x + 320 : -160, -viewport.Size.y / 2));
        }

        private void Lobby(RoomView room, SeatView self)
        {
            ResetPage(ScreenPage.Lobby);
            Transform left = CreateTable("等候开局", room.poolCount > 0 ? "卡池就绪" : "准备卡池");
            Transform right = CreateSide();
            ui.PanelBox(left, "Lobby status", 258, 221, 399, 248, Deep, Line);
            ui.Stripes(left, 426, 235, 62, 7, Gold);
            ui.Metric(left, room.seats.Length + " / 8", 294, 251, 325, 91, 82, Paper, TextAnchor.MiddleCenter);
            ui.Heading(left, solo != null ? "1 人 + 7 AI" : room.seats.Length >= 2 ? "等待房主发牌" : "邀请朋友入座",
                286, 345, 341, 37, 23, Ink, TextAnchor.MiddleCenter);
            Fit(ui.Label(left, room.poolStatus, 269, 399, 376, 32, 15,
                room.poolCount > 0 ? Muted : Gold, TextAnchor.MiddleCenter), 11);
            SeatView[] ordered = new[] { self }.Concat(room.seats.Where(seat => seat.id != room.self)).ToArray();
            for (int i = 0; i < LobbySeats.Length; i++)
            {
                Vector2 position = LobbySeats[i];
                SeatView seat = i < ordered.Length ? ordered[i] : null;
                float x = position.x - 64;
                Color outline = i == 0 ? Gold : Line;
                ui.PanelBox(left, "Lobby seat " + (i + 1), x, position.y, 128, 55,
                    seat == null ? Deep : Surface, outline);
                if (seat != null)
                    Rule(left, x + 2, position.y + 14, 3, 27, i == 0 ? Gold : Green);
                Fit(ui.Label(left, seat?.name ?? "空位", x + 4, position.y + 3, 120, 24,
                    16, seat == null ? Muted : Ink, TextAnchor.MiddleCenter, seat != null), 8);
                string role = seat == null ? "" : seat.id == room.host ? "房主" : "玩家";
                if (solo != null)
                    role = i == 0 ? "你" : "AI 对手";
                else if (i == 0)
                    role += " · 你";
                ui.Label(left, role, x + 5, position.y + 27, 118, 22, 12, i == 0 ? Gold : Muted,
                    TextAnchor.MiddleCenter);
            }

            if (solo != null)
            {
                SoloSettings(right, room);
                return;
            }
            bool host = room.self == room.host;
            ui.Label(left, Rules(room.rounds, room.hints, room.seconds), 269, 429, 376, 33,
                16, Green, TextAnchor.MiddleCenter, true);
            LobbyOptions(right, room, host);
            Rule(right, 30, 289, InnerWidth, 1, Line);
            ui.Label(right, "已入座", 30, 302, 258, 32, 18, Ink, bold: true);
            DrawScores(right, room, 340, lobby: true);
            string start = room.poolCount == 0 ? "等待房主准备卡池…" : host ? "开始游戏  →" : "等待房主开局";
            ui.Action(right, start, 30, 589, InnerWidth, 51, () => Play("start"), true, size: 18)
                .interactable = host && room.seats.Length >= 2 && room.poolCount >= room.rounds * room.seats.Length;
            notice = ui.Label(right, host && room.seats.Length < 2 ? "至少需要 2 位玩家才能开局。" :
                room.poolCount == 0 ? "卡池准备好后即可开局。" : "", 30, 641, InnerWidth, 39, 13, Muted);
        }

        private void BuildHand(RoomView room)
        {
            ResetPage(ScreenPage.Hand);
            Transform left = CreateTable("猜卡牌桌", "R " + room.round.ToString("00") + " / " + room.rounds.ToString("00"));
            handCards = Place(left, "Cards in play", 0, 0, TableWidth, ContentHeight);
            handStatus = Place(left, "Round status", 0, 0, TableWidth, ContentHeight);
        }

        private void BuildHandControls(RoomView room, SeatView self)
        {
            if (chat == null)
                CloseModal();
            Remove(handSidebar);
            ResetGuessControls();
            handSidebar = Place(sideSlot, "Hand controls", 0, 0, PanelWidth, ContentHeight);
            Transform right = CreateSide(handSidebar, 0, 0);
            bool host = room.self == room.host;
            bool guessing = room.phase == RoomPhase.Guessing;
            DrawSideHeading(right, guessing ? "猜你的卡" : "本轮已翻牌");

            if (canGuess)
            {
                suggestionPage = 0;
                if (solo != null)
                {
                    int count = solo.Choices.Length;
                    ui.Label(right, $"卡名 {solo.Clue} 字  ·  {count} 张候选", 31, 80, 231, 31, 16, Green);
                    if (count > CardSearch.SuggestionCount)
                        ui.Action(right, "换一组", 267, 79, 104, 33, NextChoices);
                }
                else if (room.hints)
                {
                    hintButton = ui.Action(right, "获取提示", 202, 21, 169, 43,
                        () => Play("hint", lastRoom.hintLevel + 1));
                    hintText = ui.Label(right, "", 31, 79, InnerWidth, 33, 15, Green);
                    Fit(hintText, 11);
                }
                else
                    ui.Label(right, "搜索卡名或别名，从候选中选择。", 31, 81, InnerWidth, 28, 15, Muted);
                guessEntry = ui.Entry(right, "Guess", "输入卡名、别名或关键词", "", 30, 114, InnerWidth, 44, 100);
                guessEntry.navigation = new Navigation { mode = Navigation.Mode.None };
                guessSuggestions = Place(right, "Guess suggestions", 30, 162, InnerWidth, 129);
                guessEntry.onValueChanged.AddListener(SearchGuesses);
                guessEntry.onSubmit.AddListener(_ => SubmitGuessFromKeyboard());
                guessSubmit = ui.Action(right, "提交答案", 30, 298, 225, 43, Submit, true);
                ui.Action(right, "跳过", 267, 298, 104, 43, () => Play("pass"));
                SearchGuesses("");
            }
            else if (guessing)
            {
                ui.PanelBox(right, "Submitted", 30, 109, InnerWidth, 121, Surface, Line);
                Rule(right, 30, 119, 4, 101, Gold);
                ui.Label(right, "已提交", 45, 122, 305, 39, 22, Gold, bold: true);
                ui.Label(right, "等待其他玩家完成本轮。", 45, 172, 305, 40, 16, Muted);
            }
            else
            {
                Color outcome = self.correct ? Green : self.passed ? Gold : Red;
                ui.PanelBox(right, "Your answer", 30, 109, InnerWidth, 121, Surface, Line);
                Rule(right, 30, 119, 4, 101, outcome);
                ui.Label(right, self.correct ? "猜中了  +" + self.points : room.timedOut && !self.submitted ? "时间到 · 未提交" : self.passed ? "本轮跳过" : "本轮猜错", 45, 118, 305, 40,
                    22, outcome, bold: true);
                ui.Label(right, self.cardName, 45, 160, 305, 60, 17, Ink);
            }

            float scoreHeader = canGuess ? 377 : 293;
            notice = ui.Label(right, "", 30, canGuess ? 341 : 246, InnerWidth, 30, 13, Red);
            Rule(right, 30, scoreHeader - 11, InnerWidth, 1, Line);
            ui.Label(right, "积分榜", 30, scoreHeader, 264, 34, 18, Ink, bold: true);
            ui.Label(right, "分数", 305, scoreHeader, 66, 34, 13, Muted, TextAnchor.MiddleRight);
            scores = Place(right, "Score rows", 0, 0, PanelWidth, ContentHeight);
            Rule(right, 30, 568, InnerWidth, 1, Line);
            if (host)
            {
                if (guessing && solo != null)
                    ui.Label(right, "全员提交后自动翻牌", 30, 590, 207, 49, 15, Muted);
                else
                    ui.Action(right, guessing ? "现在翻牌" : room.round == room.rounds ? "查看结算" : "下一轮  →",
                        30, 590, 207, 49, () => Play(guessing ? "reveal" : "next"), true);
                ui.Action(right, "结束游戏", 249, 590, 122, 49, () => Confirm("提前结束本局？",
                    "将公布本轮卡牌，并按已提交的答案结算。", "结束游戏", () => Play("end")), danger: true);
            }
            else
            {
                ui.Label(right, guessing ? "所有人提交后将自动翻牌" : "等待房主进入下一阶段",
                    30, 590, InnerWidth, 49, 15, Muted, TextAnchor.MiddleCenter);
            }
            motion.Enter(handSidebar, new Vector2(11, 0), 0.22f);
        }

        private void RefreshHand(RoomView room, SeatView self, RoomView previous)
        {
            ClearChildren(handStatus);
            ClearChildren(scores);
            int submitted = room.seats.Count(seat => seat.submitted);
            bool guessing = room.phase == RoomPhase.Guessing;
            var others = room.seats.Where(seat => seat.id != room.self).ToArray();
            Vector2[] positions = Opponents[others.Length];
            var localPosition = new Vector2(457, 496);
            bool dealt = guessing && (previous == null || previous.turn != room.turn);
            bool revealed = !guessing && previous?.phase == RoomPhase.Guessing;
            if (handCards.childCount == 0 || dealt || revealed || previous?.seats.Length != room.seats.Length)
            {
                ClearChildren(handCards);
                DrawCardSeat(handCards, room, self, localPosition, dealt, revealed, 0);
                for (int i = 0; i < others.Length; i++)
                    DrawCardSeat(handCards, room, others[i], positions[i], dealt, false, i + 1);
            }
            DrawSeatStatus(handStatus, room, self, localPosition);
            for (int i = 0; i < others.Length; i++)
                DrawSeatStatus(handStatus, room, others[i], positions[i]);

            ui.PanelBox(handStatus, "Current round", 319, 264, 275, 164, Deep, Line);
            UpdateHint(room);
            bool timed = guessing && room.seconds > 0;
            Pill(handStatus, timed ? $"第 {room.round} 轮" : guessing ? "猜卡中" : room.timedOut ? "时间到" : "已翻牌",
                393, 271, 127, guessing ? Gold : Green);
            if (timed)
            {
                countdown = ui.Metric(handStatus, "", 324, 305, 264, 65, 52, Ink, TextAnchor.MiddleCenter);
                countdownEnd = Time.realtimeSinceStartupAsDouble + room.remaining;
                displayedSeconds = -1;
                UpdateCountdown();
            }
            else
                ui.Heading(handStatus, "第 " + room.round + " 轮", 324, 308, 264, 61, 43, Ink, TextAnchor.MiddleCenter);
            string status = solo == null ? "本轮答案已公开" : self.correct ? "你猜中了  +" + self.points :
                self.passed ? "你已跳过" : "你猜错了";
            if (guessing)
                status = solo == null ? $"还有 {room.seats.Length - submitted} 人未提交" :
                    submitted + " / " + room.seats.Length + " 人已提交";
            ui.Label(handStatus, status, 328, 372, 258, 35, 15, Muted, TextAnchor.MiddleCenter);
            Rule(handStatus, 342, 411, 230, 3, Line);
            Rule(handStatus, 342, 411, guessing ? 230f * submitted / room.seats.Length : 230,
                3, guessing ? Gold : Green);
            DrawScores(scores, room, canGuess ? 411 : 333, lobby: false, rowHeight: canGuess ? 19 : 28);
        }

        private void Results(RoomView room)
        {
            ResetPage(ScreenPage.Results);
            Transform left = CreateTable("本局结算", room.round + " / " + room.rounds + " 轮");
            Transform right = CreateSide();
            int best = room.seats.Max(seat => seat.score);
            string leaders = string.Join("、", room.seats.Where(seat => seat.score == best).Select(seat => seat.name));
            ui.PanelBox(left, "Match result", 180, 157, 555, 275, Deep, Line);
            ui.Stripes(left, 181, 162, 94, 7, Gold);
            ui.Stripes(left, 640, 413, 94, 7, Gold);
            Pill(left, room.result, 356, 181, 202, Gold);
            ui.Heading(left, best == 0 ? "本局无人猜中" : "最高得分  " + best, 163, 229, 588, 91, 55,
                Ink, TextAnchor.MiddleCenter);
            if (best > 0)
                Fit(ui.Label(left, leaders, 159, 328, 596, 87, 27, Gold, TextAnchor.MiddleCenter), 16);
            SeatView self = Array.Find(room.seats, seat => seat.id == room.self);
            if (self?.cardId > 0)
            {
                DrawCardSeat(left, room, self, new Vector2(457, 446));
                DrawSeatStatus(left, room, self, new Vector2(457, 446));
            }
            DrawSideHeading(right, "最终积分");
            ui.Label(right, "玩家", 30, 111, 180, 33, 14, Muted);
            ui.Label(right, "分数", 305, 111, 66, 33, 14, Muted, TextAnchor.MiddleRight);
            DrawScores(right, room, 159, lobby: false);
            if (room.self == room.host)
                ui.Action(right, "返回房间  →", 30, 588, InnerWidth, 53, () => Play("lobby"), true);
            else
                ui.Label(right, "等待房主返回房间", 30, 588, InnerWidth, 53, 16, Muted, TextAnchor.MiddleCenter);
            notice = ui.Label(right, "", 30, 643, InnerWidth, 32, 13, Red);
        }

        private Transform CreateTable(string title, string detail)
        {
            CreateRoomViewport();
            Transform table = boardSlot;
            ui.Deck(table, 47, 94, 820, 488);
            ui.Box(table, "Table heading plate", 0, 9, 299, 54, Paper);
            Rule(table, 0, 16, 5, 40, Gold);
            ui.Stripes(table, 25, 643, 78, 7, Line);
            ui.Stripes(table, 808, 643, 78, 7, Line);
            ui.Heading(table, title, 22, 10, 269, 53, 25, Deep);
            Pill(table, detail, 734, 20, 152, Gold);
            return table;
        }

        private Transform CreateSide() => CreateSide(sideSlot, 0, 0);

        private Transform CreateSide(Transform root, float x, float y)
        {
            return ui.PanelBox(root, "Room actions", x, y, PanelWidth, ContentHeight, Panel, Line).transform;
        }

        private void DrawSideHeading(Transform side, string title)
        {
            ui.Box(side, "Side heading plate", 9, 9, PanelWidth - 20, 68, Paper);
            Rule(side, 9, 18, 4, 50, Gold);
            ui.Heading(side, title, 29, 10, InnerWidth, 65, 31, Deep);
        }

        private void DrawScores(Transform parent, RoomView room, float top, bool lobby, int rowHeight = 28)
        {
            SeatView[] ordered = lobby ? room.seats : room.seats.OrderByDescending(seat => seat.score).ToArray();
            bool compact = rowHeight < 28;
            for (int i = 0; i < ordered.Length; i++)
            {
                SeatView seat = ordered[i];
                float y = top + i * rowHeight;
                if (i % 2 == 0)
                    ui.Box(parent, "Score row", 30, y, InnerWidth, rowHeight - 1, Surface);
                Fit(ui.Label(parent, seat.name, 40, y, 214, rowHeight - 1, compact ? 12 : 15,
                    Ink, bold: seat.id == room.self), 10);
                if (seat.id == room.self || seat.id == room.host)
                {
                    string role = solo != null ? "你" : (seat.id == room.host ? "房主" : "") + (seat.id == room.self ? " · 你" : "");
                    ui.Label(parent, role.TrimStart(' ', '·'), 241, y, 73, rowHeight - 1,
                        compact ? 11 : 12, Gold, TextAnchor.MiddleRight);
                }
                if (!lobby)
                    ui.Label(parent, seat.score.ToString(), 321, y, 39, rowHeight - 1,
                        compact ? 13 : 16, Gold, TextAnchor.MiddleRight, true);
                if (solo == null && room.self == room.host && seat.id != room.host)
                    ui.Action(parent, "移出", lobby ? 312 : 254, y + 1, 55, rowHeight - 3,
                        () => Confirm("移出玩家？", "将「" + seat.name + "」移出房间。", "移出",
                            () => Play("kick", value: seat.id)), danger: true, size: compact ? 10 : 12);
            }
        }

        private void DrawCardSeat(Transform parent, RoomView room, SeatView seat, Vector2 position,
            bool deal = false, bool flip = false, int order = 0)
        {
            bool self = seat.id == room.self;
            RectTransform marker = Place(parent, "Seat cards", position.x - 89, position.y, 178, 172);
            RectTransform cardFace = Place(marker, "Card face", 89, 61, 94, 131);
            cardFace.pivot = new Vector2(0.5f, 0.5f);
            ui.PanelBox(cardFace, "Card frame", 0, 0, 94, 131, Deep, self ? Gold : Line);
            if (seat.cardId == 0)
                ui.CardBack(cardFace, 6, 5, 82, 120);
            else
            {
                RawImage picture = Picture(cardFace, seat.cardName, null, 6, 5, 82, 120);
                picture.raycastTarget = true;
                art.Bind(seat.cardId, picture);
                var zoom = picture.gameObject.AddComponent<Button>();
                zoom.targetGraphic = picture;
                zoom.onClick.AddListener(() => InspectCard(seat));
                if (flip)
                {
                    RawImage back = ui.CardBack(cardFace, 6, 5, 82, 120);
                    Image glint = Rule(cardFace, 1, 1, 92, 129, Paper);
                    motion.Flip(cardFace, picture.rectTransform, back.rectTransform, glint);
                }
            }

            ui.PanelBox(marker, "Seat name plate", 4, 125, 170, 45, Deep, self ? Color.Lerp(Line, Gold, 0.5f) : Line);
            string label = self ? seat.name + "（你）" : seat.name;
            Fit(ui.Label(marker, label, 8, 126, 162, 23, 14, self ? Gold : Ink,
                TextAnchor.MiddleCenter, true), 12);
            Text title = ui.Label(marker, seat.cardName ?? "牌面隐藏", 8, 148, 162, 20, 12, Muted, TextAnchor.MiddleCenter);
            Fit(title, 10);
            if (flip)
                motion.Enter(title.rectTransform, new Vector2(0, 4), 0.16f, 0.21f);
            if (deal)
            {
                var offset = new Vector2((457 - position.x) * 0.2f, (position.y - 328) * 0.18f);
                motion.Enter(marker, offset, 0.26f, order * 0.042f);
            }
        }

        private void DrawSeatStatus(Transform parent, RoomView room, SeatView seat, Vector2 position)
        {
            bool guessing = room.phase == RoomPhase.Guessing;
            string status = guessing ? seat.submitted ? "已提交" : "" : seat.correct ? "猜中 +" + seat.points : seat.passed ? "跳过" : "猜错";
            if (guessing && solo?.Latest?.Player == seat.id)
            {
                // Offset the bubble away from the adjacent name plate on the eight-seat table.
                float offset = seat.id == room.self ? 0 : position.x < 160 ? -47 : position.x > 755 ? 47 :
                    position.y > 435 ? Mathf.Sign(457 - position.x) * 30 : 0;
                var bubble = ui.Box(parent, "Seat speech", position.x + offset - 70, position.y - 36, 140, 36, Paper).rectTransform;
                Rule(bubble, 61 - offset, 28, 12, 12, Paper).rectTransform.localRotation = Quaternion.Euler(0, 0, -45);
                Fit(ui.Label(bubble, solo.Latest.Text, 4, 0, 132, 36, 15, Deep, TextAnchor.MiddleCenter, true), 10);
                motion.Enter(bubble, new Vector2(0, -6), 0.16f);
            }
            else if (status.Length != 0)
                Pill(parent, status, position.x - 43, position.y - 19, 86, seat.correct || guessing ? Green : Gold, 25, 12);
        }

        private void Pill(Transform parent, string text, float x, float y, float width, Color color,
            float height = 35, int size = 14)
        {
            ui.PanelBox(parent, "Status badge", x, y, width, height, Deep, Line);
            Rule(parent, x + 2, y + 7, 2, height - 14, color);
            ui.Label(parent, text, x + 4, y, width - 8, height, size, color, TextAnchor.MiddleCenter, true);
        }

        private void SubmitNickname()
        {
            if (joinMode && RoomGame.IsValidName(nickname) && string.IsNullOrWhiteSpace(address))
            {
                FocusEntry(ipEntry);
                return;
            }
            EnterRoom();
        }

        private void EnterRoom()
        {
            if (connecting)
                return;
            string player = nickname.Trim();
            if (!RoomGame.IsValidName(player))
            {
                ShowNotice("请输入 1–16 字的昵称。");
                FocusEntry(nameEntry);
                return;
            }
            string host = address.Trim();
            if (joinMode && host.Length == 0)
            {
                ShowNotice("请输入房主的局域网地址。");
                FocusEntry(ipEntry);
                return;
            }
            this.SendCommand(new EnterRoomCommand { Name = player, Address = joinMode ? host : null });
        }

        private static void FocusEntry(InputField input)
        {
            if (input == null || !input.interactable)
                return;
            input.Select();
            input.ActivateInputField();
        }

        private void SearchGuesses(string input)
        {
            if (solo != null && string.IsNullOrWhiteSpace(input))
            {
                selectedGuess = null;
                guessMatches = solo.Choices.Skip(suggestionPage * CardSearch.SuggestionCount)
                    .Take(CardSearch.SuggestionCount).ToArray();
                guessHeading = "候选卡牌";
            }
            else
            {
                guessMatches = guessSearch.Find(input, out selectedGuess);
                guessHeading = string.IsNullOrWhiteSpace(input) ? "热门推荐" : "候选卡牌";
            }
            highlightedGuess = -1;
            DrawGuessSuggestions();
            ShowNotice("");
        }

        private void HighlightGuess(int direction)
        {
            int count = guessMatches.Length;
            highlightedGuess = highlightedGuess < 0 ? (direction > 0 ? 0 : count - 1) :
                (highlightedGuess + direction + count) % count;
            DrawGuessSuggestions();
        }

        private void DrawGuessSuggestions()
        {
            ClearChildren(guessSuggestions);
            ui.Label(guessSuggestions, guessHeading, 0, 0, InnerWidth, 22, 13, Muted);
            if (!viewport.Compact && guessMatches.Length > 0 && guessHeading != "已选择")
                ui.Label(guessSuggestions, "↑↓ 选择", 213, 0, 128, 22, 12, Muted, TextAnchor.MiddleRight);
            if (guessMatches.Length == 0)
                ui.Label(guessSuggestions, "没有匹配的卡牌，试试较短的关键词。", 0, 29, InnerWidth, 34, 14, Muted);
            for (int i = 0; i < guessMatches.Length; i++)
            {
                Card card = guessMatches[i];
                bool highlighted = highlightedGuess >= 0 ? i == highlightedGuess : card == selectedGuess;
                float width = viewport.Compact ? (InnerWidth - 6) / 2f : InnerWidth;
                float x = viewport.Compact ? (i % 2) * (width + 6) : 0;
                float y = viewport.Compact ? 24 + (i / 2) * 52 : 24 + i * 26;
                Button option = ui.Action(guessSuggestions, card.name, x, y, width, viewport.Compact ? 48 : 24,
                    () => ChooseGuess(card), primary: highlighted, size: 14);
                Text label = option.GetComponentInChildren<Text>();
                label.alignment = TextAnchor.MiddleLeft;
                label.rectTransform.anchoredPosition += new Vector2(8, 0);
                label.rectTransform.sizeDelta -= new Vector2(8, 0);
                Fit(label, 11);
            }
            guessSubmit.interactable = selectedGuess != null;
        }

        private void ChooseGuess(Card card)
        {
            selectedGuess = card;
            guessEntry.SetTextWithoutNotify(card.name);
            guessMatches = new[] { card };
            guessHeading = "已选择";
            highlightedGuess = -1;
            DrawGuessSuggestions();
            ShowNotice("");
        }

        private void SubmitGuessFromKeyboard()
        {
            if (highlightedGuess >= 0)
            {
                ChooseGuess(guessMatches[highlightedGuess]);
                focusSubmitFrame = Time.frameCount + 1;
                return;
            }
            Submit();
        }

        private void Submit()
        {
            if (guessEntry == null)
                return;
            if (selectedGuess == null)
                ShowNotice("请先选择候选卡牌，或点击跳过。");
            else
                Play("guess", value: selectedGuess.id);
        }

        private Transform Dialog(string title, float height)
        {
            CloseModal();
            EventSystem.current?.SetSelectedGameObject(null);
            modal = Place(frame.parent, "Modal", 0, 0, 0, 0);
            Fill(modal);
            Image shade = Rule(modal, 0, 0, 0, 0, new Color(0, 0, 0, 0.67f));
            Fill(shade.rectTransform);
            shade.raycastTarget = true;
            Button dismiss = shade.gameObject.AddComponent<Button>();
            dismiss.transition = Selectable.Transition.None;
            dismiss.onClick.AddListener(DismissModal);
            Image dialog = ui.PanelBox(modal, title, 0, 0, 466, height, Panel, Line);
            RectTransform border = (RectTransform)dialog.transform.parent;
            border.anchorMin = border.anchorMax = border.pivot = Vector2.one / 2;
            border.anchoredPosition = Vector2.zero;
            dialogBorder = border;
            border.localScale = Vector3.one * viewport.OverlayScale(border.sizeDelta);
            dialog.raycastTarget = true;
            ui.Box(dialog.transform, "Dialog heading plate", 7, 7, 450, 63, Paper);
            Rule(dialog.transform, 7, 14, 4, 49, Gold);
            ui.Heading(dialog.transform, title, 30, 8, 402, 63, 27, Deep);
            motion.Enter(modal, Vector2.zero, 0.14f);
            motion.Enter(border, new Vector2(0, -10), 0.17f);
            return dialog.transform;
        }

        private void Confirm(string title, string body, string actionTitle, Action action)
        {
            Transform dialog = Dialog(title, 225);
            ui.Label(dialog, body, 32, 83, 397, 46, 16, Muted);
            ui.Action(dialog, "取消", 31, 153, 186, 46, DismissModal);
            ui.Action(dialog, actionTitle, 235, 153, 197, 46, () =>
            {
                CloseModal();
                action();
            }, danger: true);
        }

        private void InspectCard(SeatView seat)
        {
            Transform dialog = Dialog("查看卡牌", 586);
            var picture = Picture(dialog, seat.cardName, null, 101, 85, 263, 382);
            art.Bind(seat.cardId, picture);
            Fit(ui.Label(dialog, seat.cardName, 28, 474, 408, 46, 17, Ink, TextAnchor.MiddleCenter, true), 13);
            ui.Action(dialog, "关闭", 31, 527, 402, 40, DismissModal);
        }

        private void DismissModal()
        {
            if (screen == ScreenPage.Home && entryFormVisible)
            {
                if (connecting)
                {
                    Leave();
                    return;
                }
                entryFormVisible = false;
                nameEntry = ipEntry = null;
                notice = null;
            }
            StopBrowsing();
            ClearChat();
            RectTransform closing = modal;
            modal = null;
            if (closing != null)
                motion.Exit(closing, Vector2.zero, 0.13f);
        }

        private void CloseModal()
        {
            StopBrowsing();
            ClearChat();
            Remove(modal);
            modal = null;
        }

        private static void Fit(Text text, int minimum)
        {
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = minimum;
            text.resizeTextMaxSize = text.fontSize;
        }

        private static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Remove(parent.GetChild(i));
        }

        private static void Remove(Transform target)
        {
            if (target == null)
                return;
            target.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(target.gameObject);
        }

        public void Dispose()
        {
            StopBrowsing();
            this.UnRegisterAll();
            updates.Dispose();
            art.ClearRoom();
            ui.Dispose();
        }
    }
}
