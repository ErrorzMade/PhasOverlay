using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;

namespace PhasOverlay
{
    public partial class SettingsWindow : Window
    {
        private MainWindow _overlay;
        private bool _isLoaded = false;

        private Button? _activeBindButton;

        public SettingsWindow(MainWindow overlay)
        {
            InitializeComponent();
            this.Topmost = true;

            _overlay = overlay;

            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            VersionLabel.Text = v != null ? $"v{v.Major}.{v.Minor}.{v.Build}" : "";

            BuildPositionSpots();
            PopulateDisplays();
            OpacitySlider.Value = _overlay.BgOpacity;
            ScaleSlider.Value = _overlay.OverlayScale.ScaleX;

            VolumeSlider.Value = _overlay.MasterVolume;
            ChkDiscord.IsChecked = _overlay.DiscordStatusEnabled;
            (PossessionIcons.Tinted ? RbIconsTinted : RbIconsSolid).IsChecked = true;
            ShowIconPreviews();

            UpdateVolumeLabel();
            UpdateSliderLabels();

            SyncModuleRows();

            RefreshBindVisuals();
            BuildThemeCards();
            ThemeService.ThemesReloaded += BuildThemeCards;
            ThemeService.Changed += SyncThemePicker;
            ThemeService.Changed += ShowIconPreviews;
#if PORTABLE
            NavUpdates.Content = "About";
            BtnCheckUpdates.Visibility = Visibility.Collapsed;
#else
            _overlay.UpdateStateChanged += RefreshUpdatesPage;
            this.Activated += (s, e) => RefreshUpdatesPage();
#endif
            this.Closed += (s, e) =>
            {
                ThemeService.ThemesReloaded -= BuildThemeCards;
                ThemeService.Changed -= SyncThemePicker;
                ThemeService.Changed -= ShowIconPreviews;
#if !PORTABLE
                _overlay.UpdateStateChanged -= RefreshUpdatesPage;
#endif
            };
            RefreshUpdatesPage();

            _isLoaded = true;

            WindowFit.Attach(this, () => _overlay.DisplayIndex);
        }

        private void MapIcons_Checked(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded) return;
            PossessionIcons.Tinted = RbIconsTinted.IsChecked == true;
        }

        private void ShowIconPreviews()
        {
            const double glyph = 18;
            string item = PossessionIcons.Items.FirstOrDefault(i => i.Equals("Ouija Board", System.StringComparison.OrdinalIgnoreCase))
                          ?? PossessionIcons.Items.FirstOrDefault() ?? "";
            foreach (var (image, tinted) in new[] { (ImgIconsSolid, false), (ImgIconsTinted, true) })
            {
                image.Source = PossessionIcons.For(item, glyph, tinted);
                image.Width = image.Height = PossessionIcons.Extent(glyph);
                image.Margin = PossessionIcons.Overhang(glyph, glyph);
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            }
        }

