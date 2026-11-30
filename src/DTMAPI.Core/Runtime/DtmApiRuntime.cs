using System.Text.RegularExpressions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Text;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Services;
using DTMAPI.Internal.Authoring;

namespace DTMAPI.Core.Runtime
{
    public sealed partial class DtmApiRuntime
    {
        public const string ApiVersion = DtmApiBuildVersion.ReleaseVersion;
        public const string BinaryVersion = DtmApiBuildVersion.BinaryFileVersion;

        private readonly IRuntimeHost host;
        private readonly IDtmConfigMenuApi? configMenuApi;
        private readonly IConfigMenuRuntime? configMenuRuntime;
        private readonly List<DiscoveredMod> discoveredMods = new List<DiscoveredMod>();
        private readonly List<DiscoveredMod> loadedMods = new List<DiscoveredMod>();
        private DependencyAssemblyLoader? activeDependencyLoader;
        private readonly ModPackageLoader packageLoader;
        private DiscoveredMod[] discoveredModsSnapshot = Array.Empty<DiscoveredMod>();
        private DiscoveredMod[] loadedModsSnapshot = Array.Empty<DiscoveredMod>();
        private IReadOnlyList<DiscoveredMod> discoveredModsView = Array.AsReadOnly(Array.Empty<DiscoveredMod>());
        private IReadOnlyList<DiscoveredMod> loadedModsView = Array.AsReadOnly(Array.Empty<DiscoveredMod>());
        private readonly Dictionary<string, DiscoveredMod> discoveredById = new Dictionary<string, DiscoveredMod>(StringComparer.OrdinalIgnoreCase);
        private readonly ModOwnerInstanceStore ownerInstances = new ModOwnerInstanceStore();
        private readonly Dictionary<string, List<Action>> entryRegistrations = new Dictionary<string, List<Action>>(StringComparer.OrdinalIgnoreCase);

        internal void TrackEntryRegistration(string owner, Action release)
        {
            if (modOwnerLifecycle.TryGetState(owner, out var state) && state == ModOwnerLifecycleState.Entering)
            {
                if (!entryRegistrations.TryGetValue(owner, out var registrations))
                    entryRegistrations.Add(owner, registrations = new List<Action>());
                registrations.Add(release);
            }
        }

        private void ReleaseEntryRegistrations(string owner)
        {
            if (!entryRegistrations.TryGetValue(owner, out var registrations)) return;
            entryRegistrations.Remove(owner);
            for (int i = registrations.Count - 1; i >= 0; i--)
            {
                try { registrations[i](); }
                catch (Exception ex) { Diagnostics.RecordError(owner, "清理 Mod 注册项失败。", ex.ToString()); }
            }
        }

        private readonly RuntimeBoundarySlot<Action<int?, bool>> saveSessionLoadedBoundary = new RuntimeBoundarySlot<Action<int?, bool>>();
        private readonly RuntimeBoundarySlot<Action> returnedToTitleBoundary = new RuntimeBoundarySlot<Action>();
        private readonly RuntimeBoundarySlot<Action<int, bool>> nativeLoadGameReturnedBoundary = new RuntimeBoundarySlot<Action<int, bool>>();
        private readonly RuntimeBoundarySlot<Action> nativeGameFrameBoundary = new RuntimeBoundarySlot<Action>();
        private readonly OwnerServiceManager ownerServices;
        private readonly PlatformRuntimeServices platformServices;
        private readonly ModOwnerLifecycleCoordinator modOwnerLifecycle = new ModOwnerLifecycleCoordinator();
        private readonly IModPatchCleanup? modPatchCleanup;

        private DateTimeOffset lastSecondTick = DateTimeOffset.Now;
        private IReadOnlyList<UnreadablePackage> unreadablePackages = Array.Empty<UnreadablePackage>();
        private NativeWorkshopSubscriptionSnapshot nativeWorkshopSubscriptions = NativeWorkshopSubscriptionSnapshot.Unavailable("GameBridge has not captured the native subscription owner yet.");
        private ulong updateTick;
        private uint secondTick;
        private int? currentLoadingSlot;
        private int runtimeThreadId;
        private bool started;
        internal RuntimeLanguageSource LanguageSource { get; } = new RuntimeLanguageSource();

        internal DtmApiRuntime(IRuntimeHost host, IDtmConfigMenuApi? configMenuApi, IModPatchCleanup modPatchCleanup)
            : this(host, configMenuApi)
        {
            this.modPatchCleanup = modPatchCleanup;
        }

