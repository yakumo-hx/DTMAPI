using System;
using DTMAPI.Abstractions;
namespace DTMAPI.Zoom
{
    public sealed class ModEntry : DtmMod
    {
        private IDtmHelper helper = null!;
        private ZoomConfig config = new ZoomConfig();
        private ZoomInputBindings bindings = null!;
        private ZoomNativeRuntime runtime = null!;
        private readonly IInputRegistration?[] registrations = new IInputRegistration?[4];
        private bool observing;
        private Func<string, bool> pressed = _ => false, down = _ => false, released = _ => false;
        public override void Entry(IDtmHelper helper)
        {
            this.helper = helper;
            pressed = helper.Input.WasPressed; down = helper.Input.IsDown; released = helper.Input.WasReleased;
            runtime = new ZoomNativeRuntime(helper.Monitor);
            ZoomCallbacks.Install(runtime);
            runtime.ObservationChanged += SetObservation;
            config = helper.ReadConfig<ZoomConfig>();
            ApplyConfig(config.Copy());
            helper.Events.Input.KeybindPressed += OnKeybindPressed;
            helper.Events.Save.SaveLoaded += OnSaveLoaded;
            helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
            RegisterConfigMenu();
        }
        private void OnKeybindPressed(object sender, KeybindPressedEventArgs e)
        {
            if (!string.Equals(e.OwnerId, helper.ModManifest.UniqueID, StringComparison.OrdinalIgnoreCase)) return;
            int action = bindings.Select(pressed, down, released);
            if (action < 0 || !string.Equals(e.KeybindId, ZoomInputBindings.Ids[action], StringComparison.OrdinalIgnoreCase)) return;
            switch (action)
            {
                case 0: runtime.SetViewScale(config.MaxViewScale); break;
                case 1: runtime.SetViewScale(1d); break;
                case 2: runtime.Step(1); break;
                case 3: runtime.Step(-1); break;
            }
        }
        private void OnSaveLoaded(object sender, SaveLoadedEventArgs e) => runtime.ResetToVanilla();
        private void OnReturnedToTitle(object sender, ReturnedToTitleEventArgs e) => runtime.ResetToVanilla();
        private void OnUpdateTicked(object sender, UpdateTickedEventArgs e) => runtime.Tick();
        private void SetObservation(bool value)
        {
            if (observing == value) return;
            if (value) helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            else helper.Events.GameLoop.UpdateTicked -= OnUpdateTicked;
            observing = value;
        }
        private void RefreshBindings(ZoomConfig applied)
        {
            bindings = new ZoomInputBindings(applied);
            for (int i = 0; i < registrations.Length; ++i)
            {
                if (registrations[i] == null) registrations[i] = helper.Input.RegisterKeybind(ZoomInputBindings.Ids[i], bindings.Values[i], DtmInputScope.Gameplay);
                else registrations[i]!.Update(bindings.Values[i], DtmInputScope.Gameplay);
            }
        }
        private void SaveConfig()
        {
            var applied = config.Copy();
            helper.WriteConfig(applied);
            ApplyConfig(applied);
        }
        private void ApplyConfig(ZoomConfig applied)
        {
            runtime.Configure(applied);
            RefreshBindings(applied);
        }
        private void ResetConfig() { config = new ZoomConfig(); }
        private void RegisterConfigMenu()
        {
            var menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
            if (menu == null) return;
            menu.Register(helper.ModManifest, ResetConfig, SaveConfig);
            menu.SetDisplayName(helper.ModManifest, () => T("mod.name", "DTMAPI Zoom"));
            menu.AddSectionTitle(helper.ModManifest, () => T("config.section.main", "Zoom"));
            menu.AddNumberOption(helper.ModManifest, () => T("config.maxScale.name", "Maximum view"), () => T("config.maxScale.tooltip", "Maximum visible range multiplier (1–10)."), () => config.MaxViewScale, v => config.MaxViewScale = v, 1d, 10d, 0.25d);
            menu.AddNumberOption(helper.ModManifest, () => T("config.step.name", "Step"), () => T("config.step.tooltip", "View scale changed per key press."), () => config.Step, v => config.Step = v, 0.05d, 2d, 0.05d);
            menu.AddKeybindOption(helper.ModManifest, () => T("config.increaseKey.name", "Increase view key"), () => T("config.increaseKey.tooltip", "Equals or keypad plus; physical Shift selects maximum by default."), () => config.IncreaseKey, v => config.IncreaseKey = v);
            menu.AddKeybindOption(helper.ModManifest, () => T("config.decreaseKey.name", "Decrease view key"), () => T("config.decreaseKey.tooltip", "Decrease visible range."), () => config.DecreaseKey, v => config.DecreaseKey = v);
            menu.AddKeybindOption(helper.ModManifest, () => T("config.maximumKey.name", "Maximum view key"), () => T("config.maximumKey.tooltip", "Go directly to the configured maximum."), () => config.MaximumKey, v => config.MaximumKey = v);
            menu.AddKeybindOption(helper.ModManifest, () => T("config.resetKey.name", "Reset view key"), () => T("config.resetKey.tooltip", "Return to the original view."), () => config.ResetKey, v => config.ResetKey = v);
        }
        private string T(string key, string fallback) => helper.Translation.Get(key, fallback);
    }
}
