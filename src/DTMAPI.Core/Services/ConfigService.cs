using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.Serialization;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Json;
using DTMAPI.Core.Runtime;

namespace DTMAPI.Core.Services
{
    internal sealed class ConfigService : IConfigHelper
    {
        private readonly RuntimePaths paths;
        private readonly DiagnosticsService diagnostics;
        private readonly ConfigFileOperations files;

        public ConfigService(RuntimePaths paths, DiagnosticsService diagnostics, ConfigFileOperations? files = null)
        {
            this.paths = paths;
            this.diagnostics = diagnostics;
            this.files = files ?? new ConfigFileOperations();
        }

        public TConfig ReadConfig<TConfig>(IManifest manifest) where TConfig : new() => ReadConfig<TConfig>(manifest.UniqueID);
        public void WriteConfig<TConfig>(IManifest manifest, TConfig config) => WriteConfig(manifest.UniqueID, config);
        public string GetConfigPath(IManifest manifest) => GetConfigPath(manifest.UniqueID);

        internal TConfig ReadConfig<TConfig>(string ownerId) where TConfig : new()
        {
            string path = GetConfigPath(ownerId);
            string json;
            try
            {
                json = files.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                var defaultConfig = new TConfig();
                WriteConfig(ownerId, defaultConfig);
                return defaultConfig;
            }
            catch (Exception ex)
            {
                diagnostics.RecordError(ownerId, "配置读取失败，保留原文件。", "config/" + Path.GetFileName(path) + "：" + ex);
                throw;
            }

            TConfig config;
            try
            {
                config = JsonFile.Deserialize<TConfig>(json);
            }
            catch (SerializationException ex)
            {
                string backupPath = BackupInvalidConfig(path, ownerId, ex);
                var defaultConfig = new TConfig();
                try { WriteConfig(ownerId, defaultConfig); }
                catch (Exception writeEx)
                {
                    diagnostics.RecordError(ownerId, "配置已备份，但默认配置写入失败。", "config/" + Path.GetFileName(path) + "，备份 config/" + Path.GetFileName(backupPath) + "：" + writeEx);
                    throw;
                }
                diagnostics.RecordError(
                    ownerId,
                    "配置 JSON 损坏，已备份并恢复默认配置。",
                    "config/" + Path.GetFileName(path) + "，备份 config/" + Path.GetFileName(backupPath) + "：" + ex);
                return defaultConfig;
            }

            return config;
        }

        private void WriteConfig<TConfig>(string ownerId, TConfig config)
        {
            string path = GetConfigPath(ownerId);
            string dir = Path.GetDirectoryName(path) ?? ".";
            Directory.CreateDirectory(dir);
            string tempPath = Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                JsonFile.Write(tempPath, config);
                files.Replace(tempPath, path);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        private string GetConfigPath(string ownerId)
        {
            string file = MakeSafeFileName(ownerId) + ".json";
            return Path.Combine(paths.ConfigPath, file);
        }

        internal IConfigHelper CreateOwnerBound(IManifest owner, Action ensureOwnerActive)
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (ensureOwnerActive == null)
                throw new ArgumentNullException(nameof(ensureOwnerActive));
            return new OwnerBoundConfigHelper(this, owner, ensureOwnerActive);
        }

        private string BackupInvalidConfig(string path, string ownerId, Exception ex)
        {
            string backupPath = path + ".invalid-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".bak";
            try
            {
                files.Copy(path, backupPath);
                return backupPath;
            }
            catch (Exception backupEx)
            {
                diagnostics.RecordError(
                    ownerId,
                    "配置 JSON 损坏，但备份失败。",
                    "config/" + Path.GetFileName(path) + "，备份 config/" + Path.GetFileName(backupPath) + "，读取错误：" + ex + "，备份错误：" + backupEx);
                throw new IOException("Cannot back up invalid config; original preserved: " + path, backupEx);
            }
        }

        internal static void ReplaceWithTempFile(string tempPath, string path)
        {
            if (!File.Exists(path))
            {
                File.Move(tempPath, path);
                return;
            }

            // Never trade atomic replacement for a delete-then-move fallback. If the
            // platform can't replace the destination atomically, leave the last-good
            // config in place and let the caller observe the write failure. The
            // temporary candidate is removed by WriteConfig's finally block.
            File.Replace(tempPath, path, null);
        }

        private static string MakeSafeFileName(string value)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                value = value.Replace(c, '_');
            return string.IsNullOrWhiteSpace(value) ? "Unknown.Mod" : value;
        }

        private sealed class OwnerBoundConfigHelper : IConfigHelper
        {
            private readonly ConfigService inner;
            private readonly IManifest owner;
            private readonly Action ensureOwnerActive;

            public OwnerBoundConfigHelper(ConfigService inner, IManifest owner, Action ensureOwnerActive)
            {
                this.inner = inner;
                this.owner = owner;
                this.ensureOwnerActive = ensureOwnerActive;
            }

            public TConfig ReadConfig<TConfig>(IManifest manifest) where TConfig : new()
            {
                EnsureOwner(manifest);
                ensureOwnerActive();
                return inner.ReadConfig<TConfig>(owner);
            }

            public void WriteConfig<TConfig>(IManifest manifest, TConfig config)
            {
                EnsureOwner(manifest);
                ensureOwnerActive();
                inner.WriteConfig(owner, config);
            }

            public string GetConfigPath(IManifest manifest)
            {
                EnsureOwner(manifest);
                ensureOwnerActive();
                return inner.GetConfigPath(owner);
            }

            private void EnsureOwner(IManifest manifest)
            {
                if (manifest == null || !string.Equals(manifest.UniqueID, owner.UniqueID, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Config helper for owner '" + owner.UniqueID + "' can't access another owner manifest.");
            }
        }
    }

    // Internal filesystem boundary for deterministic failure-window tests.
    internal sealed class ConfigFileOperations
    {
        internal Func<string, string> ReadAllText { get; set; } = path => File.ReadAllText(path, new UTF8Encoding(false, true));
        internal Action<string, string> Copy { get; set; } = (source, target) => File.Copy(source, target, false);
        internal Action<string, string> Replace { get; set; } = ConfigService.ReplaceWithTempFile;
    }
}
