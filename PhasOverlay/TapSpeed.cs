using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PhasOverlay
{
    public enum SpeedFit { All, Walk, Los, Out, Any, MidChase }

    /// <summary>How one ghost can move during a hunt, built from its ghost data and the rules below.</summary>
    public sealed class TapSpeedProfile
    {
        public string Name = "";
        public bool Varies;
        public bool HasLos;
        public double Seconds;
        public List<double> Bases = new();
        public List<(double Lo, double Hi)> Spans = new();
        public double[] Flats = Array.Empty<double>();
        public double[]? ClimbOnlyFrom;
        public Dictionary<double, double>? Tops;
        public bool Linked, Down, Free;

        public bool ClimbFrom(double b) => HasLos && (ClimbOnlyFrom == null || ClimbOnlyFrom.Any(f => Math.Abs(f - b) < 1e-9));

        public double Top(double b)
        {
            if (Tops != null)
                foreach (var kv in Tops)
                    if (kv.Key == b) return kv.Value;
            return b * TapSpeed.LosFactor;
        }
    }

    public sealed class TapHypothesis
    {
        public double B;
        public int Strikes;
        public bool Dead;
        public bool ReachedTop;
        public double? HeardAt;
    }

    public sealed class TapReading
    {
        public double V;
        public double Margin;
        public int Gaps;
        public int Dropped;
        public bool Settling;
        public double T;
    }

    /// <summary>
    /// Tap to speed with line of sight. Every ghost is judged from the speed it was heard walking at;
    /// from there it can only stay, climb at its own rate up to its own top, or do its documented
    /// special move. Three readings in a row outside every starting speed rule it out for the run.
    /// </summary>
    public static class TapSpeed
    {
        public const double LosFactor = 1.65;
        const double LosSeconds = 13;
        const double QuickLosSeconds = 8.667;
        const double StepOffset = 0.075;
        const double BloodMoon = 0.15;
        const int MaxTaps = 6;

        internal const double GapErrorMs = 40;
        internal const double MinGapErrorMs = 15;
        const double Averaging = 0.75;
        const double DataMargin = 0.06;
        internal const int Strikes = 3;
        const double SpanStep = 0.05;
        internal const int HeardGaps = 3;

        sealed class Rule
        {
            public double[]? From;
            public double[]? Flats;
            public Dictionary<double, double>? Tops;
            public bool Linked, Down, Free;
        }

        static readonly Dictionary<string, Rule> Rules = new()
        {
            ["Jinn"] = new Rule { From = new[] { 1.7 }, Flats = new[] { 2.5 } },
            ["Raiju"] = new Rule { From = new[] { 1.7 }, Flats = new[] { 2.5 } },
            ["Dayan"] = new Rule { From = new[] { 1.7 }, Flats = new[] { 1.2, 2.25 } },
            ["The Twins"] = new Rule { Tops = new Dictionary<double, double> { [1.5] = 2.605, [1.9] = 3.005 } },
            ["Kormos"] = new Rule { Linked = true },
            ["Obambo"] = new Rule { Linked = true },
            ["Gallu"] = new Rule { Linked = true },
            ["Revenant"] = new Rule { Down = true },
            ["Deogen"] = new Rule { Down = true },
            ["Hantu"] = new Rule { Free = true },
        };

        public static double EffectiveMultiplier(double multiplier, bool bloodMoon) => multiplier + (bloodMoon ? BloodMoon : 0);

        public static double TapGapSeconds(double multiplier, bool bloodMoon)
        {
            double slowest = 1 / (0.4 * EffectiveMultiplier(multiplier, bloodMoon)) - StepOffset;
            return Math.Max(2.5, slowest + 0.6);
        }

        static double RoundJs(double x, int dp)
        {
            double f = Math.Pow(10, dp);
            return Math.Floor(x * f + 0.5) / f;
        }

        public static double Median(IList<double> a)
        {
            if (a.Count == 0) return double.NaN;
            var s = a.ToArray();
            Array.Sort(s);
            int m = s.Length >> 1;
            return s.Length % 2 == 1 ? s[m] : (s[m - 1] + s[m]) / 2;
        }

        public static TapSpeedProfile BuildProfile(string name, string? speed, string? losSpeedup)
        {
            var p = new TapSpeedProfile { Name = name };
            var points = new List<double>();
            if (string.IsNullOrEmpty(speed) || speed == "Varies") p.Varies = true;
            else
            {
                foreach (var piece in speed.Split(" / "))
                {
                    var ends = piece.Split(" - ").Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                    if (ends.Length == 1) points.Add(ends[0]);
                    else for (int i = 0; i + 1 < ends.Length; i++) p.Spans.Add((ends[i], ends[i + 1]));
                }
            }
            Rules.TryGetValue(name, out var rule);
            string los = string.IsNullOrEmpty(losSpeedup) ? "Yes" : losSpeedup;
            p.HasLos = !p.Varies && (los == "Yes" || los == "Quicker");
            p.Seconds = los == "Quicker" ? QuickLosSeconds : LosSeconds;
            p.Bases.AddRange(points);
            foreach (var sp in p.Spans)
                for (double b = sp.Lo; b <= sp.Hi + 1e-9; b += SpanStep) p.Bases.Add(RoundJs(b, 3));
            foreach (var sp in p.Spans)
                if (!p.Bases.Contains(sp.Hi)) p.Bases.Add(sp.Hi);
            p.ClimbOnlyFrom = rule?.From;
            p.Flats = rule?.Flats ?? Array.Empty<double>();
            p.Tops = rule?.Tops;
            p.Linked = rule?.Linked ?? false;
            p.Down = rule?.Down ?? false;
            p.Free = rule?.Free ?? false;
            return p;
        }

        static bool Odd(double ratio) => (ratio >= 1.7 && ratio <= 2.4) || (ratio >= 0.35 && ratio <= 0.62);

        /// <summary>
        /// The latest steady stretch of gaps (at most six), without missed or doubled taps or the catch-up
        /// gaps after a change of speed. The margin follows the gap count, the pace and this person's wobble.
        /// </summary>
        public static TapReading? JudgeReading(IList<double> taps, double multiplier, bool bloodMoon, double? gapSd)
        {
            double em = EffectiveMultiplier(multiplier, bloodMoon);
            int start = Math.Max(0, taps.Count - 16);
            var gaps = new List<double>();
            for (int i = start + 1; i < taps.Count; i++) gaps.Add(taps[i] - taps[i - 1]);
            if (gaps.Count == 0) return null;
            int dropped = 0;
            if (gaps.Count >= 4)
            {
                var prev = gaps.GetRange(gaps.Count - 4, 3);
                if (Odd(gaps[^1] / Median(prev)) && prev.Max() <= 1.4 * prev.Min())
                {
                    gaps.RemoveAt(gaps.Count - 1);
                    dropped++;
                }
            }
            var stretch = new List<double> { gaps[^1] };
            bool changed = false;
            for (int i = gaps.Count - 2; i >= 0; i--)
            {
                double m = Median(stretch.Take(MaxTaps).ToList());
                double ratio = gaps[i] / m;
                if (ratio >= 0.7 && ratio <= 1.4) stretch.Add(gaps[i]);
                else if (Odd(ratio) && !(i > 0 && Odd(gaps[i - 1] / m)) && !(i + 1 < gaps.Count - 1 && stretch.Count == 1)) dropped++;
                else { changed = true; break; }
            }
            var usable = stretch;
            bool settling = false;
            if (changed)
            {
                usable = stretch.Take(Math.Max(0, stretch.Count - 3)).ToList();
                if (usable.Count < 3) { settling = true; usable = stretch; }
            }
            var kept = usable.Take(MaxTaps).ToList();
            double dt = kept.Sum() / kept.Count / 1000;
            double actual = 1 / (dt + StepOffset);
            double sdGap = (gapSd ?? GapErrorMs) / 1000 / Math.Pow(kept.Count, Averaging);
            double margin = DataMargin + 2.5 * actual * actual * sdGap / em;
            return new TapReading { V = actual / em, Margin = margin, Gaps = kept.Count, Dropped = dropped, Settling = settling };
        }

        /// <summary>The speeds a starting speed allows t seconds after the first tap.</summary>
        public static List<(double Lo, double Hi)> Allowed(TapSpeedProfile p, TapHypothesis h, double t)
        {
            var output = new List<(double, double)>();
            t = h.HeardAt == null ? 0 : Math.Max(0, t - h.HeardAt.Value);
            double Climb(double b, double from)
            {
                if (!p.ClimbFrom(from)) return b;
                double tp = p.Top(from) * (b / from);
                return Math.Min(tp, b + (tp - b) * Math.Min(1, t / p.Seconds));
            }
            if (p.Free) { output.Add((p.Spans[0].Lo, p.Spans[0].Hi)); return output; }
            if (p.Linked) foreach (var b in p.Bases) output.Add((b, Climb(b, b)));
            else output.Add((h.B, Climb(h.B, h.B)));
            foreach (var f in p.Flats) output.Add((f, f));
            if (p.Down && h.ReachedTop) output.Add((p.Bases.Min(), p.Bases.Max()));
            if (p.Down) foreach (var b in p.Bases) output.Add((b, b));
            return output;
        }
    }

    /// <summary>One run of taps, judged as it goes.</summary>
    public sealed class TapSpeedRun
    {
        readonly List<TapSpeedProfile> _profiles;
        readonly List<double> _taps = new();
        public readonly List<TapReading> Readings = new();
        public readonly Dictionary<string, List<TapHypothesis>> Hyps = new();

        public TapSpeedRun(IEnumerable<TapSpeedProfile> profiles)
        {
            _profiles = profiles.ToList();
            foreach (var p in _profiles)
            {
                if (p.Varies || p.Bases.Count == 0) continue;
                var starts = p.Linked || p.Free || p.Down ? new List<double> { p.Bases[0] } : p.Bases;
                Hyps[p.Name] = starts.Select(b => new TapHypothesis { B = b }).ToList();
            }
        }

        public double? LastTap => _taps.Count > 0 ? _taps[^1] : null;

        double? GapSd()
        {
            var g = new List<double>();
            for (int i = 1; i < _taps.Count; i++) g.Add(_taps[i] - _taps[i - 1]);
            var res = new List<double>();
            for (int i = 0; i < g.Count; i++)
            {
                var near = new List<double>();
                for (int j = Math.Max(0, i - 2); j < i; j++) near.Add(g[j]);
                for (int j = i + 1; j < Math.Min(g.Count, i + 3); j++) near.Add(g[j]);
                if (near.Count < 3) continue;
                double m = TapSpeed.Median(near);
                if (g[i] > 1.6 * m || g[i] < 0.6 * m || near.Max() > 1.4 * near.Min()) continue;
                res.Add(Math.Abs(g[i] - m) / m);
            }
            if (res.Count < 6) return null;
            double rel = 1.3 * 1.4826 * TapSpeed.Median(res);
            return Math.Max(TapSpeed.MinGapErrorMs, rel * TapSpeed.Median(g));
        }

        public TapReading? Tap(double ms, double multiplier, bool bloodMoon, bool noLos)
        {
            _taps.Add(ms);
            double? sd = GapSd();
            var r = TapSpeed.JudgeReading(_taps, multiplier, bloodMoon, sd == null ? null : Math.Max(sd.Value, 0.6 * TapSpeed.GapErrorMs));
            if (r == null) return null;
            double t = (ms - _taps[0]) / 1000;
            r.T = t;
            Readings.Add(r);
            foreach (var p in _profiles)
            {
                if (!Hyps.TryGetValue(p.Name, out var hyps)) continue;
                foreach (var h in hyps)
                {
                    if (h.Dead) continue;
                    var ranges = TapSpeed.Allowed(p, h, noLos ? 0 : t);
                    double off = double.PositiveInfinity;
                    foreach (var (lo, hi) in ranges) off = Math.Min(off, Math.Max(0, Math.Max(lo - r.V, r.V - hi)));
                    bool fits = off <= r.Margin;
                    if (h.HeardAt == null && r.Gaps >= TapSpeed.HeardGaps && !r.Settling)
                    {
                        var bases = p.Linked ? p.Bases : new List<double> { h.B };
                        if (bases.Any(b => Math.Abs(r.V - b) <= r.Margin)) h.HeardAt = t;
                    }
                    if (fits || r.Gaps < 3 || r.Settling) { if (fits) h.Strikes = 0; }
                    else if (++h.Strikes >= TapSpeed.Strikes) h.Dead = true;
                    if (p.Down && r.Gaps >= 2 && r.V >= p.Bases.Max() - r.Margin) h.ReachedTop = true;
                }
            }
            return r;
        }

        public SpeedFit Fit(string name)
        {
            var p = _profiles.FirstOrDefault(x => x.Name == name);
            if (p == null || p.Varies || !Hyps.ContainsKey(name)) return SpeedFit.Any;
            if (Readings.Count == 0) return SpeedFit.All;
            var alive = Hyps[name].Where(h => !h.Dead).ToList();
            if (alive.Count == 0) return SpeedFit.Out;
            var r = Readings[^1];
            bool walking = alive.Any(h => TapSpeed.Allowed(p, h, 0).Any(x => r.V >= x.Lo - r.Margin && r.V <= x.Hi + r.Margin));
            return walking ? SpeedFit.Walk : SpeedFit.Los;
        }

        /// <summary>Ghosts whose line-of-sight range covers the latest reading, for a run that started mid-chase.</summary>
        public HashSet<string> MidChase()
        {
            var set = new HashSet<string>();
            if (Readings.Count == 0) return set;
            var r = Readings[^1];
            foreach (var p in _profiles)
                if (!p.Varies && p.HasLos && p.Bases.Any(b => p.ClimbFrom(b) && r.V >= b - r.Margin && r.V <= p.Top(b) + r.Margin))
                    set.Add(p.Name);
            return set;
        }
    }
}
