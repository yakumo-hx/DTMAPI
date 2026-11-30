using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DolocTown;
using DolocTown.Config.Item;
using HarmonyLib;
using UnityEngine;

namespace DTMAPI.StrongPlantingGun
{
    internal static class FarmingGunHooks
    {
        internal static void Install()
        {
            var harmony = new Harmony("DTMAPI.StrongPlantingGunMod.Native");
            var gun = typeof(ItemFarmingGun);
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FarmingGun), name);
            foreach (var ctor in AccessTools.GetDeclaredConstructors(gun))
                harmony.Patch(ctor, postfix: Hook(nameof(FarmingGun.Prepare)));
            foreach (var property in new[] { "totalCapacity", "lineCapacity" })
                harmony.Patch(AccessTools.PropertyGetter(gun, property), postfix: Hook(nameof(FarmingGun.ShowFourSlots)));
            harmony.Patch(AccessTools.Method(gun, "OnUseAsTool"), prefix: Hook(nameof(FarmingGun.Use)));
            harmony.Patch(AccessTools.Method(gun, "OnQuickDeselect"), prefix: Hook(nameof(FarmingGun.Deselect)));
            harmony.Patch(AccessTools.Method(gun, "RefreshCellTip"), prefix: Hook(nameof(FarmingGun.Preview)));
            harmony.Patch(AccessTools.Method(gun, "InitCellTip"), prefix: Hook(nameof(FarmingGun.CanPreview)),
                transpiler: new HarmonyMethod(typeof(FarmingGunHooks), nameof(UseConfiguredArea)));

            var forward = new HarmonyMethod(typeof(FarmingGunHooks), nameof(UseContainerOperation));
            foreach (var name in new[] { "HandlePlaceToOtherSide", "HandleSwapOneItem", "OnBackpackItemClick",
                "OnContainerItemClick", "HandleSwapHalfItems", "PutAll", "PutMax", "GetTipInBackpack", "GetTipInContainer" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(FarmingGunUiState), name), transpiler: forward);
        }

        private static IEnumerable<CodeInstruction> UseConfiguredArea(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.PropertyGetter(typeof(ItemFunctionFarmingGun), nameof(ItemFunctionFarmingGun.Area));
            var replacement = AccessTools.Method(typeof(FarmingGunHooks), nameof(Area));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                }
                yield return instruction;
            }
        }

        private static Vector2Int Area(ItemFunctionFarmingGun function) => new Vector2Int(FarmingGun.Range, FarmingGun.Range);

        // 原版喷枪只在第一个槽上操作。四槽使用游戏已有的通用容器操作。
        private static IEnumerable<CodeInstruction> UseContainerOperation(MethodBase __originalMethod)
        {
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            for (int i = 0; i < __originalMethod.GetParameters().Length; i++)
                yield return new CodeInstruction(OpCodes.Ldarg, i + 1);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(ContainerBaseUiState), __originalMethod.Name));
            yield return new CodeInstruction(OpCodes.Ret);
        }
    }
}