        public DtmApiRuntime(IRuntimeHost host, IDtmConfigMenuApi? configMenuApi = null)
        {
            this.host = host;
            packageLoader = new ModPackageLoader(this);
            this.configMenuApi = configMenuApi;
            configMenuRuntime = configMenuApi as IConfigMenuRuntime;
            runtimeThreadId = Thread.CurrentThread.ManagedThreadId;
            Paths = new RuntimePaths(host.GamePath, host.PluginPath);
            Diagnostics = new DiagnosticsService(Paths);
            platformServices = new PlatformRuntimeServices(() => Thread.CurrentThread.ManagedThreadId == runtimeThreadId, Diagnostics);
            platformServices.TrackEntryRegistration = TrackEntryRegistration;
            ownerServices = new OwnerServiceManager(platformServices);
            Events = new EventManager(Diagnostics, TrackEntryRegistration);
            Config = new ConfigService(Paths, Diagnostics);
            ModRegistry = new ModRegistryService { TrackEntryRegistration = TrackEntryRegistration };
            Workshop = new WorkshopService();
            Content = new ContentQueryService(Diagnostics);
            Input = new InputService { TrackEntryRegistration = TrackEntryRegistration };
            UI = new UiRuntimeService(ExportLogs, Diagnostics.RecordError);
            UI.TrackEntryRegistration = TrackEntryRegistration;
            ConfigDialogs = new ConfigMenuDialogService(UI, () => EnsureModHelperRuntimeThread("ConfigDialog"),
                (owner, ex) => Diagnostics.RecordError(owner, "配置窗口回调失败。", ex.ToString()));
            configMenuRuntime?.ConfigureDialogs(ConfigDialogs);
            configMenuRuntime?.OnPageRegistered(owner => TrackEntryRegistration(owner, () => configMenuRuntime.RemoveOwner(owner)));
        }

        public RuntimePaths Paths { get; }
        public DiagnosticsService Diagnostics { get; }
        public UiRuntimeService UI { get; }
        internal ConfigMenuDialogService ConfigDialogs { get; }
        internal IConfigMenuRuntime? ConfigMenuRuntime => configMenuRuntime;
        internal EventManager Events { get; }
        internal ConfigService Config { get; }
        internal ModRegistryService ModRegistry { get; }
        internal WorkshopService Workshop { get; }
        internal ContentQueryService Content { get; }
        internal InputService Input { get; }
        public IMonitor RuntimeMonitor { get; private set; } = NullMonitor.Instance;
        public IReadOnlyList<DiscoveredMod> DiscoveredMods => discoveredModsView;
        public IReadOnlyList<DiscoveredMod> LoadedMods => loadedModsView;

        internal void ConfigureLanguageProvider(Func<string?>? provider)
        {
            LanguageSource.SetNativeLanguageProvider(provider);
        }
        internal void UpdateNativeWorkshopSubscriptions(bool available, string source, string failure, IEnumerable<NativeWorkshopSubscription> subscriptions)
        {
            NativeWorkshopSubscriptionSnapshot snapshot = available
                ? NativeWorkshopSubscriptionSnapshot.Captured(source, failure, subscriptions ?? Array.Empty<NativeWorkshopSubscription>())
                : NativeWorkshopSubscriptionSnapshot.Unavailable(failure);
            nativeWorkshopSubscriptions = snapshot;
        }
        internal bool OwnerRequiresRestart(string ownerId) => modOwnerLifecycle.RequiresRestart(ownerId);
        internal bool IsRuntimeThread => Thread.CurrentThread.ManagedThreadId == runtimeThreadId;
        public event Action<int?, bool>? SaveSessionLoaded
        {
            add => saveSessionLoadedBoundary.Add(value);
            remove => saveSessionLoadedBoundary.Remove(value);
        }

        public event Action? ReturnedToTitleBoundary
        {
            add => returnedToTitleBoundary.Add(value);
            remove => returnedToTitleBoundary.Remove(value);
        }

        internal event Action<int, bool>? NativeLoadGameReturned
        {
            add => nativeLoadGameReturnedBoundary.Add(value);
            remove => nativeLoadGameReturnedBoundary.Remove(value);
        }

        internal event Action? NativeGameFrame
        {
            add => nativeGameFrameBoundary.Add(value);
            remove => nativeGameFrameBoundary.Remove(value);
        }

