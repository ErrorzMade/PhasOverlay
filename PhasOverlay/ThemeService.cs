using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PhasOverlay
{
    /// <summary>A gradient's direction in CSS degrees (90 runs left to right) and where each colour sits, 0 to 100.</summary>
    public sealed record GradientLayout(double Angle, double[] At);

    public sealed class ThemeDefinition
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Group { get; init; } = "standard";
        public int Order { get; init; } = 100;
        public Color? Accent { get; init; }
        public Color[]? Stripe { get; init; }
        public Dictionary<string, Color> Neutrals { get; } = new();
        public Dictionary<string, Color[]> Gradients { get; } = new();
        /// <summary>Optional angle and colour positions per gradient role. Builds without it spread the colours evenly.</summary>
        public Dictionary<string, GradientLayout> Layouts { get; } = new();
        /// <summary>The file a custom theme was loaded from, so the editor can save over it.</summary>
        public string? FilePath { get; init; }
        /// <summary>The theme editor's own settings for a custom theme. Never read by the theme engine.</summary>
        public string? EditorJson { get; init; }
        /// <summary>The custom file's contents when it was loaded, to notice it being changed outside the editor.</summary>
        public string? FileHash { get; init; }
    }

    /// <summary>Applies a theme by rewriting the app's colour resources. Themes only restate the colours
    /// they change; every other palette colour is derived from those, so Default is the untouched palette.</summary>
    public static class ThemeService
    {
        public const string DefaultId = "default";
        public static readonly string[] GroupOrder = { "standard", "events", "pride", "custom" };

        public static readonly string[] NeutralKeys = { "background", "panel", "border", "textDim", "text" };
        public static readonly string[] GradientRoles = { "windowBackground", "panelBackground", "accentFill", "outline", "divider", "headline" };
        public static readonly Color[] NeutralDefaults =
        {
            Color.FromRgb(0x11, 0x11, 0x12), Color.FromRgb(0x1C, 0x1C, 0x1F), Color.FromRgb(0x2A, 0x2A, 0x2E),
            Color.FromRgb(0xAA, 0xAA, 0xAA), Color.FromRgb(0xDD, 0xDD, 0xDD)
        };
        public static readonly Color DefaultAccent = Color.FromRgb(0xB4, 0x55, 0xFF);
        private const string CustomPrefix = "custom-";

        private static readonly List<ThemeDefinition> _themes = new();
        private static readonly Dictionary<string, object> _originals = new();
        private static readonly Dictionary<string, Brush> _brushCache = new();
        // Which colour or resource each handed-out brush stands for, so a theme switch can repaint it.
        private static readonly ConditionalWeakTable<Brush, string> _recipes = new();

        public static IReadOnlyList<ThemeDefinition> Themes => _themes;
        public static ThemeDefinition Current { get; private set; } = new() { Id = DefaultId, Name = "Default" };
        public static event Action? Changed;
        /// <summary>Raised when the theme list itself changes, after a remote update.</summary>
        public static event Action? ThemesReloaded;
        /// <summary>Goes up on every repaint, for caches that hold themed images.</summary>
        public static int Revision { get; private set; }
        /// <summary>True while the theme editor shows an unsaved theme.</summary>
        public static bool IsPreviewing => _preview != null;
        private static ThemeDefinition? _preview;
        private static string _previewReturnId = DefaultId;

        public const string RemoteUrl = "https://raw.githubusercontent.com/ErrorzMade/PhasOverlay-data/main/themes.json";
        public const int MaxSupportedSchema = 1;
        public static bool DataTooNew { get; private set; }

        private static string AppDataFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay");
        private static string UiPath => System.IO.Path.Combine(AppDataFolder, "ui.txt");
        private static string RemoteCachePath => System.IO.Path.Combine(AppDataFolder, "themes.json");
        public static string CustomFolder => System.IO.Path.Combine(AppDataFolder, "themes");

        public static void Initialize()
        {
            var res = Application.Current.Resources;
            foreach (var dict in res.MergedDictionaries)
                foreach (var key in dict.Keys.OfType<string>())
                    _originals[key] = dict[key];
            foreach (var key in res.Keys.OfType<string>())
            {
                if (res[key] is not System.Windows.Media.Brush) continue;
                _originals[key] = res[key];
                _topLevel.Add(key);
            }

            LoadThemes();
            string saved = ReadUiValue("Theme") ?? DefaultId;
            Apply(_themes.Any(t => t.Id == saved) ? saved : DefaultId, save: false);
        }

        private static void LoadThemes()
        {
            string? remote = null;
            try { if (File.Exists(RemoteCachePath)) remote = File.ReadAllText(RemoteCachePath); } catch { }
            var built = BuildCatalog(ReadFolder(System.IO.Path.Combine(AppContext.BaseDirectory, "Themes")), remote, ReadFolder(CustomFolder));
            _themes.Clear();
            _themes.AddRange(built);
        }

        private static List<(string Path, string Json)> ReadFolder(string folder)
        {
            var files = new List<(string, string)>();
            if (!Directory.Exists(folder)) return files;
            foreach (var file in Directory.GetFiles(folder, "*.json").OrderBy(f => f))
            {
                try { files.Add((file, File.ReadAllText(file))); } catch { }
            }
            return files;
        }

        /// <summary>The theme list from its three sources, in order: Default, the bundled files, the remote
        /// cache (which replaces a bundled theme of the same id, so a published fix wins), then custom themes,
        /// whose <c>custom-</c> ids neither of the others may take.</summary>
        internal static List<ThemeDefinition> BuildCatalog(IEnumerable<(string Path, string Json)> bundled, string? remoteJson, IEnumerable<(string Path, string Json)> custom)
        {
            var list = new List<ThemeDefinition> { new() { Id = DefaultId, Name = "Default", Group = "standard", Order = -1 } };
            AddFiles(list, bundled, null);
            if (remoteJson != null) AddRemote(list, remoteJson);
            AddFiles(list, custom, "custom");
            return list.OrderBy(t => t.Order).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void AddRemote(List<ThemeDefinition> list, string json)
        {
            using var doc = ParseRemote(json);
            if (doc == null) return;
            foreach (var entry in doc.RootElement.GetProperty("themes").EnumerateObject())
            {
                try
                {
                    var theme = Parse(entry.Name.ToLowerInvariant(), entry.Value.GetRawText(), null);
                    if (theme == null || theme.Id == DefaultId || theme.Id.StartsWith(CustomPrefix)) continue;
                    list.RemoveAll(t => t.Id == theme.Id);
                    list.Add(theme);
                }
                catch (Exception ex) { AppLog.Warn($"Remote theme '{entry.Name}' skipped", ex); }
            }
        }

        private static void AddFiles(List<ThemeDefinition> list, IEnumerable<(string Path, string Json)> files, string? forcedGroup)
        {
            bool custom = forcedGroup == "custom";
            foreach (var (path, json) in files)
            {
                try
                {
                    string id = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    // Custom ids are prefixed so a copied bundled file is not dropped as a duplicate.
                    if (custom) id = CustomPrefix + id;
                    else if (id.StartsWith(CustomPrefix)) continue;
                    var theme = Parse(id, json, forcedGroup, custom ? path : null, custom ? Hash(json) : null);
                    if (theme == null) AppLog.Warn($"Theme file {System.IO.Path.GetFileName(path)} skipped: it has no name");
                    else if (list.All(t => t.Id != theme.Id)) list.Add(theme);
                }
                catch (Exception ex) { AppLog.Warn($"Theme file {System.IO.Path.GetFileName(path)} skipped", ex); }
            }
        }

        internal static string Hash(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

        /// <summary>The remote file, or null when this build cannot use it. Refused before it is cached,
        /// like ghost data, so a newer layout can never replace a working cache.</summary>
        private static JsonDocument? ParseRemote(string json)
        {
            JsonDocument? doc = null;
            try
            {
                doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("schemaVersion", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int schema)
                    || !root.TryGetProperty("themes", out var themes) || themes.ValueKind != JsonValueKind.Object)
                {
                    doc.Dispose();
                    return null;
                }
                if (schema > MaxSupportedSchema)
                {
                    DataTooNew = true;
                    doc.Dispose();
                    return null;
                }
                return doc;
            }
            catch
            {
                doc?.Dispose();
                return null;
            }
        }

#if !PORTABLE
        /// <summary>Pulls themes.json into the cache when it changed and is usable, then reloads the
        /// list on the UI thread. Offline or bad data leaves everything as it was.</summary>
        public static async Task RefreshRemoteAsync()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
                http.DefaultRequestHeaders.Add("User-Agent", "PhasOverlay");
                http.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                string remote = await http.GetStringAsync(RemoteUrl).ConfigureAwait(false);

                using (var doc = ParseRemote(remote))
                    if (doc == null) return;

                string local = File.Exists(RemoteCachePath) ? File.ReadAllText(RemoteCachePath) : "";
                if (Normalize(remote) == Normalize(local)) return;

                Directory.CreateDirectory(AppDataFolder);
                File.WriteAllText(RemoteCachePath, remote);

                var app = Application.Current;
                if (app != null && !app.Dispatcher.HasShutdownStarted) await app.Dispatcher.InvokeAsync(ReloadThemes);
            }
            catch (Exception ex) { AppLog.Info($"Remote themes not refreshed: {ex.GetType().Name}"); }
        }
