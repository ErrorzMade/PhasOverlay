using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace PhasOverlay
{
    public class GhostFileDto
    {
        public int SchemaVersion { get; set; } = 1;
        public string UpdatedAt { get; set; } = "";
        // Null when the file predates checks; an empty list switches them off.
        public List<CheckDto>? Checks { get; set; }
        public List<GhostDto> Ghosts { get; set; } = new();
    }

    /// <summary>A yes or no question for 0 evidence. Ghosts name the answer that rules them out.</summary>
    public class CheckDto
    {
        public string Id { get; set; } = "";
        public string Group { get; set; } = "";
        public string Question { get; set; } = "";
    }

    public class GhostDto
    {
        public string Name { get; set; } = "";
        public string ShortFact { get; set; } = "";
        public string Speed { get; set; } = "";        // e.g. "0.4 - 3.0", "1.7", "Varies"
        public string Sanity { get; set; } = "";
        public string LosSpeedup { get; set; } = "Yes";
        public string? LosTooltip { get; set; }
        public List<string> Evidence { get; set; } = new();
        public string? ForcedEvidence { get; set; }
        public List<string> CanBe { get; set; } = new();    // slow / normal / fast
        public List<string> CanHunt { get; set; } = new();  // veryearly / early / normal / late
        public string Tell { get; set; } = "";

        // Optional. If omitted, the standard LOS-speedup curve (1.7 -> 2.805 over 13s) is used.
        public GraphDto? SpeedGraph { get; set; }
        public List<BehaviorDto> Behaviors { get; set; } = new();
        public bool? HideBehaviorScroll { get; set; }
        // Check id to the answer ("yes" or "no") that rules this ghost out for certain.
        public Dictionary<string, string>? RuledOutBy { get; set; }
    }

    public class GraphDto
    {
        public double Base { get; set; } = 1.7;
        public double Max { get; set; } = 2.805;
        public double TimeToMax { get; set; } = 13.0;
    }

    // ConditionGhost and TextIfConditionValid change the text while another ghost is still possible.
    public class BehaviorDto
    {
        public string Type { get; set; } = "mark";   // "mark" or "ruleout"
        public string Prefix { get; set; } = "";
        public string Text { get; set; } = "";
        public string? ConditionGhost { get; set; }
        public string? TextIfConditionValid { get; set; }
    }

    /// <summary>The ghost data file: the local cache first, then the bundled copy.</summary>
    public static class GhostDataService
    {
        public const string RemoteUrl = "https://raw.githubusercontent.com/ErrorzMade/PhasOverlay-data/main/ghosts.json";

        // Highest ghosts.json layout this build can read. Bump only when the file's *shape* changes
        // in a way old readers can't handle, never for content edits (new ghosts, fixed values).
        public const int MaxSupportedSchema = 1;

        /// <summary>True once a ghosts.json declaring a newer schema has been refused.</summary>
        public static bool DataTooNew { get; private set; }

        public static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string LocalPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay", "ghosts.json");

        public static string BundledPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ghosts.json");

        /// <summary>Never touches the network. Seeds the local cache from the bundled copy on first run.</summary>
        public static string GetGhostJson()
        {
            try
            {
                if (File.Exists(LocalPath))
                {
                    string local = File.ReadAllText(LocalPath);
                    if (IsValid(local)) return local;
                    AppLog.Warn("Cached ghost data is unusable, using the bundled copy");
                }
            }
            catch (Exception ex) { AppLog.Warn("Reading cached ghost data failed", ex); }

            try
            {
                string bundled = File.ReadAllText(BundledPath);
                TryWriteLocal(bundled);
                return bundled;
            }
            catch (Exception ex) { AppLog.Error("Reading the bundled ghost data failed", ex); }

            return "{\"schemaVersion\":1,\"ghosts\":[]}";
        }

        /// <summary>True when the local cache was updated. Any failure leaves it as it was.</summary>
        public static async Task<bool> CheckForUpdatesAsync()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
                http.DefaultRequestHeaders.Add("User-Agent", "PhasOverlay");

                string remote = await http.GetStringAsync(RemoteUrl).ConfigureAwait(false);
                if (!IsValid(remote)) return false;

                string local = "";
                try { if (File.Exists(LocalPath)) local = File.ReadAllText(LocalPath); } catch { }

                if (Normalize(remote) == Normalize(local)) return false;

                return TryWriteLocal(remote);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryWriteLocal(string content)
        {
            try
            {
                string? dir = Path.GetDirectoryName(LocalPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LocalPath, content);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Without the schema gate a restructured file still deserializes, passes the count check
        /// and gets cached, leaving a permanently blank tracker.
        /// </summary>
        private static bool IsValid(string json)
        {
            try
            {
                var file = JsonSerializer.Deserialize<GhostFileDto>(json, Json);
                if (file?.Ghosts == null || file.Ghosts.Count == 0) return false;

                if (file.SchemaVersion > MaxSupportedSchema)
                {
                    DataTooNew = true;
                    return false;
                }
                return true;
            }
            catch { return false; }
        }

        private static string Normalize(string s) => s.Replace("\r\n", "\n").Trim();
    }
}
