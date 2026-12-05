using System;
using System.IO;

namespace PhasOverlay
{
    /// <summary>A plain text log at %AppData%/PhasOverlay/log.txt, for bug reports. One timestamped line per
    /// entry; over 512 KB it moves to log.old.txt, so two files at most. Never log room codes, tokens,
    /// participant IDs or board state. Logging can never throw into the caller.</summary>
    public static class AppLog
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object Gate = new();

        public static bool Enabled = true;

        public static string FilePath => Path.Combine(SettingsFile.Folder, "log.txt");

        public static void Info(string message) => Write("INFO ", message);

        /// <summary>Things worth knowing about that the app recovered from.</summary>
        public static void Warn(string message, Exception? ex = null) => Write("WARN ", Describe(message, ex));

        public static void Error(string message, Exception? ex = null) => Write("ERROR", Describe(message, ex));

        /// <summary>Window style, session, power and display events, for an overlay that stops showing.</summary>
        public static void Diag(string message) => Write("DIAG ", message);

        private static string Describe(string message, Exception? ex)
            => ex == null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}";

        private static void Write(string level, string message)
        {
            if (!Enabled) return;
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(SettingsFile.Folder);
                    var info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > MaxBytes)
                        File.Move(FilePath, Path.Combine(SettingsFile.Folder, "log.old.txt"), overwrite: true);
                    File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
                }
            }
            catch { }
        }
    }
}