        private void InvokeRuntimeBoundary(RuntimeBoundarySlot<Action> boundary, string boundaryName)
        {
            Action[] handlers = boundary.Snapshot;
            for (int index = 0; index < handlers.Length; index++)
            {
                Action handler = handlers[index];
                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    RecordRuntimeBoundaryFailure(boundaryName, handler, ex);
                }
            }
        }

        private void InvokeRuntimeBoundary<TFirst, TSecond>(
            RuntimeBoundarySlot<Action<TFirst, TSecond>> boundary,
            string boundaryName,
            TFirst first,
            TSecond second)
        {
            Action<TFirst, TSecond>[] handlers = boundary.Snapshot;
            for (int index = 0; index < handlers.Length; index++)
            {
                Action<TFirst, TSecond> handler = handlers[index];
                try
                {
                    handler(first, second);
                }
                catch (Exception ex)
                {
                    RecordRuntimeBoundaryFailure(boundaryName, handler, ex);
                }
            }
        }

        private void RecordRuntimeBoundaryFailure(string boundaryName, Delegate handler, Exception ex)
        {
            string target = handler.Method.DeclaringType?.FullName ?? handler.Method.Name;
            Diagnostics.RecordErrorOnce(
                "DTMAPI.Runtime",
                boundaryName + " 回调失败：" + target + "." + handler.Method.Name, ex.ToString());
        }

        private void RemoveFailedModPatches(string ownerId)
        {
            if (activeDependencyLoader != null && !runtimeModuleIds.Contains(ownerId, StringComparer.OrdinalIgnoreCase))
            {
                // Mod disposal has finished. Include dependencies it loaded while cleaning up.
                var bindings = activeDependencyLoader.GetBindings().Where(pair => pair.Value.Contains(ownerId, StringComparer.OrdinalIgnoreCase)).ToArray();
                var exclusive = bindings.Where(pair => pair.Value.Length == 1).Select(pair => pair.Key).ToArray();
                var shared = bindings.Where(pair => pair.Value.Length > 1).Select(pair => pair.Key).ToArray();
                string hint = discoveredById.TryGetValue(ownerId, out var mod) ? mod.Classification.ExpectedHarmonyOwner : "";
                try
                {
                    var result = modPatchCleanup?.RemovePatches(exclusive, shared, hint)
                        ?? (bindings.Length == 0
                            ? ModPatchCleanupResult.None("此 Mod 没有加载程序集。")
                            : new ModPatchCleanupResult(0, 0, 1, "无法清理此 Mod 的补丁，请重启游戏。"));
                    if (result.FailureCount != 0 || result.RemainingResources != 0)
                        Diagnostics.RecordError(ownerId, "Mod 补丁未清理完，需要重启。", result.Details);
                }
                catch (Exception ex)
                {
                    Diagnostics.RecordError(ownerId, "清理 Mod 补丁失败，需要重启。", ex.ToString());
                }
            }
        }

