using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Services;
using DTMAPI.Internal.Authoring;

namespace DTMAPI.Core.Runtime
{
    public sealed partial class DtmApiRuntime
    {
        // Startup and official-page commits use the same package initialization.
        private sealed class ModPackageLoader
        {
            private readonly DtmApiRuntime runtime;
            internal ModPackageLoader(DtmApiRuntime runtime) { this.runtime = runtime; }

            internal bool Load(DiscoveredMod mod, DependencyAssemblyLoader dependencies, bool late)
            {
                string id = mod.Manifest.UniqueID;
                if (!mod.OfficialEnabled || runtime.IsLoadedMod(id) || runtime.modOwnerLifecycle.TryGetState(id, out _)) return false;
                if (runtime.IsReservedRuntimeOwnerId(id))
                {
                    RecordLoadError(mod, "UniqueID 被 DTMAPI 运行时保留。", id);
                    return false;
                }
                if (!CanLoadApiVersion(mod) || !CanLoadGameVersion(mod)) return false;
                if (dependencies.Plan.Blocked.TryGetValue(id, out string? blockedReason))
                {
                    if (late && GetRestartReason(mod).Length != 0) return false;
                    if (blockedReason.StartsWith("required-dependency", StringComparison.Ordinal))
                    {
                        string message = blockedReason.StartsWith("required-dependency-cycle:", StringComparison.Ordinal) ? "依赖循环阻止加载。"
                            : blockedReason.Contains("version outside range") ? "必需依赖版本不符。"
                            : blockedReason.Contains("(missing)") ? "缺少必需依赖。" : "必需依赖无法加载。";
                        string detail = blockedReason.Replace("required-dependency-cycle: ", "循环依赖：")
                            .Replace("required-dependency-unavailable: ", "必需依赖不可用：").Replace("required-dependency-blocked: ", "必需依赖无法加载：")
                            .Replace("(missing)", "（未安装）").Replace("(version outside range: ", "（版本不符：").Replace(")", "）");
                        RecordLoadError(mod, message, detail);
                    }
                    else
                    {
                        RecordLoadError(mod, "依赖或包文件阻止加载。", blockedReason);
                        runtime.modOwnerLifecycle.RequireColdStart(id);
                    }
                    return false;
                }
                if (late && GetRestartReason(mod).Length != 0) return false;
                if (!CanLoadDependencies(mod)) return false;
                runtime.Diagnostics.ClearErrors(id);
                bool loaded = mod.Classification.IsContentPack ? LoadContentPack(mod) : LoadCodeMod(mod, dependencies);
                if (!loaded) return false;
                runtime.Content.SetOwners(runtime.loadedModsSnapshot);
                runtime.CoordinateRuntimeModuleContent(mod);
                if (late) runtime.Events.DispatchGameLaunched(id);
                return true;
            }

            private void RecordLoadError(DiscoveredMod mod, string message, string details)
            {
                string source = mod.WorkshopId.HasValue ? "创意工坊 " + mod.WorkshopId : "本地";
                string package = $"{mod.Manifest.Name} {mod.Manifest.Version}（{source}），未加载：";
                runtime.Diagnostics.RecordError(mod.Manifest.UniqueID, message, details, package);
            }

            private bool LoadContentPack(DiscoveredMod mod)
            {
                string id = mod.Manifest.UniqueID;
                try
                {
                    runtime.modOwnerLifecycle.BeginEntry(id);
                    runtime.ModRegistry.AddLoaded(mod.Manifest);
                    runtime.loadedMods.Add(mod);
                    runtime.modOwnerLifecycle.Activate(id);
                    runtime.PublishLoadedModsSnapshot();
                }
                catch (Exception ex)
                {
                    runtime.RollbackFailedEntry(id);
                    RecordLoadError(mod, "内容包加载失败：" + ex.GetBaseException().Message, ex.ToString());
                    return false;
                }

                return true;
            }

