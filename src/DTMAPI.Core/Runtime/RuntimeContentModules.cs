using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DTMAPI.Abstractions;
using DTMAPI.Abstractions.Internal;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Services;

namespace DTMAPI.Core.Runtime
{
    public sealed partial class DtmApiRuntime
    {
        internal bool AppendBgmGroups { get; set; } = true;
        private readonly List<string> runtimeModuleIds = new List<string>();
        private readonly RuntimeModuleHost runtimeModules = new RuntimeModuleHost();
        private RuntimeComponentFiles? runtimeComponents;
        private IRuntimeModuleCatalog? moduleCatalog;
        internal void RegisterRuntimeModule(string provider)
        {
            if (runtimeModuleIds.Contains(provider, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Duplicate Runtime module: " + provider);
            runtimeModuleIds.Add(provider); ModRegistry.ReserveRuntimeProvider(provider);
        }
        private void InitializeRuntimeModules()
        {
            if (runtimeModuleIds.Count == 0) return;
            runtimeComponents = new RuntimeComponentFiles(Paths.GamePath);
            try { moduleCatalog = (IRuntimeModuleCatalog)Activator.CreateInstance(runtimeComponents.Load("DTMAPI.RuntimeModules").GetType("DTMAPI.RuntimeModules.Entry", true)!)!; }
            catch (Exception ex) { Diagnostics.RecordError("DTMAPI", "无法加载内置模块。", ex.ToString()); return; }
            foreach (string provider in runtimeModuleIds)
            {
                try
                {
                    modOwnerLifecycle.BeginEntry(provider);
                    var module = moduleCatalog.Create(provider);
                    runtimeModules.Register(module, new ModuleContext(this, provider));
                    modOwnerLifecycle.Activate(provider);
                    entryRegistrations.Remove(provider);
                }
                catch (Exception ex)
                {
                    Diagnostics.RecordError(provider, "模块启动失败。", ex.ToString());
                    RollbackFailedEntry(provider);
                }
            }
        }
        private sealed class ModuleContext : IRuntimeModuleContext
        {
            private readonly DtmApiRuntime runtime;
            internal ModuleContext(DtmApiRuntime runtime, string provider)
            {
                this.runtime = runtime; ProviderId = provider;
                Monitor = runtime.MonitorFor(provider);
                Runtime = (IDtmRuntimeContext)runtime.platformServices.Resolve(provider, typeof(IDtmRuntimeContext))!;
                Scheduler = runtime.platformServices.GetScheduler(provider);
            }
            public string ProviderId { get; }
            public IMonitor Monitor { get; }
            public IDtmRuntimeContext Runtime { get; }
            public IDtmScheduler Scheduler { get; }
            public string ComponentDirectory => runtime.runtimeComponents!.DirectoryFor("DTMAPI.Modules." + ProviderId.Substring("DTMAPI.".Length));
            public string CacheDirectory => Path.Combine(runtime.Paths.DtmApiPath, "cache", ProviderId);
            public T ReadConfig<T>() where T : new() => runtime.Config.ReadConfig<T>(ProviderId);
            public void RegisterApi<T>(Func<IRuntimeModuleOwnerContext, T> create) where T : class
                => runtime.ModRegistry.RegisterRuntimeApiFactory<T>(ProviderId, ApiVersion, (owner, guard) => create(new ModuleOwnerContext(runtime, owner, guard)));
            public T CreateBackend<T>(string component, params object[] arguments) where T : class
            {
                runtime.EnsureModOwnerRegistrationAllowed(ProviderId);
                var assembly = runtime.runtimeComponents!.Load(component);
                runtime.activeDependencyLoader!.RecordBinding(ProviderId, assembly);
                return (T)Activator.CreateInstance(assembly.GetType(component + ".NativeModule", true)!, arguments)!;
            }
            public void ReportErrorOnce(string owner, string message, string details) => runtime.Diagnostics.RecordErrorOnce(owner, message, details);
            public void AuthorizePatches(Action install)
            {
                runtime.EnsureModOwnerRegistrationAllowed(ProviderId);
                install();
            }
        }
        private sealed class ModuleOwnerContext : IRuntimeModuleOwnerContext
        {
            private readonly DtmApiRuntime runtime;
            private readonly Action guard;
            private readonly DiscoveredMod source;
            internal ModuleOwnerContext(DtmApiRuntime runtime, IManifest manifest, Action guard)
            {
                this.runtime = runtime; this.guard = guard; Manifest = manifest;
                source = runtime.loadedModsSnapshot.Concat(runtime.discoveredMods).FirstOrDefault(m => string.Equals(m.Manifest.UniqueID, manifest.UniqueID, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("Module requires a real package Owner: " + manifest.UniqueID);
                Resources = new ModResourceService(source.RootPath, Guard);
                Files = new OwnerFileService(source.RootPath, Guard);
            }
            public IManifest Manifest { get; }
            public int LoadOrder => runtime.ResolveOwnerLoadIndex(source.Manifest) ?? throw new InvalidOperationException("Owner load order unavailable.");
            public int OfficialOrder => runtime.ResolveOfficialOwnerOrder(source.Manifest) ?? throw new InvalidOperationException("Official Owner order unavailable.");
            public IPackageResourceReader Resources { get; }
            public IPackageTextReader Files { get; }
            public void Guard()
            {
                runtime.EnsureModHelperRuntimeThread(Manifest.UniqueID); guard();
                runtime.EnsureModOwnerRegistrationAllowed(Manifest.UniqueID);
            }
            public PackageResourceReference Reference(string key) => ((ModResourceService)Resources).BackgroundReference(key,
                string.Join("\n", Manifest.UniqueID, source.Source, source.OfficialId, source.RootPath, source.Manifest.Version));
            public T? GetApi<T>(string provider) where T : class => runtime.ModRegistry.GetContributionApi<T>(Manifest, provider, Guard);
            public void Report(string section, string message)
            {
                runtime.Diagnostics.RecordError(Manifest.UniqueID, "加载内容失败：" + section, message);
            }
            public IRuntimeContribution CreateContribution(string id) { Guard(); return runtime.CreateContribution(Manifest.UniqueID, id, Guard); }
        }
        private ContributionScope CreateContribution(string owner, string id, Action guard)
        {
            var scope = new ContributionScope(owner, id, guard);
            TrackEntryRegistration(owner, () =>
            {
                if (!scope.TryClose(out string error))
                    Diagnostics.RecordError(owner, "清理内容失败。", error);
            });
            return scope;
        }

        private void CoordinateRuntimeModuleContent(DiscoveredMod mod)
        {
            if (moduleCatalog == null) return;
            const string contentPath = "PackData/content.json";
            ContributionScope? scope = null;
            try
            {
                string path = OwnerFilePath.Resolve(mod.RootPath, contentPath);
                if (!File.Exists(path))
                    return;
                scope = CreateContribution(mod.Manifest.UniqueID, contentPath, () =>
                {
                    EnsureModOwnerRegistrationAllowed(mod.Manifest.UniqueID);
                });
                var owner = new ModuleOwnerContext(this, mod.Manifest, scope.Guard);
                scope.Activate(() => moduleCatalog.Prepare(owner), activation => activation.Activate());
            }
            catch (Exception ex)
            {
                scope?.TryClose(out _);
                Diagnostics.RecordError(mod.Manifest.UniqueID, "加载 PackData/content.json 失败。", ex.ToString());
            }
        }
    }
}
