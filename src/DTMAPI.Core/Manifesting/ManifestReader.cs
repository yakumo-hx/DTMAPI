using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using DTMAPI.Internal.Authoring;
using DTMAPI.Core.Json;
using DTMAPI.Core.Runtime;

namespace DTMAPI.Core.Manifesting
{
    internal sealed class ManifestReader
    {
        public ManifestModel Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            // Report invalid UTF-8 at its offset in the file. The XML reader reports a token-relative offset.
            new UTF8Encoding(false, true).GetCharCount(bytes);
            var document = PackageDependencyContract.ReadJson(bytes);
            var fields = PackageDependencyContract.Object(document);
            ManifestModel model;
            using (var reader = document.CreateReader())
                model = (ManifestModel)new DataContractJsonSerializer(typeof(ManifestModel)).ReadObject(reader);
            model.Normalize();
            // Legacy format selector is only an ownership convention, never a proof requirement.
            model.NativeContractSelected = fields.ContainsKey("NativeContractVersion");
            if (model.ManifestVersion != 0 && model.ManifestVersion != 2)
                throw new InvalidDataException("manifest-format-unsupported: " + model.ManifestVersion + "; update DTMAPI.");
            if (PackageSemanticVersion.CompareRuntimeToMinimum(DtmApiBuildVersion.ReleaseVersion, model.MinimumDTMApiVersion) < 0)
                return model; // Keep the upgrade message even if a newer dependency format is unknown.
            if (model.ManifestVersion == 2)
            {
                string root = RuntimePackage.FindRoot(path);
                string info = Path.Combine(root, "info.json");
                if (File.Exists(info))
                {
                    var metadata = PackageDocumentFacts.ReadInfo(File.ReadAllBytes(info), out string warning);
                    model.InfoReadWarning = warning;
                    string Field(string key) => metadata.TryGetValue(key, out var value) ? value : "";
                    model.Name = Field("name"); model.Author = Field("author");
                    model.Description = Field("description"); model.Version = Field("version");
                }
                else { model.Name = ""; model.Author = ""; model.Description = ""; model.Version = ""; }
            }
            model.PackageDependencies = PackageDependencyContract.ReadManifest(fields).Dependencies;
            if (string.IsNullOrWhiteSpace(model.UniqueID))
                throw new InvalidDataException("manifest 缺少 UniqueID。");
            if (string.IsNullOrWhiteSpace(model.Name))
                model.Name = model.UniqueID;
            if (string.IsNullOrWhiteSpace(model.Author))
                model.Author = "Unknown";
            return model;
        }

    }

    internal sealed class ModScanner
    {
        private readonly RuntimePaths paths;
        private readonly ManifestReader reader = new ManifestReader();
        private readonly ManagedModClassifier classifier;
        private readonly StartupPackageReadTransaction? packageReads;
        private readonly List<string> errors = new List<string>();
        private readonly List<string> warnings = new List<string>();
        private readonly List<UnreadablePackage> unreadable = new List<UnreadablePackage>();
        private readonly NativeWorkshopSubscriptionSnapshot workshopSubscriptions;

        public ModScanner(
            RuntimePaths paths,
            NativeWorkshopSubscriptionSnapshot? workshopSubscriptions = null,
            StartupPackageReadTransaction? packageReads = null)
        {
            this.paths = paths;
            this.packageReads = packageReads;
            classifier = new ManagedModClassifier();
            this.workshopSubscriptions = workshopSubscriptions ?? NativeWorkshopSubscriptionSnapshot.Unavailable("snapshot not supplied");
        }

        public IReadOnlyList<string> Errors => errors;
        public IReadOnlyList<string> Warnings => warnings;
        // 找到了但读不了的包：manifest 读不出来，或者选中的那份包内容不合法。
        public IReadOnlyList<UnreadablePackage> Unreadable => unreadable;
        public IReadOnlyList<DiscoveredMod> Discover()
        {
            var mods = new List<DiscoveredMod>();
            errors.Clear();
            warnings.Clear();
            unreadable.Clear();
            OfficialModEnablementIndex official = OfficialModEnablementIndex.Load();
            if (Directory.Exists(official.LocalModsRoot))
            {
                try { AddFromRoot(official.LocalModsRoot, "Local", official, mods); }
                catch (IOException ex) { RecordError("无法扫描本地 MODS：" + ex); }
                catch (UnauthorizedAccessException ex) { RecordError("无法扫描本地 MODS：" + ex); }
            }
            if (workshopSubscriptions.Available)
            {
                foreach (NativeWorkshopSubscription subscription in workshopSubscriptions.Subscriptions)
                {
                    if (string.IsNullOrWhiteSpace(subscription.InstallPath) || !Directory.Exists(subscription.InstallPath))
                    {
                        AddScanWarning("创意工坊条目 " + subscription.WorkshopId + " 的安装目录不可用。");
                        continue;
                    }
                    AddSingleDirectory(subscription.InstallPath, "Workshop", subscription.WorkshopId, official, mods);
                }
            }
            else
                AddScanWarning("无法取得原生订阅快照，本次不加载创意工坊 Mod：" + workshopSubscriptions.Failure);
            IReadOnlyList<DiscoveredMod> result = PreferSourceManagedDuplicates(mods);
            return result;
        }

        private void AddFromRoot(string root, string source, OfficialModEnablementIndex official, List<DiscoveredMod> mods)
        {
            if (!Directory.Exists(root))
                return;
            foreach (string dir in Directory.GetDirectories(root))
                AddSingleDirectory(dir, source, null, official, mods);
        }

        private void AddSingleDirectory(string dir, string source, ulong? workshopId, OfficialModEnablementIndex official, List<DiscoveredMod> mods)
        {
            string manifestPath = FindManifest(dir);
            if (manifestPath.Length == 0)
                return;

            try
            {
                ManifestModel manifest = reader.Read(manifestPath);
                if (!string.IsNullOrEmpty(manifest.InfoReadWarning)) AddScanWarning(manifest.UniqueID + ": " + manifest.InfoReadWarning);
                if (manifest.UpdateKeyModels.Any(key => !string.IsNullOrWhiteSpace(key)))
                {
                    AddScanWarning(
                        manifest.UniqueID + " 声明了 UpdateKeys，当前版本不会据此检查更新。");
                }
                bool enabled;
                string reason;
                bool isWorkshop = source.Equals("Workshop", StringComparison.OrdinalIgnoreCase);
                string officialId = isWorkshop
                    ? (workshopId.HasValue ? "Workshop." + workshopId.Value.ToString() : string.Empty)
                    : "Local." + Path.GetFileName(dir);
                int officialPriority = -1;
                if (!string.IsNullOrWhiteSpace(officialId) && official.TryGetState(officialId, out OfficialModInfoState officialState))
                {
                    enabled = officialState.Enabled;
                    officialPriority = officialState.Priority ?? -1;
                    reason = enabled ? string.Empty : "此 Mod 已在 Doloc Town 官方 Mod 界面或 Steam 创意工坊路径中禁用。";
                }
                else
                {
                    enabled = false;
                    reason = official.FileExists
                        ? "未找到 " + officialId + " 的官方启用状态。请在 Doloc Town 官方 Mod 界面中启用这个本地 Mod。"
                        : "未找到官方启用状态文件：" + official.EnablementFilePath + "。请先打开一次 Doloc Town 官方 Mod 界面，再由 DTMAPI 加载这个官方路径管理的 Mod。";
                    if (!string.IsNullOrWhiteSpace(official.LoadError))
                        reason = "无法读取官方启用状态：" + official.LoadError;
                }
                bool subscriptionVerified = false;
                if (source.Equals("Workshop", StringComparison.OrdinalIgnoreCase))
                {
                    if (!workshopId.HasValue)
                    {
                        enabled = false;
                        reason = "工坊目录名不是有效的订阅编号。";
                    }
                    else if (!workshopSubscriptions.Available)
                    {
                        enabled = false;
                        reason = "无法读取当前的创意工坊订阅列表。";
                    }
                    else
                    {
                        bool subscriptionKnown = workshopSubscriptions.TryGet(workshopId.Value, out NativeWorkshopSubscription subscription);
                        subscriptionVerified = subscriptionKnown &&
                            !string.IsNullOrWhiteSpace(subscription.InstallPath) &&
                            PathsEqual(subscription.InstallPath, dir);
                        if (!subscriptionKnown)
                        {
                            enabled = false;
                            reason = "你没有订阅这个创意工坊项目。";
                        }
                        else if (string.IsNullOrWhiteSpace(subscription.InstallPath))
                        {
                            enabled = false;
                            reason = "游戏找不到这个订阅项目的安装目录。";
                            AddScanWarning("创意工坊条目 " + workshopId.Value + " 缺少安装目录。");
                        }
                        else if (!subscriptionVerified)
                        {
                            enabled = false;
                            reason = "这个目录和游戏记录的安装位置不同。";
                            AddScanWarning("创意工坊条目 " + workshopId.Value + " 的安装目录与扫描位置不符。");
                        }
                        else if (!subscription.NativeEnabled.HasValue)
                        {
                            if (string.IsNullOrWhiteSpace(workshopSubscriptions.Failure))
                            {
                                enabled = false;
                                reason = "游戏的 Mod 列表里没有这个订阅项目。";
                            }
                            else
                            {
                                AddScanWarning("创意工坊条目 " + workshopId.Value + " 的额外启用信息不可用：" + workshopSubscriptions.Failure);
                            }
                        }
                        else
                        {
                            enabled = subscription.NativeEnabled.Value;
                            if (subscription.NativePriority >= 0)
                                officialPriority = subscription.NativePriority;
                            officialId = string.IsNullOrWhiteSpace(subscription.NativeOfficialId)
                                ? officialId
                                : subscription.NativeOfficialId;
                            if (!subscription.NativeEnabled.Value)
                                reason = "这个工坊 Mod 已在游戏中禁用。";
                            else
                                reason = string.Empty;
                        }
                    }
                }
                // Source selection and enablement precede payload/native inspection.
                ManagedModClassification classification = ManagedModClassifier.ClassifyDeclaredIdentity(manifest);
                mods.Add(new DiscoveredMod(manifest, dir, manifestPath, source, workshopId, enabled, officialId, reason, subscriptionVerified, classification: classification, officialPriority: officialPriority));
            }
            catch (Exception ex)
            {
                RecordError($"{(workshopId.HasValue ? "创意工坊 " + workshopId : Path.GetFileName(dir))}/{Path.GetFileName(manifestPath)}：{ex}");
                unreadable.Add(new UnreadablePackage(dir, source, ex.Message));
            }
        }

        private static string FindManifest(string dir)
        {
            return PackageDocumentFacts.FindManifest(dir) ?? string.Empty;
        }

        private IReadOnlyList<DiscoveredMod> PreferSourceManagedDuplicates(IEnumerable<DiscoveredMod> mods)
        {
            var byId = new Dictionary<string, DiscoveredMod>(StringComparer.OrdinalIgnoreCase);
            var unnamed = new List<DiscoveredMod>();
            foreach (IGrouping<string, DiscoveredMod> group in mods.GroupBy(m => m.Manifest.UniqueID ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                string id = group.Key;
                if (string.IsNullOrWhiteSpace(id))
                {
                    unnamed.AddRange(group);
                    continue;
                }

                var candidates = group.Where(IsOfficialPlayerCandidate).ToArray();
                if (candidates.Length == 0) continue;
                var enabled = candidates.Where(mod => mod.OfficialEnabled).ToArray();
                DiscoveredMod selected;
                // 都没启用时也留一份，设置页的 Mod 列表才看得到这个 Mod。
                if (enabled.Length <= 1)
                    selected = enabled.FirstOrDefault() ?? candidates.OrderBy(mod => mod.OfficialId, StringComparer.Ordinal)
                        .ThenBy(mod => mod.RootPath, StringComparer.Ordinal).First();
                else
                {
                    int priority = enabled.Max(mod => mod.OfficialPriority);
                    var first = enabled.Where(mod => mod.OfficialPriority == priority).ToArray();
                    bool prioritiesKnown = enabled.All(mod => mod.OfficialPriority >= 0);
                    bool hasOrder = prioritiesKnown && first.Length == 1;
                    selected = (prioritiesKnown ? first : enabled).OrderBy(mod => mod.OfficialId, StringComparer.Ordinal)
                        .ThenBy(mod => mod.RootPath, StringComparer.Ordinal).First();
                    AddScanWarning(hasOrder
                        ? $"Mod {id} 有多份已启用的副本，按官方加载顺序使用 {selected.OfficialId}。"
                        : $"Mod {id} 有多份已启用的副本，无法确定官方加载顺序，使用 {selected.OfficialId}。");
                }
                if (selected.OfficialEnabled)
                {
                    try
                    {
                        selected = selected.WithClassification(classifier.Classify(
                            selected.Manifest, selected.Source, selected.NativeSubscriptionVerified));
                    }
                    catch (Exception ex)
                    {
                        RecordError($"{selected.OfficialId}/{Path.GetFileName(selected.ManifestPath)}：{ex}");
                        unreadable.Add(new UnreadablePackage(selected.RootPath, selected.Source, ex.Message));
                        // Invalid selected sources never silently fall back to an ignored candidate.
                        continue;
                    }
                }
                byId[id] = selected;

            }

            unnamed.AddRange(byId.Values.OrderBy(m => m.Manifest.UniqueID, StringComparer.OrdinalIgnoreCase));
            return unnamed;
        }

        private bool IsOfficialPlayerCandidate(DiscoveredMod candidate)
        {
            if (candidate.Source.Equals("Workshop", StringComparison.OrdinalIgnoreCase))
                return candidate.NativeSubscriptionVerified;
            return candidate.Source.Equals("Local", StringComparison.OrdinalIgnoreCase);
        }



        private static bool PathsEqual(string left, string right)
        {
            try
            {
                string leftFull = Path.GetFullPath(left ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string rightFull = Path.GetFullPath(right ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return string.Equals(leftFull, rightFull, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private void RecordError(string value) => errors.Add(value);

        private void AddScanWarning(string value) => warnings.Add(value);
    }

    internal sealed class OfficialModEnablementIndex
    {
        private readonly Dictionary<string, OfficialModInfoState> stateByOfficialId = new Dictionary<string, OfficialModInfoState>(StringComparer.OrdinalIgnoreCase);

        private OfficialModEnablementIndex(string dolocPersistentRoot)
        {
            DolocPersistentRoot = dolocPersistentRoot;
            LocalModsRoot = Path.Combine(dolocPersistentRoot, "MODS");
        }

        public string DolocPersistentRoot { get; }
        public string LocalModsRoot { get; }
        public string EnablementFilePath { get; private set; } = string.Empty;
        public bool FileExists { get; private set; }
        public string LoadError { get; private set; } = string.Empty;
        public bool HasData => stateByOfficialId.Count > 0;
        public int EntryCount => stateByOfficialId.Count;

        public static OfficialModEnablementIndex Load()
        {
            string root = GetDolocPersistentRoot();
            var index = new OfficialModEnablementIndex(root);
            string path = Path.Combine(root, "SAVE", "mod_infos.json");
            index.EnablementFilePath = path;
            if (!File.Exists(path))
                return index;

            index.FileExists = true;
            try
            {
                OfficialModInfoFile? file = JsonFile.Read<OfficialModInfoFile>(path);
                if (file?.ModInfos == null)
                    return index;
                foreach (KeyValuePair<string, OfficialModInfoState> pair in file.ModInfos)
                {
                    string id = string.IsNullOrWhiteSpace(pair.Value.Id) ? pair.Key : pair.Value.Id;
                    if (!string.IsNullOrWhiteSpace(id))
                        index.stateByOfficialId[id] = pair.Value;
                }
            }
            catch (Exception ex)
            {
                index.LoadError = ex.Message;
            }
            return index;
        }

        public bool TryGetState(string officialId, out OfficialModInfoState state) => stateByOfficialId.TryGetValue(officialId, out state);

        internal static string GetDolocPersistentRoot()
        {
            string configured = Environment.GetEnvironmentVariable("DTMAPI_DOLOC_PERSISTENT_ROOT") ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(configured))
                return Path.GetFullPath(configured);

            string userProfile = Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(userProfile))
                userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
                return Path.Combine(userProfile, "AppData", "LocalLow", "RedSawGames", "DolocTown");

            string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                DirectoryInfo? appDataRoot = Directory.GetParent(localAppData);
                if (appDataRoot != null)
                    return Path.Combine(appDataRoot.FullName, "LocalLow", "RedSawGames", "DolocTown");
            }

            return Path.Combine("AppData", "LocalLow", "RedSawGames", "DolocTown");
        }
    }

    [DataContract]
    internal sealed class OfficialModInfoFile
    {
        [DataMember(Name = "modInfos")]
        public Dictionary<string, OfficialModInfoState> ModInfos { get; set; } = new Dictionary<string, OfficialModInfoState>(StringComparer.OrdinalIgnoreCase);
    }

    [DataContract]
    internal sealed class OfficialModInfoState
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "enabled")]
        public bool Enabled { get; set; }

        [DataMember(Name = "priority")]
        public int? Priority { get; set; }

        [DataMember(Name = "source")]
        public string Source { get; set; } = string.Empty;

        [DataMember(Name = "title")]
        public string Title { get; set; } = string.Empty;
    }
}
