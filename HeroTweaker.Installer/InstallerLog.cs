using System;
using System.IO;
using System.Text;

namespace HeroTweaker.Installer
{
    public sealed class InstallerLog
    {
        private readonly object _gate = new object();
        private readonly string _logPath;

        public string LogPath => _logPath;

        public InstallerLog(string prefix)
        {
            string directory = Path.Combine(Path.GetTempPath(), "HeroTweaker", "Logs");
            Directory.CreateDirectory(directory);
            string safePrefix = string.IsNullOrWhiteSpace(prefix) ? "installer" : prefix;
            _logPath = Path.Combine(directory, safePrefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".log");
            Info("HeroTweaker installer log started.");
        }

        public void Info(string message) => Write("INFO", message);
        public void Warn(string message) => Write("WARN", message);
        public void Error(string message) => Write("ERROR", message);

        public void Exception(string context, Exception ex)
        {
            Write("ERROR", context + ": " + ex);
        }

        private void Write(string level, string message)
        {
            try
            {
                lock (_gate)
                {
                    string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] [" + level + "] " + (message ?? string.Empty) + Environment.NewLine;
                    File.AppendAllText(_logPath, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Logging must never break installation.
            }
        }
    }
}
