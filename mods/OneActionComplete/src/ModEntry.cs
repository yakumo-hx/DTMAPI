using System;
using DolocTown;
using HarmonyLib;
using UnityEngine;
using global::DTMAPI.Abstractions;

namespace Yuuka.DTMAPI.OneActionComplete
{
    public sealed class ModEntry : DtmMod
    {
        private IDtmHelper helper = null!;
        private OneActionConfig config = new OneActionConfig();
        public override void Entry(IDtmHelper helper)
        {
            this.helper = helper;
            config = helper.ReadConfig<OneActionConfig>();
            OneActionCallbacks.Engine = new OneActionEngine(helper.Monitor);
            OneActionCallbacks.Engine.Configure(config);
            RegisterConfigMenu();
            var harmony = new Harmony("Yuuka.DTMAPI.OneActionComplete.Native");
            harmony.Patch(AccessTools.Method(typeof(ToolCollider), "HandleTools", new[] { typeof(Collider2D) }),
                prefix: Callback(nameof(OneActionCallbacks.ToolColliderHandleToolsPrefix)),
                postfix: Callback(nameof(OneActionCallbacks.ToolColliderHandleToolsPostfix)));
            harmony.Patch(AccessTools.Method(typeof(AgentStateInteract), "OnExit", Type.EmptyTypes),
                prefix: Callback(nameof(OneActionCallbacks.AgentStateInteractExitPrefix)),
                postfix: Callback(nameof(OneActionCallbacks.AgentStateInteractExitPostfix)));
        }

        private static HarmonyMethod Callback(string name) => new HarmonyMethod(typeof(OneActionCallbacks), name);

        private void RegisterConfigMenu()
        {
            IDtmConfigMenuApi menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu")
                ?? throw new InvalidOperationException("The DTMAPI configuration menu is required.");
            menu.Register(helper.ModManifest, () => config = new OneActionConfig(), () =>
            {
                helper.WriteConfig(config);
                OneActionCallbacks.Engine.Configure(config);
            });
            menu.SetDisplayName(helper.ModManifest, () => T("mod.name", helper.ModManifest.Name));
            menu.AddBoolOption(helper.ModManifest, () => T("config.trees.name", "Trees"), () => string.Empty, () => config.CompleteTrees, value => config.CompleteTrees = value);
            menu.AddBoolOption(helper.ModManifest, () => T("config.ores.name", "Ores"), () => string.Empty, () => config.CompleteOres, value => config.CompleteOres = value);
            menu.AddBoolOption(helper.ModManifest, () => T("config.garbage.name", "Garbage"), () => string.Empty, () => config.CompleteGarbage, value => config.CompleteGarbage = value);
            menu.AddBoolOption(helper.ModManifest, () => T("config.weeds.name", "Weeds"), () => string.Empty, () => config.CompleteWeeds, value => config.CompleteWeeds = value);
            menu.AddBoolOption(helper.ModManifest, () => T("config.fuel.name", "Fuel machines"), () => string.Empty, () => config.CompleteMachineFuel, value => config.CompleteMachineFuel = value);
            menu.AddBoolOption(helper.ModManifest, () => T("config.feeders.name", "Feeders"), () => string.Empty, () => config.CompleteFeeder, value => config.CompleteFeeder = value);
        }
        private string T(string key, string fallback) => helper.Translation.Get(key, fallback);
    }
}
