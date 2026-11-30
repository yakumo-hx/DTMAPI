using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DTMAPI.MultiPlatformInstaller;

internal enum HostKind { Windows, Linux, CrossOver }

internal static class PlatformEnvironment
{
    internal static HostKind DetectHost()
    {
        if (OperatingSystem.IsLinux()) return HostKind.Linux;
        if (new[] { "CX_BOTTLE", "CX_ROOT", "WINEPREFIX", "WINELOADERNOEXEC", "WINEDATADIR" }
            .Any(key => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))) return HostKind.CrossOver;
        if (OperatingSystem.IsWindows())
        {
            using var wine = Registry.CurrentUser.OpenSubKey(@"Software\Wine");
            if (wine != null) return HostKind.CrossOver;
        }
        return HostKind.Windows;
    }

    internal static DirectoryInfo? SteamApps(string path)
    {
        for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
            if (dir.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)) return dir;
        return null;
    }

    internal static string? FindGame(string package)
    {
        var local = SteamApps(package);
        foreach (string apps in LibraryFolders(local?.FullName).Distinct())
        {
            string? game = ReadLibrary(apps);
            if (game != null) return game;
        }
        return null;
    }

    private static IEnumerable<string> LibraryFolders(string? local)
    {
        if (local != null) yield return local;
        var roots = new List<string>();
        if (local != null) roots.Add(local);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
                roots.Add(Path.Combine(steam, "steamapps"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps"));
        }
        else
        {
            foreach (var dir in new[] { ".local/share/Steam", ".steam/steam", ".var/app/com.valvesoftware.Steam/data/Steam" })
                roots.Add(Path.Combine(home, dir, "steamapps"));
        }
        foreach (string apps in roots.Distinct())
        {
            yield return apps;
            var vdf = Path.Combine(apps, "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), @"""path""\s*""([^""]+)"""))
                yield return Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps");
        }
    }

    private static string? ReadLibrary(string apps)
    {
        var manifest = Path.Combine(apps, "appmanifest_2285550.acf");
        if (!File.Exists(manifest)) return null;
        var match = Regex.Match(File.ReadAllText(manifest), @"""installdir""\s*""([^""]+)""");
        var game = Path.Combine(apps, "common", match.Groups[1].Value);
        return match.Success && File.Exists(Path.Combine(game, "DolocTown.exe")) ? Path.GetFullPath(game) : null;
    }

    internal static bool IsRunning(string game)
    {
        string exe = Path.Combine(game, "DolocTown.exe");
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!process.ProcessName.Contains("DolocTown", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(process.MainModule?.FileName, exe, FileSystemSafety.PathComparison)) return true;
                    if (OperatingSystem.IsLinux())
                    {
                        string cmd = File.ReadAllText($"/proc/{process.Id}/cmdline").Replace('\\', '/');
                        if (cmd.Contains(exe, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(new DirectoryInfo($"/proc/{process.Id}/cwd").ResolveLinkTarget(true)?.FullName, game, StringComparison.Ordinal))
                            return true;
                    }
                }
                catch (InvalidOperationException) { } // Process exited.
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Win32Exception) { return true; }
                catch (UnauthorizedAccessException) { return true; }
            }
        }
        return false;
    }
}
