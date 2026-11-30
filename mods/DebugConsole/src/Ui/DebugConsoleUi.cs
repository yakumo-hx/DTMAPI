using System;
using System.Collections.Generic;
using System.Linq;
using DTMAPI.Abstractions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using static DTMAPI.DebugConsole.ConsoleSkin;
using Object = UnityEngine.Object;

namespace DTMAPI.DebugConsole
{
    internal sealed partial class DebugConsoleUi
    {
        private readonly IDtmHelper helper;
        private readonly Func<DebugConsoleConfig> config;
        private readonly ConsoleCatalog catalog;
        private ConsoleSkin skin = null!;
        private IUiModalSession? modal;
        private GameObject? canvas, ownEvents;
        private RectTransform panel = null!, left = null!, right = null!, cards = null!, filters = null!, footer = null!;
        private RectTransform? tip, picker, dialog;
        private InputField searchField = null!;
        private ConsoleNavigation navigation = null!;
        private ConsolePointer currentCategory = null!;
        private int searchEndedFrame = -1;
        private Text measurement = null!;
        private List<CatalogEntry> entries = new List<CatalogEntry>();
        private string query = "", category = "", source = "", result = "";
        private string? catalogLanguage;
        private int page;
        private float width, height, catalogWidth, filterWidth, bodyTop, bodyBottom;
        private Rect safeArea;
        private Vector2Int screen;
        private DolocTown.Room? shownRoom;
        private float saveUntil;
        private SelectedStack? selectedStack;
        private bool escapeDrain;
        // 滚动区里行首选项左边焦点箭头的位置。
        private const float Gutter = 16;
        internal bool IsOpen => modal != null;
        internal bool NeedsUpdate => IsOpen || escapeDrain;

        internal DebugConsoleUi(IDtmHelper helper, Func<DebugConsoleConfig> config)
        {
            this.helper = helper; this.config = config; catalog = new ConsoleCatalog(helper);
        }

        private string T(string key) => helper.Translation.Get(key, key);
        private string F(string key, params object[] args) => string.Format(T(key), args);

        internal static bool Editing()
        {
            var go = EventSystem.current?.currentSelectedGameObject;
            return go != null && (go.GetComponent<InputField>()?.isFocused == true ||
                go.GetComponent<TMP_InputField>()?.isFocused == true);
        }

