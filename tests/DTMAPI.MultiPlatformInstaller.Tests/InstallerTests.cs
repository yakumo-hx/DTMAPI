using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using DTMAPI.MultiPlatformInstaller;

namespace DTMAPI.UnitTests;

internal static class InstallerTests
{
    internal static void InstallUpgradeUninstall()
    {
        var root = Directory.CreateTempSubdirectory("dtmapi-install-");
        try
        {
            string package = Path.Combine(root.FullName, "package");
            string game = Path.Combine(root.FullName, "game");
            void Write(string path, string value)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, value);
            }
            void Install()
            {
                if (InstallAction.Run(package, game, HostKind.Windows) != 0) throw new Exception("Install failed");
            }
            Write(Path.Combine(game, "DolocTown.exe"), "");
            foreach (string file in RuntimePackageFiles.PayloadFiles())
                Write(Path.Combine(package, RuntimePackageFiles.PayloadDirectory, file), file);
            void Release(string version) => Write(Path.Combine(package, RuntimePackageFiles.ReleaseManifest),
                "{\"DTMAPIVersion\":\"" + version + "\",\"BuildCommit\":\"local\"}");
            Release("0.7.6");
            var zip = Path.Combine(package, RuntimePackageFiles.BepInExArchive);
            Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var entry = new StreamWriter(archive.CreateEntry("BepInEx/core/BepInEx.dll").Open()))
                entry.Write("bootstrap");
            Install();
            if (File.ReadAllText(Path.Combine(game, "BepInEx/core/BepInEx.dll")) != "bootstrap")
                throw new Exception("Missing BepInEx");
            foreach (string file in RuntimePackageFiles.PayloadFiles())
                if (File.ReadAllText(Path.Combine(game, file)) != file) throw new Exception(file);

            string[] obsolete = { "BepInEx/plugins/DTMAPI/retired.dll", "DTMAPI/components/unused.dll", "DTMAPI/tools/old.ps1", ".dtmapi-runtime-install-abandoned/old" };
            foreach (string file in obsolete) Write(Path.Combine(game, file), "old");
            string config = Path.Combine(game, "DTMAPI/config/player.json");
            Write(config, "player settings");
            Release("0.7.7");
            Install();
            Install();
            using (var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(game, "DTMAPI/install-state.json"))))
                if (state.RootElement.GetProperty("DTMAPIVersion").GetString() != "0.7.7") throw new Exception("Version");
            foreach (string file in obsolete)
                if (File.Exists(Path.Combine(game, file))) throw new Exception(file);
            if (File.ReadAllText(config) != "player settings") throw new Exception("Player settings lost");

            string plugin = Path.Combine(game, "BepInEx/plugins/other.dll");
            Write(plugin, "third party");
            string core = Path.Combine(game, RuntimePackageFiles.RuntimeDirectory, "DTMAPI.Core.dll");
            var input = Console.In;
            try
            {
                Console.SetIn(new StringReader("\ny\n"));
                if (UninstallAction.Run(game) != 0 || !File.Exists(core)) throw new Exception("Cancel");
                if (UninstallAction.Run(game) != 0 || File.Exists(core)) throw new Exception("Uninstall");
            }
            finally { Console.SetIn(input); }
            if (File.Exists(Path.Combine(game, "DTMAPI/install-state.json"))) throw new Exception("Install record left");
            if (File.ReadAllText(config) != "player settings") throw new Exception("Uninstall removed player settings");
            if (!File.Exists(plugin) || !File.Exists(Path.Combine(game, "BepInEx/core/BepInEx.dll")))
                throw new Exception("Other plugin or BepInEx removed");
        }
        finally { root.Delete(recursive: true); }
    }
}
