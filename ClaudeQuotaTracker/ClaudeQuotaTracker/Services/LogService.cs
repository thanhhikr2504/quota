using System;
using System.IO;
using System.Linq;

namespace ClaudeQuotaTracker.Services
{
    /// <summary>
    /// Simple thread-safe file logger. Writes to
    /// %APPDATA%\ClaudeQuotaTracker\logs\app-yyyyMMdd.log and keeps 7 days of files.
    /// </summary>
    public static class LogService
    {
        private static readonly object _lock = new object();
        private static readonly string LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ClaudeQuotaTracker", "logs");

        public static string CurrentLogFile =>
            Path.Combine(LogDirectory, $"app-{DateTime.Now:yyyyMMdd}.log");

        public static void Info(string message) => Write("INFO ", message);
        public static void Warn(string message) => Write("WARN ", message);
        public static void Error(string message) => Write("ERROR", message);

        public static void Error(string message, Exception ex) =>
            Write("ERROR", $"{message}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");

        private static void Write(string level, string message)
        {
            try
            {
                lock (_lock)
                {
                    Directory.CreateDirectory(LogDirectory);
                    File.AppendAllText(CurrentLogFile,
                        $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Logging must never crash the app
            }
        }

        /// <summary>Deletes log files older than 7 days.</summary>
        public static void CleanupOldLogs()
        {
            try
            {
                if (!Directory.Exists(LogDirectory)) return;
                var cutoff = DateTime.Now.AddDays(-7);
                foreach (var file in Directory.GetFiles(LogDirectory, "app-*.log")
                             .Where(f => File.GetLastWriteTime(f) < cutoff))
                {
                    File.Delete(file);
                }
            }
            catch
            {
                // Best effort
            }
        }
    }
}
