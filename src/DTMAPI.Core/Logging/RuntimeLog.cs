using System;
using System.Collections.Generic;
using System.IO;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;

namespace DTMAPI.Core.Logging
{
    internal sealed class RuntimeLog : IDisposable
    {
        private readonly IRuntimeHost host;
        private readonly Action<string, string, string> recordError;
        private readonly object gate = new object();
        private readonly Dictionary<string, HashSet<string>> once = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly StreamWriter? writer;
        private bool fileError;
        private bool closed;

        internal RuntimeLog(IRuntimeHost host, string path, Action<string, string, string> recordError)
        {
            this.host = host;
            this.recordError = recordError;
            try
            {
                writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete)) { AutoFlush = true };
            }
            catch (Exception ex) { ReportFileError(ex); }
        }

        internal void Write(string owner, string message, LogLevel level, string? key = null, bool record = true)
        {
            lock (gate)
            {
                if (closed && level < LogLevel.Error) return;
                if (key != null)
                {
                    if (!once.TryGetValue(owner, out var keys))
                        once[owner] = keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!keys.Add(key)) return;
                }
                level = level >= LogLevel.Error ? LogLevel.Error : level == LogLevel.Warn ? LogLevel.Warn : LogLevel.Info;
                string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] [{owner}] {message}";
                bool delivered = false;
                if (!closed && writer != null)
                {
                    try { writer.WriteLine(line); delivered = true; }
                    catch (Exception ex) { ReportFileError(ex); }
                }
                if (level == LogLevel.Error && record) recordError(owner, message, string.Empty);
                if (level == LogLevel.Error || !delivered) WriteHost(line, level);
            }
        }

        private void ReportFileError(Exception ex)
        {
            if (fileError) return;
            fileError = true;
            const string message = "无法写入 latest.log，日志转交给宿主。";
            recordError("DTMAPI", message, ex.ToString());
            WriteHost(message + Environment.NewLine + ex, LogLevel.Error);
        }

        private void WriteHost(string line, LogLevel level)
        {
            try
            {
                if (level == LogLevel.Error) host.LogError(line);
                else if (level == LogLevel.Warn) host.LogWarning(line);
                else host.Log(line);
            }
            catch (Exception ex)
            {
                recordError("DTMAPI", "宿主日志写入失败。", ex.ToString());
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (closed) return;
                closed = true;
                try { writer?.Dispose(); }
                catch (Exception ex) { ReportFileError(ex); }
            }
        }
    }
}
