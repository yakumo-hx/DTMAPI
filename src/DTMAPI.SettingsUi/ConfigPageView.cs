using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // Mod 配置页：左边是注册了配置的 Mod（官方 Mod 页那种带图标的卡片），右边一行一项，照游戏的设置面板：
    // 分组标题醒目绿，名字靠左，控件靠右，选中的行垫浅色底、左边一个小箭头。保存、取消、恢复默认在底部。
    internal sealed class ConfigPageView
    {
        // 卡片左边留出焦点箭头的位置；右边一栏紧挨着列表的滚动条，留够名字长的 Mod 的宽度。
        private const float ListX = 16f;
        private const float ListWidth = 424f;
        private const float CardX = 24f;
        private const float CardWidth = ListWidth - 36f;
        private const float CardHeight = 64f;
        private const float CardStep = 72f;
        private const float PaneX = 456f;
        private const float PaneWidth = TitleSettingsView.Width - PaneX - 24f;
        private const float SectionX = 54f;
        private const float LabelX = 78f;
        private const float Right = PaneWidth - 46f;
        private const float RowHeight = 72f;

        private readonly TitleSettingsController controller;
        private readonly EditRenderBarrier editBarrier;
        private readonly ModIcons icons;
        private Button? saveButton, cancelButton;
        private IConfigMenuPage? drawnPage;

        internal ConfigPageView(TitleSettingsController controller, EditRenderBarrier editBarrier, ModIcons icons)
        {
            this.controller = controller;
            this.editBarrier = editBarrier;
            this.icons = icons;
        }

        private string T(string key, string fallback) => controller.T(key, fallback);

        internal void Render(Widgets w, bool followSelection)
        {
            float top = TitleSettingsView.ContentTop, height = top - TitleSettingsView.ContentBottom;
            saveButton = cancelButton = null;
            drawnPage = null;
            IConfigMenuPage[] pages = SettingsLayout.OrderConfigPages(controller.ConfigMenu.GetPages());
            IConfigMenuPage? selected = controller.ResolveSelectedPage(pages, out bool selectionChanged);
            if (selected == null)
            {
                w.Label("DTMAPI.Config.Empty", T("config.empty", "No enabled DTMAPI mods have registered config pages."),
                    Skin.TextSize, Skin.TextMuted, 0f, top - 240f, TitleSettingsView.Width, 48f, TextAnchor.MiddleCenter);
                return;
            }

            // 卡片上的图标按包的文件夹找。同一个 Mod 有两份时取先列出来的那份。
            var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModPackageStatus mod in controller.Runtime.GetModPackages())
                if (mod.UniqueID.Length != 0 && !folders.ContainsKey(mod.UniqueID)) folders[mod.UniqueID] = mod.RootPath;

            RectTransform list = w.Scroll("DTMAPI.Config.List", ListX, top, ListWidth, height);
            RectTransform? selectedCard = null;
            for (int i = 0; i < pages.Length; i++)
            {
                IConfigMenuPage page = pages[i];
                string id = page.Manifest.UniqueID;
                bool current = ReferenceEquals(page, selected) || id.Equals(selected.Manifest.UniqueID, StringComparison.OrdinalIgnoreCase);
                string name = "DTMAPI.Config.Mod." + id;
                Button card = w.Card(name, () => controller.SelectConfigPage(id), CardX, -8f - i * CardStep, CardWidth, CardHeight, current, list);
                Sprite? icon = id.Equals(TitleSettingsController.OwnerId, StringComparison.OrdinalIgnoreCase) ? icons.Brand
                    : folders.TryGetValue(id, out string folder) ? icons.ForFolder(folder) : null;
                ModIconBox.Render(w, card.transform, name, icon, page.DisplayName, 8f, -8f, 48f);
                float nameWidth = CardWidth - 68f - (page.IsLocked ? 40f : 12f);
                Text title = w.Label(name + ".Name", page.DisplayName, Skin.TextSize, current ? Skin.Accent : Skin.Text, 68f, 0f, nameWidth, CardHeight,
                    TextAnchor.MiddleLeft, card.transform);
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 16;
                title.resizeTextMaxSize = Skin.TextSize;
                if (page.IsLocked)
                    w.Box(name + ".Lock", Skin.Lock, Color.white, CardWidth - 36f, -18f, 28f, 28f, card.transform).preserveAspect = true;
                if (current) selectedCard = (RectTransform)card.transform;
            }
            w.EndScroll(list, pages.Length * CardStep + 8f);
            if (selectedCard != null && (followSelection || selectionChanged)) Widgets.Reveal(selectedCard);
            w.LeftExit = "DTMAPI.Config.Mod." + selected.Manifest.UniqueID;

            RenderPage(w, selected);
        }

        private void RenderPage(Widgets w, IConfigMenuPage page)
        {
            float top = TitleSettingsView.ContentTop, height = top - TitleSettingsView.ContentBottom;
            drawnPage = page;
            IDisposable? preview = controller.ConfigMenu.PreviewPendingValues(page);
            try
            {
                string pageId = page.Manifest.UniqueID;
                RectTransform pane = w.Scroll("DTMAPI.Config.Items." + pageId, PaneX, top, PaneWidth, height);
                float y = 0f;
                // 整页的提示排在最上面：锁定原因、按键冲突、认不出的按键。
                if (page.IsLocked)
                    y = Note(w, pane, "DTMAPI.Config.Locked", T("config.lockedPrefix", "Locked: ") + controller.Text.TranslateEnablementReason(page.LockReason), Skin.Warning, y);
                int index = 0;
                foreach (string conflict in controller.ConfigMenu.GetKeybindConflicts(pageId))
                    y = Note(w, pane, "DTMAPI.Config.Conflict." + index++, conflict, Skin.Danger, y);
                IConfigMenuItem[] items = page.Items.ToArray();
                foreach (IConfigMenuItem item in items)
                {
                    string unknown = item.Kind == "Keybind" ? ReflectedUnityInput.FindUnrecognizedBindingButton(item.PendingValue) : string.Empty;
                    if (unknown.Length == 0) continue;
                    y = Note(w, pane, "DTMAPI.Config.UnknownBinding", item.Name + ": " + unknown + " — " +
                        T("controller.unknown", "Unrecognized button retained; capture again or reset."), Skin.Warning, y);
                    break;
                }
                foreach (IConfigMenuItem item in items)
                    y = RenderItem(w, pane, page, item, y);
                w.EndScroll(pane, -y + 16f);

                bool pending = page.HasPendingChanges;
                RectTransform bar = TitleSettingsView.BottomBar(w, 3);
                w.Button("DTMAPI.Config.Reset", T("config.reset", "Reset"), () => controller.ResetConfigPage(page),
                    TitleSettingsView.BarSlot(0), 0f, 200f, 36f, enabled: !page.IsLocked, parent: bar);
                cancelButton = w.Button("DTMAPI.Config.Cancel", T("config.cancel", "Cancel"), () => controller.CancelConfigPage(page),
                    TitleSettingsView.BarSlot(1), 0f, 200f, 36f, enabled: pending, parent: bar);
                saveButton = w.Button("DTMAPI.Config.Save", T("config.save", "Save"), () => controller.SaveConfigPage(page),
                    TitleSettingsView.BarSlot(2), 0f, 200f, 36f, enabled: pending && !page.IsLocked, parent: bar);
            }
            finally
            {
                preview?.Dispose();
            }
        }

        private static float Note(Widgets w, RectTransform pane, string name, string text, Color color, float y)
        {
            Text note = w.Label(name, text, Skin.SmallSize, color, LabelX, y - 8f, Right - LabelX, 0f, TextAnchor.UpperLeft, pane);
            float height = Mathf.Ceil(note.preferredHeight);
            ((RectTransform)note.transform).sizeDelta = new Vector2(Right - LabelX, height);
            return y - height - 16f;
        }

        // 画一项，返回下一项的 y。
        private float RenderItem(Widgets w, RectTransform pane, IConfigMenuPage page, IConfigMenuItem item, float y)
        {
            string id = item.ItemId;
            if (item.Kind == "Section")
            {
                w.Label("DTMAPI.Item." + id, item.Name, Skin.TitleSize, Skin.Accent, SectionX, y, Right - SectionX, RowHeight, TextAnchor.MiddleLeft, pane);
                return y - RowHeight;
            }
            if (item.Kind == "Paragraph")
                return Note(w, pane, "DTMAPI.Item." + id, item.Name, Skin.TextMuted, y);

            bool hasError = !string.IsNullOrWhiteSpace(item.ValidationError);
            RectTransform row = w.Node("DTMAPI.Row." + id, 0f, y, PaneWidth, RowHeight + (hasError ? 28f : 0f), pane);
            float left = RenderControl(w, row, page, item);
            w.Label("DTMAPI.Item.Label." + id, item.Name, Skin.TextSize, Skin.Text, LabelX, 0f, Math.Max(120f, left - 24f - LabelX), RowHeight,
                TextAnchor.MiddleLeft, row);
            if (hasError)
                w.Label("DTMAPI.Item.Error." + id, item.ValidationError, Skin.SmallSize, Skin.Danger, LabelX, -RowHeight + 8f, Right - LabelX, 28f,
                    TextAnchor.MiddleLeft, row);

            if (item.Kind == "InlineBoolBool" && SecondaryVisible(item))
                return RenderSecondary(w, pane, item, y - RowHeight - (hasError ? 28f : 0f));
            return y - RowHeight - (hasError ? 28f : 0f);
        }

        // 控件靠右放在行里，返回控件最左边的位置，名字放在它左边。
        private float RenderControl(Widgets w, RectTransform row, IConfigMenuPage page, IConfigMenuItem item)
        {
            string id = item.ItemId;
            string hint = item.Tooltip;
            if (page.IsLocked) return ReadOnly(w, row, "DTMAPI.Item.Lock." + id, T("item.locked", "Locked"), Skin.Warning);
            bool isButton = item.Kind.Equals("Button", StringComparison.OrdinalIgnoreCase);
            if (!item.CanEdit && !isButton)
                return ReadOnly(w, row, "DTMAPI.Item.ItemLock." + id, item.DisplayValue.Length > 0 ? item.DisplayValue : T("item.locked", "Locked"), Skin.TextMuted);

            switch (item.Kind)
            {
                case "Bool":
                {
                    bool on = IsTrue(item.PendingValue);
                    w.Toggle("DTMAPI.Item.Bool." + id, on, () => controller.SetPending(item, on ? "false" : "true"), Right - 64f, -26f, row, row, hint);
                    return Right - 64f;
                }
                case "InlineBoolNumber":
                {
                    ParseBoolNumber(item.PendingValue, out bool on, out double value);
                    double step = item.Interval ?? 1;
                    string onText = on ? "true" : "false";
                    // 刚在输入框里打的数字，点箭头或开关时这一行还没重画：点的时候再读一次值。
                    void Change(bool flip, double delta)
                    {
                        ParseBoolNumber(item.PendingValue, out bool nowOn, out double now);
                        controller.SetPending(item, (nowOn != flip ? "true" : "false") + "|" + Number(now + delta));
                    }
                    float x = NumberControl(w, row, "DTMAPI.Item.InlineNum." + id, value.ToString("0.###", CultureInfo.InvariantCulture),
                        () => Change(false, -step), () => Change(false, step),
                        v => controller.SetPending(item, onText + "|" + v), Right, hint);
                    w.Toggle("DTMAPI.Item.InlineBool." + id, on, () => Change(true, 0), x - 88f, -26f, row, row, hint);
                    return x - 88f;
                }
                case "InlineBoolBool":
                {
                    ParseBoolBool(item.PendingValue, out bool on, out bool second);
                    w.Toggle("DTMAPI.Item.InlineBoolPrimary." + id, on,
                        () => controller.SetPending(item, (on ? "false" : "true") + "|" + (second ? "true" : "false")), Right - 64f, -26f, row, row, hint);
                    return Right - 64f;
                }
                case "Number":
                {
                    double step = item.Interval ?? 1;
                    // 点的时候再读值，理由同上。
                    void Change(double delta)
                    {
                        double.TryParse(item.PendingValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double now);
                        controller.SetPending(item, Number(now + delta));
                    }
                    float x = NumberControl(w, row, "DTMAPI.Item.Num." + id, item.PendingValue, () => Change(-step), () => Change(step),
                        v => controller.SetPending(item, v), Right, hint);
                    string range = Range(item);
                    if (range.Length == 0) return x;
                    w.Label("DTMAPI.Item.NumRange." + id, range, Skin.SmallSize, Skin.TextMuted, x - 172f, 0f, 160f, RowHeight, TextAnchor.MiddleRight, row);
                    return x - 172f;
                }
                case "Text":
                    Field(w, row, "DTMAPI.Item.TextInput." + id, item.PendingValue, v => controller.SetPending(item, v), Right - 320f, 320f, hint, TextAnchor.MiddleLeft);
                    return Right - 320f;
                case "Choice":
                {
                    int count = item.AllowedValues.Count;
                    if (count == 0) return ReadOnly(w, row, "DTMAPI.Item.NoChoice." + id, T("item.noChoices", "No choices"), Skin.TextMuted);
                    int current = Math.Max(0, item.AllowedValues.ToList().FindIndex(v => v.Equals(item.PendingValue, StringComparison.OrdinalIgnoreCase)));
                    w.Option("DTMAPI.Item.Choice." + id, controller.Text.DisplayLanguageName(item.PendingValue),
                        () => controller.SetPending(item, item.AllowedValues[(current - 1 + count) % count]),
                        () => controller.SetPending(item, item.AllowedValues[(current + 1) % count]), Right - 268f, -20f, 220f, row, row, hint);
                    return Right - 268f;
                }
                case "ColorPreset":
                    return RenderColorPresets(w, row, item, hint);
                case "Keybind":
                    return RenderKeybind(w, row, item, hint);
                case "Button":
                    return w.FitButton("DTMAPI.Item.Button." + id, T("item.run", "Run"), () => controller.InvokeConfigButton(page, item), Right, -18f, 200f, 420f,
                        row, row, hint, Skin.ButtonColors, Skin.Text);
                default:
                    return Right;
            }
        }

        private static float ReadOnly(Widgets w, RectTransform row, string name, string text, Color color)
        {
            w.Label(name, text, Skin.TextSize, color, Right - 320f, 0f, 320f, RowHeight, TextAnchor.MiddleRight, row);
            return Right - 320f;
        }

        private static bool SecondaryVisible(IConfigMenuItem item)
        {
            ParseBoolBool(item.PendingValue, out bool on, out _);
            // AllowedValues：副开关的名字、（保留）、主开关打开时要不要显示副开关。
            return on && (item.AllowedValues.Count < 3 || IsTrue(item.AllowedValues[2]));
        }

        // 主开关打开时，副开关单独占一行，名字缩进一格。
        private float RenderSecondary(Widgets w, RectTransform pane, IConfigMenuItem item, float y)
        {
            string id = item.ItemId;
            ParseBoolBool(item.PendingValue, out _, out bool second);
            RectTransform row = w.Node("DTMAPI.Row." + id + ".Secondary", 0f, y, PaneWidth, RowHeight, pane);
            w.Toggle("DTMAPI.Item.InlineBoolSecondary." + id, second, () => controller.SetPending(item, "true|" + (second ? "false" : "true")),
                Right - 64f, -26f, row, row, item.Tooltip);
            w.Label("DTMAPI.Item.InlineBoolSecondaryLabel." + id, item.AllowedValues.Count > 0 ? item.AllowedValues[0] : T("item.secondary", "Secondary"),
                Skin.TextSize, Skin.TextMuted, LabelX + 32f, 0f, Right - 88f - LabelX - 32f, RowHeight, TextAnchor.MiddleLeft, row);
            return y - RowHeight;
        }

        // 数字：左箭头减、右箭头加，中间可以直接输入。
        private float NumberControl(Widgets w, RectTransform row, string name, string value, Action decrease, Action increase,
            Action<string> commit, float right, string hint)
        {
            const float box = 120f;
            float x = right - (box + 48f);
            w.Icon(name + ".Prev", Skin.OptionLeft, decrease, x, -22f, 16f, 28f, Skin.ArrowColors, parent: row, row: row, hint: hint);
            Field(w, row, name + ".Input", value, commit, x + 24f, box, hint, TextAnchor.MiddleCenter);
            w.Icon(name + ".Next", Skin.OptionRight, increase, x + 32f + box, -22f, 16f, 28f, Skin.ArrowColors, parent: row, row: row, hint: hint);
            return x;
        }

        // 色块：值是 "id|名字|RRGGBB"；Custom 是自定义，画成浅色加号。
        private float RenderColorPresets(Widgets w, RectTransform row, IConfigMenuItem item, string hint)
        {
            const float size = 28f, gap = 12f;
            int count = item.AllowedValues.Count;
            float x = Right - count * size - Math.Max(0, count - 1) * gap;
            int index = 0;
            foreach (string value in item.AllowedValues)
            {
                string[] parts = value.Split('|');
                string presetId = parts[0];
                bool custom = presetId.Equals("Custom", StringComparison.OrdinalIgnoreCase);
                Color color = custom ? Skin.ScrollHandle
                    : ColorUtility.TryParseHtmlString("#" + (parts.Length > 2 ? parts[2] : "FFFFFF"), out Color parsed) ? parsed : Color.white;
                w.Swatch("DTMAPI.Item.ColorPreset." + item.ItemId + "." + index, color, custom ? "+" : string.Empty,
                    presetId.Equals(item.PendingValue, StringComparison.OrdinalIgnoreCase), () => controller.SetPending(item, presetId),
                    x + index * (size + gap), -22f, size, row, row, parts.Length > 1 && parts[1].Length > 0 ? parts[1] : hint);
                index++;
            }
            return x;
        }

        // 按键：点按键框后按新键（按住 Ctrl、Shift、Alt 可组合），+ 添加替代键，清除，恢复默认。
        private float RenderKeybind(Widgets w, RectTransform row, IConfigMenuItem item, string hint)
        {
            string id = item.ItemId;
            bool capturing = id == controller.CapturingKeybindItemId;
            float x = Right;
            if (item is IResettableKeybindConfigMenuItem resettable && resettable.HasDefaultValue)
            {
                x -= 44f;
                if (Skin.Revert != null)
                    w.Icon("DTMAPI.Item.KeyReset." + id, Skin.Revert, () => controller.ResetKeybind(item, resettable), x, -14f, 44f, 44f,
                        Skin.ArrowColors, parent: row, row: row, hint: T("item.resetKeyHint", "Restore the default key."));
                else
                    x = w.FitButton("DTMAPI.Item.KeyReset." + id, T("config.reset", "Reset"), () => controller.ResetKeybind(item, resettable), x + 44f, -18f,
                        96f, 160f, row, row, hint, Skin.ButtonColors, Skin.Text);
                x -= 16f;
            }
            x = w.FitButton("DTMAPI.Item.KeyClear." + id, T("item.clear", "Clear"), () => controller.SetPending(item, "None"), x, -18f, 96f, 160f,
                row, row, hint, Skin.ButtonColors, Skin.Text) - 12f;
            x = w.FitButton("DTMAPI.Item.KeyAppend." + id, "+", () => controller.BeginKeyCapture(id, append: true), x, -18f, 36f, 36f,
                row, row, T("item.appendHint", "Add an alternative key."), Skin.ButtonColors, Skin.Text) - 12f;
            string keys = DtmButton.Normalize(item.PendingValue);
            string text = capturing ? T("item.pressKey", "Press a key...") : keys.Length == 0 || keys == "None" ? T("item.unbound", "Not set") : item.PendingValue;
            return w.FitButton("DTMAPI.Item.KeyCapture." + id, text, () =>
            {
                if (capturing) controller.CancelKeyCapture();
                else controller.BeginKeyCapture(id, append: false);
            }, x, -18f, 120f, 360f, row, row, hint, Skin.FieldColors, capturing ? Skin.Warning : Skin.Text);
        }

        // 输入框：打字时先把"保存""取消"点亮，这样不用等重画就能直接点；失焦时才真正提交。
        private void Field(Widgets w, RectTransform row, string name, string value, Action<string> commit, float x, float width, string hint, TextAnchor anchor)
        {
            w.Input(name, value, v =>
            {
                editBarrier.Defer();
                commit(v);
            }, x, -20f, width, 32f, onChanged: v => EnableActions(w, v != value), parent: row, row: row, hint: hint, anchor: anchor);
        }

        private void EnableActions(Widgets w, bool inputChanged)
        {
            IConfigMenuPage? page = drawnPage;
            if (page == null || saveButton == null || cancelButton == null) return;
            bool pending = inputChanged || page.HasPendingChanges;
            w.SetEnabled(saveButton, () => controller.SaveConfigPage(page), pending && !page.IsLocked);
            w.SetEnabled(cancelButton, () => controller.CancelConfigPage(page), pending);
        }

        private static bool IsTrue(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase);
        private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Range(IConfigMenuItem item) => item.MinValue == null && item.MaxValue == null ? string.Empty :
            item.MinValue?.ToString("0.###", CultureInfo.InvariantCulture) + " ~ " + item.MaxValue?.ToString("0.###", CultureInfo.InvariantCulture);

        private static void ParseBoolNumber(string value, out bool on, out double number)
        {
            string[] parts = value.Split('|');
            on = parts.Length > 0 && IsTrue(parts[0]);
            number = 1;
            if (parts.Length > 1) double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        private static void ParseBoolBool(string value, out bool on, out bool second)
        {
            string[] parts = value.Split('|');
            on = parts.Length > 0 && IsTrue(parts[0]);
            second = parts.Length > 1 && IsTrue(parts[1]);
        }
    }
}
