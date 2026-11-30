using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;

namespace DTMAPI.MultiPlatformInstaller;

internal static class ExportLogsAction
{
    internal static int Run(string game, HostKind host)
    {
        Console.WriteLine(InstallerText.ExportingLogs);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string parent = Directory.Exists(desktop) ? desktop : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string zip = Path.Combine(parent, $"DTMAPI-logs-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        try
        {
            var sources = Sources(game, host).Where(item => File.Exists(item.Path)).ToList();
            if (sources.Count == 0) { Console.WriteLine(InstallerText.LogsNothing); return 0; }
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in sources)
                {
                    if (!names.Add(item.Name)) continue;
                    try
                    {
                        // 游戏还开着时日志被占用，共享读照样能拷。
                        using var source = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var entry = archive.CreateEntry(item.Name).Open();
                        source.CopyTo(entry);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine(InstallerText.LogSkipped(item.Path));
                    }
                }
                using var output = new StreamWriter(archive.CreateEntry("environment.txt").Open());
                output.WriteLine($"{DateTime.UtcNow:O}\n{host}\n{Environment.OSVersion}\n{RuntimeInformation.ProcessArchitecture}\n{game}");
            }
            Program.Success(InstallerText.LogsExported);
            Console.WriteLine(zip);
            Console.WriteLine(InstallerText.LogsHowToSend);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.Error(InstallerText.ExportFailed);
            Console.WriteLine(InstallerText.Reason(InstallerText.SystemMessage(ex)));
            return 3;
        }
    }

    // 清单见 architecture“日志”。Name 是 zip 里的路径。
    private static IEnumerable<(string Path, string Name)> Sources(string game, HostKind host)
    {
        static IEnumerable<string> Files(string folder, string pattern) =>
            Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : Array.Empty<string>();

        foreach (string path in Files(Path.Combine(game, "DTMAPI/logs"), "*.log"))
            yield return (path, "DTMAPI/" + Path.GetFileName(path));
        yield return (Path.Combine(game, "BepInEx/LogOutput.log"), "BepInEx/LogOutput.log");
        foreach (string name in new[] { "install-state.json", "release-manifest.json" })
            yield return (Path.Combine(game, "DTMAPI", name), "State/" + name);

        // 游戏的 Player.log 和 Unity 崩溃目录在 Windows 用户目录下。Linux 上游戏跑在 Proton 里，用户目录在它的容器里。
        var users = new List<(string Profile, string Temp)>();
        if (host == HostKind.Linux)
        {
            if (PlatformEnvironment.SteamApps(game) is DirectoryInfo apps)
                foreach (string user in Folders(Path.Combine(apps.FullName, "compatdata/2285550/pfx/drive_c/users")))
                    users.Add((user, Path.Combine(user, "AppData/Local/Temp")));
        }
        else users.Add((Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.GetTempPath()));
        foreach (var user in users)
        {
            foreach (string name in new[] { "Player.log", "Player-prev.log" })
                yield return (Path.Combine(user.Profile, "AppData/LocalLow/RedSawGames/DolocTown", name), "Unity/" + name);
            foreach (string crash in Folders(Path.Combine(user.Temp, "RedSawGames/DolocTown/Crashes")))
                foreach (string path in Files(crash, "*"))
                    yield return (path, $"Unity/Crashes/{Path.GetFileName(crash)}/{Path.GetFileName(path)}");
        }

        static string[] Folders(string folder) =>
            Directory.Exists(folder) ? Directory.GetDirectories(folder) : Array.Empty<string>();
    }
}
