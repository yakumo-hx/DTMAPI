using System;
using DTMAPI.Abstractions;

namespace DTMAPI.Core.Logging
{
    internal sealed class FileMonitor : IMonitor
    {
        private readonly RuntimeLog log;
        private readonly string owner;

        internal FileMonitor(RuntimeLog log, string owner)
        {
            this.log = log;
            this.owner = owner;
        }

        public void Log(string message, LogLevel level = LogLevel.Info) => log.Write(owner, message, level);
        public void LogOnce(string key, string message, LogLevel level = LogLevel.Info) => log.Write(owner, message, level, key);
        public void LogException(Exception exception, string message) => Log(message + Environment.NewLine + exception, LogLevel.Error);
    }
}
