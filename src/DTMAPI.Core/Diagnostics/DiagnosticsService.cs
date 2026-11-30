using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DTMAPI.Abstractions;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Runtime;

namespace DTMAPI.Core.Diagnostics
{
    // 本次运行的错误，以及日志导出。错误同时写进日志；设置页的 Mod 列表按 Mod 读这里的错误。
    public sealed class DiagnosticsService
    {
        private readonly RuntimePaths paths;
        // Mod logging can arrive from a background thread.
        private readonly object errorGate = new object();
        private readonly List<DtmErrorInfo> errors = new List<DtmErrorInfo>();
        internal RuntimeLog? Log { get; set; }

        public DiagnosticsService(RuntimePaths paths)
        {
            this.paths = paths;
        }

        public string LatestLogPath { get; set; } = string.Empty;

        public IReadOnlyList<DtmErrorInfo> GetErrors()
        {
            lock (errorGate)
                return errors.ToArray();
        }
        public void RecordError(string owner, string message, string details) => RecordError(owner, message, details, string.Empty);

        internal void RecordError(string owner, string message, string details, string prefix)
        {
            RecordLoggedError(owner, message, details);
            WriteError(owner, prefix + message, details);
        }

        internal void RecordErrorOnce(string owner, string message, string details)
        {
            lock (errorGate)
            {
                if (errors.Any(error => error.Owner == owner && error.Message == message)) return;
                errors.Add(new DtmErrorInfo(owner, message, details));
            }
            WriteError(owner, message, details);
        }

        private void WriteError(string owner, string message, string details) =>
            Log?.Write(owner, message + (details.Length == 0 ? string.Empty : " " + details), LogLevel.Error, record: false);

        internal void RecordLoggedError(string owner, string message, string details)
        {
            lock (errorGate)
                errors.Add(new DtmErrorInfo(owner, message, details));
        }

        internal void ClearErrors(string owner)
        {
            lock (errorGate)
                errors.RemoveAll(error => error.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase));
        }

