using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media;

namespace PhasOverlay
{
    /// <summary>Colour maths for the theme editor: OKLab for lightness that looks even, WCAG contrast for readability.</summary>
    public static class ColourMath
    {
        private static double Lin(byte c)
        {
            double v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        private static double Delin(double c) => 255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055);

        private static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 255));

        public static (double L, double A, double B) ToOklab(Color c)
        {
            double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
            double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                    1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                    0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        public static Color FromOklab(double L, double a, double b)
        {
            double l = Math.Pow(L + 0.3963377774 * a + 0.2158037573 * b, 3);
            double m = Math.Pow(L - 0.1055613458 * a - 0.0638541728 * b, 3);
            double s = Math.Pow(L - 0.0894841775 * a - 1.2914855480 * b, 3);
            return Color.FromRgb(
                Byte(Delin(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s)),
                Byte(Delin(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s)),
                Byte(Delin(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s)));
        }

        public static double Lightness(Color c) => ToOklab(c).L;

        public static (double L, double C, double H) ToLch(Color c)
        {
            var (L, a, b) = ToOklab(c);
            return (L, Math.Sqrt(a * a + b * b), (Math.Atan2(b, a) * 180 / Math.PI + 360) % 360);
        }

        /// <summary>A colour at an OKLCH point, giving up chroma until it fits the screen.</summary>
        public static Color FromLch(double L, double C, double h)
        {
            double r = h * Math.PI / 180, k = 1;
            for (int i = 0; i < 16; i++)
            {
                var c = FromOklab(L, C * k * Math.Cos(r), C * k * Math.Sin(r));
                var back = ToLch(c);
                if (Math.Abs(back.L - L) < 0.015 && Math.Abs(back.C - C * k) < 0.02) return c;
                k *= 0.85;
            }
            return FromOklab(L, 0, 0);
        }

        public static Color WithLightness(Color c, double L)
        {
            var (_, a, b) = ToOklab(c);
            double k = 1;
            for (int i = 0; i < 12; i++)
            {
                var o = FromOklab(L, a * k, b * k);
                if (Math.Abs(ToOklab(o).L - L) < 0.02) return o;
                k *= 0.82;
            }
            return FromOklab(L, 0, 0);
        }

        public static Color Mix(Color a, Color b, double t)
            => Color.FromRgb(Byte(a.R + (b.R - a.R) * t), Byte(a.G + (b.G - a.G) * t), Byte(a.B + (b.B - a.B) * t));

        public static Color Shift(Color c, int dr, int dg, int db) => Color.FromRgb(Byte(c.R + dr), Byte(c.G + dg), Byte(c.B + db));

        private static double Luminance(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);

        /// <summary>WCAG contrast ratio, from 1 to 21. Translucent colours are judged over black.</summary>
        public static double Contrast(Color a, Color b)
        {
            double x = Luminance(Flatten(a)), y = Luminance(Flatten(b));
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        public static double Worst(Color text, IEnumerable<Color> backgrounds) => backgrounds.Select(b => Contrast(text, b)).DefaultIfEmpty(21).Min();

        private static Color Flatten(Color c) => c.A == 255 ? c : Color.FromRgb((byte)(c.R * c.A / 255), (byte)(c.G * c.A / 255), (byte)(c.B * c.A / 255));

        public static bool IsLight(Color c) => Lightness(c) > 0.6;

        /// <summary>The colour unchanged while it reads at <paramref name="below"/> or better; otherwise the same hue moved away
        /// from the background until it reaches <paramref name="need"/>.</summary>
        public static Color Readable(Color c, Color background, double below, double need)
        {
            if (Contrast(c, background) >= below) return c;
            double L0 = Lightness(c);
            bool up = !IsLight(background);
            for (int i = 1; i <= 70; i++)
            {
                var t = WithLightness(c, Math.Clamp(L0 + (up ? 1 : -1) * i * 0.014, 0, 1));
                if (Contrast(t, background) >= need) return t;
            }
            return up ? Colors.White : Colors.Black;
        }

        public static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);

        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>Reads #abc, abc, #aabbcc, aabbcc, #aarrggbb (alpha dropped) and rgb(r, g, b).</summary>
        public static bool TryParse(string? text, out Color colour)
        {
            colour = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
            {
                int open = s.IndexOf('('), close = s.IndexOf(')');
                if (open < 0 || close < open) return false;
                var parts = s[(open + 1)..close].Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) return false;
                var v = new byte[3];
                for (int i = 0; i < 3; i++)
                    if (!byte.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return false;
                colour = Color.FromRgb(v[0], v[1], v[2]);
                return true;
            }
            s = s.TrimStart('#');
            if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
            if (s.Length == 8) s = s[2..];
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n)) return false;
            colour = Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
            return true;
        }
    }

    public sealed class ThemeStop
    {
        public Color C { get; set; }
        public double At { get; set; }
        public ThemeStop Clone() => new() { C = C, At = At };
    }

    /// <summary>A colour that may be a gradient. <see cref="C"/> is kept while it is a gradient, so going back to solid restores it.</summary>
    public sealed class ThemeFill
    {
        public bool IsGradient { get; set; }
        public Color C { get; set; }
        public double Angle { get; set; }
        public List<ThemeStop>? Stops { get; set; }

        public static ThemeFill Solid(Color c, double angle) => new() { C = c, Angle = angle };

        public static ThemeFill Gradient(IEnumerable<Color> colours, double angle, Color? main = null)
        {
            var list = colours.Take(ThemeDesign.MaxStops).ToList();
            return new ThemeFill
            {
                IsGradient = true,
                C = main ?? list[0],
                Angle = angle,
                Stops = list.Select((c, i) => new ThemeStop { C = c, At = Math.Round((double)i / (list.Count - 1) * 100) }).ToList()
            };
        }

        public ThemeFill Clone() => new() { IsGradient = IsGradient, C = C, Angle = Angle, Stops = Stops?.Select(s => s.Clone()).ToList() };

        public List<ThemeStop> Sorted() => (Stops ?? new()).OrderBy(s => s.At).ToList();

        public IEnumerable<Color> Colours => IsGradient ? Sorted().Select(s => s.C) : new[] { C };

        /// <summary>The colour at a point along the gradient, 0 to 100.</summary>
        public Color Sample(double t)
        {
            if (!IsGradient) return C;
            var s = Sorted();
            if (t <= s[0].At) return s[0].C;
            if (t >= s[^1].At) return s[^1].C;
            for (int i = 0; i < s.Count - 1; i++)
                if (t >= s[i].At && t <= s[i + 1].At)
                {
                    double d = s[i + 1].At - s[i].At;
                    return ColourMath.Mix(s[i].C, s[i + 1].C, d == 0 ? 0 : (t - s[i].At) / d);
                }
            return s[0].C;
        }

        /// <summary>The one colour that stands for this fill: itself, or a gradient's middle.</summary>
        public Color Rep => IsGradient ? Sample(50) : C;
    }

    /// <summary>The theme editor's model. One Theme Colour makes a whole dark theme; Accent, Background, Text and Borders
    /// follow it (null) until the user takes one over. Everything else is worked out, as offsets from Default's own colours
    /// so a Default copy comes out exactly.</summary>
    public sealed class ThemeDesign
    {
        public const int MaxStops = 8;
        public const int Version = 2;
        public static readonly Color DefaultAccent = Color.FromRgb(0xB4, 0x55, 0xFF);
        public static readonly Color DefaultBackground = Color.FromRgb(0x11, 0x11, 0x12);
        public const double AccentAngle = 90, BackgroundAngle = 135, BordersAngle = 135;

        // Default's derived colours as offsets from its background (#111112 to #1C1C1F, #2D2D30, #2A2A2E, #3E3E42).
        private static readonly int[] CardOffset = { 11, 11, 13 }, ButtonOffset = { 28, 28, 30 }, BorderOffset = { 25, 25, 28 }, HoverOffset = { 45, 45, 48 };
        // How far the darker text levels sit toward the background: #DDDDDD and #AAAAAA on Default.
        public const double BodyTextMix = 0.143, MutedTextMix = 0.357;

        public Color Seed { get; set; } = DefaultAccent;
        public bool SeedGradient { get; set; }
        public ThemeFill? Accent { get; set; }
        public ThemeFill? Background { get; set; }
        public ThemeFill? Borders { get; set; }
        public Color? Text { get; set; }
        public bool Stripes { get; set; }

        public static ThemeDesign New() => new();

        public static ThemeDesign DefaultExact() => new()
        {
            Accent = ThemeFill.Solid(DefaultAccent, AccentAngle),
            Background = ThemeFill.Solid(DefaultBackground, BackgroundAngle),
            Text = Colors.White
        };

        public ThemeDesign Clone() => new()
        {
            Seed = Seed, SeedGradient = SeedGradient, Accent = Accent?.Clone(), Background = Background?.Clone(),
            Borders = Borders?.Clone(), Text = Text, Stripes = Stripes
        };

        private (double L, double C, double H) SeedLch => ColourMath.ToLch(Seed);
        public bool SeedIsGrey => SeedLch.C < 0.03;
        // Default's own purple gives Default's own colours, so a new theme starts as an exact copy of Default.
        private bool SeedIsDefault => Seed == DefaultAccent;

        /// <summary>The accent the Theme Colour gives: itself while it is bright enough for a dark overlay, blending into its
        /// neighbouring hues either side when Gradient is on.</summary>
        public ThemeFill AutoAccent()
        {
            var (L, C, h) = SeedLch;
            var a = L >= 0.6 && L <= 0.86 ? Seed : ColourMath.FromLch(Math.Clamp(L, 0.6, 0.86), C, h);
            if (SeedIsGrey || !SeedGradient) return ThemeFill.Solid(a, AccentAngle);
            double al = ColourMath.Lightness(a);
            return new ThemeFill
            {
                IsGradient = true, C = a, Angle = AccentAngle,
                Stops = new()
                {
                    new() { C = ColourMath.FromLch(al - 0.06, C, h - 18), At = 0 },
                    new() { C = a, At = 50 },
                    new() { C = ColourMath.FromLch(Math.Min(al + 0.08, 0.93), C * 0.9, h + 28), At = 100 }
                }
            };
        }

        /// <summary>Near black with a trace of the Theme Colour, its corners tinted toward the same neighbours when Gradient is on.</summary>
        public ThemeFill AutoBackground()
        {
            var (_, C, h) = SeedLch;
            if (SeedIsGrey) return ThemeFill.Solid(DefaultBackground, BackgroundAngle);
            var b = SeedIsDefault ? DefaultBackground : ColourMath.FromLch(0.178, Math.Min(0.018, C * 0.12), h);
            if (!SeedGradient) return ThemeFill.Solid(b, BackgroundAngle);
            double tint = Math.Min(0.04, C * 0.25);
            return new ThemeFill
            {
                IsGradient = true, C = b, Angle = BackgroundAngle,
                Stops = new()
                {
                    new() { C = ColourMath.FromLch(0.205, tint, h - 18), At = 0 },
                    new() { C = b, At = 50 },
                    new() { C = ColourMath.FromLch(0.205, tint, h + 28), At = 100 }
                }
            };
        }

        public ThemeFill AccentFill => Accent ?? AutoAccent();
        public ThemeFill BackgroundFill => Background ?? AutoBackground();
        public Color BackgroundColour => BackgroundFill.Rep;
        public bool IsLightTheme => ColourMath.IsLight(BackgroundColour);

        // On a light background everything worked out from it goes darker instead of lighter.
        private Color Off(int[] d)
        {
            var bg = BackgroundColour;
            double k = ColourMath.IsLight(bg) ? -1.6 : 1;
            return ColourMath.Shift(bg, (int)Math.Round(d[0] * k), (int)Math.Round(d[1] * k), (int)Math.Round(d[2] * k));
        }

        public Color Card => Off(CardOffset);
        public Color ButtonFace => Off(ButtonOffset);
        public Color Hover => Off(HoverOffset);
        public ThemeFill BordersFill => Borders ?? ThemeFill.Solid(Off(BorderOffset), BordersAngle);

        /// <summary>Card and input borders. A Borders gradient only paints window and panel outlines, so these stay quiet.</summary>
        public Color Line => ColourMath.Readable(BordersFill.IsGradient ? Off(BorderOffset) : BordersFill.C, BackgroundColour, 1.2, 1.5);

        public Color AutoText => IsLightTheme ? Color.FromRgb(0x15, 0x15, 0x15) : SeedIsGrey || SeedIsDefault ? Colors.White : ColourMath.FromLch(0.965, 0.012, SeedLch.H);

        /// <summary>The text actually used: the pick, or a readable version of the same hue when it would be hard to see.</summary>
        public Color TextColour => ColourMath.Readable(Text ?? AutoText, BackgroundColour, 3, 7);
        public Color MutedText => ColourMath.Mix(TextColour, BackgroundColour, MutedTextMix);

        /// <summary>The one colour for things too small for a gradient (ticks, slider knob, icon glow): the Theme Colour,
        /// which a gradient accent is built around.</summary>
        public Color AccentMain
        {
            get
            {
                var a = AccentFill;
                return !a.IsGradient ? a.C : Accent != null ? Seed : a.C;
            }
        }

        public Color AccentText(Color c) => ColourMath.Readable(c, BackgroundColour, 3, 3.5);

        public List<Color> StripeColours()
        {
            var cs = AccentFill.Colours.ToList();
            return cs.Count > 1 ? cs : new List<Color> { cs[0], cs[0] };
        }

        /// <summary>The fill a colour row edits. Text is never a fill.</summary>
        public ThemeFill? FillOf(string key) => key switch
        {
            "accent" => AccentFill,
            "background" => BackgroundFill,
            "borders" => BordersFill,
            _ => null
        };

        public bool IsOwned(string key) => key switch
        {
            "accent" => Accent != null,
            "background" => Background != null,
            "borders" => Borders != null,
            "text" => Text != null,
            _ => true
        };

        /// <summary>Takes a following colour over, as it is now, so editing it starts from what is on screen.</summary>
        public ThemeFill Own(string key)
        {
            switch (key)
            {
                case "accent": return Accent ??= AutoAccent();
                case "background": return Background ??= AutoBackground();
                case "borders": return Borders ??= BordersFill.Clone();
                default: throw new ArgumentException(key);
            }
        }

        /// <summary>The Theme Colour as the row shows it: a solid accent picked by hand is the theme's colour, so the two always
        /// match. Picking that accent changes nothing else; only changing the Theme Colour itself moves what follows it.</summary>
        public Color ThemeColour => Accent is { IsGradient: false } a ? a.C : Seed;

        /// <summary>Changing the Theme Colour takes a solid accent back so it follows again. A hand-made gradient accent stays,
        /// with the Theme Colour as its one colour.</summary>
        public void SetThemeColour(Color c)
        {
            Seed = c;
            if (Accent is { IsGradient: false }) Accent = null;
        }

        public void HandBack(string key)
        {
            switch (key)
            {
                case "accent": Accent = null; break;
                case "background": Background = null; break;
                case "borders": Borders = null; break;
                case "text": Text = null; break;
            }
        }

        /// <summary>Every colour the theme uses, for the In This Theme swatches.</summary>
        public List<Color> UsedColours()
        {
            var list = new List<Color> { ThemeColour };
            list.AddRange(AccentFill.Colours);
            list.AddRange(BackgroundFill.Colours);
            list.AddRange(BordersFill.Colours);
            list.Add(TextColour);
            return list.Distinct().ToList();
        }

        private static readonly Color[] FileDefaults =
        {
            DefaultBackground, Color.FromRgb(0x1C, 0x1C, 0x1F), Color.FromRgb(0x2A, 0x2A, 0x2E), Color.FromRgb(0xAA, 0xAA, 0xAA), Colors.White
        };

        public ThemeDefinition ToTheme(string id, string name, string? filePath = null)
        {
            var bg = BackgroundColour;
            var accent = AccentText(AccentMain);
            var theme = new ThemeDefinition
            {
                Id = id, Name = name, Group = "custom", FilePath = filePath,
                Accent = accent == DefaultAccent ? null : accent,
                Stripe = Stripes ? StripeColours().ToArray() : null,
                EditorJson = ToEditorJson()
            };

            var neutrals = new[] { bg, Card, Line, MutedText, TextColour };
            if (!neutrals.SequenceEqual(FileDefaults))
                for (int i = 0; i < ThemeService.NeutralKeys.Length; i++) theme.Neutrals[ThemeService.NeutralKeys[i]] = neutrals[i];

            void Put(string role, ThemeFill f, byte alpha, bool layout = true)
            {
                var s = f.Sorted();
                theme.Gradients[role] = s.Select(x => Color.FromArgb(alpha, x.C.R, x.C.G, x.C.B)).ToArray();
                if (layout) theme.Layouts[role] = new GradientLayout(f.Angle, s.Select(x => x.At).ToArray());
            }

            var a = AccentFill;
            if (a.IsGradient) { Put("accentFill", a, 255); Put("headline", a, 255); }
            var g = BackgroundFill;
            if (g.IsGradient) { Put("windowBackground", g, 0xF2); Put("panelBackground", g, 255); }
            else if (bg != DefaultBackground) theme.Gradients["panelBackground"] = new[] { bg, bg };
            var b = BordersFill;
            if (b.IsGradient)
            {
                Put("outline", b, 255);
                var s = b.Sorted();
                theme.Gradients["divider"] = s.Count == 2
                    ? new[] { WithA(s[0].C, 0), WithA(s[0].C, 0x99), WithA(s[1].C, 0x99), WithA(s[1].C, 0) }
                    : s.Select((x, i) => WithA(x.C, i == 0 || i == s.Count - 1 ? (byte)0 : (byte)0x99)).ToArray();
            }
            return theme;
        }

        private static Color WithA(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        /// <summary>The model for a theme: its saved editor settings, or worked out from its colours.</summary>
        public static ThemeDesign FromTheme(ThemeDefinition t)
        {
            if (t.Id == ThemeService.DefaultId) return DefaultExact();
            if (FromEditorJson(t.EditorJson) is { } saved) return saved;

            var d = new ThemeDesign { Seed = t.Accent ?? DefaultAccent, SeedGradient = t.Gradients.ContainsKey("accentFill") };
            double Angle(string role, double fallback) => t.Layouts.TryGetValue(role, out var l) ? l.Angle : fallback;
            ThemeFill FromList(string role, double fallback, Color main)
            {
                var f = ThemeFill.Gradient(t.Gradients[role].Select(ColourMath.Opaque), Angle(role, fallback), main);
                if (t.Layouts.TryGetValue(role, out var l) && l.At.Length == f.Stops!.Count)
                    for (int i = 0; i < l.At.Length; i++) f.Stops[i].At = l.At[i];
                return f;
            }

            d.Accent = t.Gradients.ContainsKey("accentFill") ? FromList("accentFill", AccentAngle, t.Accent ?? DefaultAccent) : ThemeFill.Solid(t.Accent ?? DefaultAccent, AccentAngle);
            var bg = t.Neutrals.TryGetValue("background", out var b) ? ColourMath.Opaque(b) : DefaultBackground;
            d.Background = t.Gradients.ContainsKey("windowBackground") ? FromList("windowBackground", BackgroundAngle, bg) : ThemeFill.Solid(bg, BackgroundAngle);
            if (t.Neutrals.TryGetValue("text", out var text) && text != d.AutoText) d.Text = ColourMath.Opaque(text);
            if (t.Gradients.ContainsKey("outline")) d.Borders = FromList("outline", BordersAngle, t.Gradients["outline"][0]);
            else if (t.Neutrals.TryGetValue("border", out var border) && !Near(border, d.BordersFill.C)) d.Borders = ThemeFill.Solid(ColourMath.Opaque(border), BordersAngle);
            d.Stripes = t.Stripe != null;
            return d;
        }

        private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) <= 3 && Math.Abs(a.G - b.G) <= 3 && Math.Abs(a.B - b.B) <= 3;

        public string ToEditorJson()
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();
                w.WriteNumber("version", Version);
                w.WriteString("seed", ColourMath.Hex(Seed));
                w.WriteBoolean("seedGradient", SeedGradient);
                WriteFill(w, "accent", Accent);
                WriteFill(w, "background", Background);
                WriteFill(w, "borders", Borders);
                if (Text is Color t) w.WriteString("text", ColourMath.Hex(t));
                w.WriteBoolean("stripes", Stripes);
                w.WriteEndObject();
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteFill(Utf8JsonWriter w, string name, ThemeFill? f)
        {
            if (f == null) return;
            w.WriteStartObject(name);
            w.WriteString("type", f.IsGradient ? "gradient" : "solid");
            w.WriteString("color", ColourMath.Hex(f.C));
            w.WriteNumber("angle", f.Angle);
            if (f.Stops is { Count: >= 2 })
            {
                w.WriteStartArray("stops");
                foreach (var s in f.Stops)
                {
                    w.WriteStartObject();
                    w.WriteString("color", ColourMath.Hex(s.C));
                    w.WriteNumber("at", s.At);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }

        /// <summary>The saved editor settings, or null for a file the editor did not write (or an older editor's block).</summary>
        public static ThemeDesign? FromEditorJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != Version) return null;
                var d = new ThemeDesign
                {
                    Seed = Colour(r, "seed") ?? DefaultAccent,
                    SeedGradient = r.TryGetProperty("seedGradient", out var sg) && sg.ValueKind == JsonValueKind.True,
                    Accent = ReadFill(r, "accent"),
                    Background = ReadFill(r, "background"),
                    Borders = ReadFill(r, "borders"),
                    Text = Colour(r, "text"),
                    Stripes = r.TryGetProperty("stripes", out var st) && st.ValueKind == JsonValueKind.True
                };
                return d;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                return null;
            }
        }

        private static Color? Colour(JsonElement obj, string key)
            => obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String && ColourMath.TryParse(el.GetString(), out var c) ? c : null;

        private static ThemeFill? ReadFill(JsonElement obj, string key)
        {
            if (!obj.TryGetProperty(key, out var f) || f.ValueKind != JsonValueKind.Object) return null;
            var c = Colour(f, "color");
            if (c == null) return null;
            double angle = f.TryGetProperty("angle", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetDouble() : 90;
            var fill = new ThemeFill { C = c.Value, Angle = Math.Clamp(angle, 0, 359) };
            if (f.TryGetProperty("stops", out var stops) && stops.ValueKind == JsonValueKind.Array)
            {
                var list = new List<ThemeStop>();
                foreach (var s in stops.EnumerateArray())
                {
                    if (s.ValueKind != JsonValueKind.Object || Colour(s, "color") is not Color sc) continue;
                    double at = s.TryGetProperty("at", out var atEl) && atEl.ValueKind == JsonValueKind.Number ? atEl.GetDouble() : 0;
                    list.Add(new ThemeStop { C = sc, At = Math.Clamp(at, 0, 100) });
                }
                if (list.Count >= 2) fill.Stops = list.Take(MaxStops).ToList();
            }
            fill.IsGradient = f.TryGetProperty("type", out var t) && t.GetString() == "gradient" && fill.Stops != null;
            return fill;
        }
    }
}
