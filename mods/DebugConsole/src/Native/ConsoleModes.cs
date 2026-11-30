using System;
using DolocTown;
using DolocTown.GameData;
using DTMAPI.Abstractions;
using UnityEngine;

namespace DTMAPI.DebugConsole
{
    internal static class ConsoleModes
    {
        internal static Action? BeforeLoad;
        internal static IMonitor Monitor = NullMonitor.Instance;
        internal static bool God { get; private set; }
        internal static float Speed = 1;
        private static float sessionTime = 1;
        private static AgentArchiveData Player => DolocAPI.archiveHandle.farmData.agentData;

        internal static void SetGod(bool enabled)
        {
            if (enabled) FillVitals();
            God = enabled;
        }

        internal static void FillVitals()
        {
            var data = Player;
            var bar = DolocAPI.uiSystem.agentStatusBar;
            if (data.health != data.MaxHealth) { data.health = data.MaxHealth; bar?.UpdateHealth(); }
            if (data.energy != data.MaxEnergy) { data.energy = data.MaxEnergy; bar?.UpdateEnergy(); }
            if (data.spirit != data.MaxSpirit) { data.spirit = data.MaxSpirit; bar?.UpdateSpirit(); }
        }

        internal static bool SetTime(float value)
        {
            if (DolocAPI.gameLoop.IsPaused || DolocAPI.gameLoop.IsGlobalPaused || Time.timeScale <= 0) return false;
            DolocAPI.timeScaleManager.SetTimeScale(value, true);
            sessionTime = value;
            return true;
        }

        internal static void Reset()
        {
            God = false;
            Speed = 1;
            float previous = sessionTime;
            sessionTime = 1;
            if (previous != 1 && Time.timeScale == previous) DolocAPI.timeScaleManager.SetTimeScale(1);
        }

        public static void LoadPrefix() => BeforeLoad?.Invoke();

        public static void MoveSpeedPostfix(BodyController __instance, ref float __result)
        {
            if (Speed != 1 && ReferenceEquals(__instance, DolocAPI.agent)) __result *= Speed;
        }

        public static bool HealthCostPrefix(ArchiveDataHandle __0, ref int __result)
        {
            if (!God || !ReferenceEquals(__0, DolocAPI.archiveHandle)) return true;
            __result = Player.MaxHealth;
            return false;
        }

        public static bool EnergyCostPrefix(ArchiveDataHandle __0, ref bool __result)
        {
            if (!God || !ReferenceEquals(__0, DolocAPI.archiveHandle)) return true;
            __result = true;
            return false;
        }

        public static bool EnergyCostNoProtectPrefix(ArchiveDataHandle __0) => !God || !ReferenceEquals(__0, DolocAPI.archiveHandle);
        public static bool SpiritTickPrefix(AgentArchiveData __instance) => !God || !ReferenceEquals(__instance, Player);
        public static void SpiritChangedPostfix(AgentArchiveData __instance)
        {
            try
            {
                if (God && ReferenceEquals(__instance, Player)) FillVitals();
            }
            catch (Exception ex)
            {
                Monitor.LogOnce("spirit-changed", "Y 在精神变化后补满状态失败：" + ex, LogLevel.Error);
            }
        }
    }
}
