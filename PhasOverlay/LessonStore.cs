using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace PhasOverlay
{
    /// <summary>Which lessons this player has seen (ui.txt, never settings.txt) and the optional remote switch.</summary>
    internal static class LessonStore
    {
        private const string RecordKey = "LessonsSeen";
        private const string RemoteUrl = "https://raw.githubusercontent.com/ErrorzMade/PhasOverlay-data/main/tutorials.json";

        private static string CachePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay", "tutorials.json");

        public static LessonSwitch Switch { get; private set; } = ReadCache();

        public static string? Record => ThemeService.ReadUiValue(RecordKey);

        public static void MarkSeen(IEnumerable<string> ids)
            => ThemeService.WriteUiValue(RecordKey, LessonPlan.WithSeen(Lessons.All, Record, ids));

#if !PORTABLE
        /// <summary>Waits at most six seconds. Offline or a bad file keeps the last good copy; a deleted file turns everything back on.</summary>
        public static async Task RefreshSwitchAsync()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
                http.DefaultRequestHeaders.Add("User-Agent", "PhasOverlay");
                http.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };

                using var response = await http.GetAsync(RemoteUrl).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    if (File.Exists(CachePath)) File.Delete(CachePath);
                    Switch = LessonSwitch.None;
                    return;
                }
                if (!response.IsSuccessStatusCode) return;

                string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var parsed = LessonSwitch.Parse(text);
                if (parsed == null)
                {
                    AppLog.Warn("Ignored a tutorials.json this build cannot read");
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                File.WriteAllText(CachePath, text);
                Switch = parsed;
            }
            catch (Exception ex) { AppLog.Info($"Lesson switch not refreshed: {ex.GetType().Name}"); }
        }
#endif

        private static LessonSwitch ReadCache()
        {
            try
            {
                if (File.Exists(CachePath)) return LessonSwitch.Parse(File.ReadAllText(CachePath)) ?? LessonSwitch.None;
            }
            catch (Exception ex) { AppLog.Warn("Reading the lesson switch failed", ex); }
            return LessonSwitch.None;
        }
    }
}
