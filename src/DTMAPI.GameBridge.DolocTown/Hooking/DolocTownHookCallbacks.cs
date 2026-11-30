using System;
using System.Collections.Generic;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;

namespace DTMAPI.GameBridge.DolocTown
{
    public static class DolocTownHookCallbacks
    {
        public static DtmApiRuntime? Runtime { get; set; }

        public static DolocTownGameBridge? Bridge { get; set; }
        public static void LoadGamePrefix(int index)
        {
            SafeCallback("Platform.ResetLoadObservation", () => Bridge?.ResetPlatformWorldObservation());
            SafeCallback("LoadGame.NotifyLoadGameRequested", () => Runtime?.NotifyLoadGameRequested(index));
        }

        public static void LoadGamePostfix(int index, bool __result)
        {
            SafeCallback("LoadGame.NotifyLoadGameReturned", () => Runtime?.NotifyLoadGameReturned(index, __result));
        }

        public static void NormalGameFramePostfix()
        {
            SafeCallback("Platform.ObserveNativeFrame", () => Bridge?.ObservePlatformNativeFrame());
            SafeCallback("NormalGameState.OnUpdate.NativeFrameDrain", () => Runtime?.NotifyNativeGameFrame());
        }

        public static void AfterLoadArchiveDataPostfix(bool isNewGame)
        {
            SafeCallback("SaveLoaded.NotifyGameBridgeFeatures", () => Bridge?.NotifyGameBridgeFeaturesSaveLoaded(isNewGame));
            SafeCallback("SaveLoaded.NotifyRuntime", () => Runtime?.NotifySaveLoaded(isNewGame));
        }

        public static bool SaveGamePrefix(
            int index,
            ref bool __result)
        {
            bool runtimeReady =
                Runtime?.TryNotifySaveSaving(index) ?? true;
            if (runtimeReady)
                return true;

            __result = false;
            return false;
        }

        public static void SaveGamePostfix(int index, bool __result)
        {
            if (!__result)
                return;
            SafeCallback(
                "SaveGame.NotifySaveSaved",
                () => (Runtime ?? throw new InvalidOperationException("保存完成回调尚未就绪。")).NotifySaveSaved(index));

        }

        public static void ReturnHomePrefix()
        {
            SafeCallback("Platform.ResetTitleObservation", () => Bridge?.ResetPlatformWorldObservation());
            SafeCallback("ReturnHome.NotifyRequested", () => Runtime?.NotifyReturnHomeRequested());
        }

        public static void ReturnHomePostfix()
        {
            SafeCallback("ReturnedToTitle.NotifyGameBridgeFeatures", () => Bridge?.NotifyGameBridgeFeaturesReturnedToTitle());
            SafeCallback("ReturnedToTitle.NotifyRuntime", () => Runtime?.NotifyReturnedToTitle());
        }

        public static void PlatformNewGamePrefix(int index)
        {
            SafeCallback("Platform.NewGame.Start", () => { Bridge?.ResetPlatformWorldObservation(); Runtime?.NotifyPlatformNewGameStarting(index); });
        }
        public static void PlatformNewGamePostfix() => SafeCallback("Platform.NewGame.End", () => Runtime?.NotifyPlatformNewGameCompleted());
        // Void finalizer observes failure without swallowing or replacing the native exception.
        public static void PlatformLoadFinalizer(Exception? __exception)
        {
            if (__exception != null) SafeCallback("Platform.Load.Exception", () => { Bridge?.ResetPlatformWorldObservation(); Runtime?.NotifyPlatformLoadFailure(); });
        }
        public static void PlatformWorldTransitionPrefix() => SafeCallback("Platform.World.Start", () => Bridge?.ObservePlatformWorldTransition());
        public static void PlatformRoomEnteredPostfix(object __instance) => SafeCallback("Platform.Room.Entered", () => Bridge?.ObservePlatformRoomEntered(__instance));

        public static void ReloadModsPostfix(object __instance)
        {
            SafePostfix(
                "Workshop.ModManager.ReloadMods",
                () => (Bridge ?? throw new InvalidOperationException(
                        "工坊页面回调尚未就绪。"))
                    .HandleNativeModManagerReloaded(__instance));
        }

        public static void ModUiStateRegisterPrefix(object __instance)
        {
            SafePostfix(
                "Workshop.ModUiState.Register",
                () => (Bridge ?? throw new InvalidOperationException(
                        "工坊页面回调尚未就绪。"))
                    .BeginOfficialModUiTransaction(__instance));
        }

        public static void ModUiStateHidePrefix(object __instance)
        {
            SafePostfix(
                "Workshop.ModUiState.Hide",
                () => (Bridge ?? throw new InvalidOperationException(
                        "工坊页面回调尚未就绪。"))
                    .BeginOfficialModUiClose(__instance));
        }

        public static void SaveModManagerPostfix(
            object __0,
            bool __result)
        {
            SafePostfix(
                "Workshop.DataPersistenceManager.SaveModManager",
                () => (Bridge ?? throw new InvalidOperationException(
                        "工坊页面回调尚未就绪。"))
                    .ObserveOfficialModManagerSave(__0, __result));
        }

        public static void ModUiStateCloseTransactionPostfix(
            object __instance)
        {
            SafePostfix(
                "Workshop.ModUiState.Hide.CloseTransaction",
                () => (Bridge ?? throw new InvalidOperationException(
                        "工坊页面回调尚未就绪。"))
                    .CompleteOfficialModUiClose(__instance));
        }

        private static void SafeCallback(string operation, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                RecordLifecycleCallbackFailure(operation, ex);
            }
        }

        private static void SafePostfix(string operation, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                RecordHookCallbackFailure(operation, ex);
            }
        }

        private static void RecordLifecycleCallbackFailure(string operation, Exception ex) =>
            Runtime?.Diagnostics.RecordErrorOnce("DTMAPI.GameBridge", "生命周期回调失败：" + operation, ex.ToString());

        private static void RecordHookCallbackFailure(string operation, Exception ex) =>
            Runtime?.Diagnostics.RecordErrorOnce("DTMAPI.GameBridge", "游戏回调失败：" + operation, ex.ToString());
    }
}
