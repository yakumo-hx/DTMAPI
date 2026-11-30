using System;
using DolocTown;
using DolocTown.GameData;
using DolocTown.UI;
using DTMAPI.Abstractions;

namespace DTMAPI.ChestLocatorEnhancer
{
    public static class ChestLocatorEnhancerCallbacks
    {
        internal static ChestLocatorUiRefresh Ui = null!;
        internal static IMonitor Monitor = null!;
        private static void Report(string callback, Exception error) =>
            Monitor.LogOnce(callback, callback + " 回调失败：" + error, LogLevel.Error);

        public static void ExtendInventories(ArchiveDataHandle __instance, bool __2, ref LinearInventory[] __result)
        {
            try { __result = ChestLocatorInventoryTraversal.Shared.Append(__instance, __2 && DolocAPI.userSettings.autoUseBox, __result); }
            catch (Exception ex) { Report(nameof(ExtendInventories), ex); }
        }
        public static void EquipmentInventoriesPostfix(Equipment __0, LinearInventory[] __result)
        {
            try { Ui.RememberEquipmentQuery(__0, __result); }
            catch (Exception ex) { Report(nameof(EquipmentInventoriesPostfix), ex); }
        }
        public static void RecipeStartupPostfix(RecipePanelUiState __instance, object[] __args, bool __result)
        {
            try { Ui.RecipeStarted(__instance, __args, __result); }
            catch (Exception ex) { Report(nameof(RecipeStartupPostfix), ex); }
        }
        public static void EquipmentStartupPostfix(EquipmentPanelUiState __instance, LinearInventory[]? __1, bool __result)
        {
            try { Ui.EquipmentStarted(__instance, __1, __result); }
            catch (Exception ex) { Report(nameof(EquipmentStartupPostfix), ex); }
        }
        public static void BuildingStartupPostfix(BuildingPanelUiState __instance)
        {
            try { Ui.BuildingStarted(__instance); }
            catch (Exception ex) { Report(nameof(BuildingStartupPostfix), ex); }
        }
        public static bool UiUpdatePrefix(object __instance)
        {
            try { return Ui.Tick(__instance); }
            catch (Exception ex) { Report(nameof(UiUpdatePrefix), ex); return ReferenceEquals(DolocAPI.userInput.CurrentState, __instance); }
        }
        public static void UiExitPostfix(object __instance)
            => Ui.Forget(__instance);
        public static void CraftActionPrefix(object __instance)
        {
            try { Ui.BeforeAction(__instance); }
            catch (Exception ex) { Report(nameof(CraftActionPrefix), ex); }
        }
        public static void QuantityScopePrefix(object __instance, out object? __state)
            => __state = Ui.BeginQuantityAction(__instance);
        public static void QuantityActionPrefix(object __instance, out object? __state)
        {
            __state = null;
            try { __state = Ui.BeginQuantityAction(__instance); Ui.BeforeAction(__instance); }
            catch (Exception ex) { Report(nameof(QuantityActionPrefix), ex); }
        }
        public static bool RecipeConfirmPrefix(object __instance, int __0)
        {
            try { return Ui.BeforeConsume(__instance, null, __0); }
            catch (Exception ex) { Report(nameof(RecipeConfirmPrefix), ex); return true; }
        }
        public static bool CraftConsumePrefix(object __instance, IRecipe __0, int __1)
        {
            try { return Ui.BeforeConsume(__instance, __0, __1); }
            catch (Exception ex) { Report(nameof(CraftConsumePrefix), ex); return true; }
        }
        public static void QuantityDataPostfix(CraftQuantityData __instance, IRecipe __1, IRecipeGroup? __3)
            => Ui.QuantityCreated(__instance, __1, __3);
        public static void QuantityStartupPostfix(object __instance, object __0, bool __result)
            => Ui.QuantityStarted(__instance, __0, __result);
        public static bool QuantityConfirmPrefix(object __instance, int __0)
        {
            try { return Ui.BeforeQuantityConfirm(__instance, __0); }
            catch (Exception ex) { Report(nameof(QuantityConfirmPrefix), ex); return ReferenceEquals(DolocAPI.userInput.CurrentState, __instance); }
        }
        public static void QuantityScopeFinalizer(object? __state) => Ui.EndQuantityAction(__state);
    }
}
