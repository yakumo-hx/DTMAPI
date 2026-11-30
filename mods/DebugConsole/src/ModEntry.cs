using System;
using DTMAPI.Abstractions;

namespace DTMAPI.DebugConsole
{
    public sealed class ModEntry : DtmMod
    {
        private const string ToggleId = "debug-console.toggle";
        private const string CloseId = "debug-console.close";
        private IDtmHelper helper = null!;
        private DebugConsoleUi ui = null!;
        private DebugConsoleConfig config = new DebugConsoleConfig();
        private DebugConsoleConfig saved = new DebugConsoleConfig();
        private bool loaded, ticking;

        public override void Entry(IDtmHelper helper)
        {
            this.helper = helper;
            config = helper.ReadConfig<DebugConsoleConfig>();
            saved = config.Copy();
            RegisterConfigMenu();
            ui = new DebugConsoleUi(helper, () => saved);
            DebugConsoleHookInstaller.Install(helper.Monitor);
            ConsoleModes.Monitor = helper.Monitor;
            ConsoleModes.BeforeLoad = () => {
                try { EndSession(); }
                catch (Exception ex) { helper.Monitor.LogOnce("before-load", "Y 读档前复位失败：" + ex, LogLevel.Error); }
            };
            helper.Input.RegisterKeybind(
                ToggleId,
                "Y",
                DtmInputScope.SaveLoaded);
            helper.Input.RegisterKeybind(
                CloseId,
                "Escape",
                DtmInputScope.SaveLoaded);
            helper.Events.Save.SaveLoaded += OnSaveLoaded;
            helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
            helper.Events.Input.KeybindPressed += OnKeybindPressed;
        }

        private void OnSaveLoaded(object sender, SaveLoadedEventArgs e)
        {
            EndSession();
            loaded = true;
        }

        private void OnReturnedToTitle(object sender, ReturnedToTitleEventArgs e) => EndSession();

        private void EndSession()
        {
            loaded = false;
            Subscribe(false);
            try { ui.Reset(); }
            finally { ConsoleModes.Reset(); }
        }

        private void OnKeybindPressed(object sender, KeybindPressedEventArgs e)
        {
            if (!loaded || !string.Equals(e.OwnerId, helper.ModManifest.UniqueID, StringComparison.OrdinalIgnoreCase)) return;
            bool normal = DolocAPI.IsNormalState;
            if (e.KeybindId == ToggleId && (!normal || !DebugConsoleUi.Editing()))
            {
                if (ui.IsOpen) ui.Close();
                else if (normal)
                {
                    try { ui.Open(); }
                    catch { ui.Close(); throw; }
                }
            }
            else if (normal && e.KeybindId == CloseId && ui.IsOpen)
            {
                helper.Input.Suppress("Escape");
                ui.Close(true);
            }
            Subscribe(ui.NeedsUpdate || ConsoleModes.God);
        }

        private void OnUpdateTicked(object sender, UpdateTickedEventArgs e)
        {
            if (ConsoleModes.God) ConsoleModes.FillVitals();
            ui.Tick();
            Subscribe(ui.NeedsUpdate || ConsoleModes.God);
        }

        private void Subscribe(bool needed)
        {
            if (ticking == needed) return;
            if (needed) helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            else helper.Events.GameLoop.UpdateTicked -= OnUpdateTicked;
            ticking = needed;
        }

        private void RegisterConfigMenu()
        {
            IDtmConfigMenuApi? menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
            if (menu == null)
                throw new InvalidOperationException("DTMAPI.ModConfigMenu is required for DebugConsole settings.");
            menu.Register(helper.ModManifest, () => config = new DebugConsoleConfig(), () =>
            {
                helper.WriteConfig(config);
                saved = config.Copy();
                ui?.RefreshCatalog();
            });
            menu.SetDisplayName(helper.ModManifest, () => T("mod.name", "Y Key Console"));
            menu.AddNumberOption(helper.ModManifest,
                () => T("config.customTime.name", "Custom time multiplier"),
                () => T("config.customTime.description", "Integer 1–20. Saving does not change current speed; click Custom time in Y to apply."),
                () => config.CustomTimeMultiplier,
                value => config.SetCustomTime(value),
                1, 20, 1);
            menu.AddNumberOption(helper.ModManifest,
                () => T("config.rightClickCount.name", "Right-click quantity"),
                () => T("config.rightClickCount.description", "Integer 1–100 for items, monsters and animals. Left-click gives 1. Saving does not give or spawn anything."),
                () => config.RightClickCount,
                value => config.SetRightClickCount(value),
                1, 100, 1);
            menu.AddNumberOption(helper.ModManifest,
                () => T("config.cropRadius.name", "Crop maturity radius"),
                () => T("config.cropRadius.description", "Integer 5–100 cells; default 25. Next click affects only this room. A basin is included if any covered cell touches the circle; anchor is used only when coverage is absent."),
                () => config.CropMaturityRadius,
                value => config.SetCropRadius(value),
                5, 100, 1);
        }

        private string T(string key, string fallback) =>
            helper.Translation.Get(key, fallback);
    }
}
