using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using static DTMAPI.MultiPlatformInstaller.RuntimePackageFiles;

namespace DTMAPI.MultiPlatformInstaller;

internal static class InstallAction
{
    internal static int Run(string package, string game, HostKind host)
    {
        string target = Path.Combine(package, ReleaseManifest);
        bool installedBefore = Program.InstalledVersion(game) != null;
        string version;
        try
        {
            var files = PayloadFiles().Select(file => (Source: PayloadDirectory + file, Destination: file))
                .Append((Source: ReleaseManifest, Destination: "DTMAPI/release-manifest.json")).ToArray();
            foreach (string relative in files.Select(file => file.Source).Append(BepInExArchive))
            {
                var file = new FileInfo(Path.Combine(package, relative));
                if (!file.Exists) return Incomplete(relative);
                if (file.Length == 0) return Incomplete(relative, damaged: true);
            }
            JsonNode? release = JsonNode.Parse(File.ReadAllText(target));
            version = (string?)release?["DTMAPIVersion"] ?? "";
            string? commit = (string?)release?["BuildCommit"];
            if (version.Length == 0 || string.IsNullOrWhiteSpace(commit)) return Incomplete(ReleaseManifest, damaged: true);

            Console.WriteLine(InstallerText.Installing(version));
            Console.WriteLine(InstallerText.StepRemoveOld);
            var obsolete = new[] { RuntimeDirectory.TrimEnd('/'), "DTMAPI/components", "DTMAPI/tools" }
                .Select(path => Path.Combine(game, path)).Concat(Directory.GetDirectories(game).Where(path =>
                    UninstallCleanup.ScratchPrefixes.Any(prefix => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))));
            foreach (string directory in obsolete)
            {
                target = directory;
                FileSystemSafety.AssertNoLinksOnExistingPath(game, target);
                if (Directory.Exists(target)) RemoveDirectory(directory, ref target);
            }

            Console.Write(InstallerText.StepCopy(0, files.Length));
            int copied = 0;
            try
            {
                foreach (var file in files)
                {
                    target = Path.Combine(game, file.Destination);
                    FileSystemSafety.AssertNoLinksOnExistingPath(game, target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(package, file.Source), target, overwrite: true);
                    Console.Write("\r" + InstallerText.StepCopy(++copied, files.Length));
                }
            }
            finally { Console.WriteLine(); }

            target = Path.Combine(package, BepInExArchive);
            using (ZipArchive archive = ZipFile.OpenRead(target))
            {
                var entries = archive.Entries.Where(entry => entry.Name.Length > 0).ToArray();
                if (entries.Length == 0) return Incomplete(BepInExArchive, damaged: true);
                bool Missing(ZipArchiveEntry entry)
                {
                    var file = new FileInfo(Path.Combine(game, entry.FullName));
                    return !file.Exists || file.Length == 0;
                }
                if (entries.Any(entry => !entry.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && Missing(entry)))
                {
                    Console.WriteLine(InstallerText.StepBepInEx);
                    var scratch = Directory.CreateDirectory(Path.Combine(game, ".dtmapi-multiplatform-bepinex-source-" + Guid.NewGuid().ToString("N")));
                    string unpacked = Path.Combine(scratch.FullName, "entry");
                    foreach (var entry in entries.Where(Missing))
                    {
                        target = Path.GetFullPath(Path.Combine(game, entry.FullName));
                        FileSystemSafety.AssertNoLinksOnExistingPath(game, target);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        // A stopped extraction must not leave a partial DLL that looks installed.
                        entry.ExtractToFile(unpacked);
                        File.Move(unpacked, target, overwrite: true);
                    }
                    scratch.Delete();
                }
                else Console.WriteLine(InstallerText.BepInExPresent);
            }

            Console.WriteLine(InstallerText.StepRecord);
            target = Path.Combine(game, "DTMAPI/install-state.json");
            FileSystemSafety.AssertNoLinksOnExistingPath(game, target);
            File.WriteAllText(target, new JsonObject {
                ["DTMAPIVersion"] = version, ["BuildCommit"] = commit,
                ["InstalledAt"] = DateTime.UtcNow.ToString("O"), ["Platform"] = host.ToString()
            }.ToJsonString());
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException)
        {
            return Incomplete(target == Path.Combine(package, ReleaseManifest) ? ReleaseManifest : BepInExArchive, damaged: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.Error(InstallerText.InstallFailed);
            Console.WriteLine(InstallerText.CannotWrite(target));
            Console.WriteLine(InstallerText.Reason(InstallerText.SystemMessage(ex)));
            Console.WriteLine(InstallerText.InstallRetry);
            return 3;
        }
        ShowCompletion(version, host, installedBefore);
        return 0;
    }

    private static void RemoveDirectory(string directory, ref string target)
    {
        target = directory;
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            target = entry.FullName;
            if (entry is DirectoryInfo child && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                RemoveDirectory(child.FullName, ref target);
            else entry.Delete();
        }
        target = directory;
        Directory.Delete(directory);
    }

    private static int Incomplete(string path, bool damaged = false)
    {
        Program.Error(damaged ? InstallerText.DamagedPackageFile(path) : InstallerText.PackageIncomplete(path));
        Console.WriteLine(InstallerText.PackageIncompleteHow);
        return 3;
    }

    private static void ShowCompletion(string version, HostKind host, bool installedBefore)
    {
        // Linux 上第一次装还要填启动选项；以前装过的多半填过了，那一行照样列出来。
        if (host == HostKind.Linux && !installedBefore) Program.Prompt(InstallerText.LinuxOneStepLeft(version));
        else Program.Success(InstallerText.InstallDone(version));
        if (host == HostKind.Linux)
        {
            Console.WriteLine(InstallerText.LinuxOpenLaunchOptions);
            Program.Prompt("WINEDLLOVERRIDES=\"winhttp=n,b\" %command%");
            Console.WriteLine(InstallerText.LinuxWithoutIt);
        }
        Console.WriteLine(InstallerText.NextStep);
        if (host == HostKind.CrossOver)
        {
            Program.Prompt(InstallerText.CrossOverSetWinhttp);
            Console.WriteLine(InstallerText.CrossOverStart);
        }
        else Console.WriteLine(InstallerText.HowToConfirm);
    }
}
