using System;
using System.Linq;
using System.Reflection;
using DolocTown;
using DolocTown.GameData;
using DTMAPI.Abstractions;
using HarmonyLib;

namespace DTMAPI.DebugConsole
{
    internal static class DebugConsoleHookInstaller
    {
        internal const string HarmonyOwner = "DTMAPI.DebugConsoleMod.Native";

        internal static void Install(IMonitor monitor)
        {
            var harmony = new Harmony(HarmonyOwner);
            void Patch(Type type, string name, int arity, Type handler, string callback, bool postfix = false)
            {
                var matches = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(m => m.Name == name && m.GetParameters().Length == arity).ToArray();
                if (matches.Length == 0) throw new MissingMethodException(type.FullName, name);
                if (matches.Length > 1) throw new AmbiguousMatchException($"{type.FullName}.{name} 有多个 {arity} 参数的重载。");
                var method = new HarmonyMethod(handler, callback);
                harmony.Patch(matches[0], prefix: postfix ? null : method, postfix: postfix ? method : null);
            }

            var input = typeof(DebugConsoleInputHooks);
            Patch(typeof(AgentControllerState), "UseTool", 1, input, nameof(DebugConsoleInputHooks.UseToolPrefix));
            Patch(typeof(AgentControllerState), "UseItem", 1, input, nameof(DebugConsoleInputHooks.UseItemPrefix));
            Patch(typeof(AgentControllerState), "EnterUICheck", 2, input, nameof(DebugConsoleInputHooks.EnterUiCheckPrefix));

            void PatchMode(Type type, string name, int arity, string callback, bool postfix = false)
            {
                try { Patch(type, name, arity, typeof(ConsoleModes), callback, postfix); }
                catch (Exception ex) { monitor.Log("Y 无法安装补丁 " + type.FullName + "." + name + "：" + ex, LogLevel.Error); }
            }
            PatchMode(typeof(BodyController), "get_MoveSpeed", 0, nameof(ConsoleModes.MoveSpeedPostfix), true);
            PatchMode(typeof(ArchiveOperationGlobal), "_CostHealth", 2, nameof(ConsoleModes.HealthCostPrefix));
            PatchMode(typeof(ArchiveOperationGlobal), "_CostEnergy", 2, nameof(ConsoleModes.EnergyCostPrefix));
            PatchMode(typeof(ArchiveOperationGlobal), "_CostEnergyNoProtect", 2, nameof(ConsoleModes.EnergyCostNoProtectPrefix));
            PatchMode(typeof(AgentArchiveData), "_UpdateSpirit", 0, nameof(ConsoleModes.SpiritTickPrefix));
            PatchMode(typeof(AgentArchiveData), "AddSpirit", 1, nameof(ConsoleModes.SpiritChangedPostfix), true);
            PatchMode(typeof(DolocAPI), "LoadGame", 1, nameof(ConsoleModes.LoadPrefix));
            PatchMode(typeof(DolocAPI), "NewGame", 1, nameof(ConsoleModes.LoadPrefix));
        }
    }
}
