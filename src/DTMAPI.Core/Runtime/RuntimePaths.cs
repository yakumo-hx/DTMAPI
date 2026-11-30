using System;
using System.IO;

namespace DTMAPI.Core.Runtime
{
    public sealed class RuntimePaths
    {
        public RuntimePaths(string gamePath, string pluginPath)
        {
            GamePath = Path.GetFullPath(gamePath);
            PluginPath = Path.GetFullPath(pluginPath);
            var runtimeDirectoryOverride =
                Environment.GetEnvironmentVariable("DTMAPI_RUNTIME_DIR")
                ?? Environment.GetEnvironmentVariable("DTMAPI_STATE_DIR");
            DtmApiPath = string.IsNullOrWhiteSpace(runtimeDirectoryOverride)
                ? Path.Combine(GamePath, "DTMAPI")
                : Path.GetFullPath(runtimeDirectoryOverride);
            LogsPath = Path.Combine(DtmApiPath, "logs");
            ReportsPath = Path.Combine(DtmApiPath, "reports");
            ConfigPath = Path.Combine(DtmApiPath, "config");
        }

        public string GamePath { get; }
        public string PluginPath { get; }
        public string DtmApiPath { get; }
        public string LogsPath { get; }
        public string ReportsPath { get; }
        public string ConfigPath { get; }

        public void Ensure()
        {
            Directory.CreateDirectory(DtmApiPath);
            Directory.CreateDirectory(ReportsPath);
            Directory.CreateDirectory(ConfigPath);
        }
    }
}
