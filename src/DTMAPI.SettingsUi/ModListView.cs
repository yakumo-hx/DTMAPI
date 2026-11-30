using System;
using System.Collections.Generic;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace DTMAPI.SettingsUi
{
    // Mod 列表页：DTMAPI 找到的每个包一张卡片，样子照官方 Mod 页：图标、名字、版本和来源，右边是本次的状态。
    // 点进去看完整原因。启用、停用和排序在官方 Mod 页面做，这里只显示结果。
    internal sealed class ModListView
    {
        private const float ListX = 16f;
        private const float CardX = 24f;
        private const float CardHeight = 80f;
        private const float CardStep = 88f;
        private const float CommandsHeight = 176f;
        private readonly TitleSettingsController controller;
        private readonly FocusNavigator navigator;
        private readonly ModIcons icons;

        internal ModListView(TitleSettingsController controller, FocusNavigator navigator, ModIcons icons)
        {
            this.controller = controller;
            this.navigator = navigator;
            this.icons = icons;
        }

        private string T(string key, string fallback) => controller.T(key, fallback);

        internal void Render(Widgets w)
        {
            float top = TitleSettingsView.ContentTop;
            float listWidth = TitleSettingsView.Width - ListX - 40f;
            float cardWidth = listWidth - CardX * 2f;
            bool commands = controller.HasCommands;
            float bottom = TitleSettingsView.ContentBottom + (commands ? CommandsHeight : 0f);
            w.DefaultHint = T("mods.notice", "DTMAPI shows status only. Enable, disable, and ordering stay with Doloc Town or Steam Workshop.");

            IReadOnlyList<ModPackageStatus> mods = controller.Runtime.GetModPackages();
            if (mods.Count == 0)
                w.Label("DTMAPI.Mods.Empty", T("mods.empty", "No DTMAPI mods are currently discovered."), Skin.TextSize, Skin.TextMuted,
                    0f, top - 240f, TitleSettingsView.Width, 48f, TextAnchor.MiddleCenter);

            RectTransform list = w.Scroll("DTMAPI.Mods.List", ListX, top, listWidth, top - bottom);
            for (int i = 0; i < mods.Count; i++)
            {
                ModPackageStatus mod = mods[i];
                string name = "DTMAPI.Mods.Row." + i;
                Button card = w.Card(name, () =>
                {
                    controller.OpenDetail(mod.Name, Detail(mod), name, mod.RootPath);
                    navigator.FocusedName = DetailView.BackButtonName;
                }, CardX, -8f - i * CardStep, cardWidth, CardHeight, false, list);
                ModIconBox.Render(w, card.transform, name, icons.ForFolder(mod.RootPath), mod.Name, 8f, -8f, 64f);
                w.Label(name + ".Name", mod.Name, Skin.TextSize, Skin.Text, 88f, -6f, cardWidth - 400f, 36f, TextAnchor.MiddleLeft, card.transform);
                string version = mod.Version.Length == 0 ? Source(mod.Source) : mod.Version + "    " + Source(mod.Source);
                w.Label(name + ".Version", version, Skin.SmallSize, Skin.TextMuted, 88f, -42f, cardWidth - 400f, 30f, TextAnchor.MiddleLeft, card.transform);
                w.Label(name + ".Status", Status(mod.State), Skin.TextSize, StatusColor(mod.State), cardWidth - 300f, 0f, 240f, CardHeight,
                    TextAnchor.MiddleRight, card.transform);
                w.Box(name + ".Open", Skin.OptionRight, Color.white, cardWidth - 40f, -26f, 16f, 28f, card.transform).preserveAspect = true;
            }
            w.EndScroll(list, mods.Count * CardStep + 8f);

            if (commands) RenderCommands(w, bottom - 12f);
        }

        // 有 Mod 注册了命令才显示。help 列出命令名，完整输出在日志里。
        private void RenderCommands(Widgets w, float y)
        {
            const float x = 48f;
            float width = TitleSettingsView.Width - x * 2f;
            string label = T("commands.label", "Mod commands (help lists names; full output is in the log)");
            w.Label("DTMAPI.Commands.Label", label, Skin.SmallSize, Skin.TextMuted, x, y, width, 28f);
            w.Input("DTMAPI.Commands.Input", controller.CommandLine, value => controller.CommandLine = value, x, y - 32f, width - 224f, 36f, hint: label);
            w.Button("DTMAPI.Commands.Run", T("commands.run", "Run"), controller.RunCommand, x + width - 200f, y - 32f, 200f, 36f,
                enabled: !controller.CommandRunning, hint: label);
            for (int i = 0; i < controller.CommandOutput.Length; i++)
                w.Label("DTMAPI.Commands.Output." + i, controller.CommandOutput[i], Skin.SmallSize, Skin.Text, x, y - 76f - i * 26f, width, 26f);
        }

        private string Status(ModPackageState state)
        {
            switch (state)
            {
                case ModPackageState.Running: return T("mods.state.loaded", "Running");
                case ModPackageState.PendingDisable: return T("mods.state.pendingDisable", "Stops after restart");
                case ModPackageState.PendingActivation: return T("mods.state.pendingActivation", "Applies after restart");
                case ModPackageState.LoadFailed: return T("mods.state.loadFailed", "Load failed");
                case ModPackageState.Unreadable: return T("mods.state.unreadable", "Unreadable");
                default: return T("mods.state.notEnabled", "Not enabled");
            }
        }

        private static Color StatusColor(ModPackageState state)
        {
            switch (state)
            {
                case ModPackageState.Running: return Skin.Accent;
                case ModPackageState.PendingDisable:
                case ModPackageState.PendingActivation: return Skin.Warning;
                case ModPackageState.LoadFailed:
                case ModPackageState.Unreadable: return Skin.Danger;
                default: return Skin.TextMuted;
            }
        }

        private string Detail(ModPackageStatus mod)
        {
            var lines = new List<string>();
            // 读不了的包没有 ID 和版本。
            if (mod.UniqueID.Length != 0) lines.Add(mod.UniqueID + "  " + mod.Version);
            lines.Add(T("mods.stateLabel", "State") + ": " + Status(mod.State));
            if (mod.Reason.Length != 0)
                lines.Add(T("mods.detail.reason", "Reason") + ": " + controller.Text.TranslateEnablementReason(mod.Reason));
            lines.Add(T("mods.sourceLabel", "Source") + ": " + Source(mod.Source));
            lines.Add(T("mods.detail.folder", "Folder") + ": " + mod.RootPath);
            return string.Join("\n", lines);
        }

        private string Source(string source)
        {
            if (source.IndexOf("Workshop", StringComparison.OrdinalIgnoreCase) >= 0 || source.IndexOf("Official", StringComparison.OrdinalIgnoreCase) >= 0)
                return T("mods.source.official", "official/Steam managed");
            return source.IndexOf("Local", StringComparison.OrdinalIgnoreCase) >= 0 ? T("mods.source.local", "local DTMAPI file") : source;
        }
    }

    // 日志页：Runtime 版本、导出日志、打开日志目录。照设置页的行来排。
    internal sealed class LogsView
    {
        private const float PaneX = 24f;
        private const float LabelX = PaneX + 78f;
        private const float Right = TitleSettingsView.Width - PaneX - 46f;
        private readonly TitleSettingsController controller;

        internal LogsView(TitleSettingsController controller)
        {
            this.controller = controller;
        }

        private string T(string key, string fallback) => controller.T(key, fallback);

        internal void Render(Widgets w)
        {
            float y = TitleSettingsView.ContentTop;
            string logs = controller.Runtime.Paths.LogsPath;
            w.Label("DTMAPI.Logs.Version", "DTMAPI Runtime " + DtmApiRuntime.ApiVersion, Skin.TitleSize, Skin.Accent, PaneX + 54f, y, Right - PaneX - 54f, 72f);
            y -= 72f;

            RectTransform export = w.Node("DTMAPI.Logs.ExportRow", PaneX, y, Right + 46f - PaneX, 72f);
            w.Label("DTMAPI.Logs.Hint", T("logs.exportHint", "Export packs the logs into one ZIP. Send that file when reporting a problem."),
                Skin.TextSize, Skin.Text, 78f, 0f, Right - PaneX - 78f - 232f, 72f, TextAnchor.MiddleLeft, export);
            w.Button("DTMAPI.Logs.Export", T("logs.export", "Export logs"), controller.ExportLogs, Right - PaneX - 200f, -18f, 200f, 36f,
                parent: export, row: export);
            y -= 72f;

            y = PathRow(w, "DTMAPI.Logs.Folder", T("logs.folder", "Log folder: "), logs, y, () => Application.OpenURL(new Uri(logs).AbsoluteUri));
            if (controller.ExportedLogPath.Length > 0)
                PathRow(w, "DTMAPI.Logs.Exported", T("logs.exported", "Exported logs: "), controller.ExportedLogPath, y, null);
        }

        // 一行路径：名字、路径全文、复制路径；日志目录那行还能直接打开。打不开目录的平台上，路径照样能看、能复制。
        private float PathRow(Widgets w, string name, string label, string path, float y, Action? open)
        {
            float width = Right + 46f - PaneX;
            float buttons = open == null ? 200f : 448f;
            RectTransform row = w.Node(name, PaneX, y, width, 96f);
            w.Label(name + ".Label", label, Skin.TextSize, Skin.Text, 78f, -12f, Right - PaneX - 78f - buttons - 24f, 32f, TextAnchor.MiddleLeft, row);
            w.Label(name + ".Path", path, Skin.SmallSize, Skin.TextMuted, 78f, -44f, Right - PaneX - 78f - buttons - 24f, 44f, TextAnchor.UpperLeft, row);
            float x = Right - PaneX - 200f;
            w.Button(name + ".Copy", T("logs.copyPath", "Copy path"), () =>
            {
                GUIUtility.systemCopyBuffer = path;
                controller.SetStatus(T("logs.pathCopied", "Path copied."));
            }, x, -30f, 200f, 36f, parent: row, row: row);
            if (open != null)
                w.Button(name + ".Open", T("logs.openFolder", "Open log folder"), open, x - 248f, -30f, 200f, 36f, parent: row, row: row);
            return y - 96f;
        }
    }
}
