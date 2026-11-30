using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DolocTown;
using DolocTown.GameData;
using DolocTown.UI;
using HarmonyLib;
using UnityEngine;

namespace DTMAPI.ChestLocatorEnhancer
{
    internal sealed class ChestLocatorUiRefresh
    {
        private readonly AccessTools.FieldRef<RecipePanelUiState, LinearInventory[]> recipeItems =
            AccessTools.FieldRefAccess<RecipePanelUiState, LinearInventory[]>("inventoriesAround");
        private readonly AccessTools.FieldRef<EquipmentPanelUiState, LinearInventory[]> equipmentItems =
            AccessTools.FieldRefAccess<EquipmentPanelUiState, LinearInventory[]>("inventoriesAround");
        private readonly AccessTools.FieldRef<BuildingPanelUiState, LinearInventory[]> buildingItems =
            AccessTools.FieldRefAccess<BuildingPanelUiState, LinearInventory[]>("inventoriesAround");
        private readonly MethodInfo recipeMax = AccessTools.PropertyGetter(typeof(RecipePanelUiState), "maxCraftCount")
            ?? throw new MissingMemberException(nameof(RecipePanelUiState), "maxCraftCount");
        private readonly MethodInfo cancel = Require(typeof(CraftQuantitySubmitUiState).BaseType!, "Cancel", 0);
        private readonly Dictionary<object, Session> sessions = new Dictionary<object, Session>();
        private ConditionalWeakTable<LinearInventory[], Equipment> benches = new ConditionalWeakTable<LinearInventory[], Equipment>();
        private ConditionalWeakTable<CraftQuantityData, Dialog> pending = new ConditionalWeakTable<CraftQuantityData, Dialog>();
        private readonly Dictionary<object, Dialog> dialogs = new Dictionary<object, Dialog>();
        private Session? creating;

        internal void RememberEquipmentQuery(Equipment bench, LinearInventory[] result)
        {
            if (bench.GetType() != typeof(Workbench) && bench.GetType() != typeof(EquipmentWorkbench)) return;
            benches.Add(result, bench);
        }

        internal void RecipeStarted(RecipePanelUiState state, object[] args, bool ok)
        {
            Forget(state);
            if (!ok || args[1] != null || args[3] != null || args[7] != null || args[8] != null ||
                args[15] != null || args[19] != null || (bool)args[12] || (bool)args[13]) return;
            if (args[4] is LinearInventory[] items && benches.TryGetValue(items, out var bench) && bench is Workbench)
                sessions[state] = new Session(bench, items, value => recipeItems(state) = value,
                    () => DolocAPI.uiSystem.GetEntity<CookPanel>(state).recipePanel.RefreshView(),
                    _ => (int)recipeMax.Invoke(state, null));
        }

        internal void EquipmentStarted(EquipmentPanelUiState state, LinearInventory[]? items, bool ok)
        {
            Forget(state);
            if (ok && items != null && benches.TryGetValue(items, out var bench) && bench is EquipmentWorkbench)
                sessions[state] = new Session(bench, items, value => equipmentItems(state) = value,
                    () => DolocAPI.uiSystem.GetEntity<EquipmentPanel>(state).RefreshView(),
                    recipe => recipe!.MaxAffordScale(equipmentItems(state), 0));
        }

        internal void BuildingStarted(BuildingPanelUiState state)
        {
            sessions[state] = new Session(null, buildingItems(state), value => buildingItems(state) = value,
                () => DolocAPI.uiSystem.GetEntity<BuildingPanel>(state).RefreshView(),
                recipe => recipe!.MaxAffordScale(buildingItems(state), DolocAPI.archiveHandle.CurrentMoney));
        }

        internal object? BeginQuantityAction(object state)
        {
            var previous = creating;
            sessions.TryGetValue(state, out creating);
            return previous;
        }
        internal void EndQuantityAction(object? previous) => creating = (Session?)previous;

        internal void QuantityCreated(CraftQuantityData data, IRecipe recipe, IRecipeGroup? group)
        {
            if (creating == null) return;
            data.initCount = Math.Min(data.initCount, data.maxCount);
            pending.Add(data, new Dialog(creating, recipe, group, data));
        }
        internal void QuantityStarted(object state, object data, bool ok)
        {
            dialogs.Remove(state);
            if (ok && data is CraftQuantityData value && pending.TryGetValue(value, out var dialog))
                dialogs[state] = dialog;
        }

        internal bool Tick(object state)
        {
            if (dialogs.TryGetValue(state, out var dialog))
                return Time.unscaledTime < dialog.Parent.Next || RefreshDialog((CraftQuantitySubmitUiState)state, dialog) > 0;
            if (sessions.TryGetValue(state, out var session) && Time.unscaledTime >= session.Next) Refresh(session);
            return true;
        }
        internal void BeforeAction(object state)
        {
            if (sessions.TryGetValue(state, out var session)) Refresh(session);
        }
        internal bool BeforeConsume(object state, IRecipe? recipe, int count)
        {
            if (!sessions.TryGetValue(state, out var session)) return true;
            Refresh(session);
            return count > 0 && (!DolocAPI.gameManager.shouldBuilderCostAssets || count <= session.Maximum(recipe));
        }
        internal bool BeforeQuantityConfirm(object state, int count)
        {
            if (!dialogs.TryGetValue(state, out var dialog)) return true;
            int max = RefreshDialog((CraftQuantitySubmitUiState)state, dialog);
            return count > 0 && count <= max;
        }

