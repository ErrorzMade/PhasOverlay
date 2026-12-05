using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PhasOverlay
{
    public partial class SettingsWindow
    {
        private static readonly Color DefaultAccent = Color.FromRgb(0xB4, 0x55, 0xFF);
        private static readonly Color DefaultBackground = Color.FromRgb(0x11, 0x11, 0x12);

        private static readonly System.Collections.Generic.Dictionary<string, string> GroupTitles = new()
        {
            ["standard"] = "STANDARD", ["events"] = "EVENTS", ["pride"] = "PRIDE", ["custom"] = "CUSTOM"
        };

        private static Brush Frozen(Brush b)
        {
            b.Freeze();
            return b;
        }

        private static Brush AccentOf(ThemeDefinition theme) => Frozen(new SolidColorBrush(theme.Accent ?? DefaultAccent));

        private static Brush CardBackgroundOf(ThemeDefinition theme)
        {
            if (theme.Gradients.TryGetValue("windowBackground", out var stops)) return Frozen(StopsBrush(stops, false, true));
            return Frozen(new SolidColorBrush(theme.Neutrals.TryGetValue("background", out var c) ? c : DefaultBackground));
        }

        private static Brush StripeOf(ThemeDefinition theme)
        {
            if (theme.Stripe == null) return AccentOf(theme);
            return Frozen(StopsBrush(theme.Stripe, false, false, hard: true));
        }

        private static LinearGradientBrush StopsBrush(Color[] stops, bool vertical, bool diagonal, bool hard = false)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = diagonal ? new Point(1, 1) : vertical ? new Point(0, 1) : new Point(1, 0)
            };
            int n = stops.Length;
            for (int i = 0; i < n; i++)
            {
                if (hard)
                {
                    brush.GradientStops.Add(new GradientStop(stops[i], (double)i / n));
                    brush.GradientStops.Add(new GradientStop(stops[i], (double)(i + 1) / n));
                }
                else brush.GradientStops.Add(new GradientStop(stops[i], n == 1 ? 0 : (double)i / (n - 1)));
            }
            return brush;
        }

        private readonly System.Collections.Generic.Dictionary<string, RadioButton> _themeCards = new();
        private static readonly string[] PageGroupOrder = { "custom", "standard", "events", "pride" };
        private const string ClosedGroupsKey = "ThemeGroupsClosed";
        private System.Collections.Generic.HashSet<string>? _closedGroups;
        private Button? _importButton;

        private void BuildThemeCards()
        {
            ThemeGroupsPanel.Children.Clear();
            _themeCards.Clear();
            _closedGroups ??= new((ThemeService.ReadUiValue(ClosedGroupsKey) ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries));

            var groups = ThemeService.Themes.GroupBy(t => t.Group).ToDictionary(g => g.Key, g => g.ToList());
            // A closed Events group opens again for the next event.
            if (!groups.ContainsKey("events") && _closedGroups.Remove("events")) SaveClosedGroups();

            var order = PageGroupOrder.Concat(ThemeService.GroupOrder.Except(PageGroupOrder));
            foreach (var key in order)
            {
                var themes = groups.GetValueOrDefault(key) ?? new();
                if (themes.Count == 0 && key != "custom") continue;

                var cards = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 0, -4, 0) };
                foreach (var theme in themes)
                {
                    var card = BuildThemeCard(theme);
                    _themeCards[theme.Id] = card;
                    cards.Children.Add(card);
                }
                ThemeGroupsPanel.Children.Add(GroupHeader(key, themes.Count, cards));
                ThemeGroupsPanel.Children.Add(cards);
            }
        }

        // The scroll bar takes its width from the content, so the cards would move when it comes and goes.
        private void PageThemes_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            double right = 24;
            if (PageThemes.ComputedVerticalScrollBarVisibility == Visibility.Visible && PageThemes.Template.FindName("PART_VerticalScrollBar", PageThemes) is FrameworkElement bar)
                right -= double.IsNaN(bar.Width) ? bar.ActualWidth : bar.Width;
            if (PageThemes.Padding.Right != right) PageThemes.Padding = new Thickness(0, 0, right, 0);
        }

        private void SaveClosedGroups() => ThemeService.WriteUiValue(ClosedGroupsKey, string.Join(",", _closedGroups!.OrderBy(g => g)));

        private Grid GroupHeader(string key, int count, UniformGrid cards)
        {
            var header = new Grid { Margin = new Thickness(0, ThemeGroupsPanel.Children.Count == 0 ? 0 : 12, 0, 6), MinHeight = 26 };
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var chevron = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 9, Width = 16, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(chevron);
            var title = new TextBlock { Text = GroupTitles.GetValueOrDefault(key, key.ToUpperInvariant()), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            var number = new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            number.SetResourceReference(TextBlock.ForegroundProperty, "B_FF55555A");
            Grid.SetColumn(number, 2);
            row.Children.Add(number);
            var line = new Border { Height = 1, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Border.BackgroundProperty, "B_FF252528");
            Grid.SetColumn(line, 3);
            row.Children.Add(line);

            var toggle = new Button { Style = (Style)FindResource("GroupToggle"), Content = row };
            void Show()
            {
                bool open = !_closedGroups!.Contains(key);
                cards.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Text = open ? "\uE70D" : "\uE76C";
            }
            toggle.Click += (s, e) =>
            {
                if (!_closedGroups!.Remove(key)) _closedGroups.Add(key);
                SaveClosedGroups();
                Show();
            };
            Show();
            header.Children.Add(toggle);

            if (key == "custom")
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
                var folder = new Button { Content = "\uE838", FontFamily = new FontFamily("Segoe MDL2 Assets"), Style = (Style)FindResource("ModernButton"), Height = 26, Width = 32, FontSize = 12, ToolTip = "Open themes folder" };
                folder.Click += OpenThemesFolder_Click;
                _importButton = new Button { Content = "IMPORT", Style = (Style)FindResource("ModernButton"), Height = 26, Width = 90, FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
                _importButton.Click += ImportTheme_Click;
                var create = new Button { Content = "+ CREATE THEME", Style = (Style)FindResource("PrimaryActionButton"), Height = 26, FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
                create.Click += CreateTheme_Click;
                buttons.Children.Add(folder);
                buttons.Children.Add(_importButton);
                buttons.Children.Add(create);
                Grid.SetColumn(buttons, 1);
                header.Children.Add(buttons);
            }
            return header;
        }

        /// <summary>Keeps the selected card right when the theme changes from elsewhere.</summary>
        private void SyncThemePicker()
        {
            if (_themeCards.TryGetValue(ThemeService.Current.Id, out var card) && card.IsChecked != true) card.IsChecked = true;
        }

        private RadioButton BuildThemeCard(ThemeDefinition theme)
        {
            var accent = AccentOf(theme);

            var preview = new Grid { Height = 54 };
            preview.Children.Add(new Border { Background = CardBackgroundOf(theme), CornerRadius = new CornerRadius(5) });

            var timer = new StackPanel { Margin = new Thickness(10, 7, 0, 0) };
            timer.Children.Add(new TextBlock { Text = "HUNT", Foreground = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x92))), FontSize = 9, FontWeight = FontWeights.Bold });
            timer.Children.Add(new TextBlock { Text = "0:24", Foreground = accent, FontSize = 17, FontWeight = FontWeights.Bold });
            preview.Children.Add(timer);

            bool striped = theme.Stripe != null;
            preview.Children.Add(new Border
            {
                Height = 4,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = striped ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
                Width = striped ? double.NaN : 40,
                Margin = striped ? new Thickness(0) : new Thickness(10, 0, 0, 7),
                CornerRadius = striped ? new CornerRadius(0, 0, 5, 5) : new CornerRadius(2),
                Background = StripeOf(theme)
            });

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 5, 0)
            };
            actions.Children.Add(CardAction("\uE8C8", "Duplicate", () => OpenThemeEditor(theme, edit: false)));
            if (theme.FilePath != null) actions.Children.Add(CardAction("\uE70F", "Edit", () => OpenThemeEditor(theme, edit: true)));
            preview.Children.Add(actions);

            var content = new StackPanel();
            content.Children.Add(preview);
            var name = new TextBlock
            {
                Text = theme.Name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 7, 0, 1),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            content.Children.Add(name);

            var card = new RadioButton
            {
                GroupName = "Theme",
                Style = (Style)FindResource("ThemeCard"),
                Tag = accent,
                Content = content,
                IsChecked = theme.Id == ThemeService.Current.Id
            };
            // Shown on hover, on the current theme and while the keyboard is on the card, so Tab reaches them.
            void ShowActions() => actions.Visibility = card.IsMouseOver || card.IsChecked == true || card.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
            card.MouseEnter += (s, e) => ShowActions();
            card.MouseLeave += (s, e) => ShowActions();
            card.Unchecked += (s, e) => ShowActions();
            card.IsKeyboardFocusWithinChanged += (s, e) => ShowActions();
            ShowActions();
            card.Checked += (s, e) =>
            {
                if (!_isLoaded || theme.Id == ThemeService.Current.Id) return;
                if (ThemeService.IsPreviewing)
                {
                    card.IsChecked = false;
                    ThemeEditorWindow.Instance?.Activate();
                    return;
                }
                ThemeService.Apply(theme.Id);
            };
            card.Checked += (s, e) => ShowActions();
            return card;
        }

        private Button CardAction(string glyph, string tip, System.Action act)
        {
            var button = new Button { Style = (Style)FindResource("CardEditButton"), Content = glyph, ToolTip = tip, Margin = new Thickness(4, 0, 0, 0) };
            button.Click += (s, e) =>
            {
                e.Handled = true;
                act();
            };
            return button;
        }

        private void CreateTheme_Click(object sender, RoutedEventArgs e) => OpenThemeEditor(null, edit: false);

        private System.Windows.Threading.DispatcherTimer? _importNotice;

        private void ImportTheme_Click(object sender, RoutedEventArgs e)
        {
            if (ThemeEditorWindow.Instance != null)
            {
                ThemeEditorWindow.Instance.Activate();
                return;
            }
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Theme",
                Filter = "PhasOverlay theme (*.json)|*.json",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) != true) return;
            bool imported = false;
            foreach (var file in dialog.FileNames)
            {
                try
                {
                    if (new System.IO.FileInfo(file).Length > ThemeService.ImportLimit) continue;
                    if (ThemeService.ImportCustom(System.IO.File.ReadAllText(file)) != null) imported = true;
                }
                catch { }
            }
            if (imported) return;

            if (_importButton == null) return;
            _importButton.Content = "NOT A THEME";
            if (_importNotice == null)
            {
                _importNotice = new System.Windows.Threading.DispatcherTimer { Interval = System.TimeSpan.FromSeconds(1.8) };
                _importNotice.Tick += (s, e) =>
                {
                    _importNotice.Stop();
                    if (_importButton != null) _importButton.Content = "IMPORT";
                };
            }
            _importNotice.Stop();
            _importNotice.Start();
        }

        private void OpenThemesFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(ThemeService.CustomFolder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{ThemeService.CustomFolder}\"") { UseShellExecute = true });
            }
            catch { }
        }

        private void OpenThemeEditor(ThemeDefinition? theme, bool edit) => ThemeEditorWindow.Open(_overlay, theme, edit);
    }
}
