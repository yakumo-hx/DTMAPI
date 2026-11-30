using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Manifesting;

namespace DTMAPI.Core.Runtime
{
    // 按这个顺序排：有问题的在前。
    internal enum ModPackageState
    {
        Unreadable,
        LoadFailed,
        PendingActivation,
        PendingDisable,
        Running,
        NotEnabled
    }

    // DTMAPI 找到的一个包现在怎么样。设置页的 Mod 列表一行一个，运行日志也用它。
    internal sealed class ModPackageStatus
    {
        private ModPackageStatus(string uniqueId, string name, string version, string source, string rootPath,
            bool loaded, bool officialEnabled, ModPackageState state, string reason)
        {
            UniqueID = uniqueId;
            Name = name;
            Version = version;
            Source = source;
            RootPath = rootPath;
            Loaded = loaded;
            OfficialEnabled = officialEnabled;
            State = state;
            Reason = reason;
        }

        public string UniqueID { get; }
        public string Name { get; }
        public string Version { get; }
        public string Source { get; }
        public string RootPath { get; }
        public bool Loaded { get; }
        public bool OfficialEnabled { get; }
        public ModPackageState State { get; }
        // 运行中且没出过错时是空的。
        public string Reason { get; }

        internal static IReadOnlyList<ModPackageStatus> Build(
            IReadOnlyList<DiscoveredMod> discoveredMods,
            IReadOnlyList<DiscoveredMod> loadedMods,
            IReadOnlyList<UnreadablePackage> unreadable,
            IReadOnlyList<DtmErrorInfo> errors,
            IReadOnlyCollection<string> restartRequiredOwners,
            Func<DiscoveredMod, string> pendingRestartReason)
        {
            var loadedById = loadedMods.ToDictionary(mod => mod.Manifest.UniqueID, StringComparer.OrdinalIgnoreCase);
            var discoveredIds = new HashSet<string>(discoveredMods.Select(mod => mod.Manifest.UniqueID), StringComparer.OrdinalIgnoreCase);
            var restartRequired = new HashSet<string>(restartRequiredOwners, StringComparer.OrdinalIgnoreCase);
            ILookup<string, DtmErrorInfo> errorsByOwner = errors.ToLookup(error => error.Owner, StringComparer.OrdinalIgnoreCase);
            var rows = new List<ModPackageStatus>();

            foreach (UnreadablePackage package in unreadable)
                rows.Add(new ModPackageStatus(string.Empty, Path.GetFileName(package.RootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    string.Empty, package.Source, package.RootPath, false, false, ModPackageState.Unreadable, package.Reason));

            // 已经停用或换掉、但本次还在运行的包不在发现列表里，也要列出来。
            foreach (DiscoveredMod mod in discoveredMods.Concat(loadedMods.Where(mod => !discoveredIds.Contains(mod.Manifest.UniqueID))))
            {
                string id = mod.Manifest.UniqueID;
                bool loaded = loadedById.TryGetValue(id, out DiscoveredMod resident);
                bool enabled = discoveredIds.Contains(id) && mod.OfficialEnabled;
                string errorText = string.Join(" | ", errorsByOwner[id]
                    .Select(error => error.Details.Length == 0 ? error.Message : error.Message + " " + error.Details));
                string pending = enabled ? pendingRestartReason(mod) : string.Empty;
                ModPackageState state;
                string reason;

                if (restartRequired.Contains(id))
                {
                    // Entry 已经跑过一次：失败了就是加载失败，否则要等重启。
                    state = errorText.Length != 0 ? ModPackageState.LoadFailed : ModPackageState.PendingActivation;
                    reason = errorText.Length != 0 ? errorText : "此 Mod 本次已结束初始化，不能再次加载。";
                }
                else if (loaded && !enabled)
                {
                    state = ModPackageState.PendingDisable;
                    reason = "本次仍在运行。" + RunningCopy(resident);
                }
                else if (loaded && (!DtmApiRuntime.HasSameSourceIdentity(resident, mod) || resident.Manifest.Version != mod.Manifest.Version))
                {
                    state = ModPackageState.PendingActivation;
                    reason = "本次仍使用已加载的来源和版本。" + RunningCopy(resident);
                }
                else if (loaded)
                {
                    state = ModPackageState.Running;
                    reason = errorText;
                }
                else if (pending.Length != 0)
                {
                    state = ModPackageState.PendingActivation;
                    reason = pending;
                }
                else if (errorText.Length != 0)
                {
                    state = ModPackageState.LoadFailed;
                    reason = errorText;
                }
                else
                {
                    state = ModPackageState.NotEnabled;
                    reason = mod.OfficialEnabled ? "尚未加载。" : mod.EnablementReason;
                }

                rows.Add(new ModPackageStatus(id, mod.Manifest.Name, mod.Manifest.Version, mod.Source, mod.RootPath, loaded, enabled, state, reason));
            }

            return rows.OrderBy(row => row.State).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static string RunningCopy(DiscoveredMod resident) =>
            "本次版本：" + resident.Manifest.Version + "；本次来源：" + resident.Source + "/" + resident.OfficialId + "。";
    }
}