            internal string GetRestartReason(DiscoveredMod mod) => GetRestartReason(mod, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

            private string GetRestartReason(DiscoveredMod mod, HashSet<string> visiting)
            {
                string id = mod.Manifest.UniqueID;
                if (runtime.IsLoadedMod(id) || runtime.modOwnerLifecycle.TryGetState(id, out _) || !visiting.Add(id)) return "";
                if (!(PackageSemanticVersion.CompareRuntimeToMinimum(ApiVersion, mod.Manifest.MinimumDTMApiVersion) >= 0)) return "";
                if (runtime.activeDependencyLoader?.Plan.Blocked.TryGetValue(id, out string? blocked) == true &&
                    (!blocked.StartsWith("required-dependency", StringComparison.Ordinal) || blocked.Contains("(missing)") ||
                        blocked.Contains("required-dependency-cycle:"))) return "";
                if (mod.Manifest.RequiresRestart) return "重启后生效：作者要求在游戏启动时加载。";
                foreach (var dependency in mod.Manifest.PackageDependencies.Where(dependency => dependency.Required))
                {
                    if (runtime.ModRegistry.TryGetVersion(dependency.Id, out string actual) && dependency.AcceptsVersion(actual)) continue;
                    if (!runtime.discoveredById.TryGetValue(dependency.Id, out var provider) || !provider.OfficialEnabled) continue;
                    if (runtime.IsLoadedMod(dependency.Id) && dependency.AcceptsVersion(provider.Manifest.Version))
                        return "重启后生效：必需依赖 " + provider.Manifest.Name + " 的新来源或版本尚未加载。";
                    string reason = GetRestartReason(provider, visiting);
                    if (reason.Length != 0) return "重启后生效：必需依赖 " + provider.Manifest.Name + " 需要重启。";
                }
                return "";
            }

            private bool LoadCodeMod(DiscoveredMod mod, DependencyAssemblyLoader dependencyLoader)
            {
                try
                {
                    if (!TryResolveEntryDllPath(mod, out string dllPath))
                    {
                        runtime.modOwnerLifecycle.RequireColdStart(mod.Manifest.UniqueID);
                        return false;
                    }
                    runtime.modOwnerLifecycle.BeginEntry(mod.Manifest.UniqueID);
                    Assembly assembly = dependencyLoader.LoadEntry(mod.Manifest.UniqueID, dllPath);
                    if (!TryResolveEntryType(mod, assembly, out Type? entryType))
                    {
                        runtime.RollbackFailedEntry(mod.Manifest.UniqueID);
                        return false;
                    }

                    var modInstance = (DtmMod)Activator.CreateInstance(entryType);
                    runtime.ownerInstances.Capture(mod.Manifest.UniqueID, modInstance);
                    var monitor = runtime.MonitorFor(mod.Manifest.UniqueID);
                    modInstance.AttachContext(mod.Manifest, monitor);
                    Action ensureRuntimeThread = () => runtime.EnsureModHelperRuntimeThread(mod.Manifest.UniqueID);
                    Action ensureOwnerActive = () => runtime.EnsureModOwnerRegistrationAllowed(mod.Manifest.UniqueID);
                    var translation = new TranslationService(mod.RootPath, runtime.LanguageSource, message => monitor.Log(message, LogLevel.Warn));
                    var helper = new DtmHelper(
                        mod.Manifest,
                        monitor,
                        runtime.Events.CreateOwnerBoundProxy(mod.Manifest.UniqueID, ensureOwnerActive),
                        runtime.Config.CreateOwnerBound(mod.Manifest, ensureOwnerActive),
                        runtime.ModRegistry.CreateOwnerBoundRegistry(mod.Manifest, ensureOwnerActive),
                        runtime.Workshop,
                        runtime.UI.CreateOwnerBound(mod.Manifest.UniqueID, ensureRuntimeThread, ensureOwnerActive),
                        runtime.Content,
                        runtime.Input.CreateOwnerBound(mod.Manifest.UniqueID, ensureOwnerActive),
                        translation,
                        runtime.ownerServices.Create(mod.Manifest.UniqueID, ensureOwnerActive, ensureRuntimeThread,
                            () =>
                            {
                                try { runtime.modOwnerLifecycle.EnsureRegistrationAllowed(mod.Manifest.UniqueID); }
                                catch (InvalidOperationException ex) { throw new ObjectDisposedException(mod.Manifest.UniqueID, ex.Message); }
                            }));
                    modInstance.Entry(helper);

                    runtime.ModRegistry.AddLoaded(mod.Manifest);
                    runtime.ownerInstances.Publish(mod.Manifest.UniqueID);
                    runtime.loadedMods.Add(mod);
                    runtime.PublishLoadedModsSnapshot();
                    runtime.modOwnerLifecycle.Activate(mod.Manifest.UniqueID);
                    runtime.entryRegistrations.Remove(mod.Manifest.UniqueID);
                }
                catch (Exception ex)
                {
                    runtime.RollbackFailedEntry(mod.Manifest.UniqueID);
                    RecordLoadError(mod, "代码 Mod 加载失败：" + ex.GetBaseException().Message, ex.ToString());
                    return false;
                }

                return true;
            }

            private bool CanLoadDependencies(DiscoveredMod mod)
            {
                foreach (var dependency in mod.Manifest.PackageDependencies)
                {
                    bool present = runtime.ModRegistry.TryGetVersion(dependency.Id, out string providerVersion);
                    bool available = present && dependency.AcceptsVersion(providerVersion);
                    if (available) continue;
                    if (!dependency.Required)
                    {
                        runtime.MonitorFor(mod.Manifest.UniqueID).Log("可选依赖 " + dependency.Id + " 不可用，当前版本 " + providerVersion + "。", LogLevel.Warn);
                        continue;
                    }
                    RecordLoadError(mod, "必需依赖未成功启动或版本不满足。", mod.Manifest.UniqueID + " -> " + dependency.Id);
                    return false;
                }
                return true;
            }

            private bool CanLoadApiVersion(DiscoveredMod mod)
            {
                string minimum = mod.Manifest.MinimumDTMApiVersion;
                if (PackageSemanticVersion.CompareRuntimeToMinimum(ApiVersion, minimum) >= 0)
                    return true;

                RecordLoadError(mod,
                    "DTMAPI 前置版本过旧。",
                    "需要 DTMAPI " + minimum + "，当前 " + ApiVersion + "。请运行安装器更新。");

                return false;
            }

            private bool CanLoadGameVersion(DiscoveredMod mod)
            {
                string minimum = mod.Manifest.MinimumGameVersion;
                if (string.IsNullOrWhiteSpace(minimum))
                    return true;

                runtime.MonitorFor(mod.Manifest.UniqueID).Log("作者要求游戏版本至少为 " + minimum + "，本次未校验。", LogLevel.Warn);
                return true;
            }

            private bool TryResolveEntryDllPath(DiscoveredMod mod, out string dllPath)
            {
                dllPath = string.Empty;
                string entryDll = mod.Manifest.EntryDll.Trim();
                if (string.IsNullOrWhiteSpace(entryDll))
                {
                    RecordLoadError(mod, "EntryDll 缺失。", string.Empty);

                    return false;
                }

                if (Path.IsPathRooted(entryDll))
                {
                    RecordLoadError(mod, "EntryDll 必须是相对路径。", entryDll);

                    return false;
                }

                string root = Path.GetFullPath(mod.RootPath);
                string resolved = Path.GetFullPath(Path.Combine(root, entryDll));
                string rootWithSeparator = EnsureTrailingDirectorySeparator(root);
                if (!resolved.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    RecordLoadError(mod, "EntryDll 不能逃出 Mod 根目录。", entryDll);

                    return false;
                }

                if (!File.Exists(resolved))
                {
                    RecordLoadError(mod, "EntryDll 缺失。", entryDll);

                    return false;
                }

                dllPath = resolved;
                return true;
            }

            private bool TryResolveEntryType(DiscoveredMod mod, Assembly assembly, out Type? entryType)
            {
                entryType = null;
                string requestedEntryType = mod.Manifest.EntryType.Trim();
                if (requestedEntryType.Length > 0)
                {
                    Type? requested = assembly.GetType(requestedEntryType, throwOnError: false);
                    if (requested != null && typeof(DtmMod).IsAssignableFrom(requested) && !requested.IsAbstract && requested.GetConstructor(Type.EmptyTypes) != null)
                    { entryType = requested; return true; }
                }
                Type[] availableTypes;
                try { availableTypes = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex)
                {
                    // An unused integration must not hide a legacy inferred entry.
                    availableTypes = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
                }
                Type[] entryTypes = availableTypes
                    .Where(t => typeof(DtmMod).IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
                    .OrderBy(t => t.FullName, StringComparer.Ordinal)
                    .ToArray();

                if (!string.IsNullOrWhiteSpace(requestedEntryType))
                {
                    Type[] matches = entryTypes
                        .Where(t =>
                            string.Equals(t.FullName, requestedEntryType, StringComparison.Ordinal) ||
                            string.Equals(t.Name, requestedEntryType, StringComparison.Ordinal))
                        .ToArray();
                    if (matches.Length == 1)
                    {
                        entryType = matches[0];
                        return true;
                    }

                    string details = "EntryType=" + requestedEntryType + "; candidates=" + string.Join(", ", entryTypes.Select(t => t.FullName ?? t.Name).ToArray());
                    RecordLoadError(mod,
                        matches.Length == 0 ? "EntryType 未找到。" : "EntryType 匹配多个 DtmMod 类型。",
                        details);

                    return false;
                }

                if (entryTypes.Length == 0)
                {
                    RecordLoadError(mod, "未找到 DtmMod 入口类型。", "入口类型需要公共无参构造函数。");

                    return false;
                }

                if (entryTypes.Length > 1)
                {
                    string details =  "请在 EntryType 中指定以下类型之一：" + string.Join(", ", entryTypes.Select(t => t.FullName ?? t.Name).ToArray());
                    RecordLoadError(mod, "EntryType 缺失且 DLL 内包含多个 DtmMod 子类。", details);

                    return false;
                }

                entryType = entryTypes[0];
                return true;
            }
        }
    }
}