        public string ExportLogs()
        {
            Directory.CreateDirectory(paths.ReportsPath);
            string stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");
            string zipPath = Path.Combine(paths.ReportsPath, $"dtmapi-report-{stamp}.zip");
            using (FileStream file = File.Create(zipPath))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                AddFileIfExists(archive, LatestLogPath, "DTMAPI-latest.log");
                foreach (string historyLog in LatestLogRotator.GetHistoryFiles(paths.LogsPath))
                    AddFileIfExists(archive, historyLog, "DTMAPI-history/" + Path.GetFileName(historyLog));
                AddFileIfExists(archive, Path.Combine(paths.GamePath, "BepInEx", "LogOutput.log"), "BepInEx-LogOutput.log");
                AddFileIfExists(archive, FindPlayerLogPath(), "Unity-Player.log");
                AddFileIfExists(archive, FindPlayerPreviousLogPath(), "Unity-Player-prev.log");
                AddFileIfExists(archive, Path.Combine(paths.DtmApiPath, "install-state.json"), "install-state.json");
                AddFileIfExists(archive, Path.Combine(paths.DtmApiPath, "release-manifest.json"), "release-manifest.json");
                AddFiles(archive, paths.DtmApiPath, "install-state.failed-*.json", "DTMAPI-state");
                AddFiles(archive, paths.DtmApiPath, "uninstall-state-*.json", "DTMAPI-state");
                AddUnityCrashReports(archive);
            }
            return zipPath;
        }

        private static bool AddFileIfExists(ZipArchive archive, string path, string entryName)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            try
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName);
                using (Stream target = entry.Open())
                using (FileStream source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    source.CopyTo(target);
                return true;
            }
            catch (Exception ex)
            {
                AddText(archive, entryName + ".error.txt", "Failed to include " + path + Environment.NewLine + ex);
                return false;
            }
        }

        private static void AddFiles(ZipArchive archive, string directory, string filter, string entryRoot)
        {
            if (!Directory.Exists(directory))
                return;
            foreach (FileInfo file in new DirectoryInfo(directory).GetFiles(filter))
                AddFileIfExists(archive, file.FullName, entryRoot + "/" + MakeSafeFileName(file.Name));
        }

        private static void AddUnityCrashReports(ZipArchive archive)
        {
            var summary = new List<string> { "Generated: " + DateTimeOffset.Now };
            var missingDumps = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rootPath in GetUnityCrashRootCandidates(summary))
            {
                summary.Add("CrashRoot: " + rootPath);
                if (!Directory.Exists(rootPath))
                    continue;
                DirectoryInfo[] directories;
                try
                {
                    directories = new DirectoryInfo(rootPath).GetDirectories();
                }
                catch (Exception ex)
                {
                    summary.Add("DirectoryListError: " + rootPath + " " + ex.Message);
                    continue;
                }
                foreach (DirectoryInfo directory in directories)
                {
                    if (!seen.Add(directory.FullName) || IsReparsePoint(directory))
                        continue;
                    string entryRoot = "Unity-Crashes/" + MakeCrashDirectoryEntryName(directory);
                    bool hasDump = false;
                    foreach (FileInfo file in EnumerateFiles(directory, summary))
                    {
                        bool isDump = file.Name.Equals("crash.dmp", StringComparison.OrdinalIgnoreCase);
                        hasDump |= isDump;
                        string entryName = entryRoot + "/" + MakeSafeEntryPath(GetRelativePath(directory.FullName, file.FullName));
                        if (AddFileIfExists(archive, file.FullName, entryName))
                            summary.Add("CopiedFile: " + file.FullName);
                        else if (isDump)
                            missingDumps.Add("Could not copy crash dump: " + file.FullName);
                    }
                    if (!hasDump)
                        missingDumps.Add("Missing crash dump: " + Path.Combine(directory.FullName, "crash.dmp"));
                }
            }
            if (missingDumps.Count != 0)
                AddText(archive, "Unity-Crashes/MISSING-CRASH-DUMP-README.txt", string.Join(Environment.NewLine, missingDumps));
            AddText(archive, "Unity-Crashes/summary.txt", string.Join(Environment.NewLine, summary));
        }

        private static IEnumerable<FileInfo> EnumerateFiles(DirectoryInfo root, List<string> summary)
        {
            var directories = new Stack<DirectoryInfo>();
            directories.Push(root);
            while (directories.Count != 0)
            {
                DirectoryInfo directory = directories.Pop();
                FileInfo[] files;
                try
                {
                    files = directory.GetFiles();
                    foreach (DirectoryInfo child in directory.GetDirectories())
                        if (!IsReparsePoint(child))
                            directories.Push(child);
                }
                catch (Exception ex)
                {
                    summary.Add("FileListError: " + directory.FullName + " " + ex.Message);
                    continue;
                }
                foreach (FileInfo file in files)
                    if (!IsReparsePoint(file))
                        yield return file;
            }
        }

        private static bool IsReparsePoint(FileSystemInfo item) =>
            (item.Attributes & FileAttributes.ReparsePoint) != 0;

        private static void AddText(ZipArchive archive, string entryName, string text)
        {
            ZipArchiveEntry entry = archive.CreateEntry(entryName);
            using (StreamWriter writer = new StreamWriter(entry.Open()))
                writer.Write(text);
        }

        private static IEnumerable<string> GetUnityCrashRootCandidates(List<string> summary)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string tempRoot in new[] { Path.GetTempPath(), Environment.GetEnvironmentVariable("TEMP") ?? string.Empty, Environment.GetEnvironmentVariable("TMP") ?? string.Empty })
            {
                if (string.IsNullOrWhiteSpace(tempRoot))
                    continue;
                foreach (string gameFolder in new[] { "DolocTown", "Doloc Town" })
                {
                    string root;
                    try
                    {
                        root = Path.GetFullPath(Path.Combine(tempRoot, "RedSawGames", gameFolder, "Crashes"));
                    }
                    catch (Exception ex)
                    {
                        summary.Add("CrashRootError: " + tempRoot + " " + ex.Message);
                        continue;
                    }
                    if (seen.Add(root))
                        yield return root;
                }
            }
        }

        private static string MakeSafeEntryPath(string relativePath)
        {
            return string.Join("/", relativePath
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
                .Select(MakeSafeFileName));
        }

        private static string MakeCrashDirectoryEntryName(DirectoryInfo directory)
        {
            string safeName = MakeSafeFileName(directory.Name);
            string hash = ShortHash(directory.FullName);
            return safeName + "-" + hash;
        }

        private static string ShortHash(string value)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                return BitConverter.ToString(bytes, 0, 6).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static string GetRelativePath(string basePath, string path)
        {
            string baseFull = Path.GetFullPath(basePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string pathFull = Path.GetFullPath(path);
            string prefix = baseFull + Path.DirectorySeparatorChar;
            if (pathFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return pathFull.Substring(prefix.Length);

            return Path.GetFileName(pathFull);
        }

        private static string FindPlayerLogPath()
        {
            string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "RedSawGames");
            return FindNewestExistingFile(
                Path.Combine(localLow, "DolocTown", "Player.log"),
                Path.Combine(localLow, "Doloc Town", "Player.log"));
        }

        private static string FindPlayerPreviousLogPath()
        {
            string localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "RedSawGames");
            return FindNewestExistingFile(
                Path.Combine(localLow, "DolocTown", "Player-prev.log"),
                Path.Combine(localLow, "Doloc Town", "Player-prev.log"));
        }

        private static string FindNewestExistingFile(params string[] paths)
        {
            FileInfo? newest = null;
            foreach (string path in paths)
            {
                if (!File.Exists(path))
                    continue;

                var file = new FileInfo(path);
                if (newest == null || file.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                    newest = file;
            }

            return newest?.FullName ?? paths.FirstOrDefault() ?? string.Empty;
        }

        private static string MakeSafeFileName(string value)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                value = value.Replace(c, '_');
            return value;
        }
    }
}