        // 构建提交号由安装器写在 release-manifest.json 里，记在运行日志第一行；没有这个文件时记"未知"。
        private static string ReadBuildCommit(string dtmApiPath)
        {
            string path = Path.Combine(dtmApiPath, "release-manifest.json");
            if (!File.Exists(path)) return string.Empty;
            try
            {
                Match match = Regex.Match(File.ReadAllText(path), "\"BuildCommit\"\\s*:\\s*\"([0-9a-fA-F]+)\"");
                return match.Success ? match.Groups[1].Value : string.Empty;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        internal FileMonitor MonitorFor(string owner) => new FileMonitor(Diagnostics.Log!, owner);

        public void Start(string gameVersion)
        {
            if (started)
                return;
            started = true;
            runtimeThreadId = Thread.CurrentThread.ManagedThreadId;
            Paths.Ensure();
            string latestLog = Path.Combine(Paths.LogsPath, "latest.log");
            string? logRotationWarning = LatestLogRotator.TryRotateLatest(latestLog);
            Diagnostics.LatestLogPath = latestLog;
            var earlyErrors = Diagnostics.GetErrors();
            Diagnostics.Log = new RuntimeLog(host, latestLog, Diagnostics.RecordLoggedError);
            RuntimeMonitor = MonitorFor("DTMAPI");
            string buildCommit = ReadBuildCommit(Paths.DtmApiPath);
            RuntimeMonitor.Log($"DTMAPI Runtime {ApiVersion}，BuildCommit {(buildCommit.Length == 0 ? "未知" : buildCommit)}，游戏版本 {(string.IsNullOrWhiteSpace(gameVersion) ? "未知" : gameVersion)}。");
            RuntimeMonitor.Log($"系统 {Environment.OSVersion}，宿主 {host.HostName}。");
            RuntimeMonitor.Log("游戏目录 " + Paths.GamePath);
            RuntimeMonitor.Log("数据目录 " + OfficialModEnablementIndex.GetDolocPersistentRoot());
            if (logRotationWarning != null) RuntimeMonitor.Log("无法归档上次日志：" + logRotationWarning, LogLevel.Warn);
            foreach (var error in earlyErrors)
                Diagnostics.Log.Write(error.Owner, error.Message + " " + error.Details, LogLevel.Error, record: false);

            ModRegistry.RegisterRuntimeProvider(CreateRuntimeManifest());
            if (configMenuApi != null)
            {
                IManifest configMenuManifest = CreateConfigMenuManifest();
                RegisterRuntimeApi<IDtmConfigMenuApi>(configMenuManifest, configMenuApi);
            }

            InitializeRuntimeModules();
            using (var packageReads = new StartupPackageReadTransaction())
            {
                DiscoverMods(packageReads);
                LoadMods(packageReads);
                foreach (var mod in GetModPackages()) LogPackage(mod);
            }
            RefreshConfigPageLocks();
            platformServices.ReturnToTitle(completed: true);
            Events.DispatchGameLaunched();
        }

        public void Update()
        {
            try
            {
                platformServices.BeginTick(updateTick + 1);
                updateTick++;
                platformServices.Drain();
                Events.DispatchUpdateTicked(updateTick);
                DateTimeOffset now = DateTimeOffset.Now;
                if ((now - lastSecondTick).TotalSeconds >= 1)
                {
                    secondTick++;
                    lastSecondTick = now;
                    Events.DispatchOneSecondUpdateTicked(secondTick);
                    // Global patch auditing is an explicit diagnostic, never a timer gate.
                }
            }
            finally
            {
                Input.ClearFrame();
            }
        }

        internal IReadOnlyList<string> GetInputButtonsToSample() => Input.GetButtonsToSample(CreateInputAudienceSnapshot());

        internal void RecordInputFrame(IReadOnlyList<InputButtonSample> buttonSamples)
        {
            InputAudienceSnapshot audience = CreateInputAudienceSnapshot();
            Input.RecordFrame(audience, buttonSamples, Events.DispatchKeybindPressed);
        }

        public bool IsInputDown(string button) => Input.IsDown(button);

        private DtmInputScope GetCurrentInputScope()
        {
            string context = UI.InputContext ?? string.Empty;
            if (context.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0 ||
                context.IndexOf("Home", StringComparison.OrdinalIgnoreCase) >= 0)
                return DtmInputScope.Title;
            return UI.GameplayHotkeysAllowed && !UI.IsOpen ? DtmInputScope.Gameplay : DtmInputScope.SaveLoaded;
        }

        private InputAudienceSnapshot CreateInputAudienceSnapshot()
        {
            DtmInputScope scope = GetCurrentInputScope();
            if (UI.IsOpen)
            {
                return UI.ActiveMenuOwnerId.Length > 0
                    ? new InputAudienceSnapshot(InputAudienceMode.OwnerModal, UI.ActiveMenuOwnerId, scope, UI.OverlaySessionSequence)
                    : new InputAudienceSnapshot(InputAudienceMode.PlatformModal, string.Empty, scope, UI.OverlaySessionSequence);
            }

            if (!UI.GameplayHotkeysAllowed && scope != DtmInputScope.Title)
                return new InputAudienceSnapshot(InputAudienceMode.PlatformModal, string.Empty, scope, UI.OverlaySessionSequence);
            return new InputAudienceSnapshot(InputAudienceMode.Normal, string.Empty, scope, UI.OverlaySessionSequence);
        }

        public void NotifyReturnHomeRequested()
        {
            platformServices.ReturnToTitle(completed: false);
        }

        public void NotifyLoadGameRequested(int slot)
        {
            currentLoadingSlot = slot;
            platformServices.BeginSaveAttempt();

            RuntimeMonitor.Log($"正在读取第 {slot + 1} 槽。");
        }

        public void NotifyLoadGameReturned(int slot, bool result)
        {
            if (!result) RuntimeMonitor.Log($"第 {slot + 1} 槽读取失败。", LogLevel.Warn);
            platformServices.CompleteSaveAttempt(result);
            InvokeRuntimeBoundary(nativeLoadGameReturnedBoundary, "读取存档结束", slot, result);
        }

        internal void BeginOwnerEntry(string ownerId)
        {
            modOwnerLifecycle.BeginEntry(ownerId);
        }

        internal void ActivateOwnerEntry(IManifest manifest)
        {
            ModRegistry.AddLoaded(manifest);
            modOwnerLifecycle.Activate(manifest.UniqueID);
            entryRegistrations.Remove(manifest.UniqueID);
        }

        internal bool HasOwnerInstance(string ownerId) => ownerInstances.HasPublished(ownerId);
        internal DtmMod? GetOwnerInstance(string ownerId) => ownerInstances.GetPublished(ownerId);

        internal void NotifyNativeGameFrame()
        {
            InvokeRuntimeBoundary(nativeGameFrameBoundary, "游戏帧更新");
        }

        public void NotifySaveLoaded(bool isNewGame)
        {
            ConfigDialogs.Clear();
            platformServices.ObserveAfterLoad();
            RuntimeMonitor.Log(currentLoadingSlot.HasValue ? $"已进入第 {currentLoadingSlot + 1} 槽。" : "已进入游戏。");
            // Clear the previous save's input before notifying Mod callbacks.
            Input.ClearTransientState();
            InvokeRuntimeBoundary(saveSessionLoadedBoundary, "进入存档", currentLoadingSlot, isNewGame);
            Events.DispatchSaveLoaded(currentLoadingSlot, isNewGame);
        }

        public bool TryNotifySaveSaving(int? slot) => Events.TryDispatchSaveSaving(slot ?? currentLoadingSlot);

        public void NotifySaveSaved(int? slot)
        {
            slot ??= currentLoadingSlot;
            RuntimeMonitor.Log(slot.HasValue ? $"已保存第 {slot + 1} 槽。" : "已保存游戏。");
            Events.DispatchSaveSaved(slot);
        }

        public void NotifyReturnedToTitle()
        {
            ConfigDialogs.Clear();
            platformServices.ReturnToTitle(completed: true);
            if (currentLoadingSlot.HasValue) RuntimeMonitor.Log("已回到标题页。");
            currentLoadingSlot = null;
            Input.ClearTransientState();
            InvokeRuntimeBoundary(returnedToTitleBoundary, "返回标题页");
            Events.DispatchReturnedToTitle();
        }

        public void NotifyWorkshopModListChanged()
        {
            var previous = GetModPackages().ToLookup(mod => mod.RootPath, StringComparer.OrdinalIgnoreCase);
            using (var packageReads = new StartupPackageReadTransaction())
            {
                DiscoverMods(packageReads);
                LoadMods(packageReads, late: true);
                foreach (var mod in GetModPackages())
                    if (!previous[mod.RootPath].Any(old => old.UniqueID.Equals(mod.UniqueID, StringComparison.OrdinalIgnoreCase) &&
                        old.State == mod.State && old.OfficialEnabled == mod.OfficialEnabled && old.Version == mod.Version))
                        LogPackage(mod);
            }
            Events.DispatchWorkshopModListChanged(discoveredMods.Count);
            ShowModListChanges();
        }

        // Keys already shown after an earlier page close, so each change pops up once.
        private HashSet<string> shownModChanges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private void ShowModListChanges()
        {
            var mods = GetModPackages();
            var stopping = mods.Where(mod => mod.State == ModPackageState.PendingDisable).ToArray();
            var starting = mods.Where(mod => mod.State == ModPackageState.PendingActivation).ToArray();
            var failed = mods.Where(mod => mod.State == ModPackageState.LoadFailed && mod.OfficialEnabled && !mod.Loaded).ToArray();
            var current = new HashSet<string>(
                stopping.Select(mod => "stop:" + mod.UniqueID)
                    .Concat(starting.Select(mod => "start:" + mod.UniqueID))
                    .Concat(failed.Select(mod => "failed:" + mod.UniqueID)),
                StringComparer.OrdinalIgnoreCase);
            var shown = shownModChanges;
            shownModChanges = current;
            stopping = stopping.Where(mod => !shown.Contains("stop:" + mod.UniqueID)).ToArray();
            starting = starting.Where(mod => !shown.Contains("start:" + mod.UniqueID)).ToArray();
            failed = failed.Where(mod => !shown.Contains("failed:" + mod.UniqueID)).ToArray();
            if (stopping.Length == 0 && starting.Length == 0 && failed.Length == 0) return;

            var lines = new List<string>();
            if (starting.Length != 0) lines.Add("重启后生效：" + string.Join("、", starting.Select(mod => mod.Name)));
            if (stopping.Length != 0) lines.Add("重启后停用：" + string.Join("、", stopping.Select(mod => mod.Name)));
            if (failed.Length != 0)
            {
                if (lines.Count != 0) { lines.Add(""); lines.Add("加载失败 Failed："); }
                var errors = Diagnostics.GetErrors();
                foreach (var mod in failed)
                    lines.Add(mod.Name + "：" + errors.Last(error => error.Owner.Equals(mod.UniqueID, StringComparison.OrdinalIgnoreCase)).Message);
            }
            string title = stopping.Length + starting.Length != 0 ? "需要重启 Restart" : "加载失败 Failed";
            string message = string.Join("\n", lines);
            ConfigDialogs.TryShow("DTMAPI", new DtmConfigDialog(title, message,
                new[] { new DtmConfigDialogButton("ok", "知道了") }, "ok"), _ => { }, out _);
        }

        public void RegisterRuntimeApi<TApi>(IManifest owner, TApi api) where TApi : class
        {
            RegisterRuntimeApi(owner, api, ownerBoundFactory: null);
        }

        internal void RegisterRuntimeApi<TApi>(IManifest owner, TApi api, IOwnerBoundApiFactory? ownerBoundFactory) where TApi : class
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (api == null)
                throw new ArgumentNullException(nameof(api));
            if (string.IsNullOrWhiteSpace(owner.UniqueID))
                throw new ArgumentException("Manifest UniqueID is required.", nameof(owner));
            if (!ModRegistry.IsRuntimeProvider(owner.UniqueID) && ModRegistry.IsLoaded(owner.UniqueID))
            {
                throw new InvalidOperationException(
                    "Process-lifetime owner '" + owner.UniqueID + "' conflicts with an already loaded source-managed owner. " +
                    "A process provider can't share or replace an ordinary owner in the same process.");
            }
            ModRegistry.RegisterProcessLifetimeApiForOwner(owner, api, ownerBoundFactory);

        }

        public string ExportLogs()
        {
            string report = Diagnostics.ExportLogs();
            RuntimeMonitor.Log("日志已导出到 DTMAPI/reports/" + Path.GetFileName(report));
            return report;
        }

        public void NotifyRuntimeShutdown()
        {
            ConfigDialogs.Clear();
            platformServices.Shutdown();
            RuntimeMonitor.Log("正在退出游戏。");
            foreach (DiscoveredMod mod in loadedMods.AsEnumerable().Reverse().ToArray())
                DisposeMod(mod.Manifest.UniqueID);
            runtimeComponents?.Dispose();
            activeDependencyLoader?.Dispose();
            activeDependencyLoader = null;
            Diagnostics.Log?.Dispose();
        }

        // 设置页和运行日志都从这里读取包状态：DTMAPI 找到的每个包现在怎么样。
        internal IReadOnlyList<ModPackageStatus> GetModPackages() => ModPackageStatus.Build(
            discoveredModsSnapshot,
            loadedModsSnapshot,
            unreadablePackages,
            Diagnostics.GetErrors(),
            modOwnerLifecycle.GetRestartRequiredOwners(),
            mod => packageLoader.GetRestartReason(mod));

        private void LogPackage(ModPackageStatus mod)
        {
            if (mod.State == ModPackageState.LoadFailed) return; // 加载错误已包含包名、版本和来源。
            string source = mod.Source == "Workshop" ? "创意工坊 " + Path.GetFileName(mod.RootPath) : "本地";
            string reason = mod.Reason.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (reason.StartsWith("未找到官方启用状态文件：", StringComparison.Ordinal))
                reason = "未找到 SAVE/mod_infos.json，请先打开游戏的 Mod 页面";
            string status = mod.State == ModPackageState.Running ? "已加载" :
                mod.State == ModPackageState.PendingDisable ? "已停用，重启后生效" :
                mod.State == ModPackageState.NotEnabled && reason.EndsWith("禁用。", StringComparison.Ordinal) ? "未启用" :
                "未加载：" + reason.TrimEnd('。');
            MonitorFor(mod.UniqueID.Length == 0 ? "DTMAPI" : mod.UniqueID).Log($"{mod.Name} {mod.Version}（{source}），{status}。");
        }

        private bool IsReservedRuntimeOwnerId(string uniqueId)
        {
            return ModRegistry.IsRuntimeProvider(uniqueId) ||

                uniqueId.Equals("DTMAPI", StringComparison.OrdinalIgnoreCase) ||
                uniqueId.Equals("DTMAPI.ModConfigMenu", StringComparison.OrdinalIgnoreCase) ||
                uniqueId.Equals("DTMAPI.GameBridge.DolocTown", StringComparison.OrdinalIgnoreCase);
        }

        private void DiscoverMods(StartupPackageReadTransaction? packageReads = null)
        {
            discoveredMods.Clear();
            discoveredById.Clear();
            var scanner = new ModScanner(
                Paths,
                nativeWorkshopSubscriptions,
                packageReads);
            IReadOnlyList<DiscoveredMod> discovered = scanner.Discover();
            unreadablePackages = scanner.Unreadable.ToArray();
            foreach (DiscoveredMod mod in discovered)
            {
                discoveredMods.Add(mod);
                if (!string.IsNullOrWhiteSpace(mod.Manifest.UniqueID) && !discoveredById.ContainsKey(mod.Manifest.UniqueID))
                    discoveredById.Add(mod.Manifest.UniqueID, mod);
            }
            PublishDiscoveredModsSnapshot();
            foreach (string error in scanner.Errors)
                Diagnostics.RecordError("DTMAPI.ModScanner", "无法读取 Mod 清单：" + error, string.Empty);
            foreach (string warning in scanner.Warnings)
            {
                RuntimeMonitor.Log("扫描 Mod 清单：" + warning, LogLevel.Warn);
            }
            Workshop.SetMods(discoveredMods);
        }

        private int LoadMods(StartupPackageReadTransaction? packageReads = null, bool late = false)
        {
            var residentIds = new HashSet<string>(loadedMods.Select(mod => mod.Manifest.UniqueID), StringComparer.OrdinalIgnoreCase);
            var available = loadedMods.Concat(discoveredMods.Where(mod => mod.OfficialEnabled && !residentIds.Contains(mod.Manifest.UniqueID))).ToArray();
            if (activeDependencyLoader == null)
                activeDependencyLoader = new DependencyAssemblyLoader(available, ModRegistry.RuntimeProviders,
                    message => RuntimeMonitor.Log(message, LogLevel.Warn), Paths.GamePath, packageReads);
            else
                activeDependencyLoader.UpdatePackages(available, ModRegistry.RuntimeProviders, packageReads);
            var byId = available.ToDictionary(mod => mod.Manifest.UniqueID, StringComparer.OrdinalIgnoreCase);
            var ordered = activeDependencyLoader.Plan.LoadOrder.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            ordered.AddRange(available.Where(mod => !ordered.Contains(mod)));
            var ready = ordered.Where(mod => !IsReservedRuntimeOwnerId(mod.Manifest.UniqueID) &&
                !activeDependencyLoader.Plan.Blocked.ContainsKey(mod.Manifest.UniqueID));
            if (frozenLoadPlan == null)
                frozenLoadPlan = new FrozenModLoadPlan(ready);
            else
                frozenLoadPlan.Append(ready);
            int loadedNow = 0;
            foreach (DiscoveredMod mod in ordered)
                if (packageLoader.Load(mod, activeDependencyLoader, late)) loadedNow++;
            RefreshConfigPageLocks();
            return loadedNow;
        }

        private void PublishDiscoveredModsSnapshot()
        {
            discoveredModsSnapshot = discoveredMods.ToArray();
            discoveredModsView = Array.AsReadOnly(discoveredModsSnapshot);
        }

        private void PublishLoadedModsSnapshot()
        {
            if (loadedModsSnapshot.Length == loadedMods.Count)
            {
                bool unchanged = true;
                for (int index = 0; index < loadedModsSnapshot.Length; index++)
                {
                    if (!ReferenceEquals(loadedModsSnapshot[index], loadedMods[index]))
                    {
                        unchanged = false;
                        break;
                    }
                }
                if (unchanged)
                    return;
            }
            loadedModsSnapshot = loadedMods.ToArray();
            loadedModsView = Array.AsReadOnly(loadedModsSnapshot);
        }

        private readonly HashSet<string> runtimeConfigOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal void RegisterRuntimeConfigOwner(string ownerId) => runtimeConfigOwners.Add(ownerId);
        internal void RemoveRuntimeConfigOwner(string ownerId) => runtimeConfigOwners.Remove(ownerId);

        private void RefreshConfigPageLocks()
        {
            if (configMenuRuntime == null)
                return;

            foreach (IConfigMenuPage page in configMenuRuntime.GetPages())
            {
                if (runtimeConfigOwners.Contains(page.Manifest.UniqueID))
                {
                    configMenuRuntime.SetPageLock(page.Manifest.UniqueID, false, string.Empty);
                    continue;
                }
                bool loaded = IsLoadedMod(page.Manifest.UniqueID);
                configMenuRuntime.SetPageLock(page.Manifest.UniqueID, !loaded,
                    loaded ? string.Empty : "此 Mod 本次未加载；请重启游戏或先检查依赖错误，再编辑配置。");
            }
        }

        internal void EnsureModOwnerRegistrationAllowed(string ownerId)
        {
            EnsureModHelperRuntimeThread(ownerId);
            modOwnerLifecycle.EnsureRegistrationAllowed(ownerId);
        }

        internal void EnsureModHelperRuntimeThread(string ownerId)
        {
            if (Thread.CurrentThread.ManagedThreadId != runtimeThreadId)
            {
                throw new InvalidOperationException(
                    "Mod owner '" + ownerId + "' can only register or mutate owner-bound platform resources on the DTMAPI runtime thread.");
            }
        }

        internal void RollbackFailedEntry(string ownerId)
        {
            DisposeMod(ownerId);
            modOwnerLifecycle.RequireColdStart(ownerId);
            ReleaseEntryRegistrations(ownerId);
            Events.RemoveOwner(ownerId);
            UI.RemoveOwner(ownerId);
            Input.RemoveOwner(ownerId);
            configMenuRuntime?.RemoveOwner(ownerId);
            Content.RemoveOwner(ownerId);
            ModRegistry.RemoveOwner(ownerId);
            platformServices.RemoveOwner(ownerId);
            ownerServices.RemoveOwner(ownerId);
            try { runtimeModules.RemoveOwner(ownerId); }
            catch (Exception ex) { Diagnostics.RecordError(ownerId, "模块清理失败。", ex.ToString()); }
            RemoveFailedModPatches(ownerId);
            if (loadedMods.RemoveAll(mod => mod.Manifest.UniqueID.Equals(ownerId, StringComparison.OrdinalIgnoreCase)) != 0)
                PublishLoadedModsSnapshot();
        }

        private void DisposeMod(string ownerId)
        {
            if (!ownerInstances.TryGetConstructed(ownerId, out DtmMod instance))
                return;
            ownerInstances.ReleaseConstructed(ownerId);
            ownerInstances.Unpublish(ownerId);
            if (instance is IDisposable disposable)
            {
                try { disposable.Dispose(); }
                catch (Exception ex) { Diagnostics.RecordError(ownerId, "Mod 退出清理失败。", ex.ToString()); }
            }
        }

        private bool IsLoadedMod(string uniqueId)
        {
            return loadedMods.Any(m => m.Manifest.UniqueID.Equals(uniqueId, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool HasSameSourceIdentity(DiscoveredMod loaded, DiscoveredMod current)
        {
            bool sameLocation = string.Equals(loaded.Source, current.Source, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(loaded.OfficialId, current.OfficialId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    EnsureTrailingDirectorySeparator(loaded.RootPath),
                    EnsureTrailingDirectorySeparator(current.RootPath),
                    StringComparison.OrdinalIgnoreCase);
            if (!sameLocation || loaded.Classification.Identity != current.Classification.Identity)
                return false;
            if (!loaded.Classification.IsCodeMod &&
                !current.Classification.IsCodeMod)
                return true;
            return loaded.Manifest.EntryDll.Equals(current.Manifest.EntryDll, StringComparison.OrdinalIgnoreCase) &&
                loaded.Manifest.EntryType == current.Manifest.EntryType && loaded.Manifest.Version == current.Manifest.Version &&
                loaded.Classification.ExpectedHarmonyOwner == current.Classification.ExpectedHarmonyOwner;
        }

        private static string EnsureTrailingDirectorySeparator(string path)
        {
            if (path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                return path;
            return path + Path.DirectorySeparatorChar;
        }

        private static IManifest CreateRuntimeManifest()
        {
            return new ManifestModel
            {
                Name = "DTMAPI",
                Author = "DTMAPI",
                Version = ApiVersion,
                UniqueID = "DTMAPI",
                Type = "Runtime"
            };
        }

        private static IManifest CreateConfigMenuManifest()
        {
            return new ManifestModel
            {
                Name = "DTMAPI Mod Config Menu",
                Author = "DTMAPI",
                Version = ApiVersion,
                UniqueID = "DTMAPI.ModConfigMenu",
                Type = "RuntimeApi"
            };
        }

    }

}
