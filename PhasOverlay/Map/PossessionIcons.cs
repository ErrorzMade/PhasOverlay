using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PhasOverlay
{
    /// <summary>
    /// The styled possession icons, each rendered once per size into a frozen bitmap so no marker
    /// carries live effects.
    /// </summary>
    public static class PossessionIcons
    {
        /// <summary>Space around the glyph for the glow and shadow, on every side.</summary>
        public const double Pad = 8;

        public const double MapGlyph = 30;
        public const double KeyGlyph = 24;

        // Used only when maps.json carries no possessions table.
        private static readonly PossessionDto[] BuiltIn =
        {
            new() { Item = "Ouija Board", Icon = "Images/Icons/Possessions/ouija-board.png" },
            new() { Item = "Tarot Cards", Icon = "Images/Icons/Possessions/tarot-cards.png" },
            new() { Item = "Voodoo Doll", Icon = "Images/Icons/Possessions/voodoo-doll.png" },
            new() { Item = "Music Box", Icon = "Images/Icons/Possessions/music-box.png" },
            new() { Item = "Haunted Mirror", Icon = "Images/Icons/Possessions/haunted-mirror.png" },
            new() { Item = "Monkey Paw", Icon = "Images/Icons/Possessions/monkey-paw.png" },
            new() { Item = "Summoning Circle", Icon = "Images/Icons/Possessions/summoning-circle.png" }
        };

        // The solid set ships in the app; a possessions entry may name its own with solidIcon.
        private static readonly Dictionary<string, string> BuiltInSolid = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Ouija Board"] = "Images/Icons/Possessions/Solid/ouija-board.png",
            ["Tarot Cards"] = "Images/Icons/Possessions/Solid/tarot-cards.png",
            ["Voodoo Doll"] = "Images/Icons/Possessions/Solid/voodoo-doll.png",
            ["Music Box"] = "Images/Icons/Possessions/Solid/music-box.png",
            ["Haunted Mirror"] = "Images/Icons/Possessions/Solid/haunted-mirror.png",
            ["Monkey Paw"] = "Images/Icons/Possessions/Solid/monkey-paw.png",
            ["Summoning Circle"] = "Images/Icons/Possessions/Solid/summoning-circle.png"
        };

        private const string StyleKey = "MapIcons";
        private static bool? _tinted;

        /// <summary>Tinted takes the theme's accent; Solid, the default, draws the icons in their own colours.</summary>
        public static bool Tinted
        {
            get => _tinted ??= string.Equals(ThemeService.ReadUiValue(StyleKey), "tinted", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (Tinted == value) return;
                _tinted = value;
                ThemeService.WriteUiValue(StyleKey, value ? "tinted" : "solid");
                StyleChanged?.Invoke();
            }
        }

        public static event Action? StyleChanged;

        private static IReadOnlyList<PossessionDto> Table
        {
            get
            {
                var fromData = MapDataService.GetPossessions();
                return fromData.Count > 0 ? fromData : BuiltIn;
            }
        }

        /// <summary>Every possession in the table, in key order.</summary>
        public static IEnumerable<string> Items
        {
            get
            {
                foreach (var p in Table)
                {
                    if (!string.IsNullOrWhiteSpace(p.Item)) yield return p.Item.Trim();
                }
            }
        }

        // Above 96 DPI so the bitmap stays sharp on a scaled display.
        private const double RenderScale = 2;

        private static readonly Dictionary<(string, double, bool), ImageSource?> Cache = new();
        private static int _cacheRevision = -1;

        private static readonly Brush Outline = Frozen(Color.FromRgb(0x0B, 0x0B, 0x0D));

        /// <summary>The styled icon at <paramref name="glyph"/> DIP plus <see cref="Pad"/> each side, or null when the item has none.</summary>
        public static ImageSource? For(string item, double glyph) => For(item, glyph, Tinted);

        public static ImageSource? For(string item, double glyph, bool tinted)
        {
            string name = (item ?? "").Trim();
            PossessionDto? entry = null;
            foreach (var p in Table)
            {
                if (string.Equals(p.Item?.Trim(), name, StringComparison.OrdinalIgnoreCase)) { entry = p; break; }
            }
            if (entry == null || string.IsNullOrWhiteSpace(entry.Icon)) return null;

            string relative = entry.Icon;
            bool solid = false;
            if (!tinted)
            {
                string? solidPath = !string.IsNullOrWhiteSpace(entry.SolidIcon) ? entry.SolidIcon : BuiltInSolid.GetValueOrDefault(name);
                if (!string.IsNullOrWhiteSpace(solidPath)) { relative = solidPath; solid = true; }
            }

            // New data is only applied on the next launch, but the theme can change at any time.
            if (_cacheRevision != ThemeService.Revision)
            {
                Cache.Clear();
                _cacheRevision = ThemeService.Revision;
            }
            var key = (relative, glyph, solid);
            if (!Cache.TryGetValue(key, out var icon))
            {
                icon = (solid ? RenderSolid(relative, entry.Icon, glyph) : null) ?? Render(entry.Icon, glyph);
                Cache[key] = icon;
            }
            return icon;
        }

        /// <summary>The on-screen width of an icon from <see cref="For"/>, glow included.</summary>
        public static double Extent(double glyph) => glyph + Pad * 2;

        /// <summary>Negative margin so an icon wider than its slot is not cropped from the top left by WPF.</summary>
        public static Thickness Overhang(double glyph, double slot) => new(-(Extent(glyph) - slot) / 2);

        private static ImageSource? Render(string relative, double glyph)
        {
            var mask = MapDataService.LoadImage(MapDataService.Resolve(relative));
            if (mask == null) return null;

            var fill = Application.Current?.TryFindResource("PossessionBrush") as Brush
                       ?? Frozen(Color.FromRgb(0xC2, 0x7B, 0xFF));

            double size = Extent(glyph);

            // The outline must stay dark: it also fills the glyph's gaps, and a light one turns the icon into a blob.
            var shape = new Grid { Width = size, Height = size };
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx != 0 || dy != 0) shape.Children.Add(Glyph(mask, Outline, glyph, dx, dy));
                }
            }
            shape.Children.Add(Glyph(mask, fill, glyph, 0, 0));

            // One Effect per element, so the glow and the drop shadow nest.
            shape.Effect = new DropShadowEffect { Color = ThemeService.MapColor("#FFB455FF"), ShadowDepth = 0, Opacity = 0.55, BlurRadius = 8 };
            var root = new Grid { Width = size, Height = size };
            root.Children.Add(shape);
            root.Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 2, Direction = 270, Opacity = 0.8, BlurRadius = 6 };
            return Snapshot(root, size);
        }

        // Sized so the drawing covers about the same area as its tinted twin; a long flat one may use part of the padding.
        private static ImageSource? RenderSolid(string relative, string tintedRelative, double glyph)
        {
            var art = MapDataService.LoadImage(MapDataService.Resolve(relative));
            if (art == null) return null;
            Int32Rect drawn = OpaqueBounds(art);
            if (drawn.Width == 0 || drawn.Height == 0) return null;

            double target = glyph * 0.85;
            var twin = MapDataService.LoadImage(MapDataService.Resolve(tintedRelative));
            if (twin != null)
            {
                Int32Rect t = OpaqueBounds(twin);
                if (t.Width > 0 && t.Height > 0)
                    target = Math.Sqrt((double)t.Width * t.Height) * glyph / Math.Max(twin.PixelWidth, twin.PixelHeight);
            }
            double scale = Math.Min(target / Math.Sqrt((double)drawn.Width * drawn.Height), glyph * MaxSolidSpan / Math.Max(drawn.Width, drawn.Height));

            double size = Extent(glyph);
            var cropped = new CroppedBitmap(art, drawn);
            cropped.Freeze();
            var image = new Image { Source = cropped, Width = drawn.Width * scale, Height = drawn.Height * scale, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

            // A faint light edge so dark objects still stand out on a dark plan.
            var shape = new Grid { Width = size, Height = size };
            shape.Children.Add(image);
            shape.Effect = new DropShadowEffect { Color = Colors.White, ShadowDepth = 0, Opacity = 0.35, BlurRadius = 5 };
            var root = new Grid { Width = size, Height = size };
            root.Children.Add(shape);
            root.Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 2, Direction = 270, Opacity = 0.8, BlurRadius = 6 };
            return Snapshot(root, size);
        }

        private const double MaxSolidSpan = 1.2;

        private static Int32Rect OpaqueBounds(BitmapSource source)
        {
            var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * stride + x * 4 + 3] <= 20) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            return maxX < 0 ? Int32Rect.Empty : new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        private static ImageSource Snapshot(FrameworkElement root, double size)
        {
            root.Measure(new Size(size, size));
            root.Arrange(new Rect(0, 0, size, size));
            root.UpdateLayout();

            int px = (int)Math.Ceiling(size * RenderScale);
            var bitmap = new RenderTargetBitmap(px, px, 96 * RenderScale, 96 * RenderScale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            bitmap.Freeze();
            return bitmap;
        }

        // Only the file's alpha is used; the colour comes from the brush.
        private static Rectangle Glyph(BitmapSource mask, Brush fill, double glyph, double dx, double dy)
        {
            var brush = new ImageBrush(mask) { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();

            var rect = new Rectangle
            {
                Width = glyph,
                Height = glyph,
                Fill = fill,
                OpacityMask = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new TranslateTransform(dx, dy)
            };
            RenderOptions.SetBitmapScalingMode(rect, BitmapScalingMode.HighQuality);
            return rect;
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
