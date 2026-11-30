#pragma warning disable CS0618 // Frozen compatibility contracts are intentionally exercised.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        internal const string AtomicCheckpointParticipantProviderId = RuntimeCodeModProbeContracts.AtomicCheckpointParticipantProviderId;

        private static void RuntimeApiRegistrationIsAtomicAndDynamicProviderReserved()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                const string providerId = "DTMAPI.Tests.DynamicProcessProvider";
                const string consumerId = "DTMAPI.Tests.DynamicProcessConsumer";
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                var canonical = new ManifestModel
                {
                    Name = "Dynamic Process Provider",
                    Author = "DTMAPI",
                    Version = "1.2.3",
                    UniqueID = providerId,
                    Type = "RuntimeApi"
                };
                var original = new UnitProbeApi("original");
                runtime.RegisterRuntimeApi<IUnitProbeApi>(canonical, original);

                AssertThrows(
                    () => runtime.RegisterRuntimeApi<IUnitProbeApi>(canonical, new UnitProbeApi("replacement")),
                    "A duplicate process-lifetime owner/contract registration must throw.");
                Assert(ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(providerId), original) && ReferenceEquals(runtime.ModRegistry.Get(providerId), canonical), "Duplicate runtime API failure must preserve the original API object and canonical manifest instance.");

                var conflicting = new ManifestModel
                {
                    Name = "Conflicting Dynamic Provider",
                    Author = "Other",
                    Version = "9.9.9",
                    UniqueID = providerId,
                    Type = "RuntimeApi"
                };
                AssertThrows(
                    () => runtime.RegisterRuntimeApi<ISecondProbeApi>(conflicting, new DualProbeApi("conflicting")),
                    "A different canonical manifest for the same process owner must fail before publishing another contract.");
                Assert(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId) == null &&
                    ReferenceEquals(runtime.ModRegistry.Get(providerId), canonical) &&
                    runtime.ModRegistry.Get(providerId)?.Name == "Dynamic Process Provider" &&
                    runtime.ModRegistry.Get(providerId)?.Version == "1.2.3",
                    "Conflicting runtime manifest failure must be atomic and leave the canonical provider unchanged.");

                var dual = new DualProbeApi("second-contract");
                runtime.RegisterRuntimeApi<ISecondProbeApi>(canonical, dual);
                Assert(ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(providerId), original) && ReferenceEquals(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId), dual), "One canonical process owner may register distinct API contracts without replacing earlier contracts.");

                WriteAtomicProbePackage(dir, providerId, string.Empty);
                WriteAtomicProbePackage(dir, consumerId, ", \"Dependencies\": [{ \"UniqueID\": \"" + providerId + "\", \"MinimumVersion\": \"1.2.3\", \"Required\": true }]");
                AtomicOwnerProbeMod.EntryCount = 0;
                runtime.Start(string.Empty);

                Assert(!runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == providerId) && runtime.Diagnostics.GetErrors().Any(error => error.Owner == providerId && error.Message.Contains("保留", StringComparison.Ordinal)),
                    "An ordinary source collision with a dynamically registered process provider must be rejected before Assembly.LoadFrom. Discovery errors: " +
                    string.Join(" | ", runtime.Diagnostics.GetErrors().Select(error => error.Owner + ": " + error.Message + " " + error.Details)));
                Assert(runtime.LoadedMods.Count(mod => mod.Manifest.UniqueID == consumerId) == 1 && AtomicOwnerProbeMod.EntryCount == 1, "An ordinary consumer should load once against the preserved dynamic process provider. " + string.Join(" | ", runtime.Diagnostics.GetErrors().Select(error => error.Owner + ": " + error.Message + " " + error.Details)));
                Assert(ReferenceEquals(runtime.ModRegistry.Get(providerId), canonical) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(providerId), original) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId), dual),
                    "Source collision rejection must preserve the canonical manifest and both runtime API contracts.");

                var consumerRoots = runtime.ModRegistry.Get(consumerId);
                runtime.NotifyWorkshopModListChanged();
                runtime.NotifyWorkshopModListChanged();
                Assert(runtime.LoadedMods.Count(mod => mod.Manifest.UniqueID == consumerId) == 1 && AtomicOwnerProbeMod.EntryCount == 1 && !runtime.OwnerRequiresRestart(consumerId), "No-op reconciliation must keep the dynamic-provider consumer active without repeating Entry.");
                Assert(ReferenceEquals(runtime.ModRegistry.Get(consumerId), consumerRoots) &&
                    ReferenceEquals(runtime.ModRegistry.Get(providerId), canonical) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(providerId), original) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId), dual),
                    "No-op reconciliation must preserve consumer roots and the dynamically reserved process provider.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void RuntimeApiCannotClaimLoadedOrdinaryOwner()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                const string providerId = "DTMAPI.Tests.OrdinaryFirstProvider";
                const string consumerId = "DTMAPI.Tests.OrdinaryFirstConsumer";
                WriteManifest(
                    dir,
                    "OrdinaryFirstProvider",
                    "{ \"Name\": \"Ordinary First Provider\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"" + providerId + "\", \"Type\": \"ContentPack\" }");
                WriteAtomicProbePackage(
                    dir,
                    consumerId,
                    ", \"Dependencies\": [{ \"UniqueID\": \"" + providerId + "\", \"MinimumVersion\": \"1.0.0\", \"Required\": true }]");

                AtomicOwnerProbeMod.EntryCount = 0;
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry(), new BindingPatchCleanup(System.Threading.Thread.CurrentThread.ManagedThreadId));
                runtime.Start(string.Empty);

                DiscoveredMod ordinaryProvider = runtime.LoadedMods.Single(mod => mod.Manifest.UniqueID == providerId);
                Assert(runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == consumerId) && AtomicOwnerProbeMod.EntryCount == 1, "The ordinary-first collision fixture should begin with an active source provider and required code consumer.");
                AssertThrows(
                    () => runtime.RegisterRuntimeApi<ISecondProbeApi>(ordinaryProvider.Manifest, new DualProbeApi("late-platform-contract")),
                    "A process-lifetime provider must not claim an owner ID after an ordinary source owner is already loaded.");
                Assert(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId) == null &&
                    ReferenceEquals(runtime.ModRegistry.Get(providerId), ordinaryProvider.Manifest),
                    "Rejected ordinary-first collision must preserve the source manifest and publish no platform API contract.");

                var providerRoots = runtime.ModRegistry.Get(providerId);
                var consumerRoots = runtime.ModRegistry.Get(consumerId);
                IUnitProbeApi? consumerApi = runtime.ModRegistry.GetApi<IUnitProbeApi>(consumerId);
                SetFixtureModEnabled(ordinaryProvider.RootPath, false);
                runtime.NotifyWorkshopModListChanged();

                Assert(runtime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == providerId).OfficialEnabled == false &&
                    runtime.ModRegistry.IsLoaded(providerId) && runtime.ModRegistry.IsLoaded(consumerId),
                    "An official disable refreshes discovery while the running provider and its consumer stay loaded until restart.");
                Assert(ReferenceEquals(runtime.ModRegistry.Get(providerId), providerRoots) && ReferenceEquals(runtime.ModRegistry.Get(consumerId), consumerRoots) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(consumerId), consumerApi),
                    "A list refresh must preserve actual owner registrations and the existing consumer API object.");
                Assert(runtime.ModRegistry.GetApi<ISecondProbeApi>(providerId) == null && AtomicOwnerProbeMod.EntryCount == 1,
                    "The rejected platform binding must remain absent and list refresh must not repeat Entry.");

            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void RuntimeStartsWithEmptyMods()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
            string dir = NewTempGameDir();
            var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
            runtime.Start(string.Empty);
            Assert(runtime.ModRegistry.IsLoaded("DTMAPI"), "Runtime manifest should be registered.");
            Assert(File.Exists(runtime.Diagnostics.LatestLogPath), "Latest DTMAPI log should exist.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void RuntimeDiscoveryIgnoresUnconsumedContent()
        {
            string? previousRoot = UseTempPersistentRoot();
            DtmApiRuntime? runtime = null;
            try
            {
                string dir = NewTempGameDir();
                const string owner = "DTMAPI.Tests.UnconsumedContent";
                WriteManifest(dir, owner, "{ \"Name\": \"Unconsumed content\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"" + owner + "\", \"Type\": \"ContentPack\" }");
                string content = CreateEnabledFixtureModDirectory(dir, owner, "Content", "DTMAPI");
                Directory.CreateDirectory(content);
                string unused = Path.Combine(content, "custom-animals.json");
                File.WriteAllText(unused, "not-json");
                using var held = new FileStream(unused, FileMode.Open, FileAccess.Read, FileShare.None);
                runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                runtime.NotifyWorkshopModListChanged();
                Assert(runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == owner) && runtime.Diagnostics.GetErrors().Count == 0, "Unused content must not prevent the owner from loading.");
            }
            finally
            {
                try { runtime?.NotifyRuntimeShutdown(); }
                finally { RestorePersistentRoot(previousRoot); }
            }
        }

        private static void BrokenManifestDoesNotCrashDiscovery()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
            string dir = NewTempGameDir();
            string modDir = CreateEnabledFixtureModDirectory(dir, "Broken");
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "manifest.json"), "{ \"Name\": \"Broken\" }");
            var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
            runtime.Start(string.Empty);
            Assert(runtime.Diagnostics.GetErrors().Count >= 1, "Broken manifest should be reported as an error.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void RuntimePathsDoNotCreateOrAdvertiseLegacyDevelopmentRoot()
        {
            string dir = Path.Combine(Path.GetTempPath(), "DTMAPI-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var paths = new RuntimePaths(dir, Path.Combine(dir, "BepInEx", "plugins", "DTMAPI"));
                string expectedLegacyPath = Path.Combine(dir, "Mods");
                paths.Ensure();
                Assert(!Directory.Exists(expectedLegacyPath), "Ordinary RuntimePaths.Ensure must not create the retired <game>/Mods root.");

                string? previousRoot = UseTempPersistentRoot();
                try
                {
                    var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                    runtime.Start(string.Empty);
                    Assert(!Directory.Exists(expectedLegacyPath), "Ordinary Runtime startup must leave an absent retired <game>/Mods root absent.");
                }
                finally
                {
                    RestorePersistentRoot(previousRoot);
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static void ManifestDependencyIsRequiredAliasSupportsOptionalDependencies()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string modDir = CreateEnabledFixtureModDirectory(dir, "OptionalAlias");
                Directory.CreateDirectory(modDir);
                File.WriteAllText(
                    Path.Combine(modDir, "manifest.json"),
                    "{ \"Name\": \"Optional Alias\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.OptionalAlias\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.Missing\", \"IsRequired\": false } ] }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.OptionalAlias"), "IsRequired=false alias should make a missing dependency optional.");
                Assert(!runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.OptionalAlias" && e.Message.Contains("缺少必需依赖")), "Optional alias dependency must not be reported as required missing.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void DependencyVersionApiVersionAndCircularDependencyDiagnostics()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                XElement version = XDocument.Load(Path.Combine(FindRepositoryRoot(), "build",
                    "dtmapi-runtime-version.props")).Root!.Element("PropertyGroup")!;
                Assert(DtmApiRuntime.ApiVersion == version.Element("DtmApiReleaseVersion")!.Value,
                    "Runtime API version should match the Runtime version property.");
                Assert(DtmApiRuntime.BinaryVersion == version.Element("DtmApiBinaryFileVersion")!.Value,
                    "Runtime binary version should match the Runtime file version property.");
                WriteManifest(dir, "Base", "{ \"Name\": \"Base\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.Base\", \"Type\": \"ContentPack\" }");
                WriteManifest(dir, "NeedsBase2", "{ \"Name\": \"Needs Base 2\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.NeedsBase2\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.Base\", \"MinimumVersion\": \"2.0.0\", \"Required\": true } ] }");
                WriteManifest(dir, "OptionalNeedsBase2", "{ \"Name\": \"Optional Needs Base 2\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.OptionalNeedsBase2\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.Base\", \"MinimumVersion\": \"2.0.0\", \"Required\": false } ] }");
                WriteManifest(dir, "NeedsCurrentApi", "{ \"Name\": \"Needs Current API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.CurrentApi\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"0.5.5\" }");
                WriteManifest(dir, "Legacy042Api", "{ \"Name\": \"Legacy 0.4.2 API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.Legacy042Api\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"0.4.2\" }");
                WriteManifest(dir, "Legacy031Api", "{ \"Name\": \"Legacy 0.3.1 API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.Legacy031Api\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"0.3.1\" }");
                WriteManifest(dir, "NeedsFutureAlphaApi", "{ \"Name\": \"Needs Future Alpha API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.FutureAlphaApi\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"0.8.0-alpha\" }");
                WriteManifest(dir, "NeedsFutureApi", "{ \"Name\": \"Needs Future API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.FutureApi\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"99.0.0\" }");
                WriteManifest(dir, "CycleA", "{ \"Name\": \"Cycle A\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.CycleA\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.CycleB\", \"Required\": true } ] }");
                WriteManifest(dir, "CycleB", "{ \"Name\": \"Cycle B\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.CycleB\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.CycleA\", \"Required\": true } ] }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.Base"), "Base dependency should load.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.NeedsBase2"), "Required dependency version mismatch should block loading.");
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.OptionalNeedsBase2"), "Optional dependency version mismatch should warn but not block loading.");
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.CurrentApi"), "MinimumDTMApiVersion 0.5.5 should load on the current Runtime.");
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.Legacy042Api"), "Legacy MinimumDTMApiVersion 0.4.2 should still load on the current Runtime.");
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.Legacy031Api"), "Legacy MinimumDTMApiVersion 0.3.1 should still load on the current Runtime.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.FutureAlphaApi"), "Future MinimumDTMApiVersion 0.8.0-alpha should block loading.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.FutureApi"), "Future MinimumDTMApiVersion should block loading.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.CycleA"), "CycleA should be blocked and must not load.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.CycleB"), "CycleB should be blocked and must not load.");
                IContentQueryHelper content = GetContent(runtime);
                Assert(!content.FindAssets("json").Any(asset => asset.SourceModId.Equals("DTMAPI.Tests.NeedsBase2", StringComparison.OrdinalIgnoreCase)), "A required-dependency failure must not publish the blocked owner's content.");
                Assert(!content.FindAssets("json").Any(asset => asset.SourceModId.Equals("DTMAPI.Tests.CycleA", StringComparison.OrdinalIgnoreCase) || asset.SourceModId.Equals("DTMAPI.Tests.CycleB", StringComparison.OrdinalIgnoreCase)), "Dependency-cycle failures must not publish either inactive owner's content.");
                Assert(content.FindAssets("json").Any(asset => asset.SourceModId.Equals("DTMAPI.Tests.OptionalNeedsBase2", StringComparison.OrdinalIgnoreCase)), "An optional-dependency warning must preserve the active owner's content publication.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.NeedsBase2" && e.Message.Contains("依赖版本")), "Dependency version mismatch should be diagnosed.");
                Assert(!runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.OptionalNeedsBase2"), "Optional dependency version mismatch should not be recorded as an error.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.FutureAlphaApi" && e.Message.Contains("前置版本过旧")), "Future alpha MinimumDTMApiVersion mismatch should tell players to update DTMAPI.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.FutureApi" && e.Message.Contains("前置版本过旧")), "MinimumDTMApiVersion mismatch should tell players to update DTMAPI.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Message.Contains("依赖循环") && e.Details.Contains("DTMAPI.Tests.CycleA") && e.Details.Contains("DTMAPI.Tests.CycleB")), "Circular dependencies should be diagnosed with the cycle path.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.CycleA" && e.Message.Contains("依赖循环阻止加载")), "CycleA should have an owner-specific blocked diagnostic.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.CycleB" && e.Message.Contains("依赖循环阻止加载")), "CycleB should have an owner-specific blocked diagnostic.");
                IReadOnlyList<ModPackageStatus> packages = runtime.GetModPackages();
                ModPackageState StateOf(string id) => packages.Single(m => m.UniqueID == id).State;
                Assert(StateOf("DTMAPI.Tests.Base") == ModPackageState.Running, "Loaded dependency should be running.");
                Assert(StateOf("DTMAPI.Tests.NeedsBase2") == ModPackageState.LoadFailed, "Dependency version failures should show a load failure.");
                Assert(packages.Single(m => m.UniqueID == "DTMAPI.Tests.OptionalNeedsBase2").Loaded && StateOf("DTMAPI.Tests.OptionalNeedsBase2") == ModPackageState.Running, "Optional dependency warnings should leave loaded mods running.");
                Assert(StateOf("DTMAPI.Tests.CurrentApi") == ModPackageState.Running, "Current MinimumDTMApiVersion should be running.");
                Assert(StateOf("DTMAPI.Tests.Legacy042Api") == ModPackageState.Running, "Legacy 0.4.2 MinimumDTMApiVersion should be running.");
                Assert(StateOf("DTMAPI.Tests.Legacy031Api") == ModPackageState.Running, "Legacy 0.3.1 MinimumDTMApiVersion should be running.");
                Assert(StateOf("DTMAPI.Tests.FutureAlphaApi") == ModPackageState.LoadFailed, "Future alpha MinimumDTMApiVersion should show a load failure.");
                Assert(StateOf("DTMAPI.Tests.FutureApi") == ModPackageState.LoadFailed, "Future MinimumDTMApiVersion should show a load failure.");
                Assert(StateOf("DTMAPI.Tests.CycleA") == ModPackageState.LoadFailed && StateOf("DTMAPI.Tests.CycleB") == ModPackageState.LoadFailed, "Both cycle members should show a load failure.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void EntryDllMustRemainInsideModRoot()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                WriteManifest(dir, "EscapingDll", "{ \"Name\": \"Escaping DLL\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.EscapingDll\", \"EntryDll\": \"../Escaping.dll\", \"Type\": \"CodeMod\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.EscapingDll"), "EntryDll escaping the mod root must not load.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.EscapingDll" && e.Details.Contains("dependency-path-outside-package")), "Escaping EntryDll should have a path-safety diagnostic from the common path reader.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void EntryPathUsesActualAssemblyRegardlessOfSuffix()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string package = WriteAtomicProbePackage(dir, "DTMAPI.Tests.NotDll", "");
                string manifestPath = Path.Combine(package, "manifest.json");
                string fileName = Path.GetFileName(typeof(AtomicOwnerProbeMod).Assembly.Location);
                File.Move(Path.Combine(package, fileName), Path.Combine(package, "Entry.bin"));
                File.WriteAllText(manifestPath, File.ReadAllText(manifestPath).Replace(fileName, "Entry.bin"));

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.NotDll"), "An explicitly selected valid assembly loads by path; its filename suffix is not a runtime qualification.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void EntryTypeSelectsEntryAndMissingEntryTypeRejectsAmbiguousDll()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string assemblyPath = typeof(ApiOwnerProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                string selectedEntryType = typeof(ApiOwnerProbeMod).FullName ?? nameof(ApiOwnerProbeMod);

                string ambiguousDir = CreateEnabledFixtureModDirectory(dir, "AmbiguousEntry");
                Directory.CreateDirectory(ambiguousDir);
                File.Copy(assemblyPath, Path.Combine(ambiguousDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(ambiguousDir, "manifest.json"),
                    "{ \"Name\": \"Ambiguous Entry\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.AmbiguousEntry\", \"EntryDll\": \"" + assemblyName + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\" }");

                string selectedDir = CreateEnabledFixtureModDirectory(dir, "SelectedEntry");
                Directory.CreateDirectory(selectedDir);
                File.Copy(assemblyPath, Path.Combine(selectedDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(selectedDir, "manifest.json"),
                    "{ \"Name\": \"Selected Entry\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.SelectedEntry\", \"EntryDll\": \"" + assemblyName + "\", \"EntryType\": \"" + selectedEntryType + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                IManifest selectedManifest = runtime.DiscoveredMods.Single(m => m.Manifest.UniqueID == "DTMAPI.Tests.SelectedEntry").Manifest;
                Assert(selectedManifest.EntryType == selectedEntryType, "IManifest should expose parsed EntryType.");
                Assert(!runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.AmbiguousEntry"), "DLLs with multiple DtmMod subclasses require EntryType.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.AmbiguousEntry" && e.Message.Contains("EntryType 缺失")), "Missing EntryType in an ambiguous DLL should be diagnosed.");
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.SelectedEntry"), "EntryType should select the requested DtmMod subclass.");
                IModRegistry registry = GetModRegistry(runtime);
                IUnitProbeApi? selectedApi = registry.GetApi<IUnitProbeApi>("DTMAPI.Tests.SelectedEntry");
                Assert(selectedApi != null && selectedApi.Owner == "DTMAPI.Tests.SelectedEntry", "Selected EntryType should execute the chosen DtmMod Entry method.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void MinimumGameVersionWithoutDetectedGameVersionLogsWarning()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                WriteManifest(dir, "NeedsGameVersion", "{ \"Name\": \"Needs Game Version\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.NeedsGameVersion\", \"Type\": \"ContentPack\", \"MinimumGameVersion\": \"99.0.0\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.NeedsGameVersion"), "Missing game-version detection should warn but not block loading.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void HelperModRegistryBindsApiRegistrationToOwner()
        {
            RegistryLateFactoryResultsAreDiscarded();
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string modDir = CreateEnabledFixtureModDirectory(dir, "ApiOwner");
                Directory.CreateDirectory(modDir);
                string assemblyPath = typeof(ApiOwnerProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                File.Copy(assemblyPath, Path.Combine(modDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(modDir, "manifest.json"),
                    "{ \"Name\": \"API Owner\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.ApiOwner\", \"EntryDll\": \"" + assemblyName + "\", \"EntryType\": \"" + (typeof(ApiOwnerProbeMod).FullName ?? nameof(ApiOwnerProbeMod)) + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                IModRegistry registry = GetModRegistry(runtime);
                IUnitProbeApi? ownedApi = registry.GetApi<IUnitProbeApi>("DTMAPI.Tests.ApiOwner");
                Assert(ownedApi != null && ownedApi.Owner == "DTMAPI.Tests.ApiOwner", "Helper registry should register APIs under the helper's mod owner.");
                Assert(registry.GetApi<IUnitProbeApi>("DTMAPI.Tests.SpoofedOwner") == null, "Helper registry should not let mods spoof another API owner.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void ContentQueryUsesLoadedOwnersAndExplicitCleanup()
        {
            foreach (bool queryDuringColdEntry in new[] { false, true })
            foreach (bool queryBeforeCleanup in new[] { false, true })
            {
                string? previousRoot = UseTempPersistentRoot();
                DtmApiRuntime? runtime = null;
                try
                {
                    string gameDir = NewTempGameDir();
                    const string firstOwner = "DTMAPI.Tests.ContentEntry.First";
                    const string secondOwner = "DTMAPI.Tests.ContentEntry.Second";
                    string firstRoot = WriteAtomicProbePackage(gameDir, firstOwner, string.Empty);
                    string textPath = Path.Combine(firstRoot, "entry-query.txt");
                    File.WriteAllText(textPath, "at startup");
                    runtime = new DtmApiRuntime(new FakeHost(gameDir), new ConfigMenuRegistry());
                    AtomicOwnerProbeMod.EntryCount = 0;
                    bool coldCheckpointRead = false;
                    AtomicOwnerProbeMod.EntryObserved = helper =>
                    {
                        if (!queryDuringColdEntry)
                            return;
                        coldCheckpointRead = true;
                        Assert(runtime.Content.FindAssets("txt").Count == 0,
                            "Cold Entry must see the empty publication until complete active-owner inputs exist.");
                    };
                    runtime.Start(string.Empty);
                    Assert(coldCheckpointRead == queryDuringColdEntry,
                        "Cold Entry demand is fulfilled only at the completed LoadMods boundary.");
                    Assert(runtime.Content.CountOwnerResources(firstOwner) == 0,
                        "Completing startup publishes the owner inputs without enumerating their package assets.");

                    File.WriteAllText(textPath, "current file at first demand");
                    File.WriteAllText(Path.Combine(firstRoot, "added-after-startup.txt"), "visible on first demand");
                    if (queryBeforeCleanup)
                    {
                        IContentAssetInfo[] firstAssets = runtime.Content.FindAssets("txt").ToArray();
                        Assert(firstAssets.Length == 2 && firstAssets.All(asset => asset.SourceModId == firstOwner) &&
                            firstAssets.Any(asset => asset.RelativePath == "added-after-startup.txt"),
                            "The first post-startup query lazily indexes current files from the completed startup owner set, including after an empty cold Entry query.");
                        File.WriteAllText(textPath, "current bytes after publication");
                        File.WriteAllText(Path.Combine(firstRoot, "added-after-publication.txt"), "requires a new process");
                    }
                    string secondRoot = WriteAtomicProbePackage(gameDir, secondOwner, string.Empty);
                    File.WriteAllText(Path.Combine(secondRoot, "second-entry.txt"), "not active until restart");
                    bool hotEntryObserved = false;
                    AtomicOwnerProbeMod.EntryObserved = _ => hotEntryObserved = true;
                    IUnitProbeApi? firstApi = runtime.ModRegistry.GetApi<IUnitProbeApi>(firstOwner);
                    runtime.NotifyWorkshopModListChanged();
                    Assert(hotEntryObserved && AtomicOwnerProbeMod.EntryCount == 2 &&
                        runtime.DiscoveredMods.Any(mod => mod.Manifest.UniqueID == secondOwner) && runtime.ModRegistry.IsLoaded(secondOwner) &&
                        ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(firstOwner), firstApi),
                        "A list refresh loads the new owner while preserving the running owner's API.");
                    if (queryBeforeCleanup)
                    {
                        Assert(runtime.Content.FindAssets("txt").Count == 4 &&
                            runtime.Content.FindAssets("txt").Any(asset => asset.SourceModId == secondOwner) && runtime.Content.FindAssets("txt").Any(asset => asset.RelativePath == "added-after-publication.txt"),
                            "Loading a new owner refreshes the package resource list.");
                    }

                    runtime.RollbackFailedEntry(firstOwner);
                    Assert(runtime.Content.FindAssets("txt").Count == 1 && runtime.Content.FindAssets("txt").All(asset => asset.SourceModId == secondOwner),
                        "Explicit owner cleanup removes package assets before or after their first query.");
                    runtime.NotifyWorkshopModListChanged();
                    Assert(runtime.Content.FindAssets("txt").Count == 1 && AtomicOwnerProbeMod.EntryCount == 2 &&
                        !runtime.ModRegistry.IsLoaded(firstOwner) && runtime.ModRegistry.IsLoaded(secondOwner),
                        "Subsequent discovery cannot resurrect a cleaned owner and keeps the newly loaded owner active.");
                }
                finally
                {
                    AtomicOwnerProbeMod.EntryObserved = null;
                    try { runtime?.NotifyRuntimeShutdown(); }
                    finally { RestorePersistentRoot(previousRoot); }
                }
            }
        }

        private static void HelperSharedAndOwnerBoundServicesEnforceThreadAndStaleSemantics()
        {
            ContentQueryUsesLoadedOwnersAndExplicitCleanup();
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                var host = new FakeHost(NewTempGameDir());
                var runtime = new DtmApiRuntime(host, new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                var owner = new ManifestModel
                {
                    Name = "Helper Contract Owner",
                    Author = "DTMAPI",
                    Version = "1.0.0",
                    UniqueID = "DTMAPI.Tests.HelperContract"
                };
                runtime.BeginOwnerEntry(owner.UniqueID);
                runtime.ActivateOwnerEntry(owner);

                Action ensureRuntimeThread = () => runtime.EnsureModHelperRuntimeThread(owner.UniqueID);
                Action ensureOwnerActive = () => runtime.EnsureModOwnerRegistrationAllowed(owner.UniqueID);
                IUiHelper ui = runtime.UI.CreateOwnerBound(owner.UniqueID, ensureRuntimeThread, ensureOwnerActive);
                IWorkshopHelper workshop = runtime.Workshop;
                IContentQueryHelper content = runtime.Content;
                var translation = new TranslationService(NewTempGameDir(), "english");
                IMonitor monitor = runtime.MonitorFor(owner.UniqueID);

                ui.OpenConfigPage();
                Assert(runtime.UI.IsOpen, "An active owner should be able to mutate the shared DTMAPI UI through its owner-bound helper facade.");
                runtime.UI.Close();

                _ = workshop.GetDtmApiMods();
                _ = content.FindAssets("txt");
                Assert(translation.Get("missing", "fallback") == "fallback", "Shared runtime services are read on the runtime thread.");
                Exception? offThreadUiFailure = null;
                var mutationThread = new Thread(() =>
                {
                    try
                    {
                        ui.OpenConfigPage();
                    }
                    catch (Exception ex)
                    {
                        offThreadUiFailure = ex;
                    }

                });
                mutationThread.Start();
                mutationThread.Join();
                Assert(offThreadUiFailure is InvalidOperationException, "Mutable UI helper operations must reject off-runtime-thread calls.");

                runtime.RollbackFailedEntry(owner.UniqueID);
                AssertThrows(() => ui.OpenConfigPage(), "A stale owner-bound UI helper must reject mutations after deactivation.");
                Assert(workshop.GetDtmApiMods() != null && content.FindAssets("txt") != null &&
                    translation.Get("missing", "fallback") == "fallback",
                    "Workshop, Content, and Translation reads must remain valid after owner deactivation because they retain no owner mutation authority.");
                monitor.Log("清理失败", LogLevel.Error);
                Assert(runtime.Diagnostics.GetErrors().Any(error => error.Owner == owner.UniqueID), "A deactivated owner can still report cleanup failures.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void TranslationLocaleFallbackFollowsNativeLanguageAndDeveloperOverrides()
        {
            string root = NewTempGameDir();
            string i18n = Path.Combine(root, "i18n");
            Directory.CreateDirectory(i18n);
            File.WriteAllText(
                Path.Combine(i18n, "ENGLISH.JSON"),
                "{\"origin\":\"english\",\"onlyEnglish\":\"english-fallback\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "GeRmAn.JsOn"),
                "{\"origin\":\"german-base\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "pt_BR.json"),
                "{\"origin\":\"portuguese-region\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "brazilian.json"),
                "{\"origin\":\"portuguese-alias\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "japanese.json"),
                "{\"origin\":\"japanese-override\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "russian.json"),
                "{\"origin\":\"russian-ui-override\"}",
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(i18n, "french.json"),
                "{broken-json",
                new UTF8Encoding(false));

            string? previousLanguage = Environment.GetEnvironmentVariable("DTMAPI_LANGUAGE");
            string? previousUiLanguage = Environment.GetEnvironmentVariable("DTMAPI_UI_LANGUAGE");
            try
            {
                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", null);
                Environment.SetEnvironmentVariable("DTMAPI_UI_LANGUAGE", null);
                string nativeLanguage = "de-DE";
                var source = new RuntimeLanguageSource(() => nativeLanguage);
                var warnings = new List<string>();
                var translation = new TranslationService(root, source, warnings.Add);

                Assert(
                    translation.Get("origin") == "german-base" &&
                    translation.Get("onlyEnglish") == "english-fallback" &&
                    translation.Language.Equals("GeRmAn", StringComparison.OrdinalIgnoreCase),
                    "A full regional game language must fall back to its base-language alias and then English per key, with case-insensitive filenames.");

                nativeLanguage = "pt-BR";
                source.SetNativeLanguageProvider(() => nativeLanguage);
                Assert(
                    translation.Get("origin") == "portuguese-region" &&
                    translation.Language.Equals("pt_BR", StringComparison.OrdinalIgnoreCase),
                    "An exact regional catalog must win before the Steam/base-language alias.");

                nativeLanguage = "fr-CA";
                source.SetNativeLanguageProvider(() => nativeLanguage);
                Assert(
                    translation.Get("origin") == "english" &&
                    translation.Get("origin") == "english" &&
                    warnings.Count == 1,
                    "A corrupt regional/base catalog must be skipped, fall back to English, and log only once.");

                nativeLanguage = "es-MX";
                source.SetNativeLanguageProvider(() => nativeLanguage);
                Assert(
                    translation.Get("origin") == "english" && warnings.Count == 1,
                    "A missing regional and base catalog must silently fall back to English.");

                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", "japanese");
                Assert(
                    translation.Get("origin") == "japanese-override",
                    "DTMAPI_LANGUAGE must remain an explicit developer override above the game language.");
                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", null);
                Environment.SetEnvironmentVariable("DTMAPI_UI_LANGUAGE", "russian");
                Assert(
                    translation.Get("origin") == "russian-ui-override",
                    "DTMAPI_UI_LANGUAGE must remain the secondary explicit developer override.");

                Assert(
                    TranslationService.NormalizeLanguage("english") == "english" &&
                    TranslationService.NormalizeLanguage("de-DE") == "german" &&
                    TranslationService.NormalizeLanguage("fr-FR") == "french" &&
                    TranslationService.NormalizeLanguage("ja-JP") == "japanese" &&
                    TranslationService.NormalizeLanguage("ko-KR") == "koreana" &&
                    TranslationService.NormalizeLanguage("pt-BR") == "brazilian" &&
                    TranslationService.NormalizeLanguage("ru-RU") == "russian" &&
                    TranslationService.NormalizeLanguage("zh-CN") == "schinese" &&
                    TranslationService.NormalizeLanguage("zh-TW") == "tchinese",
                    "All nine product languages and Steam aliases must normalize to the stable catalog names.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("DTMAPI_LANGUAGE", previousLanguage);
                Environment.SetEnvironmentVariable("DTMAPI_UI_LANGUAGE", previousUiLanguage);
            }
        }

        private static DtmApiRuntime CreateAtomicProbeRuntime(string gameDir, string ownerId, ConfigMenuRegistry menu)
        {
            WriteAtomicProbePackage(gameDir, ownerId, string.Empty);
            return new DtmApiRuntime(new FakeHost(gameDir), menu);
        }

        private static ManifestModel RegisterReservedRuntimeProviderProbe(DtmApiRuntime runtime, string uniqueId, string version)
        {
            var manifest = new ManifestModel
            {
                Name = "Reserved Runtime Provider Probe",
                Author = "DTMAPI",
                Version = version,
                UniqueID = uniqueId,
                Type = "RuntimeApi"
            };
            runtime.RegisterRuntimeApi<IUnitProbeApi>(manifest, new UnitProbeApi(uniqueId));
            return manifest;
        }

        private static void StructuredOwnerKeysDoNotCollideOrOverClean()
        {
            var registry = new ModRegistryService();
            var providerOne = new ManifestModel { Name = "Provider One", Author = "DTMAPI", Version = "1.0.0", UniqueID = "C" };
            var providerTwo = new ManifestModel { Name = "Provider Two", Author = "DTMAPI", Version = "1.0.0", UniqueID = "B|C" };
            var consumerOne = new ManifestModel { Name = "Consumer One", Author = "DTMAPI", Version = "1.0.0", UniqueID = "A|B" };
            var consumerTwo = new ManifestModel { Name = "Consumer Two", Author = "DTMAPI", Version = "1.0.0", UniqueID = "A" };
            registry.RegisterApiForOwner<IDtmConfigMenuApi>(providerOne, new ConfigMenuRegistry());
            registry.RegisterApiForOwner<IDtmConfigMenuApi>(providerTwo, new ConfigMenuRegistry());

            IDtmConfigMenuApi first = registry.CreateOwnerBoundRegistry(consumerOne, () => { }).GetApi<IDtmConfigMenuApi>(providerOne.UniqueID)
                ?? throw new InvalidOperationException("First structured-key facade missing.");
            IDtmConfigMenuApi second = registry.CreateOwnerBoundRegistry(consumerTwo, () => { }).GetApi<IDtmConfigMenuApi>(providerTwo.UniqueID)
                ?? throw new InvalidOperationException("Second structured-key facade missing.");
            Assert(!ReferenceEquals(first, second), "Facade keys must distinguish consumer=A|B/provider=C from consumer=A/provider=B|C.");
            registry.RemoveOwner(providerOne.UniqueID);
            second.Register(consumerTwo, () => { }, () => { });

            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string gameDir = NewTempGameDir();
                var paths = new RuntimePaths(gameDir, gameDir);
                var config = new ConfigService(paths, new DiagnosticsService(paths));
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void FailedCodeModCleanupRemovesOwnerBoundRuntimeState()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var menu = new ConfigMenuRegistry();
                IConfigMenuRuntime menuRuntime = menu;
                var runtime = new DtmApiRuntime(new FakeHost(dir), menu);
                IManifest owner = new ManifestModel
                {
                    Name = "Throw After Register",
                    Author = "DTMAPI",
                    Version = "1.0.0",
                    UniqueID = "DTMAPI.Tests.ThrowAfterRegister",
                    Type = "CodeMod"
                };

                int updateCalls = 0;
                IEventsHelper events = CreateEventsProxy(runtime, owner.UniqueID);
                events.GameLoop.UpdateTicked += (_, _) => updateCalls++;
                runtime.ModRegistry.AddLoaded(owner);
                runtime.ModRegistry.RegisterApiForOwner<IUnitProbeApi>(owner, new UnitProbeApi(owner.UniqueID));
                ((InputService)GetInput(runtime)).CreateOwnerBound(owner.UniqueID).RegisterKeybind("F11", "F11");
                menu.Register(owner, () => { }, () => { });
                menu.AddParagraph(owner, () => "this getter must not survive failed load cleanup");

                runtime.RollbackFailedEntry(owner.UniqueID);

                runtime.Update();
                Assert(updateCalls == 0, "Failed code-mod cleanup should remove owner-bound event handlers.");
                Assert(runtime.ModRegistry.GetApi<IUnitProbeApi>(owner.UniqueID) == null, "Failed code-mod cleanup should remove owner-bound API registrations.");
                Assert(!runtime.Input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Contains("F11", StringComparer.OrdinalIgnoreCase), "Failed code-mod cleanup should remove owner-bound input registrations.");
                Assert(menuRuntime.GetPage(owner.UniqueID) == null, "Failed code-mod cleanup should remove the failed mod's config page.");

            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void CodeModMinimumRuntimeRejectsBeforeAssemblyLoad()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string gameDir = NewTempGameDir();
                string persistentRoot = Environment.GetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT") ?? throw new InvalidOperationException("Temporary persistent root was not configured.");
                const string ownerId = "DTMAPI.Tests.WorkshopNeeds062";
                const ulong workshopId = 3749000011UL;
                string workshopOfficialId = "Workshop." + workshopId.ToString(CultureInfo.InvariantCulture);
                string workshopRoot = Path.Combine(gameDir, "steamapps", "workshop", "content", "2285550", workshopId.ToString(CultureInfo.InvariantCulture));
                string contentRoot = Path.Combine(workshopRoot, "Content", "DTMAPI");
                Directory.CreateDirectory(contentRoot);

                string assemblyPath = typeof(AtomicOwnerProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                File.Copy(assemblyPath, Path.Combine(contentRoot, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(contentRoot, "manifest.json"),
                    "{ \"Name\": \"Workshop Needs 0.8.0\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"" + ownerId + "\", \"EntryDll\": \"Content/DTMAPI/" + assemblyName + "\", \"EntryType\": \"" + (typeof(AtomicOwnerProbeMod).FullName ?? nameof(AtomicOwnerProbeMod)) + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\", \"MinimumDTMApiVersion\": \"0.8.0\" }");
                WriteOfficialModInfos(persistentRoot, new OfficialModInfoTestEntry(workshopOfficialId, true, "Workshop"));

                AtomicOwnerProbeMod.ConstructorCount = 0;
                AtomicOwnerProbeMod.EntryCount = 0;
                var runtime = new DtmApiRuntime(new FakeHost(gameDir), new ConfigMenuRegistry());
                runtime.UpdateNativeWorkshopSubscriptions(
                    true,
                    "unit-test-minimum-runtime-workshop",
                    string.Empty,
                    new[] { new NativeWorkshopSubscription(workshopId, workshopRoot, true, 0, workshopOfficialId) });
                runtime.Start(string.Empty);

                DiscoveredMod discovered = runtime.DiscoveredMods.Single(mod => mod.Manifest.UniqueID == ownerId);
                Assert(discovered.Source == "Workshop" && discovered.OfficialId == workshopOfficialId && PathsEqual(discovered.RootPath, workshopRoot), "The stale-Runtime fixture must be discovered only from the enabled Workshop package.");
                Assert(discovered.Manifest.MinimumDTMApiVersion == "0.8.0" && !Directory.Exists(Path.Combine(persistentRoot, "MODS")), "The Workshop package must retain its future 0.8.0 minimum without an OfficialLocal shadow copy.");
                Assert(!runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == ownerId), "A Workshop CodeMod requiring 0.8.0 must not load on the current candidate Runtime.");
                Assert(AtomicOwnerProbeMod.ConstructorCount == 0 && AtomicOwnerProbeMod.EntryCount == 0, "The too-new Runtime contract must reject the CodeMod before construction and Entry.");
                Assert(!runtime.HasOwnerInstance(ownerId), "MinimumDTMApiVersion rejection must not publish a Mod instance.");
                Assert(!runtime.OwnerRequiresRestart(ownerId) && !runtime.ModRegistry.IsLoaded(ownerId), "Pre-assembly stale-Runtime rejection must leave zero restart state, owner roots and active transactions.");

                DtmErrorInfo ownerError = runtime.Diagnostics.GetErrors().Single(error => error.Owner == ownerId);
                Assert(ownerError.Message.Contains("前置版本过旧", StringComparison.Ordinal) &&
                    ownerError.Details.Contains("0.8.0", StringComparison.Ordinal) &&
                    ownerError.Details.Contains(DtmApiRuntime.ApiVersion, StringComparison.Ordinal),
                    "The failure names the required and installed versions.");
                ModPackageStatus status = runtime.GetModPackages().Single(mod => mod.UniqueID == ownerId);
                Assert(status.State == ModPackageState.LoadFailed && !status.Loaded && status.Reason.Contains("0.8.0", StringComparison.Ordinal), "The blocked Workshop CodeMod must show a visible load failure with the version reason.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void CodeModPreAssemblyFailuresRequireRestartToRetry()
        {
            string? previousRoot = UseTempPersistentRoot();
            DtmApiRuntime? runtime = null;
            try
            {
                string dir = NewTempGameDir();
                const string missingOwnerId = "DTMAPI.Tests.MissingAssemblyRetry";
                const string badImageOwnerId = "DTMAPI.Tests.BadImageRetry";
                string entryType = typeof(AtomicOwnerProbeMod).FullName ?? nameof(AtomicOwnerProbeMod);

                string missingDir = CreateEnabledFixtureModDirectory(dir, "MissingAssemblyRetry");
                Directory.CreateDirectory(missingDir);
                const string missingDllName = "missing-retry.dll";
                File.WriteAllText(
                    Path.Combine(missingDir, "manifest.json"),
                    "{ \"Name\": \"Missing Assembly Retry\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"" + missingOwnerId + "\", \"EntryDll\": \"" + missingDllName + "\", \"EntryType\": \"" + entryType + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\" }");

                string badImageDir = CreateEnabledFixtureModDirectory(dir, "BadImageRetry");
                Directory.CreateDirectory(badImageDir);
                const string badImageDllName = "bad-image-retry.dll";
                File.WriteAllText(Path.Combine(badImageDir, badImageDllName), "This is deliberately not a managed assembly.");
                File.WriteAllText(
                    Path.Combine(badImageDir, "manifest.json"),
                    "{ \"Name\": \"Bad Image Retry\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"" + badImageOwnerId + "\", \"EntryDll\": \"" + badImageDllName + "\", \"EntryType\": \"" + entryType + "\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\" }");

                AtomicOwnerProbeMod.EntryCount = 0;
                runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);

                Assert(!runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == missingOwnerId || mod.Manifest.UniqueID == badImageOwnerId), "Missing and BadImage DLL owners must not publish any loaded state.");
                Assert(!runtime.ModRegistry.IsLoaded(missingOwnerId) && !runtime.ModRegistry.IsLoaded(badImageOwnerId), "Pre-assembly failures must leave zero owner roots and no active transaction.");

                ModPackageStatus badImageStatus = runtime.GetModPackages().Single(mod => mod.UniqueID == badImageOwnerId);
                Assert(badImageStatus.State == ModPackageState.LoadFailed &&
                    badImageStatus.Reason.Contains("entry-assembly-metadata-invalid", StringComparison.Ordinal) &&
                    runtime.DiscoveredMods.Any(mod => mod.Manifest.UniqueID == badImageOwnerId),
                    "BadImage stays visible and reports metadata preflight failure without an assembly side-effect or restart gate.");

                string validAssembly = typeof(AtomicOwnerProbeMod).Assembly.Location;
                File.Copy(validAssembly, Path.Combine(missingDir, missingDllName), overwrite: true);
                File.Copy(validAssembly, Path.Combine(badImageDir, badImageDllName), overwrite: true);
                runtime.NotifyWorkshopModListChanged();

                Assert(!runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == missingOwnerId || mod.Manifest.UniqueID == badImageOwnerId) && AtomicOwnerProbeMod.EntryCount == 0,
                    "Repairing missing and BadImage DLLs in place must not cause list refresh to enter either owner in the running session.");
                Assert(!runtime.ModRegistry.IsLoaded(missingOwnerId) && !runtime.ModRegistry.IsLoaded(badImageOwnerId),
                    "Discovery of repaired files must not create assembly load attempts or active owner registrations.");

                runtime.NotifyRuntimeShutdown();
                runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                Assert(runtime.LoadedMods.Count(mod => mod.Manifest.UniqueID == missingOwnerId || mod.Manifest.UniqueID == badImageOwnerId) == 2 && AtomicOwnerProbeMod.EntryCount == 2,
                    "A fresh Runtime startup should admit each repaired owner exactly once.");
                IUnitProbeApi? missingApi = runtime.ModRegistry.GetApi<IUnitProbeApi>(missingOwnerId);
                IUnitProbeApi? badImageApi = runtime.ModRegistry.GetApi<IUnitProbeApi>(badImageOwnerId);
                var missingRoots = runtime.ModRegistry.Get(missingOwnerId);
                var badImageRoots = runtime.ModRegistry.Get(badImageOwnerId);

                SetFixtureModEnabled(missingDir, false);
                SetFixtureModEnabled(badImageDir, false);
                runtime.NotifyWorkshopModListChanged();
                Assert(runtime.ModRegistry.IsLoaded(missingOwnerId) && runtime.ModRegistry.IsLoaded(badImageOwnerId) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(missingOwnerId), missingApi) &&
                    ReferenceEquals(runtime.ModRegistry.GetApi<IUnitProbeApi>(badImageOwnerId), badImageApi) &&
                    ReferenceEquals(runtime.ModRegistry.Get(missingOwnerId), missingRoots) && ReferenceEquals(runtime.ModRegistry.Get(badImageOwnerId), badImageRoots),
                    "Disabling the source for the next startup must preserve both running owners and their actual APIs and registrations.");

            }
            finally
            {
                try { runtime?.NotifyRuntimeShutdown(); }
                finally { RestorePersistentRoot(previousRoot); }
            }
        }

        private static void RuntimeLoggingRetainsFullErrorEvidence()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());

                Exception captured;
                try
                {
                    throw new InvalidOperationException(
                        "outer-runtime-failure",
                        new FormatException("inner-causal-failure"));
                }
                catch (Exception ex)
                {
                    captured = ex;
                }

                runtime.Start(string.Empty);
                try
                {
                    var first = runtime.MonitorFor("first");
                    var second = runtime.MonitorFor("second");
                    int before = CountLines();
                    System.Threading.Tasks.Parallel.For(0, 32, i =>
                    {
                        first.LogOnce("parallel", captured.Message, LogLevel.Alert);
                        second.LogOnce("parallel", captured.Message, LogLevel.Error);
                        second.Log(i.ToString(), LogLevel.Trace);
                    });
                    Assert(CountLines() == before + 34, "Concurrent monitors deliver every line and honor per-owner keys.");
                    Assert(runtime.Diagnostics.GetErrors().Count(error => error.Owner == "first" || error.Owner == "second") == 2,
                        "Each owner reports one error across concurrent writes.");
                    string report = runtime.ExportLogs();
                    Assert(ReadZipText(report, "DTMAPI-latest.log").Split('\n').Length - 1 == before + 34,
                        "Export includes every flushed line while the writer is open.");

                    int CountLines()
                    {
                        using var stream = new FileStream(runtime.Diagnostics.LatestLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var reader = new StreamReader(stream);
                        int count = 0;
                        while (reader.ReadLine() != null) count++;
                        return count;
                    }
                }
                finally { runtime.NotifyRuntimeShutdown(); }

                string context = "owner=DTMAPI.Tests.Lightweight; operation=SaveLoaded; requestId=SL-unit";
                runtime.Diagnostics.RecordError("DTMAPI.Tests.Lightweight", context, captured.ToString());
                DtmErrorInfo retained = runtime.Diagnostics.GetErrors().Single(error => error.Owner == "DTMAPI.Tests.Lightweight");
                Assert(retained.Message.Contains("operation=SaveLoaded", StringComparison.Ordinal) &&
                    retained.Details.Contains("outer-runtime-failure", StringComparison.Ordinal) &&
                    retained.Details.Contains("inner-causal-failure", StringComparison.Ordinal) &&
                    retained.Details.Contains(nameof(RuntimeLoggingRetainsFullErrorEvidence), StringComparison.Ordinal),
                    "Retained player diagnostics must discover an Error after diagnostic bookkeeping is removed.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void FailedEntryReleasesRegistrationsInReverseOrder()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string game = NewTempGameDir();
                const string owner = "Test.Rollback";
                WriteAtomicProbePackage(game, owner, "");
                var seen = new List<bool>();
                AtomicOwnerProbeMod.EntryObserved = helper =>
                {
                    var resources = helper.GetOptionalService<IDtmOwnedResources>()!;
                    var commands = helper.GetOptionalService<IDtmCommands>()!;
                    void Observe() => seen.Add(commands.GetHelp().Any(command => command.OwnerId == owner));
                    resources.Register(new PlatformDispose(Observe));
                    commands.Register("test", _ => { });
                    resources.Register(new PlatformDispose(Observe));
                    throw new InvalidOperationException("abort Entry");
                };
                var runtime = new DtmApiRuntime(new FakeHost(game));
                runtime.Start(string.Empty);
                Assert(seen.SequenceEqual(new[] { true, false }) && runtime.OwnerRequiresRestart(owner),
                    "Rollback releases the newer resource, command and older resource in registration-reverse order.");
            }
            finally
            {
                AtomicOwnerProbeMod.EntryObserved = null;
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void FailedCodeModCleanupRunsAfterPartialEntryFailure()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string modDir = CreateEnabledFixtureModDirectory(dir, "ThrowAfterRegister");
                Directory.CreateDirectory(modDir);
                string assemblyPath = typeof(ThrowAfterRegisterProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                File.Copy(assemblyPath, Path.Combine(modDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(modDir, "manifest.json"),
                    "{ \"Name\": \"Throw After Register\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.ThrowAfterRegister\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\", \"EntryDll\": \"" + assemblyName + "\", \"EntryType\": \"" + (typeof(ThrowAfterRegisterProbeMod).FullName ?? nameof(ThrowAfterRegisterProbeMod)) + "\" }");

                ThrowAfterRegisterProbeMod.UpdateCalls = 0;
                var menu = new ConfigMenuRegistry();
                IConfigMenuRuntime menuRuntime = menu;
                var runtime = new DtmApiRuntime(new FakeHost(dir), menu);
                runtime.Start(string.Empty);
                runtime.Update();

                Assert(!runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == "DTMAPI.Tests.ThrowAfterRegister"), "A code mod that throws after partial registration must not stay loaded.");
                Assert(runtime.Diagnostics.GetErrors().Any(error => error.Owner == "DTMAPI.Tests.ThrowAfterRegister" &&
                    (error.Message.Contains("throw-after-register-probe", StringComparison.Ordinal) ||
                    error.Details.Contains("throw-after-register-probe", StringComparison.Ordinal))), "The partial entry failure should remain visible in diagnostics.");
                Assert(ThrowAfterRegisterProbeMod.UpdateCalls == 0, "Failed code-mod cleanup should remove event handlers registered before Entry threw.");
                Assert(runtime.ModRegistry.GetApi<IUnitProbeApi>("DTMAPI.Tests.ThrowAfterRegister") == null, "Failed code-mod cleanup should remove APIs registered before Entry threw.");
                Assert(!runtime.Input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Contains("F11", StringComparer.OrdinalIgnoreCase), "Failed code-mod cleanup should remove input buttons registered before Entry threw.");
                Assert(menuRuntime.GetPage("DTMAPI.Tests.ThrowAfterRegister") == null, "Failed code-mod cleanup should remove config pages registered before Entry threw.");
                Assert(!GetContent(runtime).FindAssets("json").Any(asset => asset.SourceModId.Equals("DTMAPI.Tests.ThrowAfterRegister", StringComparison.OrdinalIgnoreCase)), "A throwing Entry must not publish its owner content.");

                ModPackageStatus failure = runtime.GetModPackages().Single(mod => mod.UniqueID == "DTMAPI.Tests.ThrowAfterRegister");
                Assert(failure.State == ModPackageState.LoadFailed && runtime.OwnerRequiresRestart(failure.UniqueID),
                    "Failed initialization reports failure and cannot enter again in this process.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void ModMonitorErrorsBecomeRuntimeDiagnostics()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string modDir = CreateEnabledFixtureModDirectory(dir, "MonitorError");
                Directory.CreateDirectory(modDir);
                string assemblyPath = typeof(MonitorErrorProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                File.Copy(assemblyPath, Path.Combine(modDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(modDir, "manifest.json"),
                    "{ \"Name\": \"Monitor Error\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.MonitorError\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\", \"EntryDll\": \"" + assemblyName + "\", \"EntryType\": \"" + (typeof(MonitorErrorProbeMod).FullName ?? nameof(MonitorErrorProbeMod)) + "\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);

                Assert(runtime.LoadedMods.Any(mod => mod.Manifest.UniqueID == "DTMAPI.Tests.MonitorError"), "A mod that logs an internal error should remain loaded when Entry succeeds.");
                Assert(runtime.Diagnostics.GetErrors().Any(error => error.Owner == "DTMAPI.Tests.MonitorError"), "Mod monitor Error lines should become structured runtime diagnostics.");
                ModPackageStatus status = runtime.GetModPackages().Single(mod => mod.UniqueID == "DTMAPI.Tests.MonitorError");
                Assert(status.State == ModPackageState.Running && status.Reason.Length > 0, "Monitor errors from loaded mods stay running with the error shown, not reported as load failures.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void SaveAndTitleBoundariesPreserveProcessLifetimeOwnerServices()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var menu = new ConfigMenuRegistry();
                var runtime = new DtmApiRuntime(new FakeHost(dir), menu);
                runtime.Start(string.Empty);
                var owner = new ManifestModel { Name = "Process Owner", Author = "DTMAPI", Version = "1.0.0", UniqueID = "DTMAPI.Tests.ProcessOwner" };
                CreateEventsProxy(runtime, owner.UniqueID).GameLoop.UpdateTicked += (_, _) => { };
                IInputHelper ownerInput = runtime.Input.CreateOwnerBound(owner.UniqueID);
                ownerInput.RegisterKeybind("F13", "F13");
                runtime.ModRegistry.RegisterApiForOwner<IUnitProbeApi>(owner, new UnitProbeApi(owner.UniqueID));
                menu.Register(owner, () => { }, () => { });
                runtime.RecordInputFrame(new[]
                {
                    new InputButtonSample("F13", true, true, false),
                    new InputButtonSample("F14", true, true, false),
                    new InputButtonSample("F15", false, false, true)
                });
                ownerInput.IsDown(DtmButton.Parse("F14"));
                ownerInput.WasReleased(DtmButton.Parse("F15"));
                ownerInput.WasPressed(DtmButton.Parse("F16"));
                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) == 4, "The SaveLoaded fixture should contain one persistent registration and three transient owner-local snapshot watches.");
                Assert(runtime.Input.IsDown("F13") && runtime.Input.IsDown("F14") && runtime.Input.WasPressed("F13") && runtime.Input.WasPressed("F14") && runtime.Input.WasReleased("F15"), "The SaveLoaded fixture should contain transient down, pressed, and released state.");

                runtime.NotifySaveLoaded(isNewGame: false);

                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) == 1, "SaveLoaded must remove owner-local snapshot watches while retaining exactly the persistent registration root.");
                Assert(!ownerInput.IsDown("F13") && !ownerInput.IsDown("F14") && !ownerInput.WasPressed("F13") && !ownerInput.WasPressed("F14") && !ownerInput.WasReleased("F15"), "SaveLoaded must hide held/edge state behind neutral rearm without erasing physical truth.");
                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) > 0, "SaveLoaded must preserve persistent input registrations.");
                Assert(runtime.ModRegistry.GetApi<IUnitProbeApi>(owner.UniqueID) != null &&
                    ((IConfigMenuRuntime)menu).GetPage(owner.UniqueID) != null &&
                    runtime.Events.CountOwnerResources(owner.UniqueID) > 0,
                    "SaveLoaded must preserve process-lifetime Event, API, ConfigPage, and migration services.");

                runtime.RecordInputFrame(new[]
                {
                    new InputButtonSample("F14", true, true, false),
                    new InputButtonSample("F15", false, false, true)
                });
                ownerInput.IsDown(DtmButton.Parse("F14"));
                ownerInput.WasReleased(DtmButton.Parse("F15"));
                ownerInput.WasPressed(DtmButton.Parse("F16"));
                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) == 4, "Transient input watches should be able to rebuild after SaveLoaded without duplicating the persistent registration.");
                runtime.NotifyReturnedToTitle();

                Assert(runtime.ModRegistry.GetApi<IUnitProbeApi>(owner.UniqueID) != null, "Save/title boundaries must preserve process-lifetime APIs.");
                Assert(((IConfigMenuRuntime)menu).GetPage(owner.UniqueID) != null, "Save/title boundaries must preserve config pages.");
                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) > 0, "Save/title boundaries must preserve persistent input registrations.");
                Assert(runtime.Events.CountOwnerResources(owner.UniqueID) > 0, "Save/title boundaries must preserve event registrations.");
                Assert(runtime.Input.CountOwnerResources(owner.UniqueID) == 1, "ReturnedToTitle must clear rebuilt local snapshot watches while retaining the persistent registration.");
                Assert(!ownerInput.IsDown("F13") && !ownerInput.IsDown("F14") && !ownerInput.WasPressed("F13") && !ownerInput.WasPressed("F14") && !ownerInput.WasReleased("F15"), "ReturnedToTitle must require neutral before exposing a new input cycle.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void EventRemoveIsOwnerBound()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                IEventsHelper ownerA = CreateEventsProxy(runtime, "DTMAPI.Tests.OwnerA");
                IEventsHelper ownerB = CreateEventsProxy(runtime, "DTMAPI.Tests.OwnerB");
                int updateCalls = 0;
                EventHandler<UpdateTickedEventArgs> sharedHandler = (_, _) => updateCalls++;

                ownerA.GameLoop.UpdateTicked += sharedHandler;
                ownerB.GameLoop.UpdateTicked += sharedHandler;
                ownerA.GameLoop.UpdateTicked -= sharedHandler;

                runtime.Start(string.Empty);
                runtime.Update();
                Assert(updateCalls == 1, "Owner A removing a shared delegate must not remove Owner B's event subscription.");

                ownerB.GameLoop.UpdateTicked -= sharedHandler;
                runtime.Update();
                Assert(updateCalls == 1, "Owner B removing its own delegate should remove the remaining subscription.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static DtmApiRuntime StartSourceAuthorityRuntime(
            string gameDir,
            ulong workshopId,
            string workshopRoot,
            bool nativeSnapshotAvailable,
            bool nativeEnabled = true,
            int nativePriority = 20)
        {
            var runtime = new DtmApiRuntime(
                new FakeHost(gameDir),
                new ConfigMenuRegistry());
            runtime.UpdateNativeWorkshopSubscriptions(
                nativeSnapshotAvailable,
                "unit-test-native-owner",
                nativeSnapshotAvailable ? string.Empty : "unit-test-native-owner-unavailable",
                nativeSnapshotAvailable
                    ? new[] { new NativeWorkshopSubscription(workshopId, workshopRoot, nativeEnabled: nativeEnabled, nativePriority: nativePriority, nativeOfficialId: "Workshop." + workshopId.ToString(CultureInfo.InvariantCulture)) }
                    : Array.Empty<NativeWorkshopSubscription>());
            runtime.Start(string.Empty);
            return runtime;
        }

        private static void RuntimeUiBoundariesIsolateInputWithoutStoppingModUpdates()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
            string dir = NewTempGameDir();
            var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
            IEventsHelper events = CreateEventsProxy(runtime, "DTMAPI.Tests.Events");
            int pressed = 0;
            int updates = 0;
            int saveScopedPressed = 0;
            int gameplayScopedPressed = 0;
            events.Input.KeybindPressed += (_, _) => pressed++;
            events.Input.KeybindPressed += (_, e) =>
            {
                if (e.KeybindId == "save-ui-close")
                    saveScopedPressed++;
                else if (e.KeybindId == "gameplay-only")
                    gameplayScopedPressed++;
            };
            events.GameLoop.UpdateTicked += (_, _) => updates++;

            IInputHelper scopedInput = ((InputService)GetInput(runtime)).CreateOwnerBound("DTMAPI.Tests.Events");
            scopedInput.RegisterKeybind("save-ui-close", "Y", DtmInputScope.SaveLoaded);
            scopedInput.RegisterKeybind("gameplay-only", "F6", DtmInputScope.Gameplay);
            scopedInput.RegisterKeybind("F10", "F10");

            runtime.Start(string.Empty);
            runtime.UI.SetUiContext("Gameplay", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "unit test");
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
            runtime.Update();
            Assert(pressed == 1 && updates == 1, $"Gameplay context should deliver input and update events. pressed={pressed} updates={updates} open={runtime.UI.IsOpen} context={runtime.UI.InputContext}");

            runtime.UI.OpenOwnerBoundCustomMenu("DTMAPI.Tests.OwnerModal", "DTMAPI.Tests.Events");
            Assert(runtime.UI.BlocksGameplayHotkeys, "An owner modal should block gameplay input while leaving the shared update clock independent.");
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("Y", false, true, true) });
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("F6", false, true, true) });
            Assert(saveScopedPressed == 1, "A SaveLoaded-scoped keybind must remain targeted to its owner while that owner's in-save modal is open.");
            Assert(gameplayScopedPressed == 0, "A Gameplay-scoped keybind must remain blocked while an owner modal is open.");
            int pressedAfterSaveScopedUiInput = pressed;
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
            runtime.Update();
            Assert(pressed == pressedAfterSaveScopedUiInput && updates == 2, "Owner modal must not deliver gameplay input, while UpdateTicked continues with native world time.");
            Assert(!runtime.IsInputDown("F10"), "Blocked input should not leave a stuck down-state.");

            runtime.UI.Close();
            runtime.UI.SetUiContext("ModUiState", canDrawOverlay: true, gameplayHotkeysAllowed: false, reason: "official mod menu");
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
            Assert(pressed == pressedAfterSaveScopedUiInput, "Official UI contexts should expose a platform-modal audience and deliver no Mod input.");
            Assert(!runtime.IsInputDown("F10"), "Blocked official-menu input should not leave a stuck down-state.");
            runtime.Update();
            Assert(updates == 3, "Platform-modal input isolation must not stop the shared UpdateTicked clock.");

            runtime.UI.SetUiContext("Gameplay", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "unit test");
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
            runtime.Input.ClearFrame();
            runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
            runtime.Update();
            Assert(pressed == pressedAfterSaveScopedUiInput + 1 && updates == 4, $"Gameplay input should resume after closing the menu while updates remain continuous. pressed={pressed}/{pressedAfterSaveScopedUiInput + 1} updates={updates}/4");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void PrepareFileSinkFailure(string gameDir)
        {
            string latestLogPath = Path.Combine(gameDir, "DTMAPI", "logs", "latest.log");
            Directory.CreateDirectory(latestLogPath);
        }

        private static bool PathsEqual(string left, string right)
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPathUnder(string path, string root)
        {
            string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
            return !Path.IsPathRooted(relative) &&
                !relative.Equals("..", StringComparison.Ordinal) &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
        }

        private static void DeleteDirectoryQuietly(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch
            {
            }
        }

        private static void WriteManifest(string gameDir, string folderName, string json)
        {
            string modDir = CreateEnabledFixtureModDirectory(gameDir, folderName);
            Directory.CreateDirectory(modDir);
            File.WriteAllText(Path.Combine(modDir, "manifest.json"), json);
        }

        private static IConfigHelper GetConfig(DtmApiRuntime runtime)
        {
            PropertyInfo? configProperty = typeof(DtmApiRuntime).GetProperty("Config", BindingFlags.Instance | BindingFlags.NonPublic);
            return (IConfigHelper)(configProperty?.GetValue(runtime) ?? throw new InvalidOperationException("Runtime config helper should exist."));
        }

        private static IInputHelper GetInput(DtmApiRuntime runtime)
        {
            PropertyInfo? inputProperty = typeof(DtmApiRuntime).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic);
            return (IInputHelper)(inputProperty?.GetValue(runtime) ?? throw new InvalidOperationException("Runtime input helper should exist."));
        }

        private static IContentQueryHelper GetContent(DtmApiRuntime runtime)
        {
            PropertyInfo? contentProperty = typeof(DtmApiRuntime).GetProperty("Content", BindingFlags.Instance | BindingFlags.NonPublic);
            return (IContentQueryHelper)(contentProperty?.GetValue(runtime) ?? throw new InvalidOperationException("Runtime content helper should exist."));
        }

        private static void DispatchOneSecondUpdateTicked(DtmApiRuntime runtime, uint second)
        {
            PropertyInfo? eventsProperty = typeof(DtmApiRuntime).GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic);
            object events = eventsProperty?.GetValue(runtime) ?? throw new InvalidOperationException("Runtime events should exist.");
            MethodInfo dispatch = events.GetType().GetMethod("DispatchOneSecondUpdateTicked", BindingFlags.Instance | BindingFlags.Public) ?? throw new InvalidOperationException("DispatchOneSecondUpdateTicked should exist.");
            dispatch.Invoke(events, new object[] { second });
        }

        private sealed class ThrowingLogHost : IRuntimeHost
        {
            public ThrowingLogHost(string gamePath)
            {
                GamePath = gamePath;
                PluginPath = Path.Combine(gamePath, "BepInEx", "plugins");
            }

            public string GamePath { get; }
            public string PluginPath { get; }
            public string HostName => "ThrowingLogHost";
            public void Log(string message) => throw new InvalidOperationException("injected-host-info-log-failure");
            public void LogWarning(string message) => throw new InvalidOperationException("injected-host-warning-log-failure");
            public void LogError(string message, Exception? exception = null) => throw new InvalidOperationException("injected-host-error-log-failure");
        }

        [DataContract]
        private sealed class SampleConfig
        {
            [DataMember] public bool Enabled { get; set; } = true;
            [DataMember] public int Count { get; set; } = 7;
        }

        public interface ISecondProbeApi
        {
            string Owner { get; }
        }

        private static void RegistryLateFactoryResultsAreDiscarded()
        {
            foreach (string operation in new[] { "provider-close", "consumer-close", "provider-replace" })
            {
                var registry = new ModRegistryService();
                var provider = new ManifestModel { UniqueID = "DTMAPI.Tests.LateProvider" };
                var consumer = new ManifestModel { UniqueID = "DTMAPI.Tests.LateConsumer" };
                bool active = true;
                var factory = new LateFactoryProbe(() =>
                {
                    if (operation == "consumer-close")
                    {
                        active = false;
                        registry.RemoveOwner(consumer.UniqueID);
                    }
                    else
                    {
                        registry.RemoveOwner(provider.UniqueID);
                        if (operation == "provider-replace")
                            registry.RegisterApiForOwner<IUnitProbeApi>(provider, new DualProbeApi("replacement"));
                    }
                });
                registry.RegisterApiForOwner<IUnitProbeApi>(provider, factory);
                IModRegistry owned = registry.CreateOwnerBoundRegistry(consumer, () =>
                {
                    if (!active) throw new InvalidOperationException("consumer inactive");
                });
                bool rejected = false;
                try { owned.GetApi<IUnitProbeApi>(provider.UniqueID); }
                catch (InvalidOperationException ex) { rejected = ex.Message.Contains("inactive", StringComparison.Ordinal); }
                Assert(rejected && factory.Facade.Deactivated && registry.CountOwner(consumer.UniqueID) == 0,
                    "A factory result after " + operation + " must be deactivated and never retained as a consumer facade.");
                if (operation == "provider-replace")
                    Assert(registry.GetApi<IUnitProbeApi>(provider.UniqueID)?.Owner == "replacement",
                        "Discarding an old factory result must not remove the replacement provider API.");
                registry.RemoveOwner(provider.UniqueID);
                Assert(registry.TotalRootCount == 0, "Late-factory rejection must leave no hidden API or facade roots.");
            }
        }

        private sealed class LateFactoryProbe : IUnitProbeApi, IOwnerBoundApiFactory
        {
            private readonly Action duringCreate;
            internal LateFactoryProbe(Action duringCreate) { this.duringCreate = duringCreate; }
            public string Owner => "factory";
            internal LateFacadeProbe Facade { get; } = new LateFacadeProbe();
            public object CreateOwnerBoundApi(Type apiType, IManifest consumer, Action ensureOwnerActive)
            {
                duringCreate();
                return Facade;
            }
        }

        private sealed class LateFacadeProbe : IUnitProbeApi, IOwnerBoundApiFacade
        {
            public string Owner => "facade";
            internal bool Deactivated { get; private set; }
            public void Deactivate() { Deactivated = true; }
        }

        public sealed class DualProbeApi : IUnitProbeApi, ISecondProbeApi
        {
            public DualProbeApi(string owner) => Owner = owner;
            public string Owner { get; }
        }

        private sealed class WeakPayload
        {
            public byte[] Buffer { get; } = new byte[1024];
        }
    }
}
