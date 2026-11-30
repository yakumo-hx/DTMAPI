using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DTMAPI.MultiPlatformInstaller;

internal sealed class UninstallCleanup
{
    internal static readonly string[] ScratchPrefixes =
    {
        ".dtmapi-runtime-install-", ".dtmapi-multiplatform-install-",
        ".dtmapi-multiplatform-genesis-", ".dtmapi-multiplatform-bepinex-source-"
    };
    private readonly string _game;
    private readonly string _config;
    public List<string> Problems { get; } = new();
    public List<string> OtherPlugins { get; } = new();
    public bool KeptConfig { get; private set; }
    public int Removed { get; private set; }

    public UninstallCleanup(string game)
    {
        _game = Path.GetFullPath(game);
        _config = Path.Combine(_game, "DTMAPI", "config");
    }

    public void Execute()
    {
        FindOtherPlugins("BepInEx/plugins", excludeDtmApi: true);
        FindOtherPlugins("BepInEx/patchers", excludeDtmApi: false);
        bool removeBepInEx = OtherPlugins.Count == 0 && Problems.Count == 0;

        Delete(Path.Combine(_game, "DTMAPI"));
        Delete(Path.Combine(_game, "BepInEx", "plugins", "DTMAPI"));
        foreach (string path in ReadEntries(Path.Combine(_game, "BepInEx", "config")))
            if (File.Exists(path) && Path.GetFileName(path).StartsWith("dev.dtmapi.", StringComparison.OrdinalIgnoreCase))
                Delete(path);
        foreach (string path in ReadEntries(_game))
            if (Directory.Exists(path) && ScratchPrefixes.Any(prefix => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                Delete(path);

        if (removeBepInEx)
        {
            Delete(Path.Combine(_game, "BepInEx"));
            foreach (string name in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" })
                Delete(Path.Combine(_game, name));
        }
    }

    private void FindOtherPlugins(string relative, bool excludeDtmApi)
    {
        foreach (string path in ReadEntries(Path.Combine(_game, relative)))
            if (!excludeDtmApi || !string.Equals(Path.GetFileName(path), "DTMAPI", FileSystemSafety.PathComparison))
                OtherPlugins.Add(Path.GetRelativePath(_game, path));
    }

    private string[] ReadEntries(string directory)
    {
        try
        {
            FileSystemSafety.AssertNoLinksOnExistingPath(_game, directory);
            return Directory.Exists(directory) ? Directory.GetFileSystemEntries(directory) : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Problems.Add(directory + " | " + InstallerText.SystemMessage(ex));
            return Array.Empty<string>();
        }
    }

    private void Delete(string path)
    {
        try
        {
            FileSystemSafety.AssertNoLinksOnExistingPath(_game, path);
            if (!(File.Exists(path) || Directory.Exists(path))) return;
            // Mod 的设置是玩家的，卸载不删。
            if (string.Equals(path, _config, FileSystemSafety.PathComparison))
            {
                KeptConfig = true;
                return;
            }
            if (Directory.Exists(path))
            {
                foreach (string child in Directory.GetFileSystemEntries(path)) Delete(child);
                if (Directory.EnumerateFileSystemEntries(path).Any()) return;
                Directory.Delete(path);
            }
            else
            {
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                File.Delete(path);
            }
            Removed++;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Problems.Add(path + " | " + InstallerText.SystemMessage(ex));
        }
    }
}
