using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace PhasOverlay
{
    public class VersionDto
    {
        public int SchemaVersion { get; set; } = 1;
        public string Version { get; set; } = "";
        public string? Notes { get; set; }
        public string? Url { get; set; }
    }

    public class ReleaseNote
    {
        public Version Version = new(0, 0, 0);
        public string Notes = "";
        public DateTime? Date;
        public List<string> Additions = new();
        public List<string> Improvements = new();
        public List<string> Changes = new();

        public string VersionLabel => $"v{Version.Major}.{Version.Minor}.{Version.Build}";
        public bool HasLists => Additions.Count + Improvements.Count + Changes.Count > 0;
    }

    public enum AppUpdateState { NotChecked, Checking, UpToDate, Available, Failed }

    public class UpdateInfo
    {
        public Version Version = new(0, 0, 0);
        public string Notes = "";
        public string Url = UpdateService.DefaultReleasesUrl;
        public List<ReleaseNote> Releases = new();

        public string VersionLabel => $"v{Version.Major}.{Version.Minor}.{Version.Build}";

        public List<ReleaseNote> ReleasesSince(Version current) =>
            Releases.Where(r => r.Version > current && r.Version <= Version)
                    .OrderByDescending(r => r.Version)
                    .ToList();
    }

    /// <summary>Reads version.json: whether a newer release exists and its notes. AppUpdater does the download.</summary>
    public static class UpdateService
    {
        public const string RemoteUrl = "https://raw.githubusercontent.com/ErrorzMade/PhasOverlay-data/main/version.json";
        public const string DefaultReleasesUrl = "https://github.com/ErrorzMade/PhasOverlay/releases/latest";
        public const string AllReleasesUrl = "https://github.com/ErrorzMade/PhasOverlay/releases";

        // Kept out of settings.txt: that file has two formats and several writers, and a skipped
        // version is not worth the migration risk.
        private static string StatePath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay", "update.txt");

        public static Version CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, v.Build);
            }
        }

        /// <summary>
        /// Returns the pending release, or null when up to date, skipped, offline or unparseable.
        /// Never throws and never blocks the app on the network.
        /// </summary>
        public static async Task<UpdateInfo?> CheckAsync()
        {
            var (_, info) = await FetchLatestAsync().ConfigureAwait(false);
            if (info == null) return null;

            if (info.Version <= CurrentVersion) return null;
            if (info.Version == GetSkippedVersion()) return null;

            return info;
        }

        /// <summary>
        /// Reads version.json with no filtering. Reached is false when offline or the file does not parse.
        /// </summary>
        public static async Task<(bool Reached, UpdateInfo? Latest)> FetchLatestAsync()
        {

            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
                http.DefaultRequestHeaders.Add("User-Agent", "PhasOverlay");

                string remote = await http.GetStringAsync(RemoteUrl).ConfigureAwait(false);
                var info = Parse(remote);
                return (info != null, info);
            }
            catch
            {
                return (false, null);
            }
        }

        public static UpdateInfo? Parse(string json)
        {
            try
            {
                var dto = JsonSerializer.Deserialize<VersionDto>(json, GhostDataService.Json);
                if (dto == null) return null;
                if (!Version.TryParse(dto.Version, out var parsed)) return null;
                if (parsed.Major < 0 || parsed.Minor < 0 || parsed.Build < 0) return null;

                string url = string.IsNullOrWhiteSpace(dto.Url) ? DefaultReleasesUrl : dto.Url.Trim();
                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = DefaultReleasesUrl;

                var info = new UpdateInfo
                {
                    Version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0)),
                    Notes = dto.Notes?.Trim() ?? "",
                    Url = url,
                    Releases = ParseReleases(json)
                };
                // A release whose entry was forgotten still gets its notes, from the line old builds read.
                if (info.Notes.Length > 0 && !info.Releases.Any(r => r.Version == info.Version))
                    info.Releases.Add(new ReleaseNote { Version = info.Version, Notes = info.Notes });
                return info;
            }
            catch { return null; }
        }

        // Separate from the DTO so a bad list can never cost the prompt.
        private static List<ReleaseNote> ParseReleases(string json)
        {
            var result = new List<ReleaseNote>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!TryGet(doc.RootElement, "releases", out var list) || list.ValueKind != JsonValueKind.Array)
                    return result;

                foreach (var r in list.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    if (!TryGet(r, "version", out var ver) || ver.ValueKind != JsonValueKind.String) continue;
                    if (!Version.TryParse(ver.GetString(), out var v) || v.Build < 0) continue;

                    var note = new ReleaseNote
                    {
                        Version = new Version(v.Major, v.Minor, v.Build),
                        Notes = TryGet(r, "notes", out var notes) && notes.ValueKind == JsonValueKind.String ? notes.GetString()?.Trim() ?? "" : "",
                        Additions = ReadLines(r, "additions"),
                        Improvements = ReadLines(r, "improvements"),
                        Changes = ReadLines(r, "changes")
                    };
                    if (TryGet(r, "date", out var date) && date.ValueKind == JsonValueKind.String
                        && DateTime.TryParseExact(date.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                        note.Date = d;

                    if (note.Notes.Length == 0 && !note.HasLists) continue;
                    if (result.Any(x => x.Version == note.Version)) continue;
                    result.Add(note);
                }
            }
            catch { }
            return result;
        }

        private static List<string> ReadLines(JsonElement obj, string name)
        {
            var lines = new List<string>();
            if (!TryGet(obj, name, out var list) || list.ValueKind != JsonValueKind.Array) return lines;
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                string line = item.GetString()?.Trim() ?? "";
                if (line.Length > 0) lines.Add(line);
            }
            return lines;
        }

        // Matches the DTO, which reads its fields whatever their case.
        private static bool TryGet(JsonElement obj, string name, out JsonElement value)
        {
            foreach (var p in obj.EnumerateObject())
            {
                if (!string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                value = p.Value;
                return true;
            }
            value = default;
            return false;
        }

        public static Version? GetSkippedVersion()
        {
            try
            {
                if (!File.Exists(StatePath)) return null;
                foreach (var line in File.ReadAllLines(StatePath))
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length == 2 && parts[0].Trim() == "SkippedVersion"
                        && Version.TryParse(parts[1].Trim(), out var v)) return v;
                }
            }
            catch { }
            return null;
        }

        public static void SkipVersion(Version v)
        {
            try
            {
                string? dir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StatePath, $"SkippedVersion={v.Major}.{v.Minor}.{v.Build}");
            }
            catch { }
        }

        public static void ClearSkippedVersion()
        {
            try
            {
                if (File.Exists(StatePath)) File.Delete(StatePath);
            }
            catch { }
        }
    }
}
