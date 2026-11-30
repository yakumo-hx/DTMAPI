using System;
using System.Collections.Generic;
using System.Linq;
using DolocTown;
using DolocTown.UI;
using DTMAPI.Abstractions;
using HarmonyLib;
using UnityEngine;

namespace DTMAPI.StrongPlantingGun
{
    internal static class FarmingGun
    {
        // 让 Entry 调用 Install 前就绑定全部游戏成员，缺成员时直接报告加载失败。
        static FarmingGun() { }

        private enum Material { Seed, Fertilizer, Film, Water, None }
        private static readonly Material[] order = { Material.Seed, Material.Fertilizer, Material.Film, Material.Water };
        private static readonly Action<ItemFarmingGun> init = GunAction("InitCellTip");
        private static readonly Action<ItemFarmingGun> hide = GunAction("HideCellTip");
        private static readonly Action<ItemFarmingGun> shine = GunAction("ShineArea");
        private static readonly Func<ItemFarmingGun, Equipment, Item, bool> accepts = Interaction("CheckCanInteract");
        private static readonly Func<ItemFarmingGun, Equipment, Item, bool> apply = Interaction("DoInteract");
        private static IDtmRuntimeContext context = null!;
        private static Shot? active;
        private static IMonitor monitor = null!;
        private static readonly AccessTools.FieldRef<AgentCellTip, Action> previewCallback = AccessTools.FieldRefAccess<AgentCellTip, Action>("updateCallBack");
        internal static int Range { get; private set; }

        private static Action<ItemFarmingGun> GunAction(string name) =>
            (Action<ItemFarmingGun>)(AccessTools.Method(typeof(ItemFarmingGun), name)
                ?? throw new MissingMethodException(nameof(ItemFarmingGun), name)).CreateDelegate(typeof(Action<ItemFarmingGun>));

        private static Func<ItemFarmingGun, Equipment, Item, bool> Interaction(string name) =>
            (Func<ItemFarmingGun, Equipment, Item, bool>)(AccessTools.Method(typeof(ItemFarmingGun), name,
                new[] { typeof(Equipment), typeof(Item) })
                ?? throw new MissingMethodException(nameof(ItemFarmingGun), name)).CreateDelegate(typeof(Func<ItemFarmingGun, Equipment, Item, bool>));

        internal static void Install(IDtmRuntimeContext runtime, IMonitor log, int range)
        {
            context = runtime;
            monitor = log;
            Range = range;
            FarmingGunHooks.Install();
            context.Subscribe(_ => {
                if (active != null && !active.IsCurrent) Cancel();
                if (context.Snapshot.IsWorldReady && DolocAPI.SelectedItem is ItemFarmingGun gun) init(gun);
                else if (DolocAPI.uiSystem?.basicTip?.AgentCellTip is AgentCellTip tip && previewCallback(tip)?.Target is ItemFarmingGun previous) hide(previous);
            });
        }

        internal static void SetRange(int next)
        {
            if (Range == next) return;
            Cancel();
            Range = next;
            if (context.Snapshot.IsWorldReady && DolocAPI.SelectedItem is ItemFarmingGun gun) init(gun);
        }

        private static void Cancel() => active = null;

        internal static void Prepare(ItemFarmingGun __instance)
        {
            try
            {
                var inventory = __instance.inventory;
                if (inventory != null && inventory.capacity < 4) inventory.ValidateCapacity(4);
            }
            catch (Exception ex) { Report(nameof(Prepare), ex); }
        }

        internal static void ShowFourSlots(ref int __result) => __result = 4;

        internal static void Deselect(ItemFarmingGun __instance)
        {
            if (active?.Gun == __instance) Cancel();
        }

        private static bool Selected(ItemFarmingGun gun) =>
            context.Snapshot.IsWorldReady && DolocAPI.CurrentRoom != null && DolocAPI.agent != null && gun.isQuickSelected;

        internal static bool CanPreview(ItemFarmingGun __instance)
        {
            try { return Selected(__instance); }
            catch (Exception ex) { Report(nameof(CanPreview), ex); return true; }
        }

        private static void Report(string callback, Exception ex) =>
            monitor.LogOnce(callback, callback + ": " + ex, LogLevel.Error);

        internal static bool Preview(ItemFarmingGun __instance)
        {
            try
            {
                if (!Selected(__instance)) return false;
                var tip = DolocAPI.uiSystem.basicTip.AgentCellTip;
                tip.CellTipValid = DolocAPI.CurrentRoom.DM_terrain.GetContentsFromArea<Equipment>(tip.CellAnchor, tip.CellSize)
                    .Any(target => Find(__instance, target, Material.None) >= 0);
                return false;
            }
            catch (Exception ex) { Report(nameof(Preview), ex); return true; }
        }

