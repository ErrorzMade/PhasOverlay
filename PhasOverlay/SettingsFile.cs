using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PhasOverlay
{
    /// <summary>The only way to write settings.txt. One lock, since Link writes from a background thread, and a
    /// temporary file, since an empty one after a crash would rerun first-time setup over the user's
    /// configuration. Callers write <c>SettingsVersion=2</c> beside <c>Difficulty</c>.</summary>
    public static class SettingsFile
    {
        public static readonly object Gate = new();

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay");
        public static string FilePath => Path.Combine(Folder, "settings.txt");

        /// <summary>A number as written to the file: always a dot, never a thousands separator.</summary>
        public static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>Reads a number written by any build: the invariant form first (dots only, so "0,9" is not
        /// read as 9), then the PC's own format for files saved before numbers were invariant.</summary>
        public static bool TryReadNumber(string text, out double value)
        {
            const NumberStyles style = NumberStyles.Float;
            return double.TryParse(text, style, CultureInfo.InvariantCulture, out value)
                || double.TryParse(text, style, CultureInfo.CurrentCulture, out value);
        }

        public static void Write(IEnumerable<string> lines)
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                string temp = FilePath + ".tmp";
                File.WriteAllLines(temp, lines);
                File.Move(temp, FilePath, overwrite: true);
            }
        }

        /// <summary>Changes the given keys in place, adding missing ones under [Game Settings]. Does nothing
        /// before the file exists, since first-time setup writes it whole.</summary>
        public static void Update(IReadOnlyDictionary<string, string> updates)
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath)) return;
                var lines = File.ReadAllLines(FilePath).ToList();
                foreach (var (key, value) in updates)
                {
                    int at = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
                    if (at >= 0)
                    {
                        lines[at] = $"{key}={value}";
                        continue;
                    }
                    int section = lines.IndexOf("[Game Settings]");
                    if (section >= 0) lines.Insert(section + 1, $"{key}={value}");
                }
                Write(lines);
            }
        }
    }
}
