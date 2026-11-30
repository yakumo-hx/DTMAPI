using System;
using DolocTown;
using DolocTown.UI;
using HarmonyLib;
using global::DTMAPI.Abstractions;

namespace Yuuka.DTMAPI.AnimalHusbandryProgress
{
    public sealed class ModEntry : DtmMod
    {
        private IDtmHelper helper = null!;
        private AnimalHusbandryConfig config = new AnimalHusbandryConfig();
        private static IMonitor monitor = null!;
        private static AnimalHusbandryNativeRuntime runtime = null!;

        public override void Entry(IDtmHelper helper)
        {
            this.helper = helper;
            monitor = helper.Monitor;
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(AnimalHusbandryView).TypeHandle);
            var names = helper.ModRegistry.GetApi<IItemDisplayNameApi>("DTMAPI.GameBridge.DolocTown")
                ?? throw new InvalidOperationException("Item display names are unavailable.");
            config = helper.ReadConfig<AnimalHusbandryConfig>();
            config.Normalize();
            runtime = new AnimalHusbandryNativeRuntime(helper, names, config.ProgressColorHex);
            RegisterConfigMenu();
            helper.Events.Save.SaveLoaded += (_, __) => runtime.Close();
            helper.Events.GameLoop.ReturnedToTitle += (_, __) => runtime.Close();
            var harmony = new Harmony("Yuuka.DTMAPI.AnimalHusbandryProgress.Native");
            harmony.Patch(AccessTools.Constructor(typeof(AnimalFullInfoData), new[] { typeof(Animal) }), postfix: Callback(nameof(TrackAnimal)));
            harmony.Patch(AccessTools.Method(typeof(AnimalViewer), "Show", new[] { typeof(AnimalFullInfoData) }),
                postfix: Callback(nameof(Show)), finalizer: Callback(nameof(ShowFailed)));
            harmony.Patch(AccessTools.Method(typeof(AnimalPanelUiState), "Unregister", Type.EmptyTypes), postfix: Callback(nameof(Close)));
        }

        private static HarmonyMethod Callback(string name) => new HarmonyMethod(typeof(ModEntry), name);
        private static void TrackAnimal(AnimalFullInfoData __instance, Animal __0)
        {
            try { runtime.Track(__instance, __0); }
            catch (Exception ex) { Report(nameof(TrackAnimal), ex); }
        }
        private static void Show(AnimalFullInfoData __0, ProgressBar ___moodBar)
        {
            try { runtime.Show(__0, ___moodBar); }
            catch (Exception ex) { Report(nameof(Show), ex); Close(); }
        }
        private static void ShowFailed(Exception? __exception)
        {
            if (__exception == null) return;
            try { runtime.Close(); }
            catch (Exception ex) { Report(nameof(ShowFailed), ex); }
        }
        private static void Close()
        {
            try { runtime.Close(); }
            catch (Exception ex) { Report(nameof(Close), ex); }
        }
        private static void Report(string callback, Exception ex) =>
            monitor.LogOnce(callback, callback + ": " + ex, LogLevel.Error);

        private void RegisterConfigMenu()
        {
            var menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu")
                ?? throw new InvalidOperationException("Configuration menu is required.");
            menu.Register(helper.ModManifest, () => config = new AnimalHusbandryConfig(), () =>
            {
                config.Normalize();
                helper.WriteConfig(config);
                runtime.SetColor(config.ProgressColorHex);
            });
            menu.SetDisplayName(helper.ModManifest, () => T("mod.name", "Animal produce progress"));
            menu.AddColorPresetOption(helper.ModManifest, () => T("config.colorPreset.name", "Color preset"), () => string.Empty,
                () => config.ColorPreset, value => config.ColorPreset = value, new[]
                {
                    new DtmColorPreset("Orange", T("config.color.orange", "Orange"), "FF942E"),
                    new DtmColorPreset("Green", T("config.color.green", "Green"), "70C978"),
                    new DtmColorPreset("Blue", T("config.color.blue", "Blue"), "65A6FF"),
                    new DtmColorPreset("Pink", T("config.color.pink", "Pink"), "FF7AC8"),
                    new DtmColorPreset("White", T("config.color.white", "White"), "F0F0F0"),
                    new DtmColorPreset("Custom", T("config.color.custom", "Custom"), config.ProgressColorHex)
                });
            Func<bool> custom = () => string.Equals(config.ColorPreset, "Custom", StringComparison.OrdinalIgnoreCase);
            menu.AddTextOption(helper.ModManifest, () => T("config.fillColor.name", "Fill color"), () => string.Empty,
                () => config.ProgressColorHex, value => config.ProgressColorHex = value, () => true, custom);
        }
        private string T(string key, string fallback) => helper.Translation.Get(key, fallback);
    }
}
