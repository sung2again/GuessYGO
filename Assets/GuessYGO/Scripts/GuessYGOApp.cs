using System;
using System.Net.Sockets;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace GuessYGO
{
    [DisallowMultipleComponent]
    public sealed class GuessYGOApp : MonoBehaviour
    {
        [SerializeField, Tooltip("当前平台的 YooAsset 发布目录 URL。留空时编辑器模拟下载，客户端读取内置包。")]
        private string resourceServerUrl = "";
        private readonly GameResources resources = new GameResources();
        private ResourceProgressView progressView;
        private Font startupFont;
        private OnlineCardPool onlinePool;
        private Coroutine refreshingPool;
        private LanRoom session;
        private GuessTable table;
        private RoomView room;
        private RectTransform safeRoot;
        private CanvasScaler scaler;
        private Rect previousSafeArea;
        private Vector2Int previousScreen;
        private string[] hostAddresses;
        private int hostAddressIndex;

        internal string HostAddress => hostAddresses[hostAddressIndex];
        internal bool HasMoreAddresses => hostAddresses.Length > 1;

        private void Awake()
        {
            Application.runInBackground = true;

            var canvasObject = new GameObject("Guess YGO UI", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

            if (EventSystem.current == null)
            {
                var events = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(transform, false);
            }

            safeRoot = TableCanvas.Place(canvas.transform, "Safe area", 0, 0, 0, 0);
            TableCanvas.Fill(safeRoot);
            startupFont = Resources.Load<Font>("GuessYGO/Fonts/NotoSansSC-UIBold");
            progressView = new ResourceProgressView(safeRoot, startupFont, () => StartCoroutine(EnterHome()));
            UpdateSafeArea();
            StartCoroutine(EnterHome());
        }

        private IEnumerator EnterHome()
        {
            progressView.Show("准备中", 0);
            yield return null;
            IEnumerator prepare = resources.Prepare(resourceServerUrl.Trim(), progressView.Show);
            while (true)
            {
                try
                {
                    if (!prepare.MoveNext())
                    {
                        onlinePool = new OnlineCardPool(resources.Snapshot);
                        break;
                    }
                }
                catch (Exception error)
                {
                    Debug.LogError("启动资源准备失败：" + error);
                    resources.Dispose();
                    progressView.Failed();
                    yield break;
                }
                yield return prepare.Current;
            }

            table = new GuessTable(safeRoot, this, resources, startupFont);
            previousScreen = default;
            UpdateSafeArea();
            table.Home();
            progressView.Close();
            progressView = null;
            yield return null;
            yield return resources.DownloadRemaining();
        }

        internal void Host(string name)
        {
            if (session != null)
                return;
            if (!RoomGame.IsValidName(name))
            {
                table.ShowNotice("昵称须为 1–16 字。");
                return;
            }
            hostAddresses = LanRoom.LocalAddresses();
            hostAddressIndex = 0;
            OpenSession();
            try
            {
                session.Host(onlinePool.CreateRoomPool(), name);
            }
            catch (SocketException error)
            {
                CloseSession(error.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "已有房间占用端口 " + LanRoom.Port + "，可尝试加入。"
                    : "无法创建局域网房间，请检查网络。");
            }
            catch (Exception error)
            {
                Debug.LogError("房间初始化失败：" + error);
                CloseSession("房间初始化失败，请重新创建房间。");
            }
        }

        internal void Join(string address, string name)
        {
            if (session != null)
                return;
            if (!RoomGame.IsValidName(name))
            {
                table.ShowNotice("昵称须为 1–16 字。");
                return;
            }
            OpenSession();
            table.Connecting(true);
            session.Join(address, name);
        }

        internal void Command(string action, string text = null, int value = 0)
        {
            if (room != null)
            {
                table.ShowNotice("");
                session?.Send(new RoomCommand { action = action, text = text, value = value, turn = room.turn });
            }
        }

        internal void NextAddress() => hostAddressIndex = (hostAddressIndex + 1) % hostAddresses.Length;

        internal void Leave() => CloseSession(null);

        private void OpenSession()
        {
            session = new LanRoom();
            session.Changed += OnRoomChanged;
            session.Notice += table.ShowNotice;
            session.Closed += CloseSession;
            session.Artwork += table.AddArtwork;
            session.SearchCards += table.SetSearchCards;
        }

        private void OnRoomChanged(RoomView view)
        {
            if (room == null)
                table.RememberConnection(view);
            room = view;
            table.ShowRoom(view);
        }

        private void CloseSession(string notice)
        {
            session?.Dispose();
            session = null;
            room = null;
            table.Connecting(false, notice);
            table.ClearArtwork();
            table.SetSearchCards(Array.Empty<Card>());
        }

        private void UpdateSafeArea()
        {
            Rect area = Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (size.x <= 0 || size.y <= 0)
                return;
            if (area.width <= 0 || area.height <= 0)
                area = new Rect(0, 0, size.x, size.y);
            if (area == previousSafeArea && size == previousScreen)
                return;
            previousSafeArea = area;
            previousScreen = size;
            safeRoot.anchorMin = new Vector2(area.xMin / size.x, area.yMin / size.y);
            safeRoot.anchorMax = new Vector2(area.xMax / size.x, area.yMax / size.y);
            safeRoot.offsetMin = safeRoot.offsetMax = Vector2.zero;
            float pixelsPerPoint = Application.isMobilePlatform && Screen.dpi > 0 ? Screen.dpi / 160f : 1;
            var viewport = new GameViewport(area, Mathf.Max(1, pixelsPerPoint));
            scaler.scaleFactor = viewport.CanvasScale;
            progressView?.Resize(viewport);
            table?.Resize(viewport);
        }

        private void Update()
        {
            UpdateSafeArea();
            if (session == null && onlinePool != null && onlinePool.NeedsRefresh)
                refreshingPool = StartCoroutine(onlinePool.Refresh());
            session?.Pump();
            table?.Tick();
        }

        private void OnDestroy()
        {
            if (refreshingPool != null)
                StopCoroutine(refreshingPool);
            onlinePool?.CancelRequests();
            session?.Dispose();
            table?.Dispose();
            resources.Dispose();
        }
    }
}
