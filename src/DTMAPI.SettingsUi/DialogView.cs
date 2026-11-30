using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Services;
using DTMAPI.GameBridge.DolocTown.Native;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // 配置弹窗：Mod 通过配置菜单 API 弹的、关官方 Mod 页后的结果、保存后的重启提醒，都画在这里。
    // 它有自己的画布，游戏里和标题页都能弹，盖在调用时的原生菜单上面。样子照游戏的确认框 ConfirmBox。
    internal sealed class DialogView
    {
        private const float Pad = 32f;
        private const float LineHeight = 36f;
        private readonly TitleSettingsController controller;
        private readonly FocusNavigator navigator;
        private readonly SceneEventSystem eventSystem;
        private readonly MenuNavigationCycle cycle = new MenuNavigationCycle();
        private ConfigMenuDialogService.Session? session;
        private object? nativeParent;
        private GameObject? root;
        private CanvasScaler? scaler;
        private Widgets? widgets;
        private int page;
        private string? focus;

        internal DialogView(TitleSettingsController controller, FocusNavigator navigator, SceneEventSystem eventSystem)
        {
            this.controller = controller;
            this.navigator = navigator;
            this.eventSystem = eventSystem;
        }

        internal bool Blocking => session != null || navigator.Input.DialogBlocking;

        internal bool Show(ConfigMenuDialogService.Session next)
        {
            if (!navigator.Input.BeginDialog(out nativeParent)) return false;
            session = next;
            page = 0;
            focus = "DTMAPI.Dialog.Button." + next.Dialog.DefaultButtonId;
            cycle.Reset();
            eventSystem.Ensure();
            navigator.AcquireLease();
            Render();
            return true;
        }

        internal void Hide(ConfigMenuDialogService.Session closing)
        {
            if (!ReferenceEquals(session, closing)) return;
            session = null;
            nativeParent = null;
            DestroyDrawing();
            navigator.Input.EndDialog();
            cycle.Reset();
            navigator.SetNativeSelection(null);
            controller.Invalidate();
        }

        internal void Update(int viewportWidth, int viewportHeight)
        {
            controller.Runtime.ConfigDialogs.Validate();
            // 调用时的原生菜单关了，弹窗跟着关。
            if (session != null && !ReferenceEquals(nativeParent, navigator.Input.CurrentNativeMenu)) session.Close();
            if (!navigator.Input.DialogBlocking) return;
            MenuInput sample = navigator.Input.Read();
            ConfigMenuDialogService.Session? current = session;
            if (current == null)
            {
                // 弹窗已经关了，等它的关闭输入放完再把导航还回去。
                if (!navigator.Input.DialogBlocking)
                {
                    if (controller.IsMenuOpen) controller.Invalidate();
                    else navigator.ReleaseLease();
                }
                return;
            }
            if (scaler != null) scaler.scaleFactor = Scale(current.Dialog.Size, viewportWidth, viewportHeight);
            int move = cycle.Advance(sample, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, out bool confirm, out bool cancel);
            if (cancel)
            {
                current.Select(current.Dialog.CancelButtonId);
                return;
            }
            List<FocusTarget> targets = widgets!.Targets;
            if (targets.Count == 0) return;
            int index = targets.FindIndex(target => target.Name == focus);
            if (index < 0)
            {
                SetFocus(targets[0]);
                return;
            }
            if (confirm)
            {
                targets[index].Action?.Invoke();
                return;
            }
            int next = FocusNavigator.Step(targets, index, move);
            if (next >= 0) SetFocus(targets[next]);
        }

        private void Render()
        {
            ConfigMenuDialogService.Session current = session!;
            DtmConfigDialog dialog = current.Dialog;
            DestroyDrawing();
            TitleSettingsView.EnsureSkin(controller.Runtime);
            root = new GameObject("DTMAPI.ConfigDialog.Canvas", typeof(RectTransform));
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.referencePixelsPerUnit = 4f;
            scaler.scaleFactor = Scale(dialog.Size, Screen.width, Screen.height);
            root.AddComponent<GraphicRaycaster>();

            var shade = new GameObject("DTMAPI.Dialog.Shade", typeof(RectTransform));
            shade.transform.SetParent(root.transform, false);
            shade.AddComponent<Image>().color = Skin.DialogShade;
            Widgets.Stretch(shade);

            float panelWidth = dialog.Size.Width, panelHeight = dialog.Size.Height;
            var panel = new GameObject("DTMAPI.Dialog.Panel", typeof(RectTransform));
            panel.transform.SetParent(root.transform, false);
            Image background = panel.AddComponent<Image>();
            background.sprite = Skin.Panel9;
            background.type = Image.Type.Sliced;
            background.pixelsPerUnitMultiplier = 0.125f;
            background.color = Skin.Panel;
            RectTransform panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(panelWidth, panelHeight);
            Widgets w = widgets = new Widgets(panelRect);

            float contentWidth = panelWidth - Pad * 2f;
            w.Label("DTMAPI.Dialog.Title", dialog.Title, Skin.TitleSize, Skin.DialogTitle, Pad, -20f, contentWidth, 48f, TextAnchor.MiddleCenter);

            // 文字和按钮多了就分页，调用方给的内容一个字都不丢。一个汉字按两个半角宽算，24 号字一个半角约 12。
            IReadOnlyList<string> lines = SettingsLayout.WrapDetailText(dialog.Message, Math.Max(1, (int)(contentWidth / 12.5f)));
            int columns = Math.Min(3, Math.Max(1, (int)((contentWidth + 24f) / 184f)));
            int buttonsPerPage = columns * (panelHeight >= 300f ? 2 : 1);
            int rows = Math.Min(2, (Math.Min(buttonsPerPage, dialog.Buttons.Count) + columns - 1) / columns);
            float buttonTop = panelHeight - Pad - rows * 36f - (rows - 1) * 12f;
            const float bodyTop = 84f;
            int linesPerPage = Math.Max(1, (int)((buttonTop - bodyTop - 48f) / LineHeight));
            int textPages = Math.Max(1, (lines.Count + linesPerPage - 1) / linesPerPage);
            int buttonPages = Math.Max(1, (dialog.Buttons.Count + buttonsPerPage - 1) / buttonsPerPage);
            int pages = Math.Max(textPages, buttonPages);
            page = Math.Min(page, pages - 1);

            int first = Math.Min(page, textPages - 1) * linesPerPage;
            for (int i = first; i < Math.Min(lines.Count, first + linesPerPage); i++)
            {
                Text line = w.Label("DTMAPI.Dialog.Line." + i, lines[i], Skin.TextSize, Skin.Text, Pad, -bodyTop - (i - first) * LineHeight,
                    contentWidth, LineHeight);
                line.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            if (pages > 1)
            {
                float pagerY = 44f - buttonTop;
                w.Label("DTMAPI.Dialog.Page", (page + 1) + " / " + pages, Skin.TextSize, Skin.TextMuted, panelWidth / 2f - 70f, pagerY, 140f, 32f, TextAnchor.MiddleCenter);
                w.Icon("DTMAPI.Dialog.Previous", Skin.OptionLeft, () => { page--; Render(); }, panelWidth / 2f - 100f, pagerY - 2f, 16f, 28f,
                    Skin.ArrowColors, enabled: page > 0);
                w.Icon("DTMAPI.Dialog.Next", Skin.OptionRight, () => { page++; Render(); }, panelWidth / 2f + 84f, pagerY - 2f, 16f, 28f,
                    Skin.ArrowColors, enabled: page + 1 < pages);
            }

            DtmConfigDialogButton[] buttons = dialog.Buttons.Skip(Math.Min(page, buttonPages - 1) * buttonsPerPage).Take(buttonsPerPage).ToArray();
            columns = Math.Max(1, Math.Min(columns, buttons.Length));
            float width = Math.Min(240f, (contentWidth - (columns - 1) * 24f) / columns);
            float left = (panelWidth - columns * width - (columns - 1) * 24f) / 2f;
            for (int i = 0; i < buttons.Length; i++)
            {
                DtmConfigDialogButton button = buttons[i];
                w.Button("DTMAPI.Dialog.Button." + button.Id, button.Label, () => current.Select(button.Id),
                    left + (i % columns) * (width + 24f), -buttonTop - (i / columns) * 48f, width, 36f, enabled: button.Enabled);
            }
            FocusTarget? firstTarget = w.Find(focus) ?? w.Targets.FirstOrDefault();
            if (firstTarget != null) SetFocus(firstTarget);
        }

        private void SetFocus(FocusTarget target)
        {
            focus = target.Name;
            widgets!.Mark(target);
            navigator.SetNativeSelection(target.Go);
        }

        private void DestroyDrawing()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            scaler = null;
            widgets = null;
        }

        private static float Scale(DtmConfigDialogSize size, int viewportWidth, int viewportHeight) =>
            Math.Min(SettingsLayout.CalculateViewportScale(viewportWidth, viewportHeight),
                Math.Min(viewportWidth / (size.Width + 40f), viewportHeight / (size.Height + 40f)));
    }
}
