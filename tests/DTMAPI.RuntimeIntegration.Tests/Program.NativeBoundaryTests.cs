#pragma warning disable CS0618 // Frozen compatibility contracts are intentionally exercised.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.BepInExBootstrap;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.GameBridge.DolocTown;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {

        private static void HookRetriesUseTheFrameClockAndClosePermanently()
        {
            double now = 10;
            var scheduler = new HookInstallScheduler(() => now);
            scheduler.StartRetry();
            now = 11;
            scheduler.PollRetry();
            Assert(!scheduler.TryConsumePending(), "No Hook retry may run before its two-second deadline.");
            now = 12;
            scheduler.PollRetry();
            scheduler.PollRetry();
            Assert(scheduler.TryConsumePending(), "A due frame schedules one retry, without a background worker or duplicate due work.");
            Assert(!scheduler.TryConsumePending(), "A pending retry is consumed once.");
            scheduler.StopRetry();
            now = 30;
            scheduler.PollRetry();
            Assert(!scheduler.TryConsumePending() && !scheduler.RetryActive, "Stopped retries cannot bleed into a later session.");
            scheduler.StartRetry();
            scheduler.Close();
            scheduler.Request();
            scheduler.StartRetry();
            now = 60;
            scheduler.PollRetry();
            Assert(!scheduler.TryConsumePending() && !scheduler.RetryActive, "A closed scheduler rejects every late request and cannot restart.");

            var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), new ConfigMenuRegistry());
            var bridge = new DolocTownGameBridge(runtime);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            foreach (string field in new[]
            {
                "saveLoadedPatched", "loadRequestedPatched", "loadReturnedPatched", "nativeGameFramePatched",
                "saveSavingPatched", "saveSavedPatched", "returnHomeRequestedPatched", "returnHomePatched",
                "workshopReloadPatched", "workshopModUiRegisterPatched", "workshopModUiHidePatched",
                "workshopModManagerSavePatched", "workshopModUiCloseTransactionPatched"
            })
                typeof(DolocTownGameBridge).GetField(field, flags)!.SetValue(bridge, true);
            var bridgeScheduler = (HookInstallScheduler)typeof(DolocTownGameBridge)
                .GetField("hookInstallScheduler", flags)!.GetValue(bridge)!;
            MethodInfo process = typeof(DolocTownGameBridge).GetMethod("ProcessPendingHookInstallRequests", flags)!;
            bridgeScheduler.StartRetry();
            bridgeScheduler.Request();
            process.Invoke(bridge, null);
            Assert(bridgeScheduler.RetryActive,
                "Installed save/frame/workshop hooks must not stop retries while platform world boundaries remain unavailable.");

            foreach (string field in new[]
            {
                "platformNewGamePrefix", "platformNewGamePostfix", "platformNewGameFinalizer", "platformLoadFinalizer",
                "platformSceneStart", "platformDungeonStart", "platformQuitRoom", "platformRoomEnterPrefix", "platformRoomEnterPostfix"
            })
                typeof(DolocTownGameBridge).GetField(field, flags)!.SetValue(bridge, true);
            bridgeScheduler.Request();
            process.Invoke(bridge, null);
            Assert(!bridgeScheduler.RetryActive, "Installing the remaining platform world boundaries completes and stops Hook retries.");
            bridgeScheduler.Close();
        }

        private static bool LatchInputSamples(IReadOnlyList<InputButtonSample> samples, int unityFrame = -1)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Type input = typeof(ReflectedUnityInput);
            if (!(bool)input.GetMethod("BeginLatchFrame", flags)!.Invoke(null, new object[] { unityFrame })!)
                return false;
            MethodInfo latch = input.GetMethod("LatchSample", flags)!;
            foreach (InputButtonSample sample in samples)
                latch.Invoke(null, new object[] { sample });
            input.GetMethod("PruneUnobservedLatchedButtons", flags)!.Invoke(null, null);
            return true;
        }

        private static void InputNativeEdgeLatchRetainsAndConsumesShortTapOnce()
        {
            ReflectedUnityInput.ClearTransientState();
            var samples = new[] { new InputButtonSample("F6", false, true, true) };
            LatchInputSamples(samples);

            InputButtonSample first = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(first.PressedEdge && first.ReleasedEdge && !first.IsDownNow, "The frame latch should retain both edges of a short tap until Core consumes it.");

            InputButtonSample consumed = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(!consumed.PressedEdge && !consumed.ReleasedEdge, "A latched edge should be consumed exactly once.");

            LatchInputSamples(samples);
            LatchInputSamples(new[] { new InputButtonSample("F7", false, false, false) });
            InputButtonSample expired = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(!expired.PressedEdge && !expired.ReleasedEdge, "A button omitted by the next watched frame should not retain a stale edge.");
            ReflectedUnityInput.ClearTransientState();
        }

        private static void InputNativeEdgeLatchRejectsDuplicateSourcesAndHeldPress()
        {
            ReflectedUnityInput.ClearTransientState();
            bool firstSource = LatchInputSamples(
                new[] { new InputButtonSample("F6", true, true, false) },
                100);
            bool duplicateSource = LatchInputSamples(
                new[] { new InputButtonSample("F6", true, true, false) },
                100);
            Assert(firstSource && !duplicateSource, "Only one input source should latch registered buttons for a Unity frame.");

            InputButtonSample first = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(first.PressedEdge && first.IsDownNow, "The first source should deliver the physical press.");

            LatchInputSamples(
                new[] { new InputButtonSample("F6", true, true, false) },
                101);
            InputButtonSample repeated = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(!repeated.PressedEdge && repeated.IsDownNow, "A repeated backend pressed flag before release must not become a second physical press.");

            LatchInputSamples(
                new[] { new InputButtonSample("F6", false, false, true) },
                102);
            InputButtonSample released = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(released.ReleasedEdge && !released.IsDownNow, "The held cycle should close on release.");

            LatchInputSamples(
                new[] { new InputButtonSample("F6", true, true, false) },
                103);
            InputButtonSample nextPress = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(nextPress.PressedEdge && nextPress.IsDownNow, "A new press after release must still dispatch normally.");
            ReflectedUnityInput.ClearTransientState();

            LatchInputSamples(new[] { new InputButtonSample("F6", true, false, false) });
            InputButtonSample firstHeld = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(firstHeld.IsDownNow && !firstHeld.PressedEdge, "First observing a held key without a native edge must not invent a press.");
            LatchInputSamples(Array.Empty<InputButtonSample>());
            LatchInputSamples(new[] { new InputButtonSample("F6", true, false, false) });
            InputButtonSample resumedHeld = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(resumedHeld.IsDownNow && !resumedHeld.PressedEdge, "Resuming a pruned held key must preserve the absence of a new edge.");
            LatchInputSamples(Array.Empty<InputButtonSample>());
            LatchInputSamples(new[] { new InputButtonSample("F6", true, true, false) });
            Assert(ReflectedUnityInput.SampleButtonCached("F6").PressedEdge, "A genuine first press after pruning must remain deliverable.");
            LatchInputSamples(new[] { new InputButtonSample("F6", false, false, false) });
            Assert(ReflectedUnityInput.SampleButtonCached("F6").ReleasedEdge, "Continuous sampled release remains inferable.");
            LatchInputSamples(new[] { new InputButtonSample("F6", true, false, false) });
            Assert(ReflectedUnityInput.SampleButtonCached("F6").PressedEdge, "Continuous sampled neutral-to-held transition remains inferable.");
            LatchInputSamples(new[] { new InputButtonSample("F6", true, true, true) });
            InputButtonSample rapid = ReflectedUnityInput.SampleButtonCached("F6");
            Assert(rapid.PressedEdge && rapid.ReleasedEdge && rapid.IsDownNow, "A real rapid release/repress retains both edges.");
            ReflectedUnityInput.ClearTransientState();
        }

        private static void TitleSettingsBoundaryClosesOnlyItsOwnedRuntimeMenu()
        {
            var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), new ConfigMenuRegistry());
            var settings = new TitleSettingsController(runtime, new ConfigMenuRegistry());

            runtime.UI.OpenCustomMenu("DTMAPI.DebugConsole");
            settings.ResetBoundary("title hidden");
            Assert(runtime.UI.IsOpen && runtime.UI.ActiveMenuId == "DTMAPI.DebugConsole", "The hidden title settings must not close another UI owner's custom runtime menu.");

            runtime.UI.Close();
            runtime.UI.SetPage(DtmOverlayPage.Config);
            settings.ResetBoundary("title hidden");
            Assert(!runtime.UI.IsOpen, "The hidden title settings must still close its own page.");
            HiddenTitleSettingsSettleAndStillProcessNewBoundaryWork();
        }

        private static void HiddenTitleSettingsSettleAndStillProcessNewBoundaryWork()
        {
            var menu = new ConfigMenuRegistry();
            var host = new FakeHost(NewTempGameDir());
            var runtime = new DtmApiRuntime(host, menu);
            var settings = new TitleSettingsController(runtime, menu);

            runtime.UI.SetUiContext("NormalGameState", false, true, "hidden title regression");
            runtime.UI.SetPage(DtmOverlayPage.Config);
            settings.Update();
            Assert(!runtime.UI.IsOpen, "Leaving title must close its owned menu.");
            int settled = settings.Revision;
            settings.Update();
            settings.Update();
            Assert(settings.Revision == settled, "Idle frames must leave the hidden page alone.");

            runtime.UI.OpenCustomMenu("DTMAPI.DebugConsole");
            settings.Update();
            Assert(runtime.UI.IsOpen && runtime.UI.ActiveMenuId == "DTMAPI.DebugConsole",
                "Another owner's menu must remain open while the title settings are idle.");
            runtime.UI.Close();
            runtime.UI.SetPage(DtmOverlayPage.Config);
            settings.Update();
            Assert(!runtime.UI.IsOpen, "A new owned menu request while already hidden must still be closed.");

            settings.RunCommand();
            settings.Update();
            Assert(!settings.CommandRunning && settings.CommandOutput.Length == 0 && settings.StatusMessage.Length == 0,
                "A command started while hidden must not leave a pending request, output or status for the next title session.");

            var manifest = new ManifestModel { Name = "Hidden draft", Author = "DTMAPI", Version = "1.0.0", UniqueID = "DTMAPI.Tests.HiddenDraft" };
            bool enabled = false;
            menu.Register(manifest, () => enabled = false, () => { });
            menu.AddBoolOption(manifest, () => "Enabled", () => "", () => enabled, value => enabled = value);
            IConfigMenuRuntime menuRuntime = menu;
            IConfigMenuPage page = menuRuntime.GetPage(manifest.UniqueID)!;
            settings.SelectConfigPage(manifest.UniqueID);
            menuRuntime.BeginEditing(manifest.UniqueID);
            Assert(page.Items[0].TrySetPendingValue("true", out _), "The test must create a real pending config draft.");
            settings.Update();
            Assert(!page.HasPendingChanges && !enabled && !runtime.UI.IsOpen,
                "A selected-page draft made while hidden must be cancelled without applying it.");
            settings.Update();

            runtime.UI.SetPage(DtmOverlayPage.Config);
            settings.ResetForSaveBoundary();
            Assert(!runtime.UI.IsOpen, "Loading a save closes the page.");
            runtime.UI.SetPage(DtmOverlayPage.Config);
            settings.ResetForTitleBoundary();
            Assert(!runtime.UI.IsOpen, "Returning to title closes the page.");
            settings.Shutdown();
            Assert(settings.InputOwnerClosed, "Shutdown must still close the title input owner.");
        }

        private static void TitleSettingsConfigListFollowsOnlyExplicitSelection()
        {
            Assert(
                !SettingsLayout.ShouldFollowConfigListSelection(
                    DtmOverlayPage.Config,
                    12,
                    "Config.Mod.01",
                    DtmOverlayPage.Config,
                    12,
                    "Config.Mod.01"),
                "An ordinary dirty render in the same Config session must not scroll the list away from where the player left it.");

            Assert(
                SettingsLayout.ShouldFollowConfigListSelection(
                    DtmOverlayPage.Config,
                    12,
                    "Config.Mod.01",
                    DtmOverlayPage.Config,
                    13,
                    "Config.Mod.01"),
                "A new overlay session must bring the selected Config Mod back into view even when its requested id did not change.");
            Assert(
                SettingsLayout.ShouldFollowConfigListSelection(
                    DtmOverlayPage.Config,
                    13,
                    "Config.Mod.01",
                    DtmOverlayPage.Config,
                    13,
                    "Config.Mod.16"),
                "A changed explicit config request must follow the requested Mod.");
        }

        private static void
            SaveSavingParticipantFailureCancelsNativeBoundary()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime =
                    new DtmApiRuntime(
                        new FakeHost(dir),
                        new ConfigMenuRegistry());
                IEventsHelper events =
                    CreateEventsProxy(
                        runtime,
                        "DTMAPI.Tests.SaveSavingFailure");
                events.Save.SaveSaving += (_, _) =>
                    throw new InvalidOperationException(
                        "prepared-sidecar-write-failed");
                runtime.Start(string.Empty);

                Assert(
                    !runtime.TryNotifySaveSaving(2),
                    "A failed SaveSaving participant must veto the native save boundary.");
                Assert(
                    runtime.Diagnostics.GetErrors().Any(
                        error =>
                            error.Owner ==
                                "DTMAPI.Tests.SaveSavingFailure" &&
                            error.Message.Contains(
                                "Save.SaveSaving",
                                StringComparison.Ordinal)),
                    "The owner whose SaveSaving preparation failed must remain visible in diagnostics.");

                MethodInfo prefix =
                    typeof(DolocTownHookCallbacks)
                        .GetMethod(
                            "SaveGamePrefix",
                            BindingFlags.Public |
                            BindingFlags.Static)
                    ?? throw new MissingMethodException(
                        "DolocTownHookCallbacks",
                        "SaveGamePrefix");
                ParameterInfo[] parameters =
                    prefix.GetParameters();
                Assert(
                    prefix.ReturnType == typeof(bool) &&
                    parameters.Length == 2 &&
                    parameters[0].ParameterType ==
                        typeof(int) &&
                    parameters[1].ParameterType ==
                        typeof(bool).MakeByRefType(),
                    "The native SaveGame prefix must be able to return false and set a false result when preparation fails.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void OfficialModUiWorkshopRefreshCommitsOnlyAfterSuccessfulCloseSave()
        {
            string gameDir = NewTempGameDir();
            string persistentRoot = Path.Combine(
                Path.GetTempPath(),
                "DTMAPI-tests-persistent",
                Guid.NewGuid().ToString("N"));
            string? previousPersistentRoot = Environment.GetEnvironmentVariable(
                "DTMAPI_DOLOC_PERSISTENT_ROOT");
            const ulong committedId = 3749000101UL;
            const ulong candidateId = 3749000102UL;
            try
            {
                Environment.SetEnvironmentVariable(
                    "DTMAPI_DOLOC_PERSISTENT_ROOT",
                    persistentRoot);

                var runtime = new DtmApiRuntime(
                    new FakeHost(gameDir),
                    new ConfigMenuRegistry());
                var bridge = new DolocTownGameBridge(runtime);
                var committedManager = new FakeNativeModManager(
                    new FakePublishedFileId(committedId),
                    Path.Combine(gameDir, committedId.ToString(CultureInfo.InvariantCulture)),
                    () => new ArrayList());
                var candidateManager = new FakeNativeModManager(
                    new FakePublishedFileId(candidateId),
                    Path.Combine(gameDir, candidateId.ToString(CultureInfo.InvariantCulture)),
                    () => new ArrayList());

                Assert(bridge.CaptureNativeWorkshopSubscriptions(
                        committedManager,
                        requireSteamInitialized: false),
                    "The official-UI transaction fixture must publish an initial committed native snapshot.");
                runtime.Start(string.Empty);
                bool HasSubscription(ulong id) => ((NativeWorkshopSubscriptionSnapshot)typeof(DtmApiRuntime)
                    .GetField("nativeWorkshopSubscriptions", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(runtime)!).TryGet(id, out _);
                Assert(HasSubscription(committedId),
                    "The initial committed Workshop source authority should be observable before opening the official UI.");

                object previewUi = new object();
                bridge.BeginOfficialModUiTransaction(previewUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                Assert(HasSubscription(committedId),
                    "Opening the official UI must stage only a preview and retain the committed source snapshot.");

                bridge.BeginOfficialModUiClose(previewUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                bridge.ObserveOfficialModManagerSave(candidateManager, succeeded: false);
                bridge.CompleteOfficialModUiClose(previewUi);
                bridge.Update();
                Assert(HasSubscription(committedId),
                    "A failed native SaveModManager result must discard the close candidate without refreshing DTMAPI.");

                object mismatchedUi = new object();
                bridge.BeginOfficialModUiTransaction(mismatchedUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                bridge.BeginOfficialModUiClose(mismatchedUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                bridge.ObserveOfficialModManagerSave(committedManager, succeeded: true);
                bridge.CompleteOfficialModUiClose(mismatchedUi);
                bridge.Update();
                Assert(HasSubscription(committedId),
                    "A successful save for a different ModManager instance must not authorize the official UI candidate.");

                object committedUi = new object();
                bridge.BeginOfficialModUiTransaction(committedUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                bridge.BeginOfficialModUiClose(committedUi);
                bridge.HandleNativeModManagerReloaded(
                    candidateManager,
                    requireSteamInitialized: false);
                bridge.ObserveOfficialModManagerSave(candidateManager, succeeded: true);
                bridge.CompleteOfficialModUiClose(committedUi);
                Assert(HasSubscription(committedId),
                    "A successful close must defer publication until the next GameBridge frame.");

                bridge.Update();
                Assert(HasSubscription(candidateId) &&
                    !HasSubscription(committedId),
                    "The next GameBridge frame must publish exactly the successful close candidate.");
                runtime.NotifyRuntimeShutdown();
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    "DTMAPI_DOLOC_PERSISTENT_ROOT",
                    previousPersistentRoot);
            }
        }

        private static void NativeWorkshopOptionalInfoFailureRetainsRequiredAuthorityWithoutInventingEnablement()
        {
            string? previousPersistentRoot = Environment.GetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT");
            try
            {
                const ulong failingWorkshopId = 3749000025UL;
                string failingGameDir = NewTempGameDir();
                string failingPersistentRoot = Path.Combine(Path.GetTempPath(), "DTMAPI-tests-persistent", Guid.NewGuid().ToString("N"));
                string failingUniqueId = "Yuuka.DTMAPI.NativeInfoFailure";
                string failingWorkshopRoot = Path.Combine(failingGameDir, "steamapps", "workshop", "content", "2285550", failingWorkshopId.ToString(CultureInfo.InvariantCulture));
                WriteSourceAuthorityContentPack(failingWorkshopRoot, failingUniqueId, "Optional native-info failure");
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", failingPersistentRoot);
                WriteOfficialModInfos(failingPersistentRoot, new OfficialModInfoTestEntry("Workshop." + failingWorkshopId.ToString(CultureInfo.InvariantCulture), true, "Workshop"));

                var failingRuntime = new DtmApiRuntime(new FakeHost(failingGameDir), new ConfigMenuRegistry());
                var failingBridge = new DolocTownGameBridge(failingRuntime);
                var failingManager = new FakeNativeModManager(
                    new FakePublishedFileId(failingWorkshopId),
                    failingWorkshopRoot,
                    () => throw new NullReferenceException("unit-native-info-not-ready"));
                Assert(failingBridge.CaptureNativeWorkshopSubscriptions(failingManager, requireSteamInitialized: false),
                    "Optional GetAllValidModInfos failure must not discard subscribed ID and exact install-root authority.");
                failingRuntime.Start(string.Empty);
                DiscoveredMod failingSelected = failingRuntime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == failingUniqueId);
                Assert(failingSelected.NativeSubscriptionVerified && failingSelected.OfficialEnabled,
                    "Verified subscription/root should retain the official enabled state when optional native-info enrichment fails.");
                failingRuntime.NotifyRuntimeShutdown();

                WriteOfficialModInfos(failingPersistentRoot, new OfficialModInfoTestEntry("Workshop." + failingWorkshopId.ToString(CultureInfo.InvariantCulture), false, "Workshop"));
                var disabledRuntime = new DtmApiRuntime(new FakeHost(failingGameDir), new ConfigMenuRegistry());
                var disabledBridge = new DolocTownGameBridge(disabledRuntime);
                Assert(disabledBridge.CaptureNativeWorkshopSubscriptions(failingManager, requireSteamInitialized: false),
                    "The required snapshot should remain capturable for an officially disabled row.");
                disabledRuntime.Start(string.Empty);
                DiscoveredMod disabledSelected = disabledRuntime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == failingUniqueId);
                Assert(disabledSelected.NativeSubscriptionVerified && !disabledSelected.OfficialEnabled,
                    "Unknown optional native enablement must never be invented as true over an official disabled state.");
                disabledRuntime.NotifyRuntimeShutdown();

                const ulong emptyWorkshopId = 3749000026UL;
                string emptyGameDir = NewTempGameDir();
                string emptyPersistentRoot = Path.Combine(Path.GetTempPath(), "DTMAPI-tests-persistent", Guid.NewGuid().ToString("N"));
                string emptyUniqueId = "Yuuka.DTMAPI.NativeInfoEmpty";
                string emptyWorkshopRoot = Path.Combine(emptyGameDir, "steamapps", "workshop", "content", "2285550", emptyWorkshopId.ToString(CultureInfo.InvariantCulture));
                WriteSourceAuthorityContentPack(emptyWorkshopRoot, emptyUniqueId, "Successful empty native-info snapshot");
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", emptyPersistentRoot);
                WriteOfficialModInfos(emptyPersistentRoot, new OfficialModInfoTestEntry("Workshop." + emptyWorkshopId.ToString(CultureInfo.InvariantCulture), true, "Workshop"));
                var emptyRuntime = new DtmApiRuntime(new FakeHost(emptyGameDir), new ConfigMenuRegistry());
                var emptyBridge = new DolocTownGameBridge(emptyRuntime);
                var emptyManager = new FakeNativeModManager(new FakePublishedFileId(emptyWorkshopId), emptyWorkshopRoot, () => new ArrayList());
                Assert(emptyBridge.CaptureNativeWorkshopSubscriptions(emptyManager, requireSteamInitialized: false), "A successful empty native-info snapshot should retain required subscription authority.");
                emptyRuntime.Start(string.Empty);
                DiscoveredMod emptySelected = emptyRuntime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == emptyUniqueId);
                Assert(emptySelected.NativeSubscriptionVerified && !emptySelected.OfficialEnabled,
                    "A successful native-info call with no matching valid row must remain fail-closed instead of using the partial-failure fallback.");
                emptyRuntime.NotifyRuntimeShutdown();

                const ulong nullRowWorkshopId = 3749000027UL;
                string nullRowGameDir = NewTempGameDir();
                string nullRowPersistentRoot = Path.Combine(Path.GetTempPath(), "DTMAPI-tests-persistent", Guid.NewGuid().ToString("N"));
                string nullRowUniqueId = "Yuuka.DTMAPI.NativeInfoNullRow";
                string nullRowWorkshopRoot = Path.Combine(nullRowGameDir, "steamapps", "workshop", "content", "2285550", nullRowWorkshopId.ToString(CultureInfo.InvariantCulture));
                WriteSourceAuthorityContentPack(nullRowWorkshopRoot, nullRowUniqueId, "Null native-info row");
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", nullRowPersistentRoot);
                WriteOfficialModInfos(nullRowPersistentRoot, new OfficialModInfoTestEntry("Workshop." + nullRowWorkshopId.ToString(CultureInfo.InvariantCulture), false, "Workshop"));
                var nullRowRuntime = new DtmApiRuntime(new FakeHost(nullRowGameDir), new ConfigMenuRegistry());
                var nullRowBridge = new DolocTownGameBridge(nullRowRuntime);
                var nullRowManager = new FakeNativeModManager(
                    new FakePublishedFileId(nullRowWorkshopId),
                    nullRowWorkshopRoot,
                    () => new ArrayList
                    {
                        null,
                        new FakeNativeModInfo("Workshop." + nullRowWorkshopId.ToString(CultureInfo.InvariantCulture), true, 23, nullRowWorkshopId, nullRowWorkshopRoot)
                    });
                Assert(nullRowBridge.CaptureNativeWorkshopSubscriptions(nullRowManager, requireSteamInitialized: false), "Null optional native-info rows should be skipped without poisoning later valid rows.");
                nullRowRuntime.Start(string.Empty);
                DiscoveredMod nullRowSelected = nullRowRuntime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == nullRowUniqueId);
                Assert(nullRowSelected.NativeSubscriptionVerified && nullRowSelected.OfficialEnabled,
                    "A later valid native row should supersede stale official disablement after a null row is skipped.");
                Assert(nullRowSelected.OfficialPriority == 23, "The later native row supplies the load order.");
                nullRowRuntime.NotifyRuntimeShutdown();
            }
            finally
            {
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", previousPersistentRoot);
            }
        }

        private static void NativeWorkshopBridgeUsesCurrentModManagerStateInsteadOfStaleEnablementFile()
        {
            string gameDir = NewTempGameDir();
            string persistentRoot = Path.Combine(Path.GetTempPath(), "DTMAPI-tests-persistent", Guid.NewGuid().ToString("N"));
            const string uniqueId = "Yuuka.DTMAPI.NativeSnapshot";
            const ulong workshopId = 3749000021UL;
            string workshopRoot = Path.Combine(gameDir, "steamapps", "workshop", "content", "2285550", workshopId.ToString(CultureInfo.InvariantCulture));
            WriteSourceAuthorityContentPack(workshopRoot, uniqueId, "Native snapshot source");

            string? previousPersistentRoot = Environment.GetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", persistentRoot);
                WriteOfficialModInfos(
                    persistentRoot,
                    new OfficialModInfoTestEntry("Workshop." + workshopId.ToString(CultureInfo.InvariantCulture), false, "Workshop"));

                var runtime = new DtmApiRuntime(new FakeHost(gameDir), new ConfigMenuRegistry());
                var bridge = new DolocTownGameBridge(runtime);
                var modManager = new FakeNativeModManager(
                    new FakePublishedFileId(workshopId),
                    workshopRoot,
                    new FakeNativeModInfo(
                        "Workshop." + workshopId.ToString(CultureInfo.InvariantCulture),
                        enabled: true,
                        priority: 17,
                        workshopId,
                        workshopRoot));

                Assert(bridge.CaptureNativeWorkshopSubscriptions(modManager, requireSteamInitialized: false), "GameBridge should capture a supplied current ModManager snapshot.");
                runtime.Start(string.Empty);
                DiscoveredMod selected = runtime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == uniqueId);
                Assert(selected.Source == "Workshop" && selected.NativeSubscriptionVerified && selected.OfficialEnabled, "Current ModManager enabled state should supersede a stale disabled mod_infos.json row.");

                Assert(selected.OfficialPriority == 17, "Current ModManager priority should supersede the saved value.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", previousPersistentRoot);
            }
        }

        private static void NativeWorkshopSubscriptionWithoutInstalledRootDoesNotAuthorizeRawDirectory()
        {
            string gameDir = NewTempGameDir();
            string persistentRoot = Path.Combine(Path.GetTempPath(), "DTMAPI-tests-persistent", Guid.NewGuid().ToString("N"));
            const string uniqueId = "Yuuka.DTMAPI.UninstalledWorkshop";
            const ulong workshopId = 3749000024UL;
            string rawWorkshopRoot = Path.Combine(gameDir, "steamapps", "workshop", "content", "2285550", workshopId.ToString(CultureInfo.InvariantCulture));
            WriteSourceAuthorityContentPack(rawWorkshopRoot, uniqueId, "Raw numeric Workshop directory");

            string? previousPersistentRoot = Environment.GetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", persistentRoot);
                WriteOfficialModInfos(
                    persistentRoot,
                    new OfficialModInfoTestEntry("Workshop." + workshopId.ToString(CultureInfo.InvariantCulture), true, "Workshop"));

                var runtime = new DtmApiRuntime(new FakeHost(gameDir), new ConfigMenuRegistry());
                var bridge = new DolocTownGameBridge(runtime);
                var modManager = new FakeNativeModManager(
                    new FakePublishedFileId(workshopId),
                    installPath: string.Empty,
                    nativeInfo: new FakeNativeModInfo(
                        "Workshop." + workshopId.ToString(CultureInfo.InvariantCulture),
                        enabled: true,
                        priority: -1,
                        workshopId,
                        rootPath: string.Empty));

                Assert(bridge.CaptureNativeWorkshopSubscriptions(modManager, requireSteamInitialized: false), "The native snapshot should retain subscribed-known evidence even when no installed root is available.");
                runtime.Start(string.Empty);
                Assert(!runtime.DiscoveredMods.Any(mod => mod.Manifest.UniqueID == uniqueId), "A subscribed ID without a native installed root must not authorize a stale numeric Workshop directory.");
                runtime.NotifyRuntimeShutdown();
            }
            finally
            {
                Environment.SetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT", previousPersistentRoot);
            }
        }

        private static void HookCallbackSafeFallbacksReturnFallbacksAndRecordDiagnostics()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                Type callbacks = typeof(DolocTownHookCallbacks);
                callbacks.GetProperty(nameof(DolocTownHookCallbacks.Runtime))!.SetValue(null, runtime);
                callbacks.GetProperty(nameof(DolocTownHookCallbacks.Bridge))!.SetValue(null, null);

                for (int i = 0; i < 6; i++)
                    DolocTownHookCallbacks.ModUiStateCloseTransactionPostfix(new object());
                Assert(runtime.Diagnostics.GetErrors().Count(e => e.Owner == "DTMAPI.GameBridge") == 1,
                    "Repeated failures of the same game callback produce one diagnostic.");
            }
            finally
            {
                DolocTownHookCallbacks.Runtime = null;
                DolocTownHookCallbacks.Bridge = null;
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void ItemDisplayNameApiReadsCurrentNativeTitles()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), new ConfigMenuRegistry());
                var service = new ItemDisplayNameService(runtime);
                DolocAPI.ItemTitles = new Dictionary<string, NativeItemTitle>(StringComparer.Ordinal)
                {
                    ["fish"] = new NativeItemTitle { Title = "鱼" }
                };
                Assert(service.TryGetDisplayName("fish", out string first) && first == "鱼",
                    "The API reads the current native item title.");
                DolocAPI.ItemTitles["fish"].Title = "Fish";
                Assert(service.TryGetDisplayName("fish", out string translated) && translated == "Fish",
                    "Language or table changes are visible on the next query without a lifecycle notification.");
                Assert(!service.TryGetDisplayName("FISH", out _) && !service.TryGetDisplayName(" fish ", out _),
                    "Item ids retain the native exact-key semantics.");
                Assert(!service.TryGetDisplayName("missing", out string missing) && missing.Length == 0,
                    "An unknown item allows the caller to use its fallback.");
                DolocAPI.ItemTitles["missing"] = new NativeItemTitle { Title = "New item" };
                Assert(service.TryGetDisplayName("missing", out string added) && added == "New item",
                    "A newly available native item is read after an earlier failed lookup.");
                DolocAPI.ItemTitles = null;
                Assert(!service.TryGetDisplayName("fish", out string unavailable) && unavailable.Length == 0,
                    "Unavailable native tables allow the caller to use its fallback.");
                DolocAPI.ItemTitles = new Dictionary<string, NativeItemTitle>(StringComparer.Ordinal)
                {
                    ["fish"] = new NativeItemTitle { Title = "Fresh native table" }
                };
                Assert(service.TryGetDisplayName("fish", out string refreshed) && refreshed == "Fresh native table",
                    "A rebuilt native table is queried without retaining the previous title.");

                Exception? offThreadFailure = null;
                var thread = new Thread(() =>
                {
                    try { service.TryGetDisplayName("fish", out _); }
                    catch (Exception ex) { offThreadFailure = ex; }
                });
                thread.Start();
                Assert(thread.Join(TimeSpan.FromSeconds(5)) && offThreadFailure is InvalidOperationException,
                    "Native title queries still require the Runtime/main thread.");
            }
            finally
            {
                DolocAPI.ItemTitles = null;
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void GameBridgeFeatureFailureIsRecordedWithoutStoppingOtherFeatures()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                var runtime = new DtmApiRuntime(new FakeHost(NewTempGameDir()), new ConfigMenuRegistry());
                var bridge = new DolocTownGameBridge(runtime);
                var failing = new ItemDisplayNameFeature(runtime);
                var other = new ItemDisplayNameFeature(runtime);
                var features = (List<IGameBridgeFeature>)typeof(DolocTownGameBridge).GetField("features", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bridge)!;
                features.Clear();
                features.Add(failing);
                features.Add(other);
                MethodInfo dispatchAll = typeof(DolocTownGameBridge).GetMethod("DispatchGameBridgeFeatures", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var reached = new List<IGameBridgeFeature>();
                Action<IGameBridgeFeature> action = feature =>
                {
                    if (feature == failing) throw new InvalidOperationException("feature-registration-boom");
                    reached.Add(feature);
                };

                for (int i = 0; i < 2; i++)
                    dispatchAll.Invoke(bridge, new object[] { "RegisterApis", action });

                Assert(reached.Count == 2 && reached.All(feature => feature == other),
                    "A failing built-in feature must not stop the next feature from running.");
                DtmErrorInfo[] errors = runtime.Diagnostics.GetErrors().Where(e => e.Owner == "DTMAPI.GameBridge.Feature." + failing.Id).ToArray();
                Assert(errors.Length == 1 && errors[0].Details.Contains("feature-registration-boom", StringComparison.Ordinal),
                    "Repeated feature failures retain the first exception.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void HarmonyTargetSignatureSelectsExactOverload()
        {
            string dir = NewTempGameDir();
            var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
            var patcher = new HarmonyPatcher(runtime);
            string targetTypeName = typeof(HarmonySignatureProbe).AssemblyQualifiedName ?? throw new InvalidOperationException("Probe type should have an assembly-qualified name.");

            MethodInfo? loose = patcher.ResolveMethod(targetTypeName, nameof(HarmonySignatureProbe.Overload), 1);
            Assert(loose != null && loose.GetParameters().Length == 1, "Loose Harmony target lookup should keep the old parameter-count behavior.");

            MethodInfo? intOverload = patcher.ResolveMethod(
                targetTypeName,
                nameof(HarmonySignatureProbe.Overload),
                HarmonyTargetSignature.Exact(typeof(HarmonySignatureProbe), typeof(int), typeof(int)));
            Assert(intOverload != null && intOverload.ReturnType == typeof(int) && intOverload.GetParameters()[0].ParameterType == typeof(int), "Exact Harmony signature should select the int overload.");

            MethodInfo? stringOverload = patcher.ResolveMethod(
                targetTypeName,
                nameof(HarmonySignatureProbe.Overload),
                HarmonyTargetSignature.Exact(typeof(HarmonySignatureProbe), typeof(string), typeof(string)));
            Assert(stringOverload != null && stringOverload.ReturnType == typeof(string) && stringOverload.GetParameters()[0].ParameterType == typeof(string), "Exact Harmony signature should select the string overload.");

            MethodInfo? typeNameOverload = patcher.ResolveMethod(
                targetTypeName,
                nameof(HarmonySignatureProbe.Overload),
                HarmonyTargetSignature.Exact(
                    typeof(HarmonySignatureProbe).FullName ?? string.Empty,
                    typeof(string).FullName ?? string.Empty,
                    typeof(string).FullName ?? string.Empty));
            Assert(typeNameOverload == stringOverload, "Harmony signature matching should support runtime type-name signatures for game types.");

            MethodInfo? wrongReturn = patcher.ResolveMethod(
                targetTypeName,
                nameof(HarmonySignatureProbe.Overload),
                new HarmonyTargetSignature(returnType: typeof(bool), parameterTypes: new[] { typeof(int) }));
            Assert(wrongReturn == null, "Harmony signature matching should reject the right parameter list with the wrong return type.");

            MethodInfo? wrongDeclaringType = patcher.ResolveMethod(
                targetTypeName,
                nameof(HarmonySignatureProbe.Overload),
                HarmonyTargetSignature.Exact(typeof(string), typeof(int), typeof(int)));
            Assert(wrongDeclaringType == null, "Harmony signature matching should reject the right shape on the wrong declaring type.");
        }

        private readonly struct FakePublishedFileId
        {
            public FakePublishedFileId(ulong value)
            {
                m_PublishedFileId = value;
            }

#pragma warning disable IDE1006
            public readonly ulong m_PublishedFileId;
#pragma warning restore IDE1006
        }

        private sealed class FakeNativeModManager
        {
            private readonly FakePublishedFileId publishedFileId;
            private readonly string installPath;
            private readonly Func<IEnumerable> nativeInfoFactory;

            public FakeNativeModManager(FakePublishedFileId publishedFileId, string installPath, FakeNativeModInfo nativeInfo)
                : this(publishedFileId, installPath, () => new ArrayList { nativeInfo })
            {
            }

            public FakeNativeModManager(FakePublishedFileId publishedFileId, string installPath, Func<IEnumerable> nativeInfoFactory)
            {
                this.publishedFileId = publishedFileId;
                this.installPath = installPath;
                this.nativeInfoFactory = nativeInfoFactory;
            }

            public List<FakePublishedFileId> GetSubscribedMods() => new List<FakePublishedFileId> { publishedFileId };

            public bool GetSubscribedModDirectory(FakePublishedFileId id, out string directory)
            {
                directory = id.m_PublishedFileId == publishedFileId.m_PublishedFileId ? installPath : string.Empty;
                return directory.Length > 0;
            }

            public IEnumerable GetAllValidModInfos() => nativeInfoFactory();
        }

        private enum FakeNativeModSource
        {
            Workshop
        }

        private sealed class FakeNativeModInfo
        {
            public FakeNativeModInfo(string id, bool enabled, int priority, ulong workshopId, string rootPath)
            {
                this.id = id;
                this.enabled = enabled;
                this.priority = priority;
                this.workshopId = workshopId;
                this.rootPath = rootPath;
            }

#pragma warning disable IDE1006
            public readonly string id;
            public readonly bool enabled;
            public readonly int priority;
            public readonly FakeNativeModSource source = FakeNativeModSource.Workshop;
            public ulong workshopId { get; }
            public string rootPath { get; }
#pragma warning restore IDE1006
        }

        private static void SetPrivateProperty(object target, string propertyName, object? value)
        {
            PropertyInfo property = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Expected property '" + propertyName + "' on " + target.GetType().FullName + ".");
            property.SetValue(target, value);
        }

        private sealed class HarmonySignatureProbe
        {
            public int Overload(int value) => value;

            public string Overload(string value) => value;

            public int Overload(int value, string suffix) => value;
        }
    }
}

public sealed class NativeItemTitle
{
    public string Title { get; set; } = string.Empty;
}

public static partial class DolocAPI
{
    public static Dictionary<string, NativeItemTitle>? ItemTitles;
    public static bool QueryItemProto(string id, out NativeItemTitle? item)
    {
        item = null;
        return ItemTitles != null && ItemTitles.TryGetValue(id, out item);
    }
}