        private static Material Kind(Item item)
        {
            if (item is ItemSeed) return Material.Seed;
            if (item is ItemFertilizer) return Material.Fertilizer;
            if (item is ItemFilm) return Material.Film;
            return item.name == DolocAPI.GlobalParameter.ItemRefBottleOfWater ? Material.Water : Material.None;
        }

        private static int Find(ItemFarmingGun gun, Equipment target, Material requested)
        {
            foreach (var kind in order)
            {
                if (requested != Material.None && kind != requested) continue;
                for (int i = 0; i < gun.inventory.capacity; i++)
                {
                    var item = gun.inventory.Read(i);
                    if (item != null && item.count > 0 && Kind(item) == kind && accepts(gun, target, item))
                        return i;
                }
            }
            return -1;
        }

        internal static bool Use(ItemFarmingGun __instance)
        {
            Shot shot;
            try
            {
                if (active != null && active.IsCurrent) return false;
                Cancel();
                if (__instance.inventory.isEmpty) return true;
                if (!Selected(__instance) || !DolocAPI.agent.IsCurrentStateSupportInteract || !DolocAPI.agent.IsCurrentStateSupportUseItem)
                    return false;
                init(__instance);
                shot = new Shot(__instance);
                if (shot.Targets.Count == 0) return false;
                hide(__instance);
                DolocAPI.Sound.PostSoundEvent(SoundEvents.PLAY_USE_FARMING_GUN);
            }
            catch (Exception ex)
            {
                Cancel();
                Report(nameof(Use), ex);
                return true;
            }

            DolocAPI.agent._Interact(shot.Launch, "chop");
            active = shot;
            return false;
        }

        private sealed class Shot
        {
            internal readonly ItemFarmingGun Gun;
            private readonly Room room = DolocAPI.CurrentRoom;
            private readonly BodyController agent = DolocAPI.agent;
            private readonly DtmRuntimeContextSnapshot scope = context.Snapshot;
            private readonly Vector2Int anchor = DolocAPI.uiSystem.basicTip.AgentCellTip.CellAnchor;
            private readonly Vector2Int size = DolocAPI.uiSystem.basicTip.AgentCellTip.CellSize;
            internal readonly List<Equipment> Targets;

            internal Shot(ItemFarmingGun gun)
            {
                Gun = gun;
                Targets = room.DM_terrain.GetContentsFromArea<Equipment>(anchor, size)
                    .Where(target => Find(gun, target, Material.None) >= 0).ToList();
            }

            internal bool IsCurrent => active == this && Selected(Gun) && agent == DolocAPI.agent && room == DolocAPI.CurrentRoom &&
                scope.WorldEpoch == context.Snapshot.WorldEpoch && scope.SaveSessionEpoch == context.Snapshot.SaveSessionEpoch;

            internal void Launch()
            {
                try
                {
                    if (!IsCurrent) { Finish(); return; }
                    Targets.RemoveAll(target => {
                        int slot = InArea(target) ? Find(Gun, target, Material.None) : -1;
                        if (slot < 0) return true;
                        DolocAPI.MoveFadeOutSprite(DolocAPI.AgentPosition, target.PositionCenter, Gun.inventory.Read(slot).uiSprite);
                        return false;
                    });
                    if (Targets.Count == 0) { Finish(); return; }
                    shine(Gun);
                    DolocAPI.Delay(0.35f, Land);
                }
                catch (Exception ex) { Report(nameof(Launch), ex); Finish(); }
            }

            private bool InArea(Equipment target)
            {
                if (target.IsRemoved || target.CurrentRoom != room) return false;
                foreach (var cell in target.CoveredPositions)
                    if (cell.x >= anchor.x && cell.x < anchor.x + size.x &&
                        cell.y >= anchor.y && cell.y < anchor.y + size.y) return true;
                return false;
            }

            private void Land()
            {
                try
                {
                    if (!IsCurrent) { Finish(); return; }
                    foreach (var target in Targets)
                    {
                        if (!InArea(target)) continue;
                        foreach (var kind in order)
                        {
                            int slot = Find(Gun, target, kind);
                            if (slot < 0) continue;
                            var source = Gun.inventory.Read(slot);
                            if (apply(Gun, target, source.Clone(1)))
                                Gun.inventory.TryCostAtIndex(slot, 1, true);
                        }
                    }
                    Finish();
                }
                catch (Exception ex) { Report(nameof(Land), ex); Finish(); }
            }

            private void Finish()
            {
                if (active != this) return;
                Cancel();
                if (Selected(Gun)) init(Gun);
            }
        }
    }
}
