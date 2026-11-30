using System;
using System.IO;

namespace DTMAPI.MultiPlatformInstaller;

internal static class UninstallAction
{
    public static int Run(string game)
    {
        Program.Prompt(InstallerText.UninstallConfirm);
        if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(InstallerText.UninstallCancelled);
            return 0;
        }
        Console.WriteLine(InstallerText.Uninstalling);
        UninstallCleanup cleanup = new(game);
        cleanup.Execute();
        if (cleanup.OtherPlugins.Count > 0)
        {
            Console.WriteLine(InstallerText.KeptBepInEx);
            foreach (string path in cleanup.OtherPlugins) Console.WriteLine(path);
        }
        if (cleanup.Problems.Count > 0)
        {
            Program.Error(InstallerText.UninstallIncomplete);
            foreach (string detail in cleanup.Problems) Console.WriteLine(detail);
            Console.WriteLine(InstallerText.UninstallRetry);
            return 3;
        }
        Program.Success(cleanup.Removed == 0 ? InstallerText.NothingToUninstall : InstallerText.UninstallDone);
        if (cleanup.KeptConfig)
            Console.WriteLine(InstallerText.KeptConfig(Path.Combine(game, "DTMAPI", "config")));
        Console.WriteLine(InstallerText.SavesUntouched);
        return 0;
    }
}
