using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.GameBridge.DolocTown.Native;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // Bootstrap 启动时按名字找到这里，调一次。
    internal static class SettingsUiEntry
    {
        internal static ITitleSettingsView Create(TitleSettingsController controller) => new TitleSettingsView(controller);
    }

    // 标题页左上角的小按钮、三页的设置面板、配置弹窗。
    // 状态都在 TitleSettingsController；这里看它的 Revision 变了就整块重画。
    internal sealed class TitleSettingsView : ITitleSettingsView
    {
        // 面板坐标：x 从左边算，y 从顶边往下是负数。内容区上下留的边、底部按钮条的位置照游戏的设置面板。
        internal const float Width = SettingsLayout.PanelWidth;
        internal const float Height = SettingsLayout.PanelHeight;
        internal const float ContentTop = -56f;
        internal const float ContentBottom = -(Height - 132f);
        private const float HintTop = ContentBottom - 10f;
        private const float BarTop = -(Height - 70f);

        private readonly TitleSettingsController controller;
        private readonly DtmApiRuntime runtime;
        private readonly SceneEventSystem eventSystem = new SceneEventSystem();
        private readonly FocusNavigator navigator;
        private readonly DialogView dialogs;
        private readonly EditRenderBarrier editBarrier = new EditRenderBarrier();
        private readonly ModIcons icons;
        private readonly ConfigPageView configPage;
        private readonly ModListView modList;
        private readonly LogsView logs;
        private NativeTitleConfigEntry? nativeTitleEntry;
        private InGameSettingsState? gameState;

        private GameObject? root;
        private CanvasScaler? scaler;
        private GameObject? titleButton;
        private GameObject? shade;
        private GameObject? panel;
        private Widgets? widgets;
        private int viewportWidth, viewportHeight;
        private int renderedRevision = -1;
        private DtmOverlayPage renderedPage = (DtmOverlayPage)(-1);
        private long renderedSession = -1;
        private string? renderedConfigRequest;
        private bool titleShownLogged;

        internal TitleSettingsView(TitleSettingsController controller)
        {
            this.controller = controller;
            runtime = controller.Runtime;
            navigator = new FocusNavigator(controller);
            dialogs = new DialogView(controller, navigator, eventSystem);
            icons = new ModIcons(runtime);
            configPage = new ConfigPageView(controller, editBarrier, icons);
            modList = new ModListView(controller, navigator, icons);
            logs = new LogsView(controller);
            runtime.ConfigDialogs.Show = dialogs.Show;
            runtime.ConfigDialogs.Hide = dialogs.Hide;
        }

        public bool DialogBlocking => dialogs.Blocking;
        public bool InGameSettingsActive => gameState != null;

        public bool TryEnterGameSettings()
        {
            if (!(DolocAPI.userInput?.CurrentState is DolocTown.NormalGameState) || !DolocAPI.IsDataLoaded) return false;
            var state = new InGameSettingsState();
            state.DisposablePause = () =>
            {
                if (gameState == state) controller.ResetBoundary("切换游戏界面");
            };
            state.DisposableExit = () =>
            {
                if (gameState != state) return;
                gameState = null;
                controller.ResetBoundary("退出游戏内设置");
            };
            state.Startup();
            if (!DolocAPI.userInput.CheckState(state)) return false;
            gameState = state;
            return true;
        }
        public bool HasDrawnContent => (widgets != null && widgets.Count > 0) || eventSystem.OwnsOne || navigator.HasLease || editBarrier.IsPending;

        // 贴图要等游戏把界面图集读进缓存，标题页出现时一定已经读好了。
        internal static void EnsureSkin(DtmApiRuntime runtime)
        {
            if (Skin.Loaded) return;
            string missing = Skin.Load();
            if (missing.Length > 0)
                runtime.RuntimeMonitor.Log("设置页没有取到这些游戏素材，对应部分画成纯色：" + missing, LogLevel.Warn);
        }

        public void Update(bool titleVisible)
        {
            if (controller.NativeTitleEntryEnabledAtStartup && !controller.InputOwnerClosed)
            {
                nativeTitleEntry ??= new NativeTitleConfigEntry(runtime, controller.Open, () => controller.T("title.entry", "Mod Settings"));
                nativeTitleEntry.Update();
            }
            EnsureCanvas();
            UpdateViewportScale();
            dialogs.Update(viewportWidth, viewportHeight);

            bool showPanel = controller.IsMenuOpen;
            bool visible = titleVisible || (gameState != null && showPanel);
            if (root!.activeSelf != visible) root.SetActive(visible);
            if (!titleVisible && gameState == null) return;

            EnsureTitleParts();
            if (titleVisible && !titleShownLogged)
            {
                titleShownLogged = true;
                runtime.RuntimeMonitor.Log("标题页已显示 Mod 配置按钮。");
            }
            eventSystem.Ensure();
            if (panel!.activeSelf != showPanel)
            {
                panel.SetActive(showPanel);
                shade!.SetActive(showPanel);
            }
            titleButton!.SetActive(titleVisible && !showPanel);
            if (!dialogs.Blocking) navigator.Tick(widgets!);
            if (!showPanel && !dialogs.Blocking && !navigator.Input.Draining)
                gameState?.Close();

            bool canRender = !editBarrier.IsPending || editBarrier.Advance(ReflectedUnityInput.GetKey("Mouse0"));
            if (showPanel && canRender &&
                (renderedRevision != controller.Revision || renderedPage != runtime.UI.CurrentPage ||
                 renderedSession != runtime.UI.OverlaySessionSequence ||
                 !string.Equals(renderedConfigRequest, runtime.UI.RequestedConfigUniqueId, StringComparison.OrdinalIgnoreCase)))
                Render();
        }

        public void Reset()
        {
            var state = gameState;
            gameState = null;
            state?.Close();
            ResetDrawing();
        }

        private void ResetDrawing()
        {
            editBarrier.Reset();
            navigator.Reset();
            widgets?.Clear(keepScroll: false);
            eventSystem.Release();
            if (panel != null) panel.SetActive(false);
            if (shade != null) shade.SetActive(false);
            if (titleButton != null) titleButton.SetActive(controller.TitleVisible);
            renderedRevision = -1;
            renderedPage = (DtmOverlayPage)(-1);
            renderedSession = -1;
            renderedConfigRequest = null;
            titleShownLogged = false;
        }

        public void Shutdown()
        {
            runtime.ConfigDialogs.Show = null;
            runtime.ConfigDialogs.Hide = null;
            nativeTitleEntry?.Dispose();
            nativeTitleEntry = null;
            Reset();
            navigator.Input.Dispose();
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
        }

        // 画布跟着场景切换活下来；被游戏销毁了就重建。缩放方式和每单位像素数跟游戏的画布一样，贴图边框才一样粗。
        private void EnsureCanvas()
        {
            if (root != null) return;
            root = new GameObject("DTMAPI.TitleSettings.Canvas", typeof(RectTransform));
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.referencePixelsPerUnit = 4f;
            root.AddComponent<GraphicRaycaster>();
            UnityEngine.Object.DontDestroyOnLoad(root);
            viewportWidth = viewportHeight = 0;
            root.SetActive(false);
            ResetDrawing();
        }

        private void EnsureTitleParts()
        {
            if (panel != null) return;
            EnsureSkin(runtime);
            icons.Brand ??= icons.LoadBrand();
            titleButton = CreateTitleButton(root!.transform);

            // 跟游戏打开设置时一样，把后面的标题页压暗，也挡住对它的点击。
            shade = new GameObject("DTMAPI.TitleSettings.Shade", typeof(RectTransform));
            shade.transform.SetParent(root.transform, false);
            shade.AddComponent<Image>().color = Skin.Shade;
            Widgets.Stretch(shade);
            shade.SetActive(false);

            panel = new GameObject("DTMAPI.TitleSettings.Panel", typeof(RectTransform));
            panel.transform.SetParent(root.transform, false);
            Image background = panel.AddComponent<Image>();
            background.sprite = Skin.Panel9;
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = 0.125f;
            background.color = Skin.Panel;
            RectTransform panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0.5f, 0.5f);
            // 跟游戏的设置面板一样略往下放，上面留出页签的位置。
            panelRect.anchoredPosition = new Vector2(0f, -26f);
            panelRect.sizeDelta = new Vector2(Width, Height);
            panel.SetActive(false);
            widgets = new Widgets(panelRect);
        }

        private GameObject CreateTitleButton(Transform parent)
        {
            var go = new GameObject("DTMAPI.TitleSettings.Button", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Image background = go.AddComponent<Image>();
            background.sprite = Skin.Panel9;
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = 0.125f;
            Button button = go.AddComponent<Button>();
            button.targetGraphic = background;
            button.colors = Skin.TitleButtonColors;
            button.onClick.AddListener(() => controller.Open());
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(40f, -32f);
            rect.sizeDelta = new Vector2(icons.Brand != null ? 64f : 112f, 64f);

            var content = new GameObject("DTMAPI.TitleSettings.Button.Content", typeof(RectTransform));
            content.transform.SetParent(go.transform, false);
            RectTransform contentRect = (RectTransform)content.transform;
            contentRect.anchorMin = contentRect.anchorMax = contentRect.pivot = new Vector2(0.5f, 0.5f);
            if (icons.Brand != null)
            {
                Image image = content.AddComponent<Image>();
                image.sprite = icons.Brand;
                image.raycastTarget = false;
                contentRect.sizeDelta = new Vector2(44f, 44f);
            }
            else
            {
                Text label = content.AddComponent<Text>();
                label.font = Skin.Font;
                label.fontSize = Skin.TextSize;
                label.color = Skin.Text;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.text = "DTMAPI";
                contentRect.sizeDelta = new Vector2(112f, 64f);
                content.AddComponent<DolocTown.FontHandle>();
            }
            return go;
        }

        private void UpdateViewportScale()
        {
            int width = Screen.width, height = Screen.height;
            if (width <= 0 || height <= 0 || (width == viewportWidth && height == viewportHeight)) return;
            viewportWidth = width;
            viewportHeight = height;
            scaler!.scaleFactor = SettingsLayout.CalculateViewportScale(width, height);
        }

        private void Render()
        {
            Widgets w = widgets!;
            DtmOverlayPage page = runtime.UI.CurrentPage;
            bool returningToModList = page == DtmOverlayPage.Mods && controller.DetailTitle == null &&
                w.Find(DetailView.BackButtonName) != null;
            w.Clear();
            bool followConfigSelection = SettingsLayout.ShouldFollowConfigListSelection(
                renderedPage, renderedSession, renderedConfigRequest,
                page, runtime.UI.OverlaySessionSequence, runtime.UI.RequestedConfigUniqueId);
            renderedPage = page;
            renderedSession = runtime.UI.OverlaySessionSequence;
            renderedConfigRequest = runtime.UI.RequestedConfigUniqueId;

            RenderTabs(w, page);
            w.Icon("DTMAPI.Close", Skin.Close, controller.Close, Width - 56f, 0f, 56f, 56f, Skin.CloseColors, focusable: false);
            w.HintLine = w.Label("DTMAPI.Hint", string.Empty, Skin.SmallSize, Skin.TextMuted, 48f, HintTop, Width - 96f, 32f, TextAnchor.MiddleCenter);

            if (controller.DetailTitle != null) DetailView.Render(w, controller, () => navigator.CloseDetail());
            else if (page == DtmOverlayPage.Mods) modList.Render(w);
            else if (page == DtmOverlayPage.Logs) logs.Render(w);
            else configPage.Render(w, followConfigSelection);

            renderedRevision = controller.Revision;
            if (!dialogs.Blocking) navigator.RestoreFocus(w, reveal: returningToModList);
            navigator.ShowHint(w);
        }

        // 页签在面板上沿外面，跟游戏的设置面板一样：两边是切换箭头和按键图标，Q/E 或手柄肩键也能切。
        private void RenderTabs(Widgets w, DtmOverlayPage page)
        {
            const float tabHeight = 52f, top = 12f + tabHeight;
            var tabs = new List<(RectTransform Tab, float Width)>();
            foreach (DtmOverlayPage target in TitleSettingsController.Tabs)
                tabs.Add(w.Tab("DTMAPI.Tab." + target, TabLabel(target), target == page, () => controller.NavigateTo(target), top, tabHeight));
            float total = tabs.Sum(tab => tab.Width);
            float x = (Width - total) / 2f;
            foreach ((RectTransform tab, float width) in tabs)
            {
                tab.anchoredPosition = new Vector2(x, top);
                x += width;
            }
            float left = (Width - total) / 2f, right = left + total, arrowTop = top - tabHeight / 2f + 30f;
            w.Icon("DTMAPI.Tab.Previous", Skin.TabLeft, () => controller.NavigateTab(-1), left - 92f, arrowTop, 60f, 60f, Skin.ArrowColors, focusable: false);
            w.Icon("DTMAPI.Tab.Next", Skin.TabRight, () => controller.NavigateTab(1), right + 32f, arrowTop, 60f, 60f, Skin.ArrowColors, focusable: false);
            KeyIcon(w, "DTMAPI.Tab.PreviousKey", "moveLast", left - 48f, arrowTop - 12f);
            KeyIcon(w, "DTMAPI.Tab.NextKey", "moveNext", right + 12f, arrowTop - 12f);
        }

        private static void KeyIcon(Widgets w, string name, string action, float x, float y)
        {
            Sprite? icon = Skin.ActionIcon(action);
            if (icon == null) return;
            Image image = w.Box(name, icon, Color.white, x, y, 36f, 36f);
            image.preserveAspect = true;
        }

        private string TabLabel(DtmOverlayPage page) =>
            page == DtmOverlayPage.Mods ? controller.T("tab.mods", "Mods")
            : page == DtmOverlayPage.Logs ? controller.T("tab.logs", "Logs")
            : controller.T("tab.config", "Mod Config");

        // 底部按钮条：每个 200×36，间隔 48，放在面板底部正中。方向键里排在所有内容下面，从最后一行往下就到这里。
        internal static RectTransform BottomBar(Widgets w, int buttons)
        {
            float width = buttons * 200f + (buttons - 1) * 48f;
            float x = (Width - width) / 2f;
            RectTransform bar = w.Node("DTMAPI.Bar", x, BarTop, width, 36f);
            w.SetNavOrigin(bar, x, w.LowestY - 60f);
            return bar;
        }

        internal static float BarSlot(int index) => index * 248f;
    }

    // 详情：一段可以滚动、可以整段复制的文字。Mod 列表的每一行点进来都是它。
    internal static class DetailView
    {
        internal const string BackButtonName = "DTMAPI.Detail.Back";

        internal static void Render(Widgets w, TitleSettingsController controller, Action back)
        {
            const float x = 24f;
            float top = TitleSettingsView.ContentTop;
            float width = TitleSettingsView.Width - x * 2f - 16f;
            w.Label("DTMAPI.Detail.Title", controller.DetailTitle!, Skin.TitleSize, Skin.Accent, x + 30f, top, width - 30f, 64f);
            RectTransform body = w.Scroll("DTMAPI.Detail.Body", x, top - 64f, width, top - 64f - TitleSettingsView.ContentBottom);
            Text text = w.Label("DTMAPI.Detail.Text", controller.DetailBody, Skin.TextSize, Skin.Text, 54f, -8f, width - 108f, 0f, TextAnchor.UpperLeft, body);
            text.verticalOverflow = VerticalWrapMode.Overflow;
            float height = Mathf.Ceil(text.preferredHeight);
            ((RectTransform)text.transform).sizeDelta = new Vector2(width - 108f, height);
            w.EndScroll(body, height + 24f);
            w.MainScroll = body;

            RectTransform bar = TitleSettingsView.BottomBar(w, 3);
            w.Button(BackButtonName, controller.T("detail.back", "Back"), back, TitleSettingsView.BarSlot(0), 0f, 200f, 36f, parent: bar);
            w.Button("DTMAPI.Detail.Copy", controller.T("detail.copy", "Copy full text"), () =>
            {
                GUIUtility.systemCopyBuffer = controller.DetailBody;
                controller.SetStatus(controller.T("detail.copied", "Full text copied."));
            }, TitleSettingsView.BarSlot(1), 0f, 200f, 36f, parent: bar);
            w.Button("DTMAPI.Detail.Folder", controller.T("detail.folder", "Open folder"),
                () => Application.OpenURL(new Uri(controller.DetailFolder).AbsoluteUri), TitleSettingsView.BarSlot(2), 0f, 200f, 36f, parent: bar);
        }
    }

    // 每个包的 icon.png，官方 Mod 页显示的就是它。读一次留着。DTMAPI 自己的配置页用 DTMAPI 的图标。
    internal sealed class ModIcons
    {
        private readonly DtmApiRuntime runtime;
        private readonly Dictionary<string, Sprite?> byFolder = new Dictionary<string, Sprite?>(StringComparer.OrdinalIgnoreCase);

        internal ModIcons(DtmApiRuntime runtime)
        {
            this.runtime = runtime;
        }

        internal Sprite? Brand { get; set; }

        internal Sprite? ForFolder(string folder)
        {
            if (folder.Length == 0) return null;
            if (byFolder.TryGetValue(folder, out Sprite? cached)) return cached;
            Sprite? sprite = Load(Path.Combine(folder, "icon.png"));
            byFolder[folder] = sprite;
            return sprite;
        }

        // 图标是包里的文件，读不到就用文字按钮。
        internal Sprite? LoadBrand()
        {
            string? path = new[]
            {
                Path.Combine(runtime.Paths.PluginPath, "DTMAPI", "assets", "branding", "dtmapi-icon.png"),
                Path.Combine(runtime.Paths.PluginPath, "assets", "branding", "dtmapi-icon.png"),
                Path.Combine(runtime.Paths.GamePath, "DTMAPI", "assets", "branding", "dtmapi-icon.png")
            }.FirstOrDefault(File.Exists);
            if (path != null) return Load(path);
            runtime.RuntimeMonitor.Log("未找到设置图标，标题页使用文字按钮。", LogLevel.Warn);
            return null;
        }

        private Sprite? Load(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var texture = new Texture2D(2, 2);
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path))) return null;
                return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                runtime.Diagnostics.RecordError(TitleSettingsController.OwnerId, "读取图标失败：" + path, ex.ToString());
                return null;
            }
        }
    }

    // 官方 Mod 页的图标框：深色 9px 底，里面是包里的图标；没有图标时写名字的第一个字。
    internal static class ModIconBox
    {
        internal static void Render(Widgets w, Transform parent, string name, Sprite? icon, string title, float x, float y, float size)
        {
            Image box = w.Box(name + ".IconBox", Skin.Panel9, Skin.IconBox, x, y, size, size, parent);
            if (icon != null)
            {
                w.Box(name + ".Icon", icon, Color.white, 4f, -4f, size - 8f, size - 8f, box.transform).preserveAspect = true;
                return;
            }
            if (title.Length == 0) return;
            string initial = char.IsHighSurrogate(title[0]) && title.Length > 1 ? title.Substring(0, 2) : title.Substring(0, 1);
            w.Label(name + ".Initial", initial, Skin.TextSize, Skin.TextMuted, 0f, 0f, size, size, TextAnchor.MiddleCenter, box.transform);
        }
    }
}
