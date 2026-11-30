using System;
using System.Linq;
using System.Reflection;
using DTMAPI.Abstractions;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void TitleSettingsTextFollowsGameLanguage()
        {
            var registry = new ConfigMenuRegistry();
            var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), registry);
            var ui = new TitleSettingsController(runtime, registry);
            string language = "en";
            runtime.ConfigureLanguageProvider(() => language);
            string? previousOverride = Environment.GetEnvironmentVariable("DTMAPI_LANGUAGE");
            try
            {
                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", "auto");
                foreach (var sample in new[] {
                    (Id: "zh-CN", Logs: "日志", Reason: "尚未加载。", Restart: "需要重启游戏", Entry: "Mod 配置"),
                    (Id: "en", Logs: "Logs", Reason: "Not loaded yet.", Restart: "Restart required", Entry: "Mod Settings"),
                    (Id: "zh-TW", Logs: "日志", Reason: "尚未加载。", Restart: "需要重启游戏", Entry: "Mod 設定"),
                    (Id: "ko", Logs: "Logs", Reason: "Not loaded yet.", Restart: "Restart required", Entry: "Mod 설정")
                })
                {
                    language = sample.Id;
                    Assert(ui.T("tab.logs", "") == sample.Logs &&
                        ui.Text.TranslateEnablementReason("尚未加载。") == sample.Reason &&
                        ui.T("config.restartTitle", "") == sample.Restart && ui.T("title.entry", "") == sample.Entry,
                        "Use the current game language for settings, reasons and restart notices: " + language);
                }
                // 游戏能选的另外几种语言：标题菜单入口各有译名，设置页里用英文。
                foreach (string id in new[] { "ja", "pt-BR", "fr", "de", "ru" })
                {
                    language = id;
                    Assert(ui.T("title.entry", "") != "Mod Settings" && ui.T("tab.logs", "") == "Logs",
                        "The title entry keeps its own translation: " + id);
                }
                language = "unknown";
                Assert(ui.T("title.entry", "") == "Mod Settings", "A language without a translation uses English.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", previousOverride);
            }
        }

        private static void TitleSettingsRestartNoticeFollowsSuccessfulSwitchChanges()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                var registry = new ConfigMenuRegistry();
                var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), registry);
                runtime.Paths.Ensure();
                var ui = new TitleSettingsController(runtime, registry);
                ui.ReadStartupBgmAppend();
                ui.InitializeInputSettings();
                var pages = (IConfigMenuRuntime)registry;
                IConfigMenuPage page = pages.GetPage("DTMAPI.TitleSettings")!;
                pages.BeginEditing(page.Manifest.UniqueID);
                runtime.UI.OpenConfigPage(page.Manifest.UniqueID);
                int notices = 0;
                runtime.ConfigDialogs.Show = _ => { notices++; return true; };
                void Save() => ui.SaveConfigPage(page);
                void Close() => ui.Close();
                IConfigMenuItem bgm = page.Items.Last();
                bgm.TrySetPendingValue("false", out _); pages.Cancel(page.Manifest.UniqueID);
                Close();
                Assert(notices == 0, "Cancel does not publish a restart notice on close.");
                runtime.UI.OpenConfigPage(page.Manifest.UniqueID);
                page.Items[0].TrySetPendingValue("F9", out _); Save();
                Assert(notices == 0 && !pages.HasUnnotifiedRestartChanges(), "Saving a hotkey alone does not request restart.");
                bgm.TrySetPendingValue("false", out _); Save();
                Assert(notices == 0 && pages.HasUnnotifiedRestartChanges() && !page.HasPendingChanges, "Successful save records the switch without opening a dialog.");
                Close();
                Assert(notices == 1 && runtime.ConfigDialogs.Current != null, "Closing the menu shows one combined reminder.");
                runtime.ConfigDialogs.Current!.Select("ok"); Save();
                Assert(notices == 1 && !runtime.UI.IsOpen && !pages.HasUnnotifiedRestartChanges(), "Acknowledging closes the menu; unchanged saves do not repeat the notice.");
                bgm.TrySetPendingValue("true", out _); Save();
                Assert(notices == 1 && pages.GetPendingRestartChanges().Count == 0, "Restoring the startup value removes the need to restart.");
                var conflict = new ManifestModel { UniqueID = "Tests.HotkeyConflict", Version = "1.0.0" };
                registry.Register(conflict, () => { }, () => { });
                registry.AddKeybindOption(conflict, () => "Conflict", () => "", () => "F9", _ => { });
                bgm.TrySetPendingValue("false", out _); Save();
                Assert(notices == 1 && page.HasPendingChanges, "Rejected save retains its draft without a misleading restart notice.");
                pages.RemoveOwner(conflict.UniqueID);
                ui.Shutdown();
            }
            finally { RestorePersistentRoot(previousRoot); }
        }

        private static void TitleSettingsPresentationPreservesOrderAndDrafts()
        {
            var registry = new ConfigMenuRegistry();
            var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), registry);
            runtime.Paths.Ensure();
            foreach (string id in new[] { "Z.Mod", "A.Mod", "B.Mod" })
                registry.Register(new ManifestModel { UniqueID = id, Version = "1.0.0" }, () => { }, () => { });
            var ui = new TitleSettingsController(runtime, registry);
            ui.InitializeInputSettings();
            var pages = (IConfigMenuRuntime)registry;
            IConfigMenuPage[] ordered = SettingsLayout.OrderConfigPages(pages.GetPages());
            Assert(ordered.Select(page => page.Manifest.UniqueID).SequenceEqual(new[] { "DTMAPI.TitleSettings", "A.Mod", "B.Mod", "Z.Mod" }),
                "Pinning the runtime page preserves the existing ID order of every product page.");
            runtime.UI.OpenConfigPage("B.Mod");
            SettingsLayout.OrderConfigPages(pages.GetPages());
            Assert(runtime.UI.RequestedConfigUniqueId == "B.Mod", "Display ordering must not replace an explicit product request.");
            IConfigMenuPage core = ordered[0];
            Assert(core.Items.Count == 3, "Runtime settings expose one keybind and two actual switches, without paragraph rows.");
            pages.BeginEditing(core.Manifest.UniqueID);
            IConfigMenuItem bgm = core.Items.Last();
            Assert(bgm.TrySetPendingValue("false", out _) && core.HasPendingChanges, "The BGM switch can be edited in the draft.");
            pages.Cancel(core.Manifest.UniqueID);
            Assert(!core.HasPendingChanges && ui.ReadStartupBgmAppend(), "Cancel restores the BGM choice without persisting it.");
            pages.BeginEditing(core.Manifest.UniqueID);
            Assert(bgm.TrySetPendingValue("false", out _), "A new edit accepts the BGM choice.");
            pages.Save(core.Manifest.UniqueID);
            Assert(!core.HasPendingChanges && !ui.ReadStartupBgmAppend(), "Save persists the actual BGM switch after presentation changes.");

            var gated = new ManifestModel { UniqueID = "Gated.Mod", Version = "1.0.0" };
            bool custom = false;
            string color = "FF942E";
            registry.Register(gated, () => { }, () => { });
            registry.AddBoolOption(gated, () => "Custom", () => "", () => custom, value => custom = value);
            registry.AddTextOption(gated, () => "Color", () => "", () => color, value => color = value, () => custom);
            ui.SelectConfigPage(gated.UniqueID);
            pages.BeginEditing(gated.UniqueID);
            IConfigMenuItem[] gatedItems = pages.GetPage(gated.UniqueID)!.Items.ToArray();
            ui.SetPending(gatedItems[0], "true");
            ui.SetPending(gatedItems[1], "123456");
            Assert(gatedItems[1].PendingValue == "123456" && ui.StatusMessage.Length == 0 && !custom && color == "FF942E",
                "An option gated by an unsaved switch on the same page can be edited before that switch is saved.");
            ui.Shutdown();
        }

        private static void TitleSettingsDetailsRetainLongDiagnosticText()
        {
            string original = "Manifest discovery failed: C:\\very-long-directory\\" + new string('W', 220) +
                "\\MODS\\ExampleMod\\Content\\DTMAPI\\manifest.json: advanced-package-marker-invalid: final actionable reason 中文😀e\u0301";
            string longBody = original + new string('中', 1300) + "END-OF-ERROR";
            var lines = SettingsLayout.WrapDetailText(longBody);
            Assert(lines.Count > 16 && string.Concat(lines) == longBody, "All detail pages together retain the entire error, including its tail.");
            Assert(lines.All(line => line.Length == 0 || !char.IsLowSurrogate(line[0]) && !char.IsHighSurrogate(line[line.Length - 1])),
                "Pagination must not split a Unicode surrogate pair.");
        }
    }
}
