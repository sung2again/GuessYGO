using UnityEngine;
using UnityEngine.UI;
using static GuessYGO.TableCanvas;

namespace GuessYGO
{
    internal sealed partial class GuessTable
    {
        private GameViewport viewport;
        private RectTransform homeMenu, boardSlot, sideSlot, dialogBorder;
        private ScrollRect roomScroll;
        private float scrollOffset;

        public void Resize(GameViewport next)
        {
            bool modeChanged = viewport.Compact != next.Compact;
            viewport = next;
            updates.Resize(next);
            frame.sizeDelta = next.Size;
            if (page == null)
                return;
            pageRoot.sizeDelta = page.sizeDelta = next.Size;
            BuildChrome(screen != ScreenPage.Home);
            LayoutHome();
            if (roomScroll != null)
                LayoutRoom(roomScroll.content.anchoredPosition.y);
            if (modeChanged && guessSuggestions != null)
                DrawGuessSuggestions();
            if (modal != null && dialogBorder != null)
                dialogBorder.localScale = Vector3.one * next.OverlayScale(dialogBorder.sizeDelta);
        }

        private static void Position(RectTransform item, float x, float top, float scale)
        {
            item.anchoredPosition = new Vector2(x, -top);
            item.localScale = Vector3.one * scale;
        }

        private void LayoutHome()
        {
            if (homeMenu == null)
                return;
            Vector2 size = viewport.Size;
            float top = viewport.Compact ? 58 : 104;
            float height = size.y - top - (viewport.Compact ? 0 : 64);
            float centerY = top + height / 2;
            float artScale = Mathf.Min(size.x * 0.55f / homeCards.sizeDelta.x, height / homeCards.sizeDelta.y);
            float menuScale = Mathf.Min(size.x * 0.40f / homeMenu.sizeDelta.x, (height - 16) / homeMenu.sizeDelta.y);
            Position(homeCards, size.x * 0.27f - homeCards.sizeDelta.x * artScale / 2,
                centerY - homeCards.sizeDelta.y * artScale / 2, artScale);
            Position(homeMenu, size.x * 0.735f - homeMenu.sizeDelta.x * menuScale / 2,
                centerY - homeMenu.sizeDelta.y * menuScale / 2, menuScale);
        }

        private void BuildChrome(bool inRoom)
        {
            Remove(chrome);
            chrome = Place(frame, "Persistent HUD", 0, 0, viewport.Size.x, viewport.Size.y);
            if (!viewport.Compact)
            {
                DrawPageChrome(chrome, inRoom);
                return;
            }

            float width = viewport.Size.x;
            if (inRoom)
            {
                ui.Box(chrome, "Header backing", 0, 0, width, 58, Deep);
                if (solo != null)
                    SoloHeader();
                else
                {
                    ui.Metric(chrome, "GUESS YGO", 16, 4, 155, 50, 26, Ink);
                    ui.Action(chrome, "离开房间", width - 106, 6, 94, 46, LeaveRoom);
                }
            }
            else
            {
                ui.Box(chrome, "Brand mark", 18, 14, 30, 30, Paper);
                ui.Label(chrome, "◇", 18, 12, 30, 30, 23, Deep, TextAnchor.MiddleCenter, true);
                ui.Label(chrome, "◆", 18, 12, 30, 30, 10, Deep, TextAnchor.MiddleCenter, true);
                ui.Metric(chrome, "GUESS YGO", 58, 4, 155, 50, 24, Ink);
                ui.Label(chrome, $"单人或联机   /   {RoomGame.RoomPoolSize} 张卡   /   最多 8 人",
                    width - 375, 5, 356, 48, 16, Green, TextAnchor.MiddleRight);
            }
        }

        private void LeaveRoom()
        {
            if (lastRoom.self == lastRoom.host)
                Confirm("关闭房间？", "离开后，所有玩家将断开连接。", "关闭房间", Leave);
            else
                Leave();
        }

        private void CreateRoomViewport()
        {
            var clip = Place(page, "Actions viewport", 0, 0, 0, 0);
            clip.gameObject.AddComponent<RectMask2D>();
            clip.gameObject.AddComponent<Image>().color = Color.clear;
            roomScroll = clip.gameObject.AddComponent<ScrollRect>();
            roomScroll.viewport = clip;
            roomScroll.horizontal = false;
            roomScroll.movementType = ScrollRect.MovementType.Clamped;
            roomScroll.scrollSensitivity = 48;
            var content = Place(clip, "Room content", 0, 0, 0, 0);
            roomScroll.content = content;
            boardSlot = Place(page, "Table", 0, 0, TableWidth, ContentHeight);
            sideSlot = Place(content, "Action panel", 0, 0, PanelWidth, ContentHeight);
            LayoutRoom(scrollOffset);
        }

        private void LayoutRoom(float offset)
        {
            Vector2 size = viewport.Size;
            float top = viewport.Compact ? 62 : 130;
            float bottom = viewport.Compact ? 4 : 70;
            float height = size.y - top - bottom;
            float sideWidth = viewport.Compact ? Mathf.Min(size.x * 0.42f, PanelWidth) : PanelWidth;
            float sideX = viewport.Compact ? size.x - sideWidth - 8 : 991;
            float boardWidth = sideX - 24;
            float boardScale = viewport.Compact ? Mathf.Min(boardWidth / TableWidth, height / ContentHeight) : 1;
            float boardX = viewport.Compact ? 8 + (boardWidth - TableWidth * boardScale) / 2 : 48;
            Position(boardSlot, boardX, top, boardScale);
            Position(roomScroll.viewport, sideX, top, 1);
            roomScroll.viewport.sizeDelta = new Vector2(sideWidth, height);
            Position(sideSlot, 0, 0, sideWidth / PanelWidth);
            float extent = ContentHeight * sideWidth / PanelWidth;
            roomScroll.content.sizeDelta = new Vector2(sideWidth, Mathf.Max(extent, height));
            roomScroll.vertical = extent > height + 1;
            ScrollTo(offset);
        }

        private void ScrollTo(float offset)
        {
            if (roomScroll == null)
                return;
            roomScroll.StopMovement();
            float max = roomScroll.content.sizeDelta.y - roomScroll.viewport.sizeDelta.y;
            roomScroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(offset, 0, max));
        }
    }
}
