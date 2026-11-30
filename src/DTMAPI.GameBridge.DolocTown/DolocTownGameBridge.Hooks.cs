using System;
using System.Linq;
using System.Reflection;

namespace DTMAPI.GameBridge.DolocTown
{
    public sealed partial class DolocTownGameBridge
    {
        private void InstallHarmonyHooks()
        {
            if (shutdownCleanupRan) return;
            patcher ??= new HarmonyPatcher(runtime);
            if (!saveLoadedPatched && !saveLoadedEventSubscribed)
            {
                saveLoadedEventSubscribed = TrySubscribeSaveLoadedUnityEvent(patcher);
                if (!saveLoadedEventSubscribed)
                    saveLoadedPatched = patcher.TryPatchPostfix("DolocAPI, Assembly-CSharp", "AfterLoadArchiveData", typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.AfterLoadArchiveDataPostfix), BindingFlags.Public | BindingFlags.Static));

                string source = saveLoadedEventSubscribed ? "UnityEvent: DolocAPI.OnAfterLoadArchiveData" : "Harmony Postfix: DolocAPI.AfterLoadArchiveData";
                patcher.LogInstall("Save.SaveLoaded", IsSaveLoadedHookReady, source);
            }

            if (!loadRequestedPatched)
            {
                MethodInfo? loadGamePrefix = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.LoadGamePrefix), BindingFlags.Public | BindingFlags.Static);
                var loadGameSignature = new HarmonyTargetSignature(returnType: typeof(bool), parameterTypes: new[] { typeof(int) });
                loadRequestedPatched =
                    patcher.TryPatchPrefix("DolocAPI, Assembly-CSharp", "LoadGame", loadGamePrefix, loadGameSignature) ||
                    patcher.TryPatchPrefix("DolocTown.GameData.DataPersistenceManager, Assembly-CSharp", "LoadGame", loadGamePrefix, loadGameSignature);
                patcher.LogInstall("Save.LoadGameRequested", loadRequestedPatched, "Harmony Prefix: LoadGame");
            }

            if (loadRequestedPatched && !loadReturnedPatched)
            {
                MethodInfo? loadGamePostfix = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.LoadGamePostfix), BindingFlags.Public | BindingFlags.Static);
                var loadGameSignature = new HarmonyTargetSignature(returnType: typeof(bool), parameterTypes: new[] { typeof(int) });
                loadReturnedPatched =
                    patcher.TryPatchPostfix("DolocAPI, Assembly-CSharp", "LoadGame", loadGamePostfix, loadGameSignature) ||
                    patcher.TryPatchPostfix("DolocTown.GameData.DataPersistenceManager, Assembly-CSharp", "LoadGame", loadGamePostfix, loadGameSignature);
                patcher.LogInstall("Save.LoadGameReturned", loadReturnedPatched, "Harmony Postfix: LoadGame");
            }

            if (!nativeGameFramePatched)
            {
                MethodInfo? nativeFramePostfix = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.NormalGameFramePostfix), BindingFlags.Public | BindingFlags.Static);
                nativeGameFramePatched = patcher.TryPatchPostfix(
                    "DolocTown.NormalGameState, Assembly-CSharp",
                    "OnUpdate",
                    nativeFramePostfix,
                    new HarmonyTargetSignature(returnType: typeof(void), parameterTypes: new[] { typeof(float) }));
                patcher.LogInstall("GameLoop.NativeFrameDrain", nativeGameFramePatched, "Harmony Postfix: NormalGameState.OnUpdate(float)");
            }

            if (!saveSavingPatched)
            {
                MethodInfo? saveGamePrefix = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.SaveGamePrefix), BindingFlags.Public | BindingFlags.Static);
                var saveGameSignature = new HarmonyTargetSignature(returnType: typeof(bool), parameterTypes: new[] { typeof(int) });
                saveSavingPatched =
                    patcher.TryPatchPrefix("DolocAPI, Assembly-CSharp", "SaveGame", saveGamePrefix, saveGameSignature) ||
                    patcher.TryPatchPrefix("DolocTown.GameData.DataPersistenceManager, Assembly-CSharp", "SaveGame", saveGamePrefix, saveGameSignature);
                patcher.LogInstall("Save.SaveSaving", saveSavingPatched, "Harmony Prefix: SaveGame");
            }

            if (!saveSavedPatched)
            {
                MethodInfo? saveGamePostfix = typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.SaveGamePostfix), BindingFlags.Public | BindingFlags.Static);
                var saveGameSignature = new HarmonyTargetSignature(returnType: typeof(bool), parameterTypes: new[] { typeof(int) });
                saveSavedPatched =
                    patcher.TryPatchPostfix("DolocAPI, Assembly-CSharp", "SaveGame", saveGamePostfix, saveGameSignature) ||
                    patcher.TryPatchPostfix("DolocTown.GameData.DataPersistenceManager, Assembly-CSharp", "SaveGame", saveGamePostfix, saveGameSignature);
                patcher.LogInstall("Save.SaveSaved", saveSavedPatched, "Harmony Postfix: SaveGame");
            }

            if (!returnHomeRequestedPatched)
            {
                returnHomeRequestedPatched = patcher.TryPatchPrefix("DolocAPI, Assembly-CSharp", "ReturnHome", typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ReturnHomePrefix), BindingFlags.Public | BindingFlags.Static), 1);
                patcher.LogInstall("GameLoop.ReturnHomeRequested", returnHomeRequestedPatched, "Harmony Prefix: DolocAPI.ReturnHome");
            }

            if (!returnHomePatched)
            {
                returnHomePatched = patcher.TryPatchPostfix("DolocAPI, Assembly-CSharp", "ReturnHome", typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ReturnHomePostfix), BindingFlags.Public | BindingFlags.Static), 1);
                patcher.LogInstall("GameLoop.ReturnedToTitle", returnHomePatched, "Harmony Postfix: DolocAPI.ReturnHome");
            }

            InstallPlatformContextHooks(patcher);

            if (!workshopReloadPatched)
            {
                workshopReloadPatched = patcher.TryPatchPostfix(
                    "DolocTown.Config.ModManager, Assembly-CSharp",
                    "ReloadMods",
                    typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ReloadModsPostfix), BindingFlags.Public | BindingFlags.Static),
                    HarmonyTargetSignature.Exact("DolocTown.Config.ModManager", "System.Void"));
            }
            if (!workshopModUiRegisterPatched)
            {
                workshopModUiRegisterPatched = patcher.TryPatchPrefix(
                    "DolocTown.ModUiState, Assembly-CSharp",
                    "Register",
                    typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ModUiStateRegisterPrefix), BindingFlags.Public | BindingFlags.Static),
                    HarmonyTargetSignature.Exact("DolocTown.ModUiState", "System.Void"));
            }
            if (!workshopModUiHidePatched)
            {
                workshopModUiHidePatched = patcher.TryPatchPrefix(
                    "DolocTown.ModUiState, Assembly-CSharp",
                    "Hide",
                    typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ModUiStateHidePrefix), BindingFlags.Public | BindingFlags.Static),
                    HarmonyTargetSignature.Exact("DolocTown.ModUiState", "System.Void"));
            }
            if (!workshopModManagerSavePatched)
            {
                workshopModManagerSavePatched = patcher.TryPatchPostfix(
                    "DolocTown.GameData.DataPersistenceManager, Assembly-CSharp",
                    "SaveModManager",
                    typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.SaveModManagerPostfix), BindingFlags.Public | BindingFlags.Static),
                    HarmonyTargetSignature.Exact(
                        "DolocTown.GameData.DataPersistenceManager",
                        "System.Boolean",
                        "DolocTown.Config.ModManager"));
            }
            if (!workshopModUiCloseTransactionPatched)
            {
                workshopModUiCloseTransactionPatched = patcher.TryPatchPostfix(
                    "DolocTown.ModUiState, Assembly-CSharp",
                    "<Hide>b__27_1",
                    typeof(DolocTownHookCallbacks).GetMethod(nameof(DolocTownHookCallbacks.ModUiStateCloseTransactionPostfix), BindingFlags.Public | BindingFlags.Static),
                    HarmonyTargetSignature.Exact("DolocTown.ModUiState", "System.Void"));
            }
            bool workshopCommitReady = IsWorkshopCommitHookReady;
            patcher.LogInstall("Workshop.ModUiCommit", workshopCommitReady, "ModUiState Register/Hide/close, ModManager.ReloadMods, DataPersistenceManager.SaveModManager");

            if (!hookResolutionDiagnosticLogged && !AllHookTargetsReady && (DateTimeOffset.Now - initializedAt).TotalSeconds >= 4)
            {
                hookResolutionDiagnosticLogged = true;
                runtime.RuntimeMonitor.Log("找不到游戏补丁目标：" + Environment.NewLine + patcher.BuildTypeResolutionReport(
                    "DolocAPI, Assembly-CSharp",
                    "DolocTown.HomePageUiState, Assembly-CSharp",
                    "DolocTown.GameData.DataPersistenceManager, Assembly-CSharp",
                    "DolocTown.Config.ModManager, Assembly-CSharp",
                    "HarmonyLib.Harmony, 0Harmony"));
            }

        }

        private void ProcessPendingHookInstallRequests()
        {
            hookInstallScheduler.PollRetry();
            if (!hookInstallScheduler.TryConsumePending())
                return;

            InstallHarmonyHooks();
            if (CoreHookTargetsReady)
                hookInstallScheduler.StopRetry();
        }

        public void Shutdown()
        {
            if (shutdownCleanupRan)
                return;
            shutdownCleanupRan = true;
            hookInstallScheduler.Close();

            void Release(string operation, Action action)
            {
                try { action(); }
                catch (Exception ex)
                {
                    runtime.Diagnostics.RecordError("DTMAPI.GameBridge", "退出时清理失败：" + operation, ex.ToString());
                }
            }
            Release("恢复音频设置", () => { audioStartupPolicies?.Dispose(); audioStartupPolicies = null; });

            Release("取消订阅存档加载事件", UnsubscribeSaveLoadedUnityEvent);

            if (ReferenceEquals(DolocTownHookCallbacks.Bridge, this))
                DolocTownHookCallbacks.Bridge = null;
            if (ReferenceEquals(DolocTownHookCallbacks.Runtime, runtime))
                DolocTownHookCallbacks.Runtime = null;
            HarmonyPatcher.ClearStaticCallbacks();
        }

        private bool CoreHookTargetsReady =>
            IsSaveLoadedHookReady &&
             loadRequestedPatched &&
             loadReturnedPatched &&
             nativeGameFramePatched &&
             saveSavingPatched &&
             saveSavedPatched &&
             returnHomeRequestedPatched &&
             returnHomePatched &&
             IsWorkshopCommitHookReady &&
             PlatformContextHooksReady;

        private bool IsSaveLoadedHookReady => saveLoadedPatched || saveLoadedEventSubscribed;

        private bool IsWorkshopCommitHookReady =>
            workshopReloadPatched &&
            workshopModUiRegisterPatched &&
            workshopModUiHidePatched &&
            workshopModManagerSavePatched &&
            workshopModUiCloseTransactionPatched;

        private bool AllHookTargetsReady => CoreHookTargetsReady;
    }
}