        /// <summary>Fills the display list. The row hides on a single-display machine.</summary>
        private void PopulateDisplays()
        {
            var displays = DisplayService.GetDisplays();

            CmbDisplay.Items.Clear();
            foreach (var d in displays)
                CmbDisplay.Items.Add(new ComboBoxItem { Content = d.Label });

            int idx = _overlay.DisplayIndex;
            if (idx < 0 || idx >= displays.Count) idx = DisplayService.PrimaryIndex();
            CmbDisplay.SelectedIndex = idx;

            foreach (var (combo, chosen) in new[] { (CmbEvidenceDisplay, _overlay.EvidenceDisplay), (CmbMapDisplay, _overlay.MapDisplay) })
            {
                combo.Items.Clear();
                combo.Items.Add(new ComboBoxItem { Content = "Same as Overlay" });
                foreach (var d in displays) combo.Items.Add(new ComboBoxItem { Content = d.Label });
                combo.SelectedIndex = chosen >= 0 && chosen < displays.Count ? chosen + 1 : 0;
            }

            DisplayRows.Visibility = displays.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void WindowDisplay_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded || _overlay == null) return;
            _overlay.EvidenceDisplay = CmbEvidenceDisplay.SelectedIndex - 1;
            _overlay.MapDisplay = CmbMapDisplay.SelectedIndex - 1;
            _overlay.ApplyWindowDisplays();
        }

        private void Display_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded || _overlay == null || CmbDisplay.SelectedIndex < 0) return;

            _overlay.ApplyDisplayChange(CmbDisplay.SelectedIndex);
            _overlay.ApplyWindowDisplays();
            _overlay.LastSettingsPreviewTime = DateTime.Now;
            _overlay.RefreshCompactModeVisuals(true);
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                this.DragMove();
            }
        }

        private void UpdateVolumeLabel()
        {
            if (VolumeValueLabel != null) VolumeValueLabel.Text = $"{Math.Round(VolumeSlider.Value * 100)}%";
        }

        private void UpdateSliderLabels()
        {
            if (ScaleValueLabel != null) ScaleValueLabel.Text = $"{Math.Round(ScaleSlider.Value * 100)}%";
            if (OpacityValueLabel != null) OpacityValueLabel.Text = $"{Math.Round(OpacitySlider.Value * 100)}%";
        }

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (MainHotkeysGrid == null || EvidenceHotkeysGrid == null) return;

            if (TabMain.IsChecked == true)
            {
                MainHotkeysGrid.Visibility = Visibility.Visible;
                EvidenceHotkeysGrid.Visibility = Visibility.Collapsed;
            }
            else
            {
                MainHotkeysGrid.Visibility = Visibility.Collapsed;
                EvidenceHotkeysGrid.Visibility = Visibility.Visible;
            }
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageGeneral == null) return;

            CancelBinding();
            if (sender == NavModules) SyncModuleRows();
            if (sender == NavUpdates) RefreshUpdatesPage();
            if (sender == NavTutorials) BuildTutorialsPage();

            PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageThemes.Visibility = NavThemes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageOverlay.Visibility = NavOverlay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageModules.Visibility = NavModules.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageHotkeys.Visibility = NavHotkeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageTutorials.Visibility = NavTutorials.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageUpdates.Visibility = NavUpdates.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CancelBinding()
        {
            if (_activeBindButton == null) return;
            _activeBindButton.Foreground = ThemeService.Brush("#CCCCCC");
            _activeBindButton = null;
            RefreshBindVisuals();
        }

        private void RefreshBindVisuals()
        {
            BtnBindSettings.Content = $"[ {FormatKeyName(_overlay.KeySettings)} ]  Settings";
            BtnBindEvidence.Content = $"[ {FormatKeyName(_overlay.KeyEvidence)} ]  Evidence Window";
            BtnBindMap.Content = $"[ {FormatKeyName(_overlay.KeyMap)} ]  Map Window";
            BtnBindMapHold.Content = $"[ {FormatKeyName(_overlay.KeyMapHold)} ]  Hold: Show Map";

            BtnBindClear.Content = $"[ {FormatKeyName(_overlay.KeyClear)} ]  Reset UI";

            BtnBindSmudge.Content = $"[ {FormatKeyName(_overlay.KeySmudge)} ]  Smudge";
            BtnBindCooldown.Content = $"[ {FormatKeyName(_overlay.KeyCooldown)} ]  Cooldown";

            BtnBindHunt.Content = $"[ {FormatKeyName(_overlay.KeyHunt)} ]  Hunt";
            BtnBindObambo.Content = $"[ {FormatKeyName(_overlay.KeyObambo)} ]  Obambo";

            BtnBindSpeedReset.Content = $"[ {FormatKeyName(_overlay.KeySpeedReset)} ]  Reset Speed";
            BtnBindBloodMoon.Content = $"[ {FormatKeyName(_overlay.KeyBloodMoon)} ]  Blood Moon";

            BtnBindCursedHunt.Content = $"[ {FormatKeyName(_overlay.KeyCursedHunt)} ]  Cursed Hunt";
            BtnBindSpeedTap.Content = $"[ {FormatKeyName(_overlay.KeySpeedTap)} ]  Tap Speed";

            BtnBindToggleEv.Content = $"[ {FormatKeyName(_overlay.KeyToggleEv)} ]  Toggle Ev Overlay";

            BtnBindEv1.Content = $"[ {FormatKeyName(_overlay.KeyEv1)} ]  EMF Level 5";
            BtnBindEv2.Content = $"[ {FormatKeyName(_overlay.KeyEv2)} ]  D.O.T.S Projector";
            BtnBindEv3.Content = $"[ {FormatKeyName(_overlay.KeyEv3)} ]  Ultraviolet";
            BtnBindEv4.Content = $"[ {FormatKeyName(_overlay.KeyEv4)} ]  Freezing Temps";
            BtnBindEv5.Content = $"[ {FormatKeyName(_overlay.KeyEv5)} ]  Ghost Orb";
            BtnBindEv6.Content = $"[ {FormatKeyName(_overlay.KeyEv6)} ]  Ghost Writing";
            BtnBindEv7.Content = $"[ {FormatKeyName(_overlay.KeyEv7)} ]  Spirit Box";
        }

        private string FormatKeyName(int vKeyRaw) => MainWindow.FormatKeyName(vKeyRaw);
        private void Bind_Click(object sender, RoutedEventArgs e)
        {
            if (_activeBindButton != null) RefreshBindVisuals();

            _activeBindButton = (Button)sender;
            _activeBindButton.Content = "[ PRESS ANY KEY ]";
            _activeBindButton.Foreground = ThemeService.Brush("#FF5555");
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_activeBindButton == null) return;

            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                _activeBindButton.Foreground = ThemeService.Brush("#CCCCCC");
                _activeBindButton = null;
                RefreshBindVisuals();
                return;
            }

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            // Wait for a real key. A lone modifier press is ignored so the user can hold Shift.
            if (key == Key.LeftShift || key == Key.RightShift || key == Key.LeftCtrl || key == Key.RightCtrl
                || key == Key.LeftAlt || key == Key.RightAlt || key == Key.System)
                return;

            int newVkCode = KeyInterop.VirtualKeyFromKey(key);
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) newVkCode |= MainWindow.ShiftFlag;

            string bindTarget = _activeBindButton.Tag.ToString()!;

            if (_overlay != null)
            {
                _overlay.SyncKeybind(bindTarget, newVkCode);
            }

            _activeBindButton.Foreground = ThemeService.Brush("#CCCCCC");
            _activeBindButton = null;
            RefreshBindVisuals();
        }

        private void ResetBinds_Click(object sender, RoutedEventArgs e)
        {
            if (_overlay != null)
            {
                if (_activeBindButton != null)
                {
                    _activeBindButton.Foreground = ThemeService.Brush("#CCCCCC");
                    _activeBindButton = null;
                }

                _overlay.ResetKeybinds();
                RefreshBindVisuals();
            }
        }

        private void PreviewUpdate_Trigger(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded || _overlay == null) return;

            _overlay.LastSettingsPreviewTime = DateTime.Now;

            _overlay.BgOpacity = OpacitySlider.Value;
            _overlay.OverlayScale.ScaleX = ScaleSlider.Value;
            _overlay.OverlayScale.ScaleY = ScaleSlider.Value;

            UpdateSliderLabels();
            _overlay.RefreshCompactModeVisuals(true);
        }

        // Rows answer Checked, not Click, since arrow keys change a radio group without clicking it.
        private bool _syncingRows;

        // A null segment is a mode the row does not offer.
        private record ModeRow(ModuleId Id, RadioButton? Off, RadioButton? Auto, RadioButton Always);

        private ModeRow[]? _rows;

        private ModeRow[] Rows => _rows ??= new[]
        {
            new ModeRow(ModuleId.Smudge, RbSmudgeOff, RbSmudgeAuto, RbSmudgeAlways),
            new ModeRow(ModuleId.Cooldown, RbCooldownOff, RbCooldownAuto, RbCooldownAlways),
            new ModeRow(ModuleId.Hunt, RbHuntOff, RbHuntAuto, RbHuntAlways),
            new ModeRow(ModuleId.Obambo, RbObamboOff, RbObamboAuto, RbObamboAlways),
            new ModeRow(ModuleId.SpeedTap, RbSpeedOff, RbSpeedAuto, RbSpeedAlways),
            new ModeRow(ModuleId.BloodMoon, null, RbBloodMoonAuto, RbBloodMoonAlways),
            new ModeRow(ModuleId.Cursed, null, RbCursedAuto, RbCursedAlways),
            new ModeRow(ModuleId.Evidence, RbEvidenceOff, null, RbEvidenceAlways),
            new ModeRow(ModuleId.Ghosts, RbGhostsOff, null, RbGhostsAlways)
        };

        private void SyncModuleRows()
        {
            _syncingRows = true;
            foreach (var row in Rows)
            {
                var mode = _overlay.ModeOf(row.Id);
                if (row.Off != null) row.Off.IsChecked = mode == ModuleMode.Off;
                if (row.Auto != null) row.Auto.IsChecked = mode == ModuleMode.Auto;

                // A mode this row cannot show lands on Always rather than leaving the row blank.
                row.Always.IsChecked = mode == ModuleMode.Always
                                       || (row.Off?.IsChecked != true && row.Auto?.IsChecked != true);
            }
            _syncingRows = false;
        }

        private ModuleMode[] ReadModuleRows()
        {
            var modes = new ModuleMode[Rows.Length];
            foreach (var row in Rows)
            {
                modes[(int)row.Id] = row.Off?.IsChecked == true ? ModuleMode.Off
                    : row.Auto?.IsChecked == true ? ModuleMode.Auto
                    : ModuleMode.Always;
            }
            return modes;
        }

        private void ModuleMode_Checked(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded || _syncingRows || _overlay == null) return;

            // Deliberately not the whole-overlay preview: only the row just changed flashes up.
            ModuleId? changed = null;
            foreach (var row in Rows)
            {
                if (ReferenceEquals(sender, row.Off) || ReferenceEquals(sender, row.Auto) || ReferenceEquals(sender, row.Always))
                {
                    changed = row.Id;
                    break;
                }
            }

            _overlay.ApplyModuleModes(ReadModuleRows(), changed);
        }

        private void ModulePreset_Click(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded || _overlay == null) return;

            var mode = (sender as FrameworkElement)?.Tag as string == "Always" ? ModuleMode.Always : ModuleMode.Auto;

            _overlay.LastSettingsPreviewTime = DateTime.Now;
            _overlay.ApplyModulePreset(mode);
            SyncModuleRows();
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isLoaded || _overlay == null) return;
            _overlay.MasterVolume = VolumeSlider.Value;
            UpdateVolumeLabel();
        }

        private void RefreshUpdatesPage()
        {
#if !PORTABLE
            var state = _overlay.UpdateState;
            UpdateStatusLabel.Text = state switch
            {
                AppUpdateState.Checking => "Checking for updates",
                AppUpdateState.UpToDate => "Up to date",
                AppUpdateState.Available => $"{_overlay.AvailableUpdate} is available",
                AppUpdateState.Failed => "Couldn't check for updates",
                _ => ""
            };
            UpdateStatusLabel.Visibility = UpdateStatusLabel.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            BtnCheckUpdates.IsEnabled = state != AppUpdateState.Checking;

            var skipped = UpdateService.GetSkippedVersion();
            bool showSkipped = skipped != null && skipped > UpdateService.CurrentVersion;
            SkippedVersionRun.Text = showSkipped ? $"v{skipped!.Major}.{skipped.Minor}.{skipped.Build}" : "";
            SkippedRow.Visibility = showSkipped ? Visibility.Visible : Visibility.Collapsed;
#endif
        }

