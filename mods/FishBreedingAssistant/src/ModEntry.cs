using System;
using DolocTown;
using global::DTMAPI.Abstractions;
using HarmonyLib;

namespace Yuuka.DTMAPI.FishBreedingAssistant
{
    public sealed class ModEntry : DtmMod
    {
        private static IMonitor monitor = null!;
        private static IItemDisplayNameApi names = null!;

        public override void Entry(IDtmHelper helper)
        {
            monitor = helper.Monitor;
            names = helper.ModRegistry.GetApi<IItemDisplayNameApi>("DTMAPI.GameBridge.DolocTown")
                ?? throw new InvalidOperationException("Item display names are unavailable.");
            new Harmony("Yuuka.DTMAPI.FishBreedingAssistant.Native").Patch(
                AccessTools.PropertyGetter(typeof(Item), nameof(Item.title)),
                postfix: new HarmonyMethod(typeof(ModEntry), nameof(ShowFishName)));
        }

        private static void ShowFishName(Item __instance, ref string __result)
        {
            if (!(__instance is ItemFishRoe roe)) return;
            try { __result = FishRoeTitle.WithFishName(__result, roe.fishName, names); }
            catch (Exception ex) { monitor.LogOnce(nameof(ShowFishName), nameof(ShowFishName) + ": " + ex, LogLevel.Error); }
        }
    }
}
