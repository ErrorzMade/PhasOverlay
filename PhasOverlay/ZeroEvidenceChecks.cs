using System;
using System.Collections.Generic;
using System.Linq;

namespace PhasOverlay
{
    /// <summary>
    /// The 0 evidence checks and which answers rule which ghosts out, read from <c>ghosts.json</c>.
    /// An answer can only remove ghosts.
    /// </summary>
    public sealed class ZeroEvidenceChecks
    {
        public const string Mimic = "The Mimic";

        public IReadOnlyList<CheckDto> Checks { get; private set; } = Array.Empty<CheckDto>();
        public bool FromBundled { get; private set; }

        /// <summary>Rules that were dropped, worded for the log.</summary>
        public IReadOnlyList<string> Ignored { get; private set; } = Array.Empty<string>();

        private Dictionary<string, Dictionary<string, string>> _rules = new();

        /// <summary>
        /// A file without a <c>checks</c> field is older than the feature, so the bundled copy supplies
        /// them. A file with an empty list switches the feature off.
        /// </summary>
        public static ZeroEvidenceChecks Build(GhostFileDto? loaded, Func<GhostFileDto?> bundled)
        {
            var result = new ZeroEvidenceChecks();
            var source = loaded;
            if (source?.Checks == null)
            {
                source = bundled();
                result.FromBundled = true;
            }

            var ignored = new List<string>();
            var checks = new List<CheckDto>();
            foreach (var check in source?.Checks ?? new List<CheckDto>())
            {
                if (check == null || string.IsNullOrWhiteSpace(check.Id) || string.IsNullOrWhiteSpace(check.Question))
                {
                    ignored.Add("a check without an id or a question");
                    continue;
                }
                if (checks.Any(c => c.Id == check.Id))
                {
                    ignored.Add($"a second check with the id '{check.Id}'");
                    continue;
                }
                checks.Add(check);
            }

            var ids = new HashSet<string>(checks.Select(c => c.Id));
            foreach (var ghost in source?.Ghosts ?? new List<GhostDto>())
            {
                if (ghost?.RuledOutBy == null || ghost.RuledOutBy.Count == 0) continue;
                if (ghost.Name == Mimic)
                {
                    ignored.Add("rules on The Mimic, which copies other ghosts");
                    continue;
                }

                var rules = new Dictionary<string, string>();
                foreach (var rule in ghost.RuledOutBy)
                {
                    string answer = (rule.Value ?? "").Trim().ToLowerInvariant();
                    if (!ids.Contains(rule.Key)) ignored.Add($"{ghost.Name}: unknown check '{rule.Key}'");
                    else if (answer != "yes" && answer != "no") ignored.Add($"{ghost.Name}: answer '{rule.Value}' for '{rule.Key}' is not yes or no");
                    else rules[rule.Key] = answer;
                }
                if (rules.Count > 0) result._rules[ghost.Name] = rules;
            }

            result.Checks = checks;
            result.Ignored = ignored;
            return result;
        }

        public IReadOnlyDictionary<string, string> RulesFor(string ghost) =>
            _rules.TryGetValue(ghost, out var rules) ? rules : new Dictionary<string, string>();

        public bool RulesOut(string ghost, IReadOnlyDictionary<string, string> answers)
        {
            if (!_rules.TryGetValue(ghost, out var rules)) return false;
            foreach (var rule in rules)
            {
                if (answers.TryGetValue(rule.Key, out string? answer) && answer == rule.Value) return true;
            }
            return false;
        }

        /// <summary>Ghosts this answer removes, in roster order.</summary>
        public IEnumerable<string> RemovedBy(string id, string answer, IEnumerable<string> roster) =>
            roster.Where(name => _rules.TryGetValue(name, out var rules)
                && rules.TryGetValue(id, out string? rule) && rule == answer);
    }
}