        private bool Refresh(Session session)
        {
            session.Next = Time.unscaledTime + 0.25f;
            var items = session.Bench == null ? DolocAPI.GetBackpackWithInsideBoxes(true)
                : DolocAPI.GetInventoriesAroundEquipment(session.Bench);
            return session.Inventory.Refresh(items, DolocAPI.archiveHandle.CurrentMoney, session.Redraw);
        }
        private int RefreshDialog(CraftQuantitySubmitUiState state, Dialog dialog)
        {
            bool changed = Refresh(dialog.Parent);
            int max = Math.Min(999, dialog.Parent.Maximum(dialog.Recipe));
            if (max <= 0) { cancel.Invoke(state, null); return 0; }
            if (changed || max != dialog.Data.maxCount)
            {
                var panel = DolocAPI.uiSystem.GetEntity<CraftQuantitySubmitPanel>(state);
                dialog.Data.maxCount = max;
                dialog.Data.initCount = Math.Min(max, Math.Max(1, panel.currentCount));
                dialog.Data.recipeData = new RecipeData(dialog.Recipe, dialog.Parent.Inventory.Items, dialog.Group, hideSingleCount: false);
                panel.Render(dialog.Data);
            }
            return max;
        }

        internal void Forget(object state) { sessions.Remove(state); dialogs.Remove(state); }
        internal void Reset()
        {
            sessions.Clear(); dialogs.Clear(); creating = null;
            benches = new ConditionalWeakTable<LinearInventory[], Equipment>();
            pending = new ConditionalWeakTable<CraftQuantityData, Dialog>();
        }

        private sealed class Session
        {
            internal readonly Equipment? Bench;
            internal readonly WorkbenchInventoryView Inventory;
            internal readonly Action<LinearInventory[]> Redraw;
            internal readonly Func<IRecipe?, int> Maximum;
            internal float Next;
            internal Session(Equipment? bench, LinearInventory[] items, Action<LinearInventory[]> assign, Action redraw, Func<IRecipe?, int> maximum)
            {
                Bench = bench;
                Maximum = maximum;
                Redraw = value => { assign(value); redraw(); };
                Inventory = new WorkbenchInventoryView(items, DolocAPI.archiveHandle.CurrentMoney);
                Next = Time.unscaledTime + 0.25f;
            }
        }
        private sealed class Dialog
        {
            internal readonly Session Parent;
            internal readonly IRecipe Recipe;
            internal readonly IRecipeGroup? Group;
            internal readonly CraftQuantityData Data;
            internal Dialog(Session parent, IRecipe recipe, IRecipeGroup? group, CraftQuantityData data)
            { Parent = parent; Recipe = recipe; Group = group; Data = data; }
        }
        private static MethodInfo Require(Type type, string name, int parameters) =>
            AccessTools.GetDeclaredMethods(type).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
            ?? throw new MissingMethodException(type.FullName, name);

        internal static void Install(Harmony harmony)
        {
            var callbacks = typeof(ChestLocatorEnhancerCallbacks);
            HarmonyMethod Hook(string name) => new HarmonyMethod(callbacks, name);
            var recipe = typeof(RecipePanelUiState);
            var equipment = typeof(EquipmentPanelUiState);
            var building = typeof(BuildingPanelUiState);
            var quantity = typeof(CraftQuantitySubmitUiState).BaseType!;
            var ui = typeof(DolocGameUiState);

            harmony.Patch(Require(typeof(DolocAPI), nameof(DolocAPI.GetInventoriesAroundEquipment), 1), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.EquipmentInventoriesPostfix)));
            harmony.Patch(Require(recipe, "HandleStartUpArgs", 20), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.RecipeStartupPostfix)));
            harmony.Patch(Require(equipment, "HandleStartUpArgs", 2), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.EquipmentStartupPostfix)));
            harmony.Patch(Require(building, "BeforeRegister", 0), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.BuildingStartupPostfix)));
            harmony.Patch(Require(ui, "OnUpdate", 1), prefix: Hook(nameof(ChestLocatorEnhancerCallbacks.UiUpdatePrefix)));
            harmony.Patch(Require(ui, "OnExit", 0), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.UiExitPostfix)));
            harmony.Patch(Require(recipe, "CheckCondition", 0), prefix: Hook(nameof(ChestLocatorEnhancerCallbacks.CraftActionPrefix)));

            var end = Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityScopeFinalizer));
            harmony.Patch(Require(recipe, "OnStartButtonClick", 2), prefix: Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityScopePrefix)), finalizer: end);
            var begin = Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityActionPrefix));
            harmony.Patch(Require(equipment, "StartCraft", 2), prefix: begin, finalizer: end);
            harmony.Patch(Require(building, "OnStartButtonClick", 1), prefix: begin, finalizer: end);
            harmony.Patch(Require(recipe, "TryConfirmCraft", 1), prefix: Hook(nameof(ChestLocatorEnhancerCallbacks.RecipeConfirmPrefix)));
            var consume = Hook(nameof(ChestLocatorEnhancerCallbacks.CraftConsumePrefix));
            harmony.Patch(Require(equipment, "MakeItem", 2), prefix: consume);
            harmony.Patch(Require(building, "MakeItem", 2), prefix: consume);

            var ctor = AccessTools.Constructor(typeof(CraftQuantityData), new[] { typeof(int), typeof(IRecipe), typeof(LinearInventory[]), typeof(IRecipeGroup), typeof(int) });
            harmony.Patch(ctor, postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityDataPostfix)));
            harmony.Patch(Require(quantity, "HandleStartUpArgs", 3), postfix: Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityStartupPostfix)));
            harmony.Patch(Require(quantity, "Confirm", 1), prefix: Hook(nameof(ChestLocatorEnhancerCallbacks.QuantityConfirmPrefix)));
        }
    }
}
