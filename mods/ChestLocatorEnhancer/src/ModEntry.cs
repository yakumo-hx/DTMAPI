using DTMAPI.Abstractions;
using DolocTown;
using DolocTown.GameData;
using HarmonyLib;

namespace DTMAPI.ChestLocatorEnhancer
{
    public sealed class ModEntry : DtmMod
    {
        public override void Entry(IDtmHelper helper)
        {
            var harmony = new Harmony("DTMAPI.ChestLocatorEnhancerMod.Native");
            var callbacks = typeof(ChestLocatorEnhancerCallbacks);
            ChestLocatorEnhancerCallbacks.Ui = new ChestLocatorUiRefresh();
            ChestLocatorEnhancerCallbacks.Monitor = helper.Monitor;
            harmony.Patch(AccessTools.Method(typeof(ArchiveDataHandle), nameof(ArchiveDataHandle.GetAvailableInventories)),
                postfix: new HarmonyMethod(callbacks, nameof(ChestLocatorEnhancerCallbacks.ExtendInventories)));
            var invalidate = new HarmonyMethod(typeof(ChestLocatorInventoryTraversal), nameof(ChestLocatorInventoryTraversal.Invalidate));
            foreach (var method in new[] { "CreateBuilding", "CreateBuildingFromDirty", "RemoveBuilding" })
                harmony.Patch(AccessTools.Method(typeof(BuildingManager), method), postfix: invalidate);
            foreach (var method in new[] { "CreateEquipment", "CreateEquipmentFromDirty", "RemoveEquipment", "Clear" })
                harmony.Patch(AccessTools.Method(typeof(EquipmentManager), method), postfix: invalidate);
            ChestLocatorUiRefresh.Install(harmony);
            helper.Events.GameLoop.ReturnedToTitle += (_, __) => Reset();
            helper.Events.Save.SaveLoaded += (_, __) => Reset();
        }

        private static void Reset()
        {
            ChestLocatorInventoryTraversal.Invalidate();
            ChestLocatorEnhancerCallbacks.Ui.Reset();
        }
    }
}
