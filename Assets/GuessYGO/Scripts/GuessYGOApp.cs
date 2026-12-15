using System;
using System.Collections;
using System.IO;
using QFramework;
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
        private RoomSystem rooms;
        private GameUIModel model;
        private GuessTable table;
        private RectTransform safeRoot;
        private CanvasScaler scaler;
        private Rect previousSafeArea;
        private Vector2Int previousScreen;

        private void Awake()
        {
            Application.runInBackground = true;
            rooms = GameArchitecture.Interface.GetSystem<RoomSystem>();
            model = GameArchitecture.Interface.GetModel<GameUIModel>();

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
            model.Startup.Value = new DownloadState("准备中", 0);
            yield return null;
            IEnumerator prepare = resources.Prepare(resourceServerUrl.Trim(),
                (label, amount) => model.Startup.Value = new DownloadState(label, amount));
            while (true)
            {
                try
                {
                    if (!prepare.MoveNext())
                    {
                        onlinePool = GameArchitecture.Interface.RegisterSystem(new OnlineCardPool(
                            resources, Path.Combine(Application.persistentDataPath, "DailyCards")));
                        break;
                    }
                }
                catch (Exception error)
                {
                    Debug.LogError("启动资源准备失败：" + error);
                    resources.Dispose();
                    model.Startup.Value = default;
                    yield break;
                }
                yield return prepare.Current;
            }

            table = new GuessTable(safeRoot, resources, startupFont);
            previousScreen = default;
            UpdateSafeArea();
            table.Bind();
            progressView.Close();
            progressView = null;
            yield return null;
            while (onlinePool.LoadingMetadata)
                yield return null;
            yield return resources.DownloadRemaining();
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
            if (onlinePool != null && onlinePool.NeedsRefresh(rooms.AtHome))
                refreshingPool = StartCoroutine(onlinePool.Refresh());
            rooms.Pump();
            table?.Tick();
        }

        private void OnDestroy()
        {
            if (refreshingPool != null)
                StopCoroutine(refreshingPool);
            progressView?.Close();
            table?.Dispose();
            GameArchitecture.Interface.Deinit();
            resources.Dispose();
        }
    }
}
