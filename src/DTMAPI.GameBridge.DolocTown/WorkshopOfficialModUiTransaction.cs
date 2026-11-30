using System;
using DTMAPI.Abstractions;

namespace DTMAPI.GameBridge.DolocTown
{
    public sealed partial class DolocTownGameBridge
    {
        private object? workshopModUiInstance;
        private object? workshopModUiManager;
        private NativeWorkshopSubscriptionSnapshot? workshopModUiCloseCandidate;
        private NativeWorkshopSubscriptionSnapshot? pendingWorkshopModUiCommit;
        private long workshopModUiTransactionGeneration;
        private bool workshopModUiCloseRequested;
        private bool workshopModUiSaveObserved;
        private bool workshopModUiSaveSucceeded;

        internal void BeginOfficialModUiTransaction(object uiInstance)
        {
            workshopModUiTransactionGeneration++;
            workshopModUiInstance = uiInstance;
            workshopModUiManager = null;
            workshopModUiCloseCandidate = null;
            workshopModUiCloseRequested = false;
            workshopModUiSaveObserved = false;
            workshopModUiSaveSucceeded = false;
        }

        internal void BeginOfficialModUiClose(object uiInstance)
        {
            if (!ReferenceEquals(workshopModUiInstance, uiInstance))
                return;
            workshopModUiCloseRequested = true;
            workshopModUiCloseCandidate = null;
            workshopModUiSaveObserved = false;
            workshopModUiSaveSucceeded = false;
        }

        internal void HandleNativeModManagerReloaded(
            object modManager,
            bool requireSteamInitialized = true)
        {
            bool transactionOwned;
            bool closing;
            long generation;
            transactionOwned = workshopModUiInstance != null &&
                (workshopModUiManager == null || ReferenceEquals(workshopModUiManager, modManager));
            if (transactionOwned && workshopModUiManager == null)
                workshopModUiManager = modManager;
            closing = transactionOwned && workshopModUiCloseRequested;
            generation = workshopModUiTransactionGeneration;

            if (!transactionOwned)
            {
                CaptureNativeWorkshopSubscriptions(modManager, requireSteamInitialized);
                return;
            }

            if (!TryCaptureNativeWorkshopSubscriptionSnapshot(
                    modManager,
                    requireSteamInitialized,
                    publishUnavailableOnFailure: false,
                    out NativeWorkshopSubscriptionSnapshot? snapshot))
            {
                if (generation == workshopModUiTransactionGeneration && closing)
                    workshopModUiCloseCandidate = null;
                return;
            }

            if (generation != workshopModUiTransactionGeneration ||
                !ReferenceEquals(workshopModUiManager, modManager))
                return;

            if (closing)
                workshopModUiCloseCandidate = snapshot;
        }

        internal void ObserveOfficialModManagerSave(object modManager, bool succeeded)
        {
            if (!workshopModUiCloseRequested ||
                !ReferenceEquals(workshopModUiManager, modManager))
                return;
            workshopModUiSaveObserved = true;
            workshopModUiSaveSucceeded = succeeded;
        }

        internal void CompleteOfficialModUiClose(object uiInstance)
        {
            bool committed = false;
            bool saveObserved = false;
            bool saveSucceeded = false;
            if (!ReferenceEquals(workshopModUiInstance, uiInstance) ||
                !workshopModUiCloseRequested)
                return;

            saveObserved = workshopModUiSaveObserved;
            saveSucceeded = workshopModUiSaveSucceeded;
            if (saveObserved && saveSucceeded && workshopModUiCloseCandidate != null)
            {
                pendingWorkshopModUiCommit = workshopModUiCloseCandidate;
                committed = true;
            }

            workshopModUiInstance = null;
            workshopModUiManager = null;
            workshopModUiCloseCandidate = null;
            workshopModUiCloseRequested = false;
            workshopModUiSaveObserved = false;
            workshopModUiSaveSucceeded = false;

            if (!committed && saveObserved)
                runtime.RuntimeMonitor.Log("游戏未保存 Mod 启用列表，保留上次设置。", LogLevel.Warn);
        }

        private void ProcessPendingOfficialModUiCommit()
        {
            NativeWorkshopSubscriptionSnapshot? snapshot;
            snapshot = pendingWorkshopModUiCommit;
            pendingWorkshopModUiCommit = null;
            if (snapshot == null)
                return;

            try
            {
                PublishNativeWorkshopSubscriptionSnapshot(snapshot);
                runtime.NotifyWorkshopModListChanged();
            }
            catch (Exception ex)
            {
                runtime.Diagnostics.RecordError(
                    "DTMAPI.GameBridge",
                    "刷新已启用的 Mod 失败。",
                    ex.ToString());
            }
        }

    }
}