#endif

        private static string Normalize(string s) => s.Replace("\r\n", "\n").Trim();

        private static void ReloadThemes()
        {
            if (_preview != null)
            {
                LoadThemes();
                ApplyDefinition(_preview);
                Changed?.Invoke();
                ThemesReloaded?.Invoke();
                return;
            }
            string current = Current.Id;
            LoadThemes();
            // A theme taken down remotely sends its users back to Default rather than leaving them on it.
            if (_themes.Any(t => t.Id == current)) Apply(current, save: false);
            else Apply(DefaultId);
            ThemesReloaded?.Invoke();
        }

        private static ThemeDefinition? Parse(string id, string json, string? forcedGroup, string? filePath = null, string? fileHash = null)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "name") is not { Length: > 0 } name) return null;

            string group = forcedGroup ?? Text(root, "group")?.ToLowerInvariant() ?? "standard";
            if (!GroupOrder.Contains(group)) group = "standard";

            Color? accent = null;
            Color[]? stripe = null;
            var neutrals = new Dictionary<string, Color>();
            var gradients = new Dictionary<string, Color[]>();

            if (root.TryGetProperty("colors", out var colors) && colors.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in colors.EnumerateObject())
                {
                    if (p.Name == "stripe") stripe = ParseList(p.Value);
                    else if (TryColor(p.Value, out var c))
                    {
                        if (p.Name == "accent") accent = c;
                        else if (NeutralKeys.Contains(p.Name)) neutrals[p.Name] = c;
                    }
                }
            }
            if (root.TryGetProperty("gradients", out var grads) && grads.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in grads.EnumerateObject())
                    if (ParseList(p.Value) is { Length: >= 2 } stops) gradients[p.Name] = stops;
            }

            var layouts = new Dictionary<string, GradientLayout>();
            if (root.TryGetProperty("gradientLayout", out var lay) && lay.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in lay.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Object || !gradients.TryGetValue(p.Name, out var stops)) continue;
                    double angle = p.Value.TryGetProperty("angle", out var a) && a.ValueKind == JsonValueKind.Number ? Math.Clamp(a.GetDouble(), 0, 360) : double.NaN;
                    double[] at = p.Value.TryGetProperty("at", out var atEl) && atEl.ValueKind == JsonValueKind.Array
                        ? atEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => Math.Clamp(x.GetDouble(), 0, 100)).ToArray()
                        : Array.Empty<double>();
                    if (at.Length != stops.Length) at = Array.Empty<double>();
                    if (!double.IsNaN(angle)) layouts[p.Name] = new GradientLayout(angle, at);
                }
            }

            int order = root.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out int ov) ? ov : 100;
            var theme = new ThemeDefinition { Id = id, Name = name, Group = group, Order = order, Accent = accent, Stripe = stripe is { Length: > 0 } ? stripe : null, FilePath = filePath, FileHash = fileHash,
                EditorJson = root.TryGetProperty("editor", out var ed) && ed.ValueKind == JsonValueKind.Object ? ed.GetRawText() : null };
            foreach (var kv in neutrals) theme.Neutrals[kv.Key] = kv.Value;
            foreach (var kv in gradients) theme.Gradients[kv.Key] = kv.Value;
            foreach (var kv in layouts) theme.Layouts[kv.Key] = kv.Value;
            return theme;
        }

        private static string? Text(JsonElement obj, string key)
            => obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : null;

        private static Color[]? ParseList(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Array) return null;
            var list = new List<Color>();
            foreach (var item in el.EnumerateArray())
                if (TryColor(item, out var c)) list.Add(c);
            return list.ToArray();
        }

        private static bool TryColor(JsonElement el, out Color color)
        {
            color = default;
            if (el.ValueKind != JsonValueKind.String) return false;
            try
            {
                color = (Color)ColorConverter.ConvertFromString(el.GetString()!);
                return true;
            }
            catch { return false; }
        }

        public static void Apply(string id, bool save = true)
        {
            _preview = null;
            ApplyDefinition(_themes.FirstOrDefault(t => t.Id == id) ?? _themes[0]);
            if (save) WriteUiValue("Theme", Current.Id);
            Changed?.Invoke();
        }

        /// <summary>Shows an unsaved theme everywhere without remembering it. <see cref="EndPreview"/> puts the saved one back.</summary>
        public static void Preview(ThemeDefinition draft)
        {
            if (_preview == null) _previewReturnId = Current.Id;
            _preview = draft;
            ApplyDefinition(draft);
            Changed?.Invoke();
        }

        public static void EndPreview()
        {
            if (_preview == null) return;
            if (_themes.Any(t => t.Id == _previewReturnId)) Apply(_previewReturnId, save: false);
            else Apply(DefaultId);
        }

        private static void ApplyDefinition(ThemeDefinition theme)
        {
            Current = theme;
            Revision++;
            _brushCache.Clear();

            var res = Application.Current.Resources;
            // Palette colours go into one dictionary swapped in whole: each single resource write re-scans
            // every open window, which made the theme editor stutter. Unchanged values keep their instance.
            var layer = new ResourceDictionary();
            bool layerChanged = _layer == null;
            foreach (var (key, original) in _originals)
            {
                object? value = original switch
                {
                    Color when key == "TextShadowColor" => TextShadow(),
                    Color c => Map(c),
                    SolidColorBrush b when key.StartsWith("G_") => RoleBrush(key.Split('_')[1], b.Color),
                    SolidColorBrush when key == "OnAccentFillBrush" => OnAccentFill(),
                    SolidColorBrush when key == "SpeedHighlightBrush" => SpeedHighlight(),
                    SolidColorBrush when key == "TextStrongBrush" => Solid(StrongText()),
                    SolidColorBrush b => Solid(Map(b.Color)),
                    LinearGradientBrush lg when key == "AccentUnderline" => Underline(lg),
                    _ => null
                };
                if (value == null) continue;
                if (_applied.TryGetValue(key, out var last) && SameValue(last, value)) value = last;
                else
                {
                    if (value is Brush brush) _recipes.AddOrUpdate(brush, "res:" + key);
                    _applied[key] = value;
                    if (_topLevel.Contains(key)) res[key] = value;
                    else layerChanged = true;
                }
                if (!_topLevel.Contains(key)) layer[key] = value;
            }
            if (layerChanged)
            {
                int index = _layer == null ? -1 : res.MergedDictionaries.IndexOf(_layer);
                if (index >= 0) res.MergedDictionaries[index] = layer;
                else res.MergedDictionaries.Add(layer);
                _layer = layer;
            }

            foreach (Window w in Application.Current.Windows) RebrushTree(w);
        }

        private static readonly Dictionary<string, object> _applied = new();
        private static readonly HashSet<string> _topLevel = new();
        private static ResourceDictionary? _layer;

        private static bool SameValue(object a, object b) => (a, b) switch
        {
            (Color x, Color y) => x == y,
            (SolidColorBrush x, SolidColorBrush y) => x.Color == y.Color && x.Opacity == y.Opacity,
            (LinearGradientBrush x, LinearGradientBrush y) => x.StartPoint == y.StartPoint && x.EndPoint == y.EndPoint
                && x.GradientStops.Count == y.GradientStops.Count
                && x.GradientStops.Zip(y.GradientStops).All(p => p.First.Color == p.Second.Color && p.First.Offset == p.Second.Offset),
            _ => false
        };

        /// <summary>The theme's version of a colour, as a frozen brush. Use for any colour set from code.</summary>
        public static Brush Brush(string colour)
        {
            if (_brushCache.TryGetValue(colour, out var cached)) return cached;
            var source = (Color)ColorConverter.ConvertFromString(colour);
            var brush = Solid(Map(source));
            _recipes.AddOrUpdate(brush, colour);
            _brushCache[colour] = brush;
            return brush;
        }

        public static Color MapColor(string colour) => Map((Color)ColorConverter.ConvertFromString(colour));

        /// <summary>A theme resource for setting from code, kept in step when the theme changes.</summary>
        public static Brush Resource(string key) => (Brush)Application.Current.Resources[key];

        /// <summary>Background for the overlay panels. A new instance, since the overlay animates its opacity.</summary>
        public static Brush OverlayPanelBrush()
        {
            if (Current.Gradients.TryGetValue("panelBackground", out var stops))
                return Gradient(stops, new Point(1, 1), Current.Layouts.GetValueOrDefault("panelBackground"));
            // A theme's own background, so a light theme's dark text never lands on black panels; Default keeps black.
            if (Current.Neutrals.TryGetValue("background", out var bg)) return new SolidColorBrush(Color.FromRgb(bg.R, bg.G, bg.B));
            return new SolidColorBrush(Colors.Black);
        }

        private static readonly DependencyProperty[] PaintProperties =
        {
            TextBlock.ForegroundProperty, Control.ForegroundProperty, Control.BackgroundProperty, Control.BorderBrushProperty,
            Border.BackgroundProperty, Border.BorderBrushProperty, Panel.BackgroundProperty, Shape.FillProperty, Shape.StrokeProperty
        };

        private static void RebrushTree(DependencyObject node)
        {
            foreach (var dp in PaintProperties)
            {
                if (node.ReadLocalValue(dp) is not Brush old || !_recipes.TryGetValue(old, out var recipe)) continue;
                var fresh = recipe.StartsWith("res:") ? (Brush)Application.Current.Resources[recipe[4..]] : Brush(recipe);
                if (!ReferenceEquals(old, fresh) && !SameValue(old, fresh)) node.SetValue(dp, fresh);
            }

            int count = node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
            for (int i = 0; i < count; i++) RebrushTree(VisualTreeHelper.GetChild(node, i));
            if (count == 0)
                foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) RebrushTree(child);
        }

        private static Color Map(Color c)
        {
            if (Current.Id == DefaultId) return c;

            RgbToHls(c, out double h, out double l, out double s);
            if (l <= 0.001 || l >= 0.999) return c;

            if (Current.Accent is Color accent && s > 0.35 && h >= 0.70 && h <= 0.84)
            {
                RgbToHls(accent, out double ah, out double al, out double asat);
                RgbToHls(DefaultAccent, out _, out double dl, out _);
                return HlsToRgb(c.A, ah, Math.Clamp(l - dl + al, 0.03, 0.95), asat);
            }

            // Saturation inflates on near-black colours, so a faint tint (#14141E) also counts as grey by chroma.
            double chroma = (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))) / 255.0;
            if ((s < 0.2 || chroma < 0.05) && Current.Neutrals.Count > 0) return Neutral(c.A, l);
            return c;
        }

        private static Color Neutral(byte alpha, double l)
        {
            var anchors = new List<(double L, Color C)> { (0, Colors.Black) };
            for (int i = 0; i < NeutralKeys.Length; i++)
            {
                RgbToHls(NeutralDefaults[i], out _, out double dl, out _);
                var colour = Current.Neutrals.TryGetValue(NeutralKeys[i], out var tc) ? tc : NeutralDefaults[i];
                // A theme's text is its strongest text (Default's white); Default's #DDDDDD body text sits a step toward the background.
                if (NeutralKeys[i] == "text" && Current.Neutrals.ContainsKey("text"))
                    colour = ColourMath.Mix(tc, Current.Neutrals.GetValueOrDefault("background", NeutralDefaults[0]), ThemeDesign.BodyTextMix);
                anchors.Add((dl, colour));
            }
            anchors.Add((1, Colors.White));

            for (int i = 0; i < anchors.Count - 1; i++)
            {
                var (l0, c0) = anchors[i];
                var (l1, c1) = anchors[i + 1];
                if (l < l0 || l > l1) continue;
                double t = l1 == l0 ? 0 : (l - l0) / (l1 - l0);
                return Color.FromArgb(alpha, Lerp(c0.R, c1.R, t), Lerp(c0.G, c1.G, t), Lerp(c0.B, c1.B, t));
            }
            return Color.FromArgb(alpha, 255, 255, 255);
        }

        private static byte Lerp(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

        private static Brush RoleBrush(string role, Color fallback)
        {
            if (Current.Gradients.TryGetValue(role, out var stops))
            {
                var end = role is "windowBackground" or "panelBackground" or "outline" ? new Point(1, 1) : new Point(1, 0);
                var g = Gradient(stops, end, Current.Layouts.GetValueOrDefault(role));
                g.Freeze();
                return g;
            }
            return Solid(Map(fallback));
        }

        // White stays where it reads (Default keeps it); a light accent fill gets the dark text the other pills use.
        private static SolidColorBrush OnAccentFill()
        {
            var fill = Current.Gradients.TryGetValue("accentFill", out var stops)
                ? stops
                : new[] { Map(((SolidColorBrush)_originals["AccentBrush"]).Color) };
            return ColourMath.Worst(Colors.White, fill) >= 3 ? Solid(Colors.White) : Solid(MapColor("#FF151515"));
        }

        /// <summary>Titles, timers and ghost names: the theme's text, white on Default and on themes that leave text alone.</summary>
        private static Color StrongText() => Current.Neutrals.TryGetValue("text", out var t) ? t : Colors.White;

        private static SolidColorBrush SpeedHighlight() =>
            Solid(ColourMath.Worst(Colors.White, new[] { MapColor("#FF3F3F46") }) >= 3 ? Colors.White : StrongText());

        // A dark shadow smudges the dark text of a light theme.
        private static Color TextShadow() =>
            Current.Neutrals.TryGetValue("background", out var bg) && ColourMath.IsLight(bg) ? Colors.White : Colors.Black;

        private static Brush Underline(LinearGradientBrush original)
        {
            var brush = new LinearGradientBrush { StartPoint = original.StartPoint, EndPoint = original.EndPoint };
            if (Current.Stripe is { } stripe)
            {
                for (int i = 0; i < stripe.Length; i++)
                {
                    brush.GradientStops.Add(new GradientStop(stripe[i], (double)i / stripe.Length));
                    brush.GradientStops.Add(new GradientStop(stripe[i], (double)(i + 1) / stripe.Length));
                }
            }
            else
            {
                foreach (var stop in original.GradientStops) brush.GradientStops.Add(new GradientStop(Map(stop.Color), stop.Offset));
            }
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush Gradient(Color[] stops, Point end, GradientLayout? layout = null)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = end };
            if (layout != null)
            {
                // CSS angles: 0 runs bottom to top, 90 left to right; the line spans the box corner to corner like CSS.
                double rad = layout.Angle * Math.PI / 180, dx = Math.Sin(rad), dy = -Math.Cos(rad);
                double half = (Math.Abs(dx) + Math.Abs(dy)) / 2;
                g.StartPoint = new Point(0.5 - dx * half, 0.5 - dy * half);
                g.EndPoint = new Point(0.5 + dx * half, 0.5 + dy * half);
            }
            for (int i = 0; i < stops.Length; i++)
            {
                double at = layout is { At.Length: > 0 } && layout.At.Length == stops.Length ? layout.At[i] / 100 : (double)i / (stops.Length - 1);
                g.GradientStops.Add(new GradientStop(stops[i], at));
            }
            return g;
        }

        private static SolidColorBrush Solid(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        internal static void RgbToHls(Color c, out double h, out double l, out double s)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (max == min) { h = 0; s = 0; return; }
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = ((g - b) / d + (g < b ? 6 : 0)) / 6;
            else if (max == g) h = ((b - r) / d + 2) / 6;
            else h = ((r - g) / d + 4) / 6;
        }

        internal static Color HlsToRgb(byte a, double h, double l, double s)
        {
            if (s == 0) { byte v = (byte)Math.Round(l * 255); return Color.FromArgb(a, v, v, v); }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            return Color.FromArgb(a, Channel(p, q, h + 1.0 / 3), Channel(p, q, h), Channel(p, q, h - 1.0 / 3));
        }

        private static byte Channel(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            double v = t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
            return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }

        /// <summary>Writes a custom theme to the user's themes folder, reloads the list and switches to it.
        /// It lives in AppData, so app updates and the remote theme list never touch it.</summary>
        public static string SaveCustom(ThemeDefinition theme, string? existingPath)
        {
            Directory.CreateDirectory(CustomFolder);
            string path = existingPath ?? UniquePath(theme.Name);
            string temp = path + ".tmp";
            File.WriteAllText(temp, ToJson(theme));
            File.Move(temp, path, overwrite: true);

            string id = CustomPrefix + System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            _preview = null;
            LoadThemes();
            Apply(_themes.Any(t => t.Id == id) ? id : DefaultId);
            ThemesReloaded?.Invoke();
            return id;
        }

        /// <summary>True when a custom theme's file was changed or replaced since the list was loaded.</summary>
        public static bool ChangedOnDisk(ThemeDefinition theme)
        {
            try
            {
                return theme.FilePath != null && theme.FileHash != null && File.Exists(theme.FilePath)
                    && Hash(File.ReadAllText(theme.FilePath)) != theme.FileHash;
            }
            catch { return false; }
        }

        /// <summary>Reads the list again from disk, for when a custom file was changed outside the editor.</summary>
        public static void ReloadFromDisk()
        {
            _preview = null;
            ReloadThemes();
        }

        public const int ImportLimit = 64 * 1024;

        /// <summary>A theme file's colours, without saving it, or null when the text is not a theme.</summary>
        public static ThemeDefinition? ReadThemeFile(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > ImportLimit) return null;
            try { return Parse(CustomPrefix + "import", json.Trim(), "custom"); }
            catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException) { return null; }
        }

        /// <summary>Saves a theme file the user picked as a new custom theme and switches to it. Null when the text
        /// is not a theme. Only colours are read from it, so a file from anyone cannot do anything else.</summary>
        public static string? ImportCustom(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > ImportLimit) return null;
            ThemeDefinition? theme;
            try { theme = Parse(CustomPrefix + "import", json.Trim(), "custom"); }
            catch { return null; }
            if (theme == null) return null;
            return SaveCustom(theme, null);
        }

        public static void DeleteCustom(ThemeDefinition theme)
        {
            if (theme.FilePath == null || !theme.Id.StartsWith(CustomPrefix)) return;
            string showing = _preview != null ? _previewReturnId : Current.Id;
            if (File.Exists(theme.FilePath)) RecycleFile(theme.FilePath);
            _preview = null;
            LoadThemes();
            if (showing != theme.Id && _themes.Any(t => t.Id == showing)) Apply(showing, save: false);
            else Apply(DefaultId);
            ThemesReloaded?.Invoke();
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct ShFileOp
        {
            public IntPtr Hwnd;
            public uint Func;
            public string From;
            public string? To;
            public ushort Flags;
            public bool Aborted;
            public IntPtr NameMappings;
            public string? ProgressTitle;
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SHFileOperation(ref ShFileOp op);

        /// <summary>Sends a file to the Recycle Bin so a deleted theme can be restored. Throws when Windows refuses.</summary>
        private static void RecycleFile(string path)
        {
            const uint Delete = 3;
            const ushort AllowUndo = 0x40, NoConfirmation = 0x10, Silent = 0x4, NoErrorUi = 0x400;
            var op = new ShFileOp { Func = Delete, From = System.IO.Path.GetFullPath(path) + "\0\0", Flags = AllowUndo | NoConfirmation | Silent | NoErrorUi };
            int result = SHFileOperation(ref op);
            if (result != 0 || op.Aborted || File.Exists(path)) throw new IOException($"The theme could not be moved to the Recycle Bin ({result}).");
        }

        /// <summary>A safe file name for a theme: lowercase letters, digits and dashes.</summary>
        public static string FileNameFor(string name) => Slug(name) + ".json";

        private static string Slug(string name)
        {
            var slug = new string(name.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray());
            while (slug.Contains("--")) slug = slug.Replace("--", "-");
            slug = slug.Trim('-');
            if (slug.Length > 40) slug = slug[..40].Trim('-');
            return slug.Length == 0 ? "theme" : slug;
        }

        private static string UniquePath(string name)
        {
            string slug = Slug(name);
            string path = System.IO.Path.Combine(CustomFolder, slug + ".json");
            for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(CustomFolder, $"{slug}-{n}.json");
            return path;
        }

        public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>The theme in the same readable layout as the bundled files.</summary>
        public static string ToJson(ThemeDefinition theme)
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteString("name", theme.Name);
                w.WriteStartObject("colors");
                if (theme.Accent is Color accent) w.WriteString("accent", Hex(accent));
                if (theme.Stripe is { Length: > 0 } stripe) WriteList(w, "stripe", stripe);
                foreach (var key in NeutralKeys)
                    if (theme.Neutrals.TryGetValue(key, out var c)) w.WriteString(key, Hex(c));
                w.WriteEndObject();
                if (theme.Gradients.Count > 0)
                {
                    w.WriteStartObject("gradients");
                    foreach (var role in GradientRoles)
                        if (theme.Gradients.TryGetValue(role, out var stops) && stops.Length >= 2) WriteList(w, role, stops);
                    w.WriteEndObject();
                }
                if (theme.Layouts.Count > 0)
                {
                    w.WriteStartObject("gradientLayout");
                    foreach (var role in GradientRoles)
                    {
                        if (!theme.Layouts.TryGetValue(role, out var layout) || !theme.Gradients.ContainsKey(role)) continue;
                        w.WriteStartObject(role);
                        w.WriteNumber("angle", Math.Round(layout.Angle, 2));
                        if (layout.At.Length > 0)
                        {
                            w.WriteStartArray("at");
                            foreach (var at in layout.At) w.WriteNumberValue(Math.Round(at, 2));
                            w.WriteEndArray();
                        }
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                if (theme.EditorJson != null)
                {
                    try
                    {
                        using var editor = JsonDocument.Parse(theme.EditorJson);
                        w.WritePropertyName("editor");
                        editor.RootElement.WriteTo(w);
                    }
                    catch (JsonException) { }
                }
                w.WriteEndObject();
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteList(Utf8JsonWriter w, string name, Color[] colours)
        {
            w.WriteStartArray(name);
            foreach (var c in colours) w.WriteStringValue(Hex(c));
            w.WriteEndArray();
        }

        internal static string? ReadUiValue(string key)
        {
            try
            {
                if (!File.Exists(UiPath)) return null;
                foreach (var line in File.ReadAllLines(UiPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim() == key) return line[(eq + 1)..].Trim();
                }
            }
            catch { }
            return null;
        }

        internal static void WriteUiValue(string key, string value)
        {
            try
            {
                Directory.CreateDirectory(AppDataFolder);
                var lines = File.Exists(UiPath) ? File.ReadAllLines(UiPath).ToList() : new List<string>();
                int idx = lines.FindIndex(l => l.Split('=')[0].Trim() == key);
                if (idx >= 0) lines[idx] = $"{key}={value}";
                else lines.Add($"{key}={value}");
                // Through a temporary file so a crash mid-write cannot leave an empty file.
                File.WriteAllLines(UiPath + ".tmp", lines);
                File.Move(UiPath + ".tmp", UiPath, overwrite: true);
            }
            catch { }
        }
    }
}