        internal void Open()
        {
            modal = ((IUiModalSessions)helper.UI).OpenModal("DTMAPI.DebugConsole").Session;
            if (modal == null) return;
            DebugConsoleInputGate.ModalOpen = true;
            DolocAPI.agent.Status.ClearHorizontalMoveFactor();
            if (DolocAPI.Motor.IsRiding) DolocAPI.Motor.Control(0, 0);
            if (EventSystem.current == null)
            {
                ownEvents = new GameObject("Y EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            }
            skin = new ConsoleSkin(names => helper.Monitor.LogOnce("skin", "Y 缺少界面资源，使用备用样式：" + names, LogLevel.Warn));
            ReadCatalogIfNeeded();
            canvas = new GameObject("Y Console", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var overlay = canvas.GetComponent<Canvas>();
            overlay.renderMode = RenderMode.ScreenSpaceOverlay;
            overlay.sortingOrder = 31000;
            navigation = canvas.AddComponent<ConsoleNavigation>();
            navigation.Begin(skin);
            Draw();
        }

        internal void Close(bool escape = false)
        {
            if (navigation != null) { navigation.End(); navigation = null!; }
            if (canvas != null) { canvas.SetActive(false); Object.Destroy(canvas); }
            if (ownEvents != null) { ownEvents.SetActive(false); Object.Destroy(ownEvents); }
            ownEvents = canvas = null;
            selectedStack = null;
            dialog = picker = tip = null;
            saveUntil = 0;
            result = "";
            DebugConsoleInputGate.ModalOpen = false;
            escapeDrain = escape;
            DebugConsoleInputGate.NativeInputDrainActive = escape;
            var session = modal;
            modal = null;
            session?.Dispose();
        }

        internal void Reset()
        {
            Close();
            category = source = query = "";
            page = 0;
            entries.Clear();
            catalogLanguage = null;
        }

        private bool ReadCatalogIfNeeded()
        {
            var language = helper.Translation.Language;
            if (language == catalogLanguage) return false;
            entries = catalog.Read();
            catalogLanguage = language;
            if (source.Length > 0 && !entries.Any(e => e.Matches(source, "", ""))) source = "";
            return true;
        }

        internal void Tick()
        {
            var esc = Keyboard.current?.escapeKey;
            if (escapeDrain)
            {
                helper.Input.Suppress("Escape");
                var cancel = Gamepad.current?.buttonEast;
                escapeDrain = esc?.isPressed == true || esc?.wasReleasedThisFrame == true ||
                    cancel?.isPressed == true || cancel?.wasReleasedThisFrame == true;
                DebugConsoleInputGate.NativeInputDrainActive = escapeDrain;
            }
            if (!IsOpen) return;
            if (modal?.IsOpen != true) { Close(); return; }
            if (!DolocAPI.IsNormalState)
            {
                if (searchField.isFocused) searchField.DeactivateInputField();
                return;
            }
            if (esc?.wasPressedThisFrame == true) { helper.Input.Suppress("Escape"); Close(true); return; }
            if (ReadCatalogIfNeeded())
            {
                result = "";
                Draw();
            }
            else if (safeArea != Screen.safeArea || screen.x != Screen.width || screen.y != Screen.height) Draw();
            if (shownRoom != DolocAPI.CurrentRoom) { RefreshCatalog(); World(); }
            else UpdateWorldTime();
            if (saveUntil > 0 && Time.unscaledTime >= saveUntil) { saveUntil = 0; result = ""; World(); Status(); }
            if (selectedStack != null && !selectedStack.Current) { DismissDialog(); Message(T("debug.delete.target-changed")); }
            RectTransform area = dialog != null ? dialog : picker != null ? picker : panel;
            navigation.UpdateFocus(panel, area, currentCategory);
            navigation.Read(area, searchField, searchEndedFrame == Time.frameCount, () => {
                if (dialog != null) { DismissDialog(); Message(T("debug.delete.cancelled")); }
                else if (picker != null) RemovePicker();
                else Close(true);
            });
        }

        private void Draw()
        {
            safeArea = Screen.safeArea;
            screen = new Vector2Int(Screen.width, Screen.height);
            float scale = Mathf.Min(screen.x / 1600f, screen.y / 900f);
            var overlay = canvas!.GetComponent<Canvas>();
            overlay.referencePixelsPerUnit = 4f;
            overlay.scaleFactor = scale;
            var root = (RectTransform)canvas.transform;
            Clear(root);
            tip = picker = dialog = null;
            selectedStack = null;
            width = safeArea.width / scale - 32;
            height = safeArea.height / scale - 32;
            panel = Box(root, "Console", safeArea.x / scale + 16, (screen.y - safeArea.yMax) / scale + 16, width, height);
            Paint(panel, skin["ui_panel_9px"], DolocUiColor.BACKCOLOR_LEVEL1_095ALPHA, true);
            measurement = skin.Label(Box(panel, "Measure", 0, 0, 1, 1), "", 20, Color.clear);
            var title = Box(panel, "Title", 24, 12, width - 100, 42);
            skin.Label(title, T("mod.name") + "   " + helper.ModManifest.Version, 29, DolocUiColor.TEXTCOLOR_STD);
            Icon(panel, "close_padding", "×", T("ui.close"), width - 58, 12, 40, false, () => Close());
            catalogWidth = (width - 70) * 0.51f;
            left = Box(panel, "Catalog", 24, 65, catalogWidth, height - 150);
            var field = Box(left, "Search", 0, 0, catalogWidth * .59f, 42);
            var bg = Paint(field, skin["ui_panel_5px"], DolocUiColor.BACKCOLOR_LEVEL3, true);
            searchField = field.gameObject.AddComponent<InputField>();
            searchField.targetGraphic = bg;
            var hint = Box(field, "Hint", 10, 0, field.sizeDelta.x - 20, 42);
            searchField.placeholder = skin.Label(hint, T("debug.searchHint"), 19, DolocUiColor.TEXTCOLOR_SLIENT);
            var text = Box(field, "Text", 10, 0, field.sizeDelta.x - 20, 42);
            searchField.textComponent = skin.Label(text, "", 20, DolocUiColor.TEXTCOLOR_STD);
            searchField.text = query;
            var searchControl = field.gameObject.AddComponent<ConsolePointer>();
            searchControl.Outline = true;
            searchControl.Click = batch => {
                if (batch) return;
                EventSystem.current.SetSelectedGameObject(field.gameObject);
                searchField.ActivateInputField();
            };
            searchField.onEndEdit.AddListener(_ => searchEndedFrame = Time.frameCount);
            searchField.onValueChanged.AddListener(value => { query = value; page = 0; RefreshCatalog(); });
            right = Scroll(panel, "World", catalogWidth + 49 - Gutter, 64, width - catalogWidth - 75 + Gutter, height - 150);
            footer = Scroll(panel, "Result", 24, height - 72, width - 48, 58);
            filters = Box(left, "Filters", 0, 46, catalogWidth, 0);
            cards = Box(left, "Entries", 0, 0, catalogWidth, 0);
            RefreshCatalog();
            World(); Status();
            navigation.UpdateFocus(panel, panel, currentCategory);
        }

        private void Status()
        {
            Clear(footer);
            if (result.Length > 0) new ConsoleFlow(skin, footer).Add(result);
        }
        private void Message(string text) { result = text; Status(); }

        private void Perform(Func<string> action, string? operation = null)
        {
            HideTip();
            try { Message(action()); }
            catch (Exception ex)
            {
                helper.Monitor.Log("Y 执行「" + (operation ?? T("mod.name")) + "」失败：" + ex, LogLevel.Error);
                Message(T("debug.error.failed"));
            }
            World();
        }

        private void Icon(RectTransform parent, string key, string fallback, string name, float x, float y, float size,
            bool active, Action action)
        {
            var box = Box(parent, name, x, y, size, size);
            Paint(box, skin["ui_background_item"], active ? DolocUiColor.EYECATCHCOLOR_CYAN : DolocUiColor.BACKCOLOR_LEVEL3, true);
            var art = Box(box, "Icon", 4, 4, size - 8, size - 8);
            if (skin[key] != null) Paint(art, skin[key], Color.white).preserveAspect = true;
            else skin.Label(art, fallback, 22, DolocUiColor.TEXTCOLOR_STD, TextAnchor.MiddleCenter);
            if (active) skin.Label(Box(box, "Selected", size - 17, 0, 17, 18), "✓", 17, DolocUiColor.TEXTCOLOR_STD);
            var pointer = box.gameObject.AddComponent<ConsolePointer>();
            pointer.Outline = true;
            pointer.Click = rightClick => { if (!rightClick) { HideTip(); action(); } };
            pointer.Hover = over => { if (over) ShowTip(box, name); else HideTip(); };
        }

        private void ShowTip(RectTransform anchor, string value)
        {
            HideTip();
            float w = Mathf.Min(440, width - 32, Measure(value) + 28);
            tip = Box(panel, "Tooltip", 0, 0, w, 0);
            Paint(tip, skin["ui_panel_5px"], DolocUiColor.BACKCOLOR_LEVEL2);
            var content = Box(tip, "Text", 10, 6, w - 20, 1);
            var label = skin.Label(content, value, 20, DolocUiColor.TEXTCOLOR_STD);
            float h = label.preferredHeight + 18;
            content.sizeDelta = new Vector2(w - 20, h - 12);
            var pos = panel.InverseTransformPoint(anchor.position);
            Place(tip, Mathf.Clamp(pos.x, 4, width - w - 4), -pos.y + anchor.rect.height + h < height
                ? -pos.y + anchor.rect.height : Mathf.Max(0, -pos.y - h), w, h);
        }
        private float Measure(string value)
        {
            measurement.text = value;
            float w = measurement.preferredWidth;
            measurement.text = "";
            return Mathf.Ceil(w);
        }
        private void HideTip() { if (tip != null) { tip.gameObject.SetActive(false); Object.Destroy(tip.gameObject); tip = null; } }
    }
}
