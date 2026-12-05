using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PhasOverlay
{
    public enum LessonSurface { Keys, Evidence, Maps }

    /// <param name="Since">The version the lesson first ships in.</param>
    /// <param name="Blurb">The lesson's line on the What's New card.</param>
    /// <param name="Advanced">Only on the Tutorials page: never in the first-run tutorial or on the What's New card.</param>
    public sealed record Lesson(string Id, string Since, string Group, string Name, string Blurb,
        LessonSurface Surface, bool Advanced = false);

    /// <summary>The tutorial's lessons, in the order they play. Ids are stored in players' files, so never reuse or rename one.</summary>
    public static class Lessons
    {
        // Lessons were not tracked before 1.4.0, so settings with no record mean this version or older.
        public const string UntrackedVersion = "1.3.0";

        private static readonly IReadOnlyList<Lesson> Table = new Lesson[]
        {
            new("timers", "1.0.0", "Timers", "Timers", "Start and cancel each timer.", LessonSurface.Keys),
            new("modifiers", "1.0.0", "Timers", "Modifiers", "Blood Moon and cursed hunts.", LessonSurface.Keys),
            new("speed", "1.0.0", "Speed", "Ghost Speed", "Tap along with the footsteps.", LessonSurface.Keys),
            new("confirm", "1.0.0", "Evidence", "Confirm Evidence", "Narrow the ghost list.", LessonSurface.Evidence),
            new("rule-out", "1.4.0", "Evidence", "Rule Out", "Right-click an evidence to rule it out, middle-click a ghost to hide it.", LessonSurface.Evidence),
            new("details", "1.0.0", "Evidence", "Inspect A Ghost", "Open a ghost's full details.", LessonSurface.Evidence),
            new("reset", "1.0.0", "Evidence", "Reset The Tracker", "Start a new investigation.", LessonSurface.Evidence),
            new("game-settings", "1.4.0", "Evidence", "Game Settings", "Match settings moved into the evidence window.", LessonSurface.Evidence),
            new("zero-evidence", "1.4.0", "Evidence", "0 Evidence Checks", "Yes or no questions for games with no evidence.", LessonSurface.Evidence),
            new("evidence-keys", "1.4.0", "Evidence", "Evidence Hotkeys", "Mark evidence without opening the tracker.", LessonSurface.Keys),
            new("maps", "1.3.0", "Maps", "Maps", "Find where cursed objects spawn.", LessonSurface.Maps),
            new("map-hold", "1.3.0", "Maps", "Hold The Map", "Bring the map up while you run.", LessonSurface.Keys),
            new("chase-tap", "1.4.0", "Advanced", "Tap Through A Chase", "Keep tapping as the ghost speeds up.", LessonSurface.Keys, Advanced: true),
        };

        public static IReadOnlyList<Lesson> All => Table;
    }

    /// <summary>The optional remote file: lessons switched off without a release. No file means nothing is off.</summary>
    public sealed record LessonSwitch(bool WhatsNew, IReadOnlySet<string> Off)
    {
        public const int MaxSupportedSchema = 1;
        public static readonly LessonSwitch None = new(true, new HashSet<string>());

        /// <summary>Null for anything unreadable or newer than this build, so the last good copy stays.</summary>
        public static LessonSwitch? Parse(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                if (!root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number
                    || !schema.TryGetInt32(out int number) || number < 1 || number > MaxSupportedSchema)
                {
                    return null;
                }

                bool whatsNew = !root.TryGetProperty("whatsNew", out var card) || card.ValueKind != JsonValueKind.False;
                var off = new HashSet<string>();
                if (root.TryGetProperty("off", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in list.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                            off.Add(item.GetString()!.Trim());
                    }
                }
                return new LessonSwitch(whatsNew, off);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public static class LessonPlan
    {
        public static IReadOnlyList<Lesson> ForNewPlayer(IEnumerable<Lesson> all, LessonSwitch sw, Func<Lesson, bool>? available = null)
            => all.Where(l => !l.Advanced && Playable(l, sw, available)).ToList();

        /// <param name="record">The saved record, or null when none has been written yet.</param>
        public static IReadOnlyList<Lesson> ForUpdate(IEnumerable<Lesson> all, string? record, LessonSwitch sw, Func<Lesson, bool>? available = null)
        {
            var list = all.ToList();
            var seen = Seen(list, record);
            return list.Where(l => !l.Advanced && !seen.Contains(l.Id) && Playable(l, sw, available)).ToList();
        }

        public static IReadOnlyList<Lesson> ForMenu(IEnumerable<Lesson> all, LessonSwitch sw, Func<Lesson, bool>? available = null)
            => all.Where(l => Playable(l, sw, available)).ToList();

        /// <summary>Ids this build does not know are kept, so going back a version and forward again repeats nothing.</summary>
        public static HashSet<string> Seen(IEnumerable<Lesson> all, string? record)
        {
            if (record != null)
            {
                return new HashSet<string>(record.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            return new HashSet<string>(all.Where(l => !NewerThan(l.Since, Lessons.UntrackedVersion)).Select(l => l.Id));
        }

        public static string WithSeen(IEnumerable<Lesson> all, string? record, IEnumerable<string> ids)
        {
            var seen = Seen(all, record);
            seen.UnionWith(ids);
            return string.Join(",", seen.OrderBy(id => id, StringComparer.Ordinal));
        }

        /// <summary>The version a set of lessons announces: the newest one among them.</summary>
        public static string NewestSince(IEnumerable<Lesson> lessons)
        {
            string newest = "0.0.0";
            foreach (var lesson in lessons)
            {
                if (NewerThan(lesson.Since, newest)) newest = lesson.Since;
            }
            return newest;
        }

        /// <summary>Every mistake a new table entry can make. A test fails on any of them.</summary>
        public static IReadOnlyList<string> Problems(IEnumerable<Lesson> all)
        {
            var problems = new List<string>();
            var ids = new HashSet<string>();
            foreach (var lesson in all)
            {
                if (string.IsNullOrWhiteSpace(lesson.Id) || lesson.Id.Contains(',') || lesson.Id.Contains('='))
                    problems.Add($"Bad id '{lesson.Id}'");
                if (!ids.Add(lesson.Id)) problems.Add($"Duplicate id '{lesson.Id}'");
                if (!Version.TryParse(lesson.Since, out _)) problems.Add($"{lesson.Id}: bad version '{lesson.Since}'");
                if (string.IsNullOrWhiteSpace(lesson.Name)) problems.Add($"{lesson.Id}: no name");
                if (string.IsNullOrWhiteSpace(lesson.Blurb)) problems.Add($"{lesson.Id}: no blurb");
            }
            return problems;
        }

        private static bool Playable(Lesson lesson, LessonSwitch sw, Func<Lesson, bool>? available)
            => !sw.Off.Contains(lesson.Id) && (available == null || available(lesson));

        // A version that cannot be read counts as new: showing a lesson twice beats never showing it.
        private static bool NewerThan(string since, string than)
            => !Version.TryParse(since, out var a) || !Version.TryParse(than, out var b) || a > b;
    }
}
