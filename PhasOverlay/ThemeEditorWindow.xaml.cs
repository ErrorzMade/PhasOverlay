using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PhasOverlay
{
    /// <summary>The theme editor. One Theme Colour makes a whole theme; Accent, Background, Text and Borders follow it until
    /// the user takes one over. The real overlay and every open window are the preview.</summary>
    public partial class ThemeEditorWindow : Window
    {
        public static ThemeEditorWindow? Instance { get; private set; }

        private const string DraftId = "custom:draft";
        private const int UndoLimit = 100;
        private const double UndoCoalesceMs = 600;
        private const int SavedLimit = 24, RecentLimit = 10;

        private static readonly (string Key, string Label)[] Rows =
        {
            ("seed", "Theme Colour"), ("accent", "Accent"), ("background", "Background"), ("text", "Text"), ("borders", "Borders")
        };

        private readonly MainWindow _overlay;
        private readonly ThemeDefinition? _editing;
        private ThemeDesign _d;
        private string _sel = "seed";
        private int _stop;
        private string _autoName;
        private bool _syncing, _dirty, _saved, _confirmDelete, _overwriteConfirmed;
        private double _h, _s, _v;

        private readonly Dictionary<string, RadioButton> _rows = new();
        private readonly List<(ThemeDesign Design, string Name)> _undo = new(), _redo = new();
        private (ThemeDesign Design, string Name) _committed;
        private DateTime _lastChange = DateTime.MinValue;
        private List<Color> _savedColours, _recentColours;

        private readonly DispatcherTimer _previewTimer, _overlayTimer, _noticeTimer, _pickTimer, _settleTimer;

        public static void Open(MainWindow overlay, ThemeDefinition? source, bool edit)
        {
            if (Instance != null)
            {
                Instance.Activate();
                return;
            }
            Instance = new ThemeEditorWindow(overlay, source, edit);
            Instance.Show();
        }

        private ThemeEditorWindow(MainWindow overlay, ThemeDefinition? source, bool edit)
        {
            InitializeComponent();
            _overlay = overlay;
            _editing = edit ? source : null;
            _d = source == null ? ThemeDesign.New() : ThemeDesign.FromTheme(source);
            _autoName = source == null ? "" : edit ? source.Name : source.Name + " Copy";

            _syncing = true;
            WindowTitle.Text = edit ? "Edit Theme" : "New Theme";
            NameBox.Text = _autoName;
            _syncing = false;
            BtnDelete.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;

            _savedColours = ReadColours("SavedColours");
            _recentColours = ReadColours("RecentColours");

            foreach (var (key, label) in Rows) ColourRows.Children.Add(BuildRow(key, label));
            _committed = Snapshot();

            // Background priority so a drag's own input and rendering always run first.
            _previewTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
            _previewTimer.Tick += (s, e) =>
            {
                _previewTimer.Stop();
                Preview();
            };
            // Keeps the real overlay's panels on screen while the editor has focus, so the theme is judged on the overlay itself.
            // Only while focused: an editor left open behind the game must not pin the overlay.
            _overlayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _overlayTimer.Tick += (s, e) =>
            {
                if (IsActive) _overlay.LastSettingsPreviewTime = DateTime.Now;
            };
            _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _noticeTimer.Tick += (s, e) =>
            {
                _noticeTimer.Stop();
                BtnExport.Content = "EXPORT";
                BtnCopy.Content = "";
            };
            _settleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            _settleTimer.Tick += (s, e) =>
            {
                _settleTimer.Stop();
                RenderAll();
            };
            _pickTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
            _pickTimer.Tick += PickTimer_Tick;

            SvArea.SizeChanged += (s, e) => DrawPicker();
            Handles.SizeChanged += (s, e) => DrawGradientEditor();
            WindowFit.Attach(this, () => _overlay.DisplayIndex);
            Loaded += (s, e) =>
            {
                Select("seed");
                Preview();
                _overlayTimer.Start();
            };
            Deactivated += (s, e) => StartFromPopup.IsOpen = false;
            Closed += (s, e) =>
            {
                Instance = null;
                _previewTimer.Stop();
                _overlayTimer.Stop();
                _noticeTimer.Stop();
                _settleTimer.Stop();
                if (_pickTimer.IsEnabled) EndPick();
                if (!_saved)
                {
                    try { ThemeService.EndPreview(); } catch { }
                }
            };
        }

        private ThemeFill? SelectedFill => _sel is "seed" or "text" ? null : _d.FillOf(_sel);

        private Color Current()
        {
            if (_sel == "seed") return _d.ThemeColour;
            if (_sel == "text") return _d.Text ?? _d.AutoText;
            var f = SelectedFill!;
            return f.IsGradient ? f.Stops![Math.Min(_stop, f.Stops.Count - 1)].C : f.C;
        }

        private void SetCurrent(Color c)
        {
            if (_sel == "seed") _d.SetThemeColour(c);
            else if (_sel == "text") _d.Text = c;
            else
            {
                var f = _d.Own(_sel);
                if (f.IsGradient) f.Stops![Math.Min(_stop, f.Stops.Count - 1)].C = c;
                else f.C = c;
            }
        }

        private void Select(string key)
        {
            if (_sel != key) _stop = 0;
            _sel = key;
            _rows[key].IsChecked = true;
            LoadHsv(Current());
            RenderAll();
        }

        private void LoadHsv(Color c)
        {
            ToHsv(c, out double h, out double s, out double v);
            // Greys and black have no hue of their own; keep the strip where it was.
            if (s > 0.01 && v > 0.01) _h = h;
            _s = s;
            _v = v;
        }

        private void RenderAll()
        {
            RenderRows();
            RenderEdit();
            DrawPicker();
            RenderSwatches();
            UpdateUndoButtons();
        }

        private RadioButton BuildRow(string key, string label)
        {
            bool seed = key == "seed";
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            double size = seed ? 34 : 28;
            var swatch = Swatch(size, size, seed ? 8 : 6);
            grid.Children.Add(swatch);

            var name = new TextBlock { Text = label, FontSize = seed ? 15 : 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);

            var value = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            value.SetResourceReference(TextBlock.ForegroundProperty, "B_FF888888");
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);

            var row = new RadioButton { GroupName = "Colour", Style = (Style)FindResource("ColourRow"), Content = grid, Tag = (swatch, value) };
            if (seed) row.Margin = new Thickness(-9, 0, -9, 10);
            row.Checked += (s, e) =>
            {
                if (_syncing || _sel == key) return;
                Select(key);
            };
            _rows[key] = row;
            return row;
        }

        /// <summary>A colour swatch with a faint ring in the text colour, so a colour close to the window's own still shows its edge.</summary>
        private Grid Swatch(double width, double height, double radius)
        {
            var g = new Grid { Width = width, Height = height };
            g.Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = (Brush)FindResource("Checker") });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(radius) });
            var ring = new Border { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), Opacity = 0.3 };
            ring.SetResourceReference(Border.BorderBrushProperty, "TextStrongBrush");
            g.Children.Add(ring);
            return g;
        }

        private static void Paint(Grid swatch, Brush brush) => ((Border)swatch.Children[1]).Background = brush;

        private void RenderRows()
        {
            foreach (var (key, _) in Rows)
            {
                var (swatch, value) = ((Grid, TextBlock))_rows[key].Tag;
                if (key == "seed")
                {
                    Paint(swatch, Solid(_d.ThemeColour));
                    value.Text = ColourMath.Hex(_d.ThemeColour);
                    continue;
                }
                if (key == "text")
                {
                    Paint(swatch, Solid(_d.TextColour));
                    value.Text = _d.Text == null ? "Auto" : ColourMath.Hex(_d.TextColour);
                    continue;
                }
                var f = _d.FillOf(key)!;
                Paint(swatch, FillBrush(f));
                value.Text = !_d.IsOwned(key) ? "Auto" : f.IsGradient ? $"{f.Stops!.Count} colours" : ColourMath.Hex(f.C);
            }
        }

        private void RenderHeader()
        {
            var f = SelectedFill;
            var c = Current();
            SelName.Text = Rows.First(r => r.Key == _sel).Label;
            string sub = ColourMath.Hex(c);
            if (f is { IsGradient: true }) sub = $"Colour {_stop + 1} of {f.Stops!.Count}  {sub}";
            if (_sel != "seed" && !_d.IsOwned(_sel)) sub += "  auto";
            SelSub.Text = sub;
            SelSwatch.Background = f != null ? FillBrush(f) : Solid(_sel == "text" ? _d.TextColour : c);
            BtnAuto.Visibility = _sel != "seed" && _d.IsOwned(_sel) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>What a drag changes, without rebuilding the swatch panels and handles; the rest catches up when it settles.</summary>
        private void RenderLight()
        {
            RenderRows();
            RenderHeader();
            DrawPicker();
            var f = SelectedFill;
            if (f is { IsGradient: true })
            {
                GradFill.Background = HorizontalBrush(f);
                if (Handles.Children.Count == f.Stops!.Count)
                    for (int i = 0; i < f.Stops.Count; i++)
                    {
                        var handle = (Border)Handles.Children[i];
                        handle.Background = Solid(f.Stops[i].C);
                        Canvas.SetLeft(handle, f.Stops[i].At / 100 * Handles.ActualWidth - 8);
                    }
                else DrawGradientEditor();
            }
            UpdateUndoButtons();
        }

        private void RenderEdit()
        {
            _syncing = true;
            var f = SelectedFill;
            RenderHeader();

            KindTrack.Visibility = f != null ? Visibility.Visible : Visibility.Collapsed;
            if (f != null)
            {
                KindSolid.IsChecked = !f.IsGradient;
                KindGradient.IsChecked = f.IsGradient;
            }
            SeedGradientRow.Visibility = _sel == "seed" ? Visibility.Visible : Visibility.Collapsed;
            SeedGradientOn.IsChecked = _d.SeedGradient;
            SeedGradientOff.IsChecked = !_d.SeedGradient;
            UnderlineRow.Visibility = _sel == "accent" ? Visibility.Visible : Visibility.Collapsed;
            UnderlineStripes.IsChecked = _d.Stripes;
            UnderlineFade.IsChecked = !_d.Stripes;

            GradientEditor.Visibility = f is { IsGradient: true } ? Visibility.Visible : Visibility.Collapsed;
            _syncing = false;
            DrawGradientEditor();
        }

        private void DrawGradientEditor()
        {
            var f = SelectedFill;
            Handles.Children.Clear();
            if (f is not { IsGradient: true }) return;

            _syncing = true;
            GradFill.Background = HorizontalBrush(f);
            AngleSlider.Value = f.Angle;
            AngleText.Text = $"{Math.Round(f.Angle)}°";
            AngleRotate.Angle = f.Angle - 90;
            BtnRemoveStop.IsEnabled = f.Stops!.Count > 2;
            BtnAddStop.IsEnabled = f.Stops.Count < ThemeDesign.MaxStops;
            _syncing = false;

            double width = Handles.ActualWidth;
            for (int i = 0; i < f.Stops.Count; i++)
            {
                int index = i;
                var stop = f.Stops[i];
                var handle = new Border
                {
                    Width = 16, Height = 18, CornerRadius = new CornerRadius(3, 3, 5, 5), Background = Solid(stop.C),
                    BorderThickness = new Thickness(index == _stop ? 2 : 1), Cursor = Cursors.SizeWE, ToolTip = ColourMath.Hex(stop.C)
                };
                if (index == _stop) handle.BorderBrush = Brushes.White;
                else handle.SetResourceReference(Border.BorderBrushProperty, "B_FF77777C");
                Canvas.SetLeft(handle, stop.At / 100 * width - 8);
                Canvas.SetTop(handle, 2);
                handle.MouseLeftButtonDown += (s, e) => StartHandleDrag(index, e);
                Handles.Children.Add(handle);
            }
        }

        private void DrawPicker()
        {
            var c = Current();
            SvHue.Background = Solid(FromHsv(_h, 1, 1));
            double w = SvArea.ActualWidth, h = SvArea.ActualHeight;
            Canvas.SetLeft(SvThumb, _s * w - SvThumb.Width / 2);
            Canvas.SetTop(SvThumb, (1 - _v) * h - SvThumb.Height / 2);
            SvThumb.Fill = Solid(c);
            Canvas.SetLeft(HueThumb, _h / 360 * HueArea.ActualWidth - HueThumb.Width / 2);
            HueThumb.Fill = Solid(FromHsv(_h, 1, 1));
            if (!HexBox.IsKeyboardFocused)
            {
                _syncing = true;
                HexBox.Text = ColourMath.Hex(c);
                _syncing = false;
            }
        }

        private void RenderSwatches()
        {
            var c = Current();
            Shades.Children.Clear();
            double l = ColourMath.Lightness(c), lo = 0.06, hi = 0.97, lc = Math.Clamp(l, lo, hi);
            // Steps share out the room left on each side, so a very dark or very light colour still gets three distinct shades.
            var targets = new double?[] { lo + (lc - lo) * 0.25, lo + (lc - lo) * 0.5, lo + (lc - lo) * 0.75, null, lc + (hi - lc) * 0.25, lc + (hi - lc) * 0.5, lc + (hi - lc) * 0.75 };
            foreach (var t in targets)
            {
                var shade = t == null ? c : ColourMath.WithLightness(c, t.Value);
                var cell = Chip(shade, 0, t == null);
                cell.Margin = new Thickness(0, 0, 3, 0);
                cell.Width = double.NaN;
                cell.Height = 30;
                Shades.Children.Add(cell);
            }
            FillChips(InThemeChips, _d.UsedColours(), false);
            FillChips(SavedChips, _savedColours, true);
            FillChips(RecentChips, _recentColours, false);
        }

        private void FillChips(WrapPanel panel, List<Color> colours, bool removable)
        {
            panel.Children.Clear();
            if (colours.Count == 0)
            {
                var empty = new TextBlock { Text = removable ? "Nothing saved yet" : "Nothing yet", FontSize = 12, Height = 26, Padding = new Thickness(0, 5, 0, 0) };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "B_FF55555A");
                panel.Children.Add(empty);
                return;
            }
            var current = Current();
            foreach (var colour in colours)
            {
                var chip = Chip(colour, 26, colour == current);
                chip.Margin = new Thickness(0, 0, 6, 6);
                if (removable)
                {
                    chip.ToolTip = ColourMath.Hex(colour) + "  (right-click to remove)";
                    chip.MouseRightButtonUp += (s, e) =>
                    {
                        _savedColours.Remove(colour);
                        WriteColours("SavedColours", _savedColours);
                        RenderSwatches();
                        e.Handled = true;
                    };
                }
                panel.Children.Add(chip);
            }
        }

        private Grid Chip(Color colour, double size, bool current)
        {
            var chip = Swatch(size, size, 5);
            Paint(chip, Solid(colour));
            chip.Cursor = Cursors.Hand;
            chip.ToolTip = ColourMath.Hex(colour);
            if (current)
            {
                var mark = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2) };
                mark.SetResourceReference(Border.BorderBrushProperty, "TextStrongBrush");
                chip.Children.Add(mark);
            }
            chip.MouseEnter += (s, e) => chip.Children[2].Opacity = 0.9;
            chip.MouseLeave += (s, e) => chip.Children[2].Opacity = 0.3;
            chip.MouseLeftButtonUp += (s, e) => Apply(colour, true);
            return chip;
        }

        private void Apply(Color c, bool commit)
        {
            SetCurrent(c);
            LoadHsv(c);
            if (commit) Remember(c);
            Changed(commit);
        }

        private void Remember(Color c)
        {
            _recentColours.Remove(c);
            _recentColours.Insert(0, c);
            if (_recentColours.Count > RecentLimit) _recentColours.RemoveRange(RecentLimit, _recentColours.Count - RecentLimit);
            WriteColours("RecentColours", _recentColours);
        }

        private void Auto_Click(object sender, RoutedEventArgs e)
        {
            _d.HandBack(_sel);
            _stop = 0;
            LoadHsv(Current());
            Changed(true);
        }

        private void Kind_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || SelectedFill == null) return;
            bool gradient = sender == KindGradient;
            if (SelectedFill.IsGradient == gradient) return;
            var f = _d.Own(_sel);
            if (gradient && f.Stops == null)
            {
                double l = ColourMath.Lightness(f.C);
                f.Stops = new() { new() { C = f.C, At = 0 }, new() { C = ColourMath.WithLightness(f.C, Math.Clamp(l + (l > 0.6 ? -0.18 : 0.18), 0.05, 0.97)), At = 100 } };
            }
            f.IsGradient = gradient;
            _stop = 0;
            LoadHsv(Current());
            Changed(true);
        }

        private void SeedGradient_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            _d.SeedGradient = sender == SeedGradientOn;
            Changed(true);
        }

        private void Underline_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            _d.Stripes = sender == UnderlineStripes;
            Changed(true);
        }

        private void StartHandleDrag(int index, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _stop = index;
            var f = _d.Own(_sel);
            LoadHsv(Current());
            RenderAll();
            var target = (Border)Handles.Children[index];
            target.CaptureMouse();
            target.MouseMove += (s, ev) =>
            {
                if (!target.IsMouseCaptured) return;
                double x = ev.GetPosition(Handles).X;
                f.Stops![index].At = Math.Round(Math.Clamp(x / Math.Max(1, Handles.ActualWidth), 0, 1) * 100);
                GradFill.Background = HorizontalBrush(f);
                Canvas.SetLeft(target, f.Stops[index].At / 100 * Handles.ActualWidth - 8);
                Changed(false, redraw: false);
            };
            target.MouseLeftButtonUp += (s, ev) =>
            {
                target.ReleaseMouseCapture();
                Changed(true);
            };
        }

        private void GradBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var current = SelectedFill;
            if (current is not { IsGradient: true } || current.Stops!.Count >= ThemeDesign.MaxStops) return;
            var f = _d.Own(_sel);
            double at = Math.Round(Math.Clamp(e.GetPosition(GradBar).X / Math.Max(1, GradBar.ActualWidth), 0, 1) * 100);
            var colour = f.Sample(at);
            f.Stops!.Add(new ThemeStop { C = colour, At = at });
            _stop = f.Stops.Count - 1;
            LoadHsv(colour);
            Remember(colour);
            Changed(true);
        }

        private void AddStop_Click(object sender, RoutedEventArgs e)
        {
            var f = _d.Own(_sel);
            var s = f.Sorted();
            double gap = -1, at = 50;
            for (int i = 0; i < s.Count - 1; i++)
                if (s[i + 1].At - s[i].At > gap)
                {
                    gap = s[i + 1].At - s[i].At;
                    at = Math.Round((s[i].At + s[i + 1].At) / 2);
                }
            f.Stops!.Add(new ThemeStop { C = f.Sample(at), At = at });
            _stop = f.Stops.Count - 1;
            LoadHsv(Current());
            Changed(true);
        }

        private void RemoveStop_Click(object sender, RoutedEventArgs e)
        {
            var f = _d.Own(_sel);
            if (f.Stops!.Count <= 2) return;
            f.Stops.RemoveAt(Math.Min(_stop, f.Stops.Count - 1));
            _stop = 0;
            LoadHsv(Current());
            Changed(true);
        }

        private void Reverse_Click(object sender, RoutedEventArgs e)
        {
            var f = _d.Own(_sel);
            foreach (var s in f.Stops!) s.At = 100 - s.At;
            Changed(true);
        }

        private void Angle_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncing || SelectedFill is not { IsGradient: true }) return;
            var f = _d.Own(_sel);
            f.Angle = Math.Round(e.NewValue);
            AngleText.Text = $"{f.Angle}°";
            AngleRotate.Angle = f.Angle - 90;
            Changed(false, redraw: false);
            RenderRows();
            SelSwatch.Background = FillBrush(f);
        }

        private void Angle_Committed(object sender, RoutedEventArgs e)
        {
            if (_dirty) Changed(true, redraw: false);
        }

        private void SvArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            SvArea.CaptureMouse();
            PickSv(e.GetPosition(SvArea));
        }

        private void SvArea_MouseMove(object sender, MouseEventArgs e)
        {
            if (SvArea.IsMouseCaptured) PickSv(e.GetPosition(SvArea));
        }

        private void PickSv(Point p)
        {
            _s = Math.Clamp(p.X / Math.Max(1, SvArea.ActualWidth), 0, 1);
            _v = Math.Clamp(1 - p.Y / Math.Max(1, SvArea.ActualHeight), 0, 1);
            SetCurrent(FromHsv(_h, _s, _v));
            Changed(false);
        }

        private void HueArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            HueArea.CaptureMouse();
            PickHue(e.GetPosition(HueArea));
        }

        private void HueArea_MouseMove(object sender, MouseEventArgs e)
        {
            if (HueArea.IsMouseCaptured) PickHue(e.GetPosition(HueArea));
        }

        private void PickHue(Point p)
        {
            _h = Math.Clamp(p.X / Math.Max(1, HueArea.ActualWidth), 0, 0.9999) * 360;
            SetCurrent(FromHsv(_h, _s, _v));
            Changed(false);
        }

        private void Drag_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var area = (UIElement)sender;
            if (!area.IsMouseCaptured) return;
            area.ReleaseMouseCapture();
            Remember(Current());
            Changed(true);
        }

        private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncing) return;
            string text = HexBox.Text.Trim();
            // Only a complete code is taken while typing, so "#12" does not flash a colour on the way to "#123456".
            bool complete = text.StartsWith("rgb", StringComparison.OrdinalIgnoreCase) ? text.EndsWith(")") : text.TrimStart('#').Length is 6 or 8;
            if (!complete || !ColourMath.TryParse(text, out var c)) return;
            SetCurrent(c);
            LoadHsv(c);
            Changed(false);
        }

        private void HexBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (ColourMath.TryParse(HexBox.Text, out var c) && c != Current()) Apply(c, true);
            else if (_dirty) Remember(Current());
            DrawPicker();
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(ColourMath.Hex(Current()));
                BtnCopy.Content = "";
                _noticeTimer.Stop();
                _noticeTimer.Start();
            }
            catch (ExternalException) { ShowError("Couldn't copy"); }
        }

        private void SaveSwatch_Click(object sender, RoutedEventArgs e)
        {
            var c = Current();
            _savedColours.Remove(c);
            _savedColours.Insert(0, c);
            if (_savedColours.Count > SavedLimit) _savedColours.RemoveRange(SavedLimit, _savedColours.Count - SavedLimit);
            WriteColours("SavedColours", _savedColours);
            RenderSwatches();
        }

        // The next click anywhere takes the colour under the cursor, Escape puts the old one back.

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint p);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

        private Color _beforePick;
        private bool _pickArmed;

        private void Pick_Click(object sender, RoutedEventArgs e)
        {
            if (_pickTimer.IsEnabled) return;
            _beforePick = Current();
            _pickArmed = false;
            BtnPick.Content = "";
            Mouse.OverrideCursor = Cursors.Cross;
            _pickTimer.Start();
        }

        private void PickTimer_Tick(object? sender, EventArgs e)
        {
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool escape = (GetAsyncKeyState(0x1B) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (escape)
            {
                EndPick();
                Apply(_beforePick, false);
                return;
            }
            if (!GetCursorPos(out var p)) return;
            IntPtr dc = GetDC(IntPtr.Zero);
            uint pixel = GetPixel(dc, p.X, p.Y);
            ReleaseDC(IntPtr.Zero, dc);
            if (pixel != 0xFFFFFFFF)
            {
                var c = Color.FromRgb((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
                if (c != Current())
                {
                    SetCurrent(c);
                    LoadHsv(c);
                    Changed(false);
                }
            }
            // The click that opened the picker is still held at first; the colour is taken on the next press.
            if (!down) _pickArmed = true;
            else if (_pickArmed)
            {
                EndPick();
                Remember(Current());
                Changed(true);
            }
        }

        private void EndPick()
        {
            _pickTimer.Stop();
            Mouse.OverrideCursor = null;
            BtnPick.Content = "";
        }

        private void StartFrom_Checked(object sender, RoutedEventArgs e)
        {
            BuildStartFrom();
            StartFromPopup.IsOpen = true;
        }

        private void StartFromPopup_Closed(object? sender, EventArgs e) => StartFromButton.IsChecked = false;

        /// <summary>Built-in themes, then event themes and custom themes; a group with nothing in it gets no heading.</summary>
        private void BuildStartFrom()
        {
            StartFromList.Children.Clear();
            var groups = new (string Title, Func<ThemeDefinition, bool> Fits)[]
            {
                ("BUILT IN", t => t.Group is "standard" or "pride"),
                ("EVENTS", t => t.Group == "events"),
                ("CUSTOM", t => t.Group == "custom")
            };
            foreach (var (title, fits) in groups)
            {
                var themes = ThemeService.Themes.Where(fits)
                    .OrderBy(t => t.Id == ThemeService.DefaultId ? 0 : 1)
                    .ThenBy(t => Array.IndexOf(ThemeService.GroupOrder, t.Group))
                    .ThenBy(t => t.Order).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (themes.Count == 0) continue;
                var header = new TextBlock { Text = title, Style = (Style)FindResource("FieldLabel"), Margin = new Thickness(8, StartFromList.Children.Count == 0 ? 4 : 12, 0, 4) };
                StartFromList.Children.Add(header);
                foreach (var theme in themes) StartFromList.Children.Add(StartFromItem(theme));
            }
        }

        private Button StartFromItem(ThemeDefinition theme)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = Swatch(14, 14, 7);
            Brush mark = theme.Stripe is { Length: > 1 } stripe
                ? Bands(stripe)
                : Solid(theme.Accent ?? ThemeDesign.DefaultAccent);
            Paint(dot, mark);
            dot.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(dot);
            row.Children.Add(new TextBlock { Text = theme.Name, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var item = new Button { Style = (Style)FindResource("MenuRow"), Content = row };
            item.Click += (s, e) =>
            {
                StartFromPopup.IsOpen = false;
                StartFrom(theme);
            };
            return item;
        }

        private void StartFrom(ThemeDefinition theme)
        {
            _d = ThemeDesign.FromTheme(theme);
            // The name follows the starting theme only while the user has not typed their own.
            if (_editing == null && (NameBox.Text.Trim() == _autoName || NameBox.Text.Trim().Length == 0))
            {
                _autoName = theme.Group == "custom" ? theme.Name : theme.Name + " Copy";
                _syncing = true;
                NameBox.Text = _autoName;
                _syncing = false;
            }
            _stop = 0;
            _sel = "seed";
            _rows["seed"].IsChecked = true;
            LoadHsv(Current());
            Changed(true);
        }

        private (ThemeDesign, string) Snapshot() => (_d.Clone(), NameBox.Text);

        private bool _burstOpen;

        /// <summary>Records a change for undo and queues the preview. A drag, a burst of typing or a run of picker moves is one
        /// step: it stays open until a committing change ends it or it goes quiet for <see cref="UndoCoalesceMs"/>.</summary>
        private void Changed(bool commit, bool redraw = true)
        {
            _dirty = true;
            ResetDeleteConfirm();
            ErrorText.Visibility = Visibility.Collapsed;
            var now = DateTime.UtcNow;
            var snap = Snapshot();
            if (!_burstOpen || (now - _lastChange).TotalMilliseconds > UndoCoalesceMs)
            {
                bool differs = snap.Item1.ToEditorJson() != _committed.Design.ToEditorJson() || snap.Item2 != _committed.Name;
                if (differs)
                {
                    _undo.Add(_committed);
                    if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
                    _redo.Clear();
                }
                // A step only opens once something changed, so a still first move cannot swallow the drag that follows.
                _burstOpen = differs && !commit;
            }
            else if (commit) _burstOpen = false;
            _committed = snap;
            _lastChange = now;
            if (!redraw) UpdateUndoButtons();
            else if (commit)
            {
                _settleTimer.Stop();
                RenderAll();
            }
            else
            {
                RenderLight();
                _settleTimer.Stop();
                _settleTimer.Start();
            }
            if (!_previewTimer.IsEnabled) _previewTimer.Start();
        }

        private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
        private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

        private void Undo()
        {
            if (_undo.Count == 0) return;
            _redo.Add(_committed);
            Restore(_undo[^1]);
            _undo.RemoveAt(_undo.Count - 1);
        }

        private void Redo()
        {
            if (_redo.Count == 0) return;
            _undo.Add(_committed);
            Restore(_redo[^1]);
            _redo.RemoveAt(_redo.Count - 1);
        }

        private void Restore((ThemeDesign Design, string Name) s)
        {
            _committed = (s.Design.Clone(), s.Name);
            _burstOpen = false;
            _d = s.Design.Clone();
            _syncing = true;
            NameBox.Text = s.Name;
            _syncing = false;
            var f = SelectedFill;
            if (f is not { IsGradient: true } || _stop >= f.Stops!.Count) _stop = 0;
            LoadHsv(Current());
            _dirty = true;
            RenderAll();
            if (!_previewTimer.IsEnabled) _previewTimer.Start();
        }

        private void UpdateUndoButtons()
        {
            BtnUndo.IsEnabled = _undo.Count > 0;
            BtnRedo.IsEnabled = _redo.Count > 0;
        }

        private string ThemeName => NameBox.Text.Trim() is { Length: > 0 } name ? name : "My Theme";

        private ThemeDefinition BuildTheme() => _d.ToTheme(_editing?.Id ?? DraftId, ThemeName, _editing?.FilePath);

        private void Preview()
        {
            ThemeService.Preview(BuildTheme());
            _overlay.LastSettingsPreviewTime = DateTime.Now;
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            NamePlaceholder.Visibility = NameBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_syncing || _previewTimer == null) return;
            Changed(false, redraw: false);
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import Theme", Filter = "PhasOverlay theme (*.json)|*.json" };
            if (dialog.ShowDialog(this) != true) return;
            ThemeDefinition? theme = null;
            try
            {
                if (new System.IO.FileInfo(dialog.FileName).Length <= ThemeService.ImportLimit)
                    theme = ThemeService.ReadThemeFile(System.IO.File.ReadAllText(dialog.FileName));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
            if (theme == null)
            {
                ShowError("Not a theme file");
                return;
            }
            _d = ThemeDesign.FromTheme(theme);
            if (_editing == null)
            {
                _autoName = theme.Name;
                _syncing = true;
                NameBox.Text = theme.Name;
                _syncing = false;
            }
            _stop = 0;
            _sel = "seed";
            _rows["seed"].IsChecked = true;
            LoadHsv(Current());
            Changed(true);
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            string downloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Theme",
                Filter = "PhasOverlay theme (*.json)|*.json",
                DefaultExt = ".json",
                FileName = ThemeService.FileNameFor(ThemeName),
                InitialDirectory = System.IO.Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                System.IO.File.WriteAllText(dialog.FileName, ThemeService.ToJson(BuildTheme()));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                ShowError("Couldn't save the file");
                return;
            }
            BtnExport.Content = "SAVED";
            _noticeTimer.Stop();
            _noticeTimer.Start();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (_editing != null && !_overwriteConfirmed && ThemeService.ChangedOnDisk(_editing))
            {
                ShowBar(ConflictBar);
                return;
            }
            _previewTimer.Stop();
            try
            {
                ThemeService.SaveCustom(BuildTheme(), _editing?.FilePath);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("Theme not saved", ex);
                ShowError("Couldn't save the theme");
                return;
            }
            _saved = true;
            Close();
        }

        private void KeepMine_Click(object sender, RoutedEventArgs e)
        {
            _overwriteConfirmed = true;
            ShowBar(FooterButtons);
            Save_Click(sender, e);
        }

        private void UseFile_Click(object sender, RoutedEventArgs e)
        {
            _previewTimer.Stop();
            _saved = true;
            ThemeService.EndPreview();
            ThemeService.ReloadFromDisk();
            Close();
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_editing == null) return;
            if (!_confirmDelete)
            {
                _confirmDelete = true;
                BtnDelete.Content = "CONFIRM DELETE";
                return;
            }
            _previewTimer.Stop();
            try
            {
                ThemeService.DeleteCustom(_editing);
            }
            catch (System.IO.IOException ex)
            {
                AppLog.Warn("Theme not deleted", ex);
                ShowError("Couldn't delete the theme");
                ResetDeleteConfirm();
                return;
            }
            _saved = true;
            Close();
        }

        private void ResetDeleteConfirm()
        {
            if (!_confirmDelete) return;
            _confirmDelete = false;
            BtnDelete.Content = "DELETE";
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void ShowBar(Grid bar)
        {
            FooterButtons.Visibility = bar == FooterButtons ? Visibility.Visible : Visibility.Collapsed;
            DiscardBar.Visibility = bar == DiscardBar ? Visibility.Visible : Visibility.Collapsed;
            ConflictBar.Visibility = bar == ConflictBar ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (!_dirty) Close();
            else ShowBar(DiscardBar);
        }

        private void KeepEditing_Click(object sender, RoutedEventArgs e) => ShowBar(FooterButtons);

        private void Discard_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool inText = Keyboard.FocusedElement is TextBox;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Escape)
            {
                if (_pickTimer.IsEnabled) return;
                if (StartFromPopup.IsOpen) StartFromPopup.IsOpen = false;
                else if (FooterButtons.Visibility != Visibility.Visible) ShowBar(FooterButtons);
                else Cancel_Click(sender, e);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && inText)
            {
                if (Keyboard.FocusedElement == HexBox && ColourMath.TryParse(HexBox.Text, out var c)) Apply(c, true);
                Keyboard.ClearFocus();
                FocusManager.SetFocusedElement(this, this);
                DrawPicker();
                e.Handled = true;
            }
            else if (ctrl && !inText && e.Key == Key.Z)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) Redo();
                else Undo();
                e.Handled = true;
            }
            else if (ctrl && !inText && e.Key == Key.Y)
            {
                Redo();
                e.Handled = true;
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }

        private static List<Color> ReadColours(string key)
        {
            var list = new List<Color>();
            foreach (var part in (ThemeService.ReadUiValue(key) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (ColourMath.TryParse(part, out var c) && !list.Contains(c)) list.Add(c);
            return list;
        }

        private static void WriteColours(string key, List<Color> colours) => ThemeService.WriteUiValue(key, string.Join(",", colours.Select(ColourMath.Hex)));

        private static SolidColorBrush Solid(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Brush HorizontalBrush(ThemeFill f)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            foreach (var s in f.Sorted()) b.GradientStops.Add(new GradientStop(s.C, s.At / 100));
            b.Freeze();
            return b;
        }

        private static Brush FillBrush(ThemeFill f)
        {
            if (!f.IsGradient) return Solid(f.C);
            double rad = f.Angle * Math.PI / 180, dx = Math.Sin(rad), dy = -Math.Cos(rad), half = (Math.Abs(dx) + Math.Abs(dy)) / 2;
            var b = new LinearGradientBrush { StartPoint = new Point(0.5 - dx * half, 0.5 - dy * half), EndPoint = new Point(0.5 + dx * half, 0.5 + dy * half) };
            foreach (var s in f.Sorted()) b.GradientStops.Add(new GradientStop(s.C, s.At / 100));
            b.Freeze();
            return b;
        }

        private static Brush Bands(Color[] colours)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < colours.Length; i++)
            {
                b.GradientStops.Add(new GradientStop(colours[i], (double)i / colours.Length));
                b.GradientStops.Add(new GradientStop(colours[i], (double)(i + 1) / colours.Length));
            }
            b.Freeze();
            return b;
        }

        private static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max;
            s = max == 0 ? 0 : d / max;
            if (d == 0) h = 0;
            else if (max == r) h = 60 * (((g - b) / d + 6) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }

        private static Color FromHsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            (double r, double g, double b) = h switch
            {
                < 60 => (c, x, 0.0),
                < 120 => (x, c, 0.0),
                < 180 => (0.0, c, x),
                < 240 => (0.0, x, c),
                < 300 => (x, 0.0, c),
                _ => (c, 0.0, x)
            };
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }
    }
}
