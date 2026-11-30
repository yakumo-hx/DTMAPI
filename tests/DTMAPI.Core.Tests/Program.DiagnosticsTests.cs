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

        private static void RuntimeRotatesLatestLogAndRetainsHistory()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                string logsDir = Path.Combine(dir, "DTMAPI", "logs");
                Directory.CreateDirectory(logsDir);

                DateTime baseTime = new DateTime(2026, 6, 16, 0, 0, 0, DateTimeKind.Utc);
                string latestPath = Path.Combine(logsDir, "latest.log");
                File.WriteAllText(latestPath, "previous-run-line");
                File.SetLastWriteTimeUtc(latestPath, baseTime.AddMinutes(1));

                string oldestHistory = string.Empty;
                for (int i = 0; i < 10; i++)
                {
                    DateTime stamp = baseTime.AddSeconds(i);
                    string historyPath = Path.Combine(logsDir, "latest-" + stamp.ToString("yyyyMMdd-HHmmssfff") + ".log");
                    if (i == 0)
                        oldestHistory = historyPath;
                    File.WriteAllText(historyPath, "history-" + i);
                    File.SetLastWriteTimeUtc(historyPath, stamp);
                }

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);

                using (var stream = new FileStream(latestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                    Assert(stream.Length > 0 && !reader.ReadToEnd().Contains("previous-run-line"), "Startup should create a fresh log.");

                string[] histories = Directory.GetFiles(logsDir, "latest-*.log");
                Assert(histories.Length == 10, "Latest log rotation should keep exactly 10 history files.");
                Assert(!File.Exists(oldestHistory), "Latest log rotation should delete the oldest history file when retaining 10.");
                string rotatedHistory = histories.FirstOrDefault(path => File.ReadAllText(path).Contains("previous-run-line")) ?? string.Empty;
                Assert(rotatedHistory.Length > 0, "Previous latest log should be rotated into retained history.");

                string report = runtime.ExportLogs();
                string[] reportEntries = ReadZipEntryNames(report);
                Assert(reportEntries.Contains("DTMAPI-history/" + Path.GetFileName(rotatedHistory)), "Diagnostic report should include retained latest-log history.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void ModPackagesShowLoadStateAndErrors()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                WriteManifest(dir, "NeedsDiagnostics", "{ \"Name\": \"Needs Diagnostics\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.NeedsDiagnostics\", \"Type\": \"ContentPack\", \"MinimumGameVersion\": \"99.0.0\" }");
                WriteManifest(dir, "NeedsMissingDependency", "{ \"Name\": \"Needs Missing Dependency\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.NeedsMissingDependency\", \"Type\": \"ContentPack\", \"Dependencies\": [ { \"UniqueID\": \"DTMAPI.Tests.MissingDependency\", \"Required\": true } ] }");
                WriteManifest(dir, "BrokenEntryDll", "{ \"Name\": \"Broken Entry DLL\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.BrokenEntryDll\", \"Type\": \"CodeMod\", \"EntryDll\": \"BrokenEntryDll.txt\" }");
                WriteManifest(dir, "NeedsFutureApi", "{ \"Name\": \"Needs Future API\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.DiagnosticsFutureApi\", \"Type\": \"ContentPack\", \"MinimumDTMApiVersion\": \"99.0.0\" }");
                WriteManifest(dir, "UnknownStatus", "{ \"Name\": \"Unknown Status\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.UnknownStatus\", \"Type\": \"ContentPack\" }");
                string throwingDir = CreateEnabledFixtureModDirectory(dir, "ThrowingEntry");
                Directory.CreateDirectory(throwingDir);
                string assemblyPath = typeof(ThrowingEntryProbeMod).Assembly.Location;
                string assemblyName = Path.GetFileName(assemblyPath);
                File.Copy(assemblyPath, Path.Combine(throwingDir, assemblyName), overwrite: true);
                File.WriteAllText(
                    Path.Combine(throwingDir, "manifest.json"),
                    "{ \"Name\": \"Throwing Entry\", \"Author\": \"DTMAPI\", \"Version\": \"1.0.0\", \"UniqueID\": \"DTMAPI.Tests.ThrowingEntry\", \"Type\": \"CodeMod\", \"CodeModKind\": \"Strict\", \"EntryDll\": \"" + assemblyName + "\", \"EntryType\": \"" + (typeof(ThrowingEntryProbeMod).FullName ?? nameof(ThrowingEntryProbeMod)) + "\" }");

                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);
                runtime.Diagnostics.RecordError("DTMAPI.Tests.UnknownStatus", "Unexpected unit diagnostic.", "No known classifier.");
                string report = runtime.ExportLogs();

                Assert(runtime.LoadedMods.Any(m => m.Manifest.UniqueID == "DTMAPI.Tests.NeedsDiagnostics" && m.Manifest.Type == "ContentPack"), "Loaded mods should include the loaded content pack.");
                IReadOnlyList<ModPackageStatus> packages = runtime.GetModPackages();
                ModPackageStatus loadedMod = packages.Single(m => m.UniqueID == "DTMAPI.Tests.NeedsDiagnostics");
                Assert(loadedMod.Loaded && loadedMod.State == ModPackageState.Running && Directory.Exists(loadedMod.RootPath), "Package rows should expose running mods and their root paths.");
                ModPackageStatus dependencyError = packages.Single(m => m.UniqueID == "DTMAPI.Tests.NeedsMissingDependency");
                Assert(!dependencyError.Loaded && dependencyError.State == ModPackageState.LoadFailed && dependencyError.Reason.Contains("缺少必需依赖"), "Package rows should expose dependency errors without parsing logs.");
                ModPackageStatus entryDllError = packages.Single(m => m.UniqueID == "DTMAPI.Tests.BrokenEntryDll");
                Assert(!entryDllError.Loaded && entryDllError.State == ModPackageState.LoadFailed && entryDllError.Reason.Contains("缺失"), "Package rows should expose actual missing-entry errors.");
                Assert(packages.Single(m => m.UniqueID == "DTMAPI.Tests.DiagnosticsFutureApi").State == ModPackageState.LoadFailed, "Package rows should expose API version failures.");
                ModPackageStatus throwingEntryStatus = packages.Single(m => m.UniqueID == "DTMAPI.Tests.ThrowingEntry");
                Assert(throwingEntryStatus.State == ModPackageState.LoadFailed && throwingEntryStatus.Reason.Contains("throwing-entry-probe", StringComparison.Ordinal), "A failed Entry displays the load failure and its cause.");
                ModPackageStatus unknownStatus = packages.Single(m => m.UniqueID == "DTMAPI.Tests.UnknownStatus");
                Assert(unknownStatus.State == ModPackageState.Running && unknownStatus.Reason.Contains("Unexpected unit diagnostic.", StringComparison.Ordinal), "A running mod with errors stays running and shows the error text.");
                Assert(runtime.Diagnostics.GetErrors().Any(e => e.Owner == "DTMAPI.Tests.NeedsMissingDependency"), "Diagnostics should include current errors.");

                Assert(ReadZipEntryNames(report).Contains("DTMAPI-latest.log"), "The report includes the current log.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void DiagnosticsServiceMissingCrashDumpWritesReadme()
        {
            string? previousRoot = UseTempPersistentRoot();
            string crashDir = Path.Combine(Path.GetTempPath(), "RedSawGames", "DolocTown", "Crashes", "dtmapi-unit-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(crashDir);
                File.WriteAllText(Path.Combine(crashDir, "error.log"), "unit fatal without dump", new UTF8Encoding(false));

                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                string report = runtime.ExportLogs();
                string summary = ReadZipText(report, "Unity-Crashes/summary.txt");
                string readme = ReadZipText(report, "Unity-Crashes/MISSING-CRASH-DUMP-README.txt");

                Assert(readme.Contains(Path.Combine(crashDir, "crash.dmp"), StringComparison.Ordinal), "The report must identify the missing crash dump path.");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(crashDir))
                        Directory.Delete(crashDir, recursive: true);
                }
                catch
                {
                }
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void DiagnosticsServiceCrashDirectoriesWithSameLeafUseDistinctZipEntries()
        {
            string? previousRoot = UseTempPersistentRoot();
            string leaf = "dtmapi-unit-same-" + Guid.NewGuid().ToString("N");
            string compactRootCrashDir = Path.Combine(Path.GetTempPath(), "RedSawGames", "DolocTown", "Crashes", leaf);
            string spacedRootCrashDir = Path.Combine(Path.GetTempPath(), "RedSawGames", "Doloc Town", "Crashes", leaf);
            try
            {
                Directory.CreateDirectory(compactRootCrashDir);
                Directory.CreateDirectory(spacedRootCrashDir);
                File.WriteAllText(Path.Combine(compactRootCrashDir, "error.log"), "unit fatal compact root", new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(compactRootCrashDir, "crash.dmp"), new byte[] { 5, 6, 7, 8 });
                File.WriteAllText(Path.Combine(spacedRootCrashDir, "error.log"), "unit fatal spaced root", new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(spacedRootCrashDir, "crash.dmp"), new byte[] { 1, 2, 3, 4 });
                DateTime compactTime = DateTime.UtcNow.AddDays(90);
                DateTime spacedTime = compactTime.AddMinutes(1);
                Directory.SetLastWriteTimeUtc(compactRootCrashDir, compactTime);
                File.SetLastWriteTimeUtc(Path.Combine(compactRootCrashDir, "error.log"), compactTime);
                File.SetLastWriteTimeUtc(Path.Combine(compactRootCrashDir, "crash.dmp"), compactTime);
                Directory.SetLastWriteTimeUtc(spacedRootCrashDir, spacedTime);
                File.SetLastWriteTimeUtc(Path.Combine(spacedRootCrashDir, "error.log"), spacedTime);
                File.SetLastWriteTimeUtc(Path.Combine(spacedRootCrashDir, "crash.dmp"), spacedTime);

                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                string report = runtime.ExportLogs();
                string[] entries = ReadZipEntryNames(report);
                string summary = ReadZipText(report, "Unity-Crashes/summary.txt");
                string[] errorEntries = entries
                    .Where(entry => entry.StartsWith("Unity-Crashes/" + leaf + "-", StringComparison.Ordinal) &&
                        entry.EndsWith("/error.log", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                string[] entryDirectories = errorEntries
                    .Select(entry => entry.Split('/')[1])
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                Assert(errorEntries.Length >= 2 && entryDirectories.Length >= 2, "Diagnostics crash collection should keep same-leaf Unity crash directories from both Temp root spellings under distinct zip entry directories.");
                Assert(summary.Contains(compactRootCrashDir, StringComparison.OrdinalIgnoreCase) && summary.Contains(spacedRootCrashDir, StringComparison.OrdinalIgnoreCase), "Diagnostics crash summary should name both same-leaf crash directories so support can see which root supplied each report.");
            }
            finally
            {
                DeleteDirectoryQuietly(compactRootCrashDir);
                DeleteDirectoryQuietly(spacedRootCrashDir);
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void DiagnosticsServiceCrashDumpKeepsFollowingTextEvidence()
        {
            string? previousRoot = UseTempPersistentRoot();
            string crashDir = Path.Combine(Path.GetTempPath(), "RedSawGames", "DolocTown", "Crashes", "dtmapi-unit-dump-text-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(crashDir);
                using (FileStream dump = new FileStream(Path.Combine(crashDir, "crash.dmp"), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    dump.WriteByte(42);
                File.WriteAllText(Path.Combine(crashDir, "error.log"), "unit fatal after dump", new UTF8Encoding(false));
                Directory.SetLastWriteTimeUtc(crashDir, DateTime.UtcNow.AddMinutes(12));

                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                string report = runtime.ExportLogs();
                string[] entries = ReadZipEntryNames(report);
                string summary = ReadZipText(report, "Unity-Crashes/summary.txt");

                Assert(entries.Any(entry => entry.StartsWith("Unity-Crashes/", StringComparison.Ordinal) && entry.EndsWith("/crash.dmp", StringComparison.OrdinalIgnoreCase)), "Diagnostics crash collection should include a crash.dmp.");
                Assert(entries.Any(entry => entry.StartsWith("Unity-Crashes/", StringComparison.Ordinal) && entry.EndsWith("/error.log", StringComparison.OrdinalIgnoreCase)), "Diagnostics crash collection should include error.log alongside crash.dmp.");
            }
            finally
            {
                DeleteDirectoryQuietly(crashDir);
                RestorePersistentRoot(previousRoot);
            }
        }

        private static void UiExportLogsReturnsReportOrRecordsFailure()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                runtime.Start(string.Empty);

                string report = runtime.UI.ExportLogs();
                Assert(File.Exists(report), "UI report export should return an existing report path.");

                bool exportFailureRecorded = false;
                var exportFailureUi = new UiRuntimeService(
                    () => throw new IOException("simulated export failure"),
                    (owner, message, details) =>
                    {
                        exportFailureRecorded = owner == "DTMAPI" &&
                            details.IndexOf("simulated export failure", StringComparison.Ordinal) >= 0;
                    });
                Assert(exportFailureUi.ExportLogs() == string.Empty, "UI export failure should return an empty path instead of throwing.");
                Assert(exportFailureRecorded, "UI export failure should record an error with the exception.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }

        private static string ReadZipText(string zipPath, string entryName)
        {
            using (FileStream file = File.OpenRead(zipPath))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName) ?? throw new InvalidOperationException("Zip entry not found: " + entryName);
                using (Stream stream = entry.Open())
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }

        private static string[] ReadZipEntryNames(string zipPath)
        {
            using (FileStream file = File.OpenRead(zipPath))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Read))
                return archive.Entries.Select(entry => entry.FullName).ToArray();
        }

    }
}