#if PORTABLE
        private void CheckUpdates_Click(object sender, RoutedEventArgs e) { }
        private void UndoSkip_Click(object sender, RoutedEventArgs e) { }
#else
        private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            await _overlay.CheckForUpdatesNowAsync();
            RefreshUpdatesPage();
        }

        private void UndoSkip_Click(object sender, RoutedEventArgs e)
        {
            UpdateService.ClearSkippedVersion();
            RefreshUpdatesPage();
        }
#endif

        private void Discord_Click(object sender, RoutedEventArgs e)
        {
            _overlay.SetDiscordStatus(ChkDiscord.IsChecked == true);
        }

        private void TestAudio_Click(object sender, RoutedEventArgs e)
        {
            if (_overlay != null)
            {
                _overlay.TestAudio();
            }
        }

        private void SaveSettingsData()
        {
            // Match settings come from the overlay. While linked the room owns them.
            int finalDurIdx = _overlay.ResolveHuntTier();
            int diffIdx = _overlay.DifficultyIndex;
            int customDurIdx = _overlay.CustomDurationIndex;
            int mapIdx = _overlay.MapSizeIndex;
            int speedIdx = MainWindow.SpeedMultiplierToIndex(_overlay.SpeedMultiplierSetting);

            string[] lines = {
                "[Game Settings]",
                "SettingsVersion=2",
                $"MapSize={mapIdx}",
                $"Difficulty={diffIdx}",
                $"CustomDuration={customDurIdx}",
                $"HuntDuration={finalDurIdx}",
                $"GhostSpeed={speedIdx}",
                $"EvidenceLimit={_overlay.EvidenceLimit}",
                "",
                "[Overlay Display]",
                $"Position={_overlay.OverlayPosition}",
                $"EvidenceSpot={_overlay.EvidencePosition}",
                $"Display={(CmbDisplay.SelectedIndex >= 0 ? CmbDisplay.SelectedIndex : DisplayService.PrimaryIndex())}",
                $"EvidenceDisplay={_overlay.EvidenceDisplay}",
                $"MapDisplay={_overlay.MapDisplay}",
                $"Opacity={SettingsFile.Number(OpacitySlider.Value)}",
                $"Scale={SettingsFile.Number(ScaleSlider.Value)}",
                $"ModuleModes={_overlay.ModuleModesString()}",
                "",
                "[Audio]",
                $"Volume={SettingsFile.Number(VolumeSlider.Value)}",
                "",
                "[Keybinds]",
                $"KeySmudge={_overlay.KeySmudge}",
                $"KeyCooldown={_overlay.KeyCooldown}",
                $"KeyHunt={_overlay.KeyHunt}",
                $"KeyObambo={_overlay.KeyObambo}",
                $"KeySpeedReset={_overlay.KeySpeedReset}",
                $"KeyBloodMoon={_overlay.KeyBloodMoon}",
                $"KeyCursedHunt={_overlay.KeyCursedHunt}",
                $"KeySpeedTap={_overlay.KeySpeedTap}",
                $"KeySettings={_overlay.KeySettings}",
                $"KeyEvidence={_overlay.KeyEvidence}",
                $"KeyClear={_overlay.KeyClear}",
                $"KeyToggleEv={_overlay.KeyToggleEv}",
                $"KeyMap={_overlay.KeyMap}",
                $"KeyMapHold={_overlay.KeyMapHold}",
                $"KeyEv1={_overlay.KeyEv1}",
                $"KeyEv2={_overlay.KeyEv2}",
                $"KeyEv3={_overlay.KeyEv3}",
                $"KeyEv4={_overlay.KeyEv4}",
                $"KeyEv5={_overlay.KeyEv5}",
                $"KeyEv6={_overlay.KeyEv6}",
                $"KeyEv7={_overlay.KeyEv7}"
            };

            SettingsFile.Write(lines);
        }

        // The Settings hotkey closes this window without either button, so saving also runs on close.
        private bool _saved;

        private void SaveOnce()
        {
            if (_saved) return;
            _saved = true;
            try { SaveSettingsData(); } catch (Exception ex) { AppLog.Error("Saving settings failed", ex); }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            SaveOnce();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            SaveOnce();

            this.Close();
        }

        private void CloseOverlay_Click(object sender, RoutedEventArgs e)
        {
            SaveOnce();
            Application.Current.Shutdown();
        }

        internal void SaveBeforeAppExit()
        {
            SaveOnce();
        }
    }
}
