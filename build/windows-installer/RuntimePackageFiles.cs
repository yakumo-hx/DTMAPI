using System;
using System.Collections.Generic;

namespace DTMAPI.MultiPlatformInstaller
{
    // The installer and the package builder use this list. Keep C# 5 syntax
    // so Windows PowerShell 5.1 can load it with Add-Type.
    public static class RuntimePackageFiles
    {
        public const string PayloadDirectory = "Content/DTMAPIInstaller/Payload/";
        public const string RuntimeDirectory = "BepInEx/plugins/DTMAPI/";
        public const string ReleaseManifest = "Content/DTMAPI/release-manifest.json";
        public const string BepInExArchive = "Content/.tools/bepinex/BepInEx_win_x64_5.4.23.5.zip";
        public const string BrandingFile = RuntimeDirectory + "assets/branding/dtmapi-icon.png";
        public const string WindowsHost = "DTMAPI-Installer.exe";
        public const string LinuxHost = "Content/DTMAPIInstaller/hosts/linux-x64/dtmapi-installer";

        public const string Info = "info.json";
        public const string Readme = "README.txt";
        public const string Icon = "icon.png";
        public const string Preview = "preview.png";
        public const string LinuxLauncher = "dtmapi-installer.sh";

        public static readonly string[] Assemblies =
        {
            "DTMAPI.Abstractions.dll",
            "DTMAPI.BepInExBootstrap.dll",
            "DTMAPI.Core.dll",
            "DTMAPI.GameBridge.DolocTown.dll",
            "DTMAPI.ModConfigMenu.dll"
        };

        public static readonly Dictionary<string, string> Components = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "DTMAPI/components/settings/DTMAPI.SettingsUi.dll", "settings-ui" },
            { "DTMAPI/components/modules/DTMAPI.RuntimeModules.dll", "runtime-modules" },
            { "DTMAPI/components/animals/DTMAPI.AnimalContent.dll", "animal-contract" },
            { "DTMAPI/components/animals/DTMAPI.Modules.Animals.dll", "animal-backend" },
            { "DTMAPI/components/audio/DTMAPI.AudioContent.dll", "audio-contract" },
            { "DTMAPI/components/audio/DTMAPI.AudioPreparation.dll", "audio-preparation" },
            { "DTMAPI/components/audio/DTMAPI.Modules.Audio.dll", "audio-backend" },
            { "DTMAPI/components/audio/audio-decoder/ffmpeg.exe", "audio-decoder-ffmpeg.exe" },
            { "DTMAPI/components/audio/audio-decoder/LICENSE.txt", "audio-decoder-LICENSE.txt" },
            { "DTMAPI/components/audio/audio-decoder/distribution.json", "audio-decoder-distribution.json" }
        };

        public static IEnumerable<string> PayloadFiles()
        {
            foreach (string assembly in Assemblies) yield return RuntimeDirectory + assembly;
            yield return BrandingFile;
            foreach (string component in Components.Keys) yield return component;
        }
    }
}
