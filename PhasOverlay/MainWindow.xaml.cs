using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace PhasOverlay
{
    public partial class MainWindow : Window
    {
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("winmm.dll")]
        private static extern long mciSendString(string command, string? returnValue, int returnLength, IntPtr winHandle);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint lpPoint);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct CursorInfo { public int Size; public int Flags; public IntPtr Handle; public NativePoint Position; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(ref CursorInfo info);

        /// <summary>False while a game hides the cursor (mouse look), so nothing follows a cursor the player cannot see.</summary>
        private static bool CursorVisible()
        {
            var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            return GetCursorInfo(ref info) && (info.Flags & 1) != 0 && info.Handle != IntPtr.Zero;
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x20;

        private const double TimersHoverOpacity = 0.25;
        private bool _timersHovered = false;

        private IntPtr _hwnd = IntPtr.Zero;
        private bool _clickThrough = false;

        private DispatcherTimer _gameLoop;
        private NotificationWindow _notifWin;

        private uint _phasmoProcessId = 0;
        // The last foreground window found not to be the game, so a background app costs one lookup, not 20 a second.
        private IntPtr _lastOtherForeground;
        private uint _lastOtherProcessId;

        private bool _k1Last = false, _k2Last = false, _k3Last = false;
        private bool _k4Last = false, _k5Last = false, _k6Last = false, _k7Last = false;
        private bool _spaceLast = false, _homeLast = false;

        private bool _kEvidenceLast = false, _kClearLast = false;
        private bool _kToggleEvLast = false, _kMapLast = false;
        private bool _kMapHoldLast, _mapHoldArmed, _mapHoldShown, _mapHoldTap;
        private bool _kLeftLast, _kRightLast, _kUpLast, _kDownLast;
        private DateTime _mapHoldStart;
        private const double MapTapMaxMs = 250;

        private bool _kEv1Last = false, _kEv2Last = false, _kEv3Last = false;
        private bool _kEv4Last = false, _kEv5Last = false, _kEv6Last = false, _kEv7Last = false;

        public double BaseHuntDuration = 30.0;
        public bool IsCursedHunt = false;
        public bool IsBloodMoonActive = false;

        public double MasterVolume = 1.0;
        public int EvidenceLimit = 3;

        public int DifficultyIndex = 1;   // 0 Amateur .. 4 Insanity, 5 Weekly, 6 Custom
        public int MapSizeIndex = 0;      // 0 Small, 1 Medium, 2 Large
        public int CustomDurationIndex = 1; // 0 Low, 1 Med, 2 High (only used when Custom)

        public const int DiffWeekly = 5;
        public const int DiffCustom = 6;

        /// <summary>Evidence the game gives on a preset difficulty, or null where it is not fixed by the
        /// preset (Weekly brings its own, Custom is free).</summary>
        public static int? PresetEvidence(int difficulty) => difficulty switch
        {
            0 or 1 or 2 => 3,
            3 => 2,
            4 => 1,
            _ => null
        };

        public void ApplyPresetEvidence()
        {
            if (PresetEvidence(DifficultyIndex) is int given) EvidenceLimit = given;
        }

        public readonly CustomDifficulties Customs = new(Path.Combine(SettingsFile.Folder, "difficulties.json"));
        public CustomValues CurrentCustomValues => new(EvidenceLimit, CustomDurationIndex, SpeedMultiplierToIndex(SpeedMultiplierSetting));

        // Non-null only while DifficultyIndex == DiffWeekly.
        public WeeklyEntry? ActiveWeekly = null;

        // [durationTier, mapSize] in seconds, the game's values.
        private static readonly double[,] HuntTimes = {
            { 15.0, 30.0, 40.0 },
            { 20.0, 40.0, 50.0 },
            { 30.0, 50.0, 60.0 }
        };

        /// <summary>Resolves the Low/Med/High duration tier (0/1/2) from difficulty + custom.</summary>
        public int ResolveHuntTier()
        {
            if (DifficultyIndex == 0) return 0;                       // Amateur -> Low
            if (DifficultyIndex == 1) return 1;                       // Intermediate -> Med
            if (DifficultyIndex >= 2 && DifficultyIndex <= 4) return 2; // Prof/Nightmare/Insanity -> High
            if (DifficultyIndex == DiffWeekly) return _authoritativeWeeklyHuntTier ?? ActiveWeekly?.HuntTier ?? 2;
            if (DifficultyIndex == DiffCustom) return Math.Clamp(CustomDurationIndex, 0, 2);
            return 1;
        }

        public void RecomputeHuntDuration()
        {
            int map = Math.Clamp(MapSizeIndex, 0, 2);
            BaseHuntDuration = HuntTimes[ResolveHuntTier(), map];
        }

        public void ApplyWeekly(WeeklyEntry w)
        {
            _authoritativeWeeklyHuntTier = null;
            ActiveWeekly = w;
            DifficultyIndex = DiffWeekly;
            MapSizeIndex = w.MapSizeIndex;
            SpeedMultiplierSetting = w.GhostSpeed;
            EvidenceLimit = w.EvidenceGiven;
            RecomputeHuntDuration();
        }

        public void NotifyMatchSettingsChanged() => _evidenceWin?.SyncMatchControls();

        public event Action<WeeklyUpdateResult>? WeeklyDataStateChanged;

        public int OverlayPosition = 1;
        /// <summary>Spot of the evidence panel, numbered like the timers': 0 Top Left, 1 Top Centre, 2 Top Right.</summary>
        public int EvidencePosition = 2;
        public bool IsOverlayEvHidden = false;

        public DateTime LastSettingsPreviewTime = DateTime.MinValue;
        public bool IsTutorialActive = false;

        // Lets the map hold key through during onboarding's hold-the-map lesson.
        public bool TutorialMapHold;
        public bool TutorialShowsGhosts;
        public bool TutorialShowsEvidence;
        private bool _mapDemo;
        private (string Map, string Version) _mapDemoSelection = ("", "");

        public readonly ModuleMode[] ModuleModes =
        {
            ModuleMode.Auto, ModuleMode.Auto, ModuleMode.Auto, ModuleMode.Auto, ModuleMode.Auto,
            ModuleMode.Auto, ModuleMode.Auto, ModuleMode.Always, ModuleMode.Always
        };

        private readonly DateTime[] _modulePreview = new DateTime[9];
        private const double ModulePreviewSeconds = 2.0;

        public ModuleMode ModeOf(ModuleId id) => ModuleModes[(int)id];

        /// <summary>False only when the module is switched off entirely.</summary>
        public bool IsModuleOn(ModuleId id) => ModuleModes[(int)id] != ModuleMode.Off;

        // Set in a binding's high bits to mean "Shift also required".
        public const int ShiftFlag = 0x10000;

        public int KeySmudge = 0x70;      // F1
        public int KeyCooldown = 0x71;    // F2
        public int KeyHunt = 0x72;        // F3
        public int KeyObambo = 0x73;      // F4
        public int KeySpeedReset = 0x74;  // F5
        public int KeyBloodMoon = 0x75;   // F6
        public int KeyCursedHunt = 0x76;  // F7
        public int KeySpeedTap = 0x20;    // Space
        public int KeySettings = 0x24;    // Home

        public int KeyEvidence = 0x4F;    // O
        public int KeyClear = 0x30;       // 0
        public int KeyToggleEv = 0xC0;    // ` (Tilde/Backtick key)
        public int KeyMap = 0x4D;         // M
        public int KeyMapHold = 0x4D;     // M, held

        public int KeyEv1 = 0x70 | ShiftFlag;  // Shift + F1
        public int KeyEv2 = 0x71 | ShiftFlag;  // Shift + F2
        public int KeyEv3 = 0x72 | ShiftFlag;  // Shift + F3
        public int KeyEv4 = 0x73 | ShiftFlag;  // Shift + F4
        public int KeyEv5 = 0x74 | ShiftFlag;  // Shift + F5
        public int KeyEv6 = 0x75 | ShiftFlag;  // Shift + F6
        public int KeyEv7 = 0x76 | ShiftFlag;  // Shift + F7

        private DateTime _huntEndTime;
        private bool _isHuntActive = false;
        private int _huntTick = 0;
        private bool _huntWarned = false;

        private DateTime _cooldownEndTime;
        private bool _isCooldownActive = false;
        private int _cooldownTick = 0;
        private bool _cdDemonWarned = false, _cdDemonAlert = false;
        private bool _cdStandardWarned = false;

        private DateTime _smudgeEndTime;
        private bool _isSmudgeActive = false;
        private bool _smudgeDemon = false, _warnedDemon = false;
        private bool _smudgeStandard = false, _warnedStandard = false;
        private bool _smudgeSpirit = false, _warnedSpirit = false;
        private int _smudgeTick = 0;

        private DateTime _obamboStartTime;
        private DateTime _obamboNextTargetTime;
        private bool _isObamboActive = false;
        private bool _obamboIsFast = false;

        private List<DateTime> _recentTaps = new List<DateTime>();

        private double _speedMultiplierSetting = 1.0;
        public double SpeedMultiplierSetting
        {
            get { return _speedMultiplierSetting; }
            set
            {
                _speedMultiplierSetting = value;
                UpdateSpeedDisplay();
            }
        }

        private SettingsWindow? _settingsWin;
#if !PORTABLE
        private UpdateWindow? _updateWin;
#endif
        private bool _wasFirstRun;

        // Which monitor the overlay lives on. Out-of-range values fall back to primary, so a
        // config written on a two-monitor setup still works after one is unplugged.
        public int DisplayIndex = DisplayService.PrimaryIndex();
        /// <summary>Where the Evidence and Maps windows open; -1 is the overlay's display. The held map always uses the overlay's.</summary>
        public int EvidenceDisplay = -1, MapDisplay = -1;
        public int EvidenceDisplayIndex => ResolveDisplay(EvidenceDisplay);
        public int MapDisplayIndex => ResolveDisplay(MapDisplay);
        private int ResolveDisplay(int chosen) => chosen >= 0 && chosen < DisplayService.GetDisplays().Count ? chosen : DisplayIndex;
        private EvidenceWindow _evidenceWin = null!;
        private MapWindow? _mapWin;
        private MapOverlayWindow? _mapOverlay;

        // Parsed key by key so one malformed value cannot abort the whole load.
        private static int ReadInt(Dictionary<string, string> d, string key, int fallback)
        {
            return d.TryGetValue(key, out var s) && int.TryParse(s, out var v) ? v : fallback;
        }

        private static double ReadDouble(Dictionary<string, string> d, string key, double fallback)
        {
            if (!d.TryGetValue(key, out var s)) return fallback;
            return SettingsFile.TryReadNumber(s, out var value) && double.IsFinite(value) ? value : fallback;
        }

        private static System.Windows.Media.Brush GetBrush(string hex) => ThemeService.Brush(hex);

        private System.Windows.Media.Brush BgBrush => TopCenterBorder.Background;

        private void ApplyThemePanels()
        {
            var panel = ThemeService.OverlayPanelBrush();
            panel.Opacity = TopCenterBorder.Background.Opacity;
            TopCenterBorder.Background = panel;
            _ghostCardBrush.Color = ThemeService.MapColor("#FF1C1C1F");
            _ghostTagBrush.Color = ThemeService.MapColor("#FF2A2A2E");
        }

        // Below this the evidence panel's cards and dim text lose their backing and read as broken.
        private const double MinBgOpacity = 0.3;
        private const double DefaultBgOpacity = 0.8;

        private readonly SolidColorBrush _ghostCardBrush = new(Color.FromRgb(0x1C, 0x1C, 0x1F));
        private readonly SolidColorBrush _ghostTagBrush = new(Color.FromRgb(0x2A, 0x2A, 0x2E));
        private double _bgLevel = DefaultBgOpacity;

        /// <summary>
        /// The opacity setting as the user sees it, 0 to 1. At or above the default it is the real
        /// opacity; below it the range 0 to the default is squeezed into the floor to the default.
        /// </summary>
        public double BgOpacity
        {
            get => _bgLevel;
            set
            {
                _bgLevel = Math.Clamp(value, 0.0, 1.0);
                double real = _bgLevel >= DefaultBgOpacity
                    ? _bgLevel
                    : MinBgOpacity + _bgLevel * (DefaultBgOpacity - MinBgOpacity) / DefaultBgOpacity;
                BgBrush.Opacity = real;
                _ghostCardBrush.Opacity = _ghostTagBrush.Opacity = Math.Min(1.0, real / DefaultBgOpacity);
            }
        }

        private static readonly IEasingFunction EaseOutQuart = FreezeEase(EasingMode.EaseOut);
        private static readonly IEasingFunction EaseInQuart = FreezeEase(EasingMode.EaseIn);
        private static IEasingFunction FreezeEase(EasingMode mode)
        {
            QuarticEase ease = new QuarticEase { EasingMode = mode };
            ease.Freeze();
            return ease;
        }

        public MainWindow()
        {
            InitializeComponent();
            ApplyThemePanels();
            ThemeService.Changed += ApplyThemePanels;
            LoadSettings();
            ((App)Application.Current).InitializeTray(this);

            _evidenceWin = new EvidenceWindow(this);
            SyncEvidenceUI();
            InitializeLink();

            this.SizeChanged += (s, e) => UpdateWindowPosition();

            _notifWin = new NotificationWindow();
            _notifWin.DisplayIndex = DisplayIndex;
            _notifWin.Show();

            _gameLoop = new DispatcherTimer();
            _gameLoop.Interval = TimeSpan.FromMilliseconds(50);
            _gameLoop.Tick += GameLoop_Tick;
            _gameLoop.Start();

            ((App)Application.Current).InitializeWeeklyRefresh(this);
            _ = StartupChecksAsync();

#if !PORTABLE
            _ = MapDataUpdater.CheckAsync();
#endif
        }

#if !PORTABLE
        /// <summary>version.json decides whether to prompt; GitHub is only asked once it says there is an update.</summary>
        private async Task CheckForAppUpdateAsync()
        {
            if (AppUpdater.JustUpdatedTo is string updatedTo)
            {
                ShowUpdateWindow(new UpdateWindow(updatedTo, DisplayIndex));
                return;
            }

            // The welcome flow already owns the screen on first run, and a fresh download is current.
            if (_wasFirstRun) return;

            var info = await RefreshUpdateStateAsync();
            if (info == null || info.Version == UpdateService.GetSkippedVersion()) return;
            await OfferUpdateAsync(info);
        }

        internal AppUpdateState UpdateState { get; private set; }
        internal string? AvailableUpdate { get; private set; }
        internal event Action? UpdateStateChanged;

        /// <summary>The Settings button: a skipped version is offered again, since the user asked.</summary>
        internal async Task CheckForUpdatesNowAsync()
        {
            if (UpdateState == AppUpdateState.Checking) return;
            var info = await RefreshUpdateStateAsync();
            if (info != null) await OfferUpdateAsync(info);
        }

        private async Task<UpdateInfo?> RefreshUpdateStateAsync()
        {
            SetUpdateState(AppUpdateState.Checking, null);
            var (reached, latest) = await UpdateService.FetchLatestAsync();
            var newer = latest != null && latest.Version > UpdateService.CurrentVersion ? latest : null;
            SetUpdateState(!reached ? AppUpdateState.Failed : newer != null ? AppUpdateState.Available : AppUpdateState.UpToDate,
                newer?.VersionLabel);
            return newer;
        }

        private void SetUpdateState(AppUpdateState state, string? available)
        {
            Dispatcher.Invoke(() =>
            {
                UpdateState = state;
                AvailableUpdate = available;
                UpdateStateChanged?.Invoke();
            });
        }

        private async Task OfferUpdateAsync(UpdateInfo info)
        {
            var download = await AppUpdater.FindAsync();
            AppLog.Info($"Update {info.VersionLabel} published, {(download != null ? "can install it" : "sending to the download page")}");

            Dispatcher.Invoke(() => ShowUpdateWindow(new UpdateWindow(info, download, DisplayIndex)));
        }

        private void ShowUpdateWindow(UpdateWindow window)
        {
            if (_updateWin != null)
            {
                window.Close();
                _updateWin.Activate();
                return;
            }
            _updateWin = window;
            _updateWin.Closed += (s, e) => _updateWin = null;
            _updateWin.Show();
        }
#endif

        internal void ApplyWeeklyRefreshResult(WeeklyUpdateResult result)
        {
            if (result == WeeklyUpdateResult.Updated)
            {
                if (DifficultyIndex == DiffWeekly && Link?.IsLinked != true)
                {
                    var weekly = WeeklyDataService.GetWeekly();
                    if (weekly != null)
                    {
                        ApplyWeekly(weekly);
                        RefreshCompactModeVisuals(true);
                    }
                }
                NotifyMatchSettingsChanged();
            }

            WeeklyDataStateChanged?.Invoke(result);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyClickThrough(true);
            StartDiagnostics();
            LoadDiscordStatus();
        }

        /// <summary>
        /// Only WS_EX_TRANSPARENT passes clicks to another process. HTTRANSPARENT falls through to
        /// windows on the same thread, so it never reaches the game.
        /// </summary>
        private void ApplyClickThrough(bool enabled)
        {
            if (_hwnd == IntPtr.Zero || enabled == _clickThrough) return;

            _clickThrough = enabled;

            CheckExStyle("before a click-through change");
            int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
            int next = enabled ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
            SetWindowLong(_hwnd, GWL_EXSTYLE, next);
            NoteExStyleWritten(next);
        }

        // The ghost list is the only interactive part of the overlay. One area over the whole visible list, gaps and
        // scroll bar included, so a scroll that lands between two cards keeps scrolling. In overlay units, so it scales.
        private const double GhostListMargin = 4;

        private bool IsOverGhostCard(int screenX, int screenY)
        {
            var list = OverlayGhostScroller;
            if (list == null || !list.IsVisible || OverlayGhostList.Children.Count == 0) return false;
            if (list.ActualWidth <= 0 || list.ActualHeight <= 0) return false;
            try
            {
                Point topLeft = list.PointToScreen(new Point(-GhostListMargin, -GhostListMargin));
                Point bottomRight = list.PointToScreen(new Point(list.ActualWidth + GhostListMargin, list.ActualHeight + GhostListMargin));
                return screenX >= topLeft.X && screenX < bottomRight.X && screenY >= topLeft.Y && screenY < bottomRight.Y;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPointOverElement(FrameworkElement element, int screenX, int screenY)
        {
            if (element == null || !element.IsVisible) return false;
            if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;

            try
            {
                // PointToScreen already accounts for the overlay scale transform and DPI.
                Point topLeft = element.PointToScreen(new Point(0, 0));
                Point bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));

                return screenX >= topLeft.X && screenX < bottomRight.X
                    && screenY >= topLeft.Y && screenY < bottomRight.Y;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

        /// <summary>
        /// True when another of this app's windows is under the cursor, so a tracker over the ghost
        /// list keeps its clicks. WindowFromPoint skips click-through windows.
        /// </summary>
        private bool OtherAppWindowAt(NativePoint cursor)
        {
            IntPtr under = WindowFromPoint(cursor);
            if (under == IntPtr.Zero) return false;

            IntPtr root = GetAncestor(under, 2); // GA_ROOT
            if (root == IntPtr.Zero || root == _hwnd) return false;

            foreach (Window window in Application.Current.Windows)
            {
                if (window == this || !window.IsVisible) continue;
                if (new WindowInteropHelper(window).Handle == root) return true;
            }
            return false;
        }

        /// <summary>
        /// Click-through everywhere except the ghost list. The window gets no mouse events while
        /// transparent, so the cursor is polled.
        /// </summary>
        private void UpdateOverlayInputState()
        {
            if (!GetCursorPos(out NativePoint cursor))
            {
                ApplyClickThrough(true);
                return;
            }

            bool overCard = IsOverGhostCard(cursor.X, cursor.Y);
            ApplyClickThrough(!overCard || OtherAppWindowAt(cursor));

            if (TopCenterBorder == null) return;

            bool hovered = IsPointOverElement(TopCenterBorder, cursor.X, cursor.Y);
            if (hovered == _timersHovered) return;

            _timersHovered = hovered;

            DoubleAnimation fade = new DoubleAnimation(hovered ? TimersHoverOpacity : 1.0,
                                                       TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = EaseOutQuart
            };
            TopCenterBorder.BeginAnimation(OpacityProperty, fade);
        }

        public void UpdateWindowPosition()
        {
            var workArea = DisplayService.WorkAreaFor(DisplayIndex);

            this.Left = workArea.Left;
            this.Top = workArea.Top;
            this.Width = workArea.Width;

            // Panels sit along the top, so the window only spans a top band; the rest of
            // the screen stays click-through. Height is generous so nothing clips at max scale.
            this.Height = Math.Min(workArea.Height, Math.Max(720, workArea.Height * 0.6));
        }

        /// <summary>Display name for a binding, including the SHIFT prefix carried in its high bits.</summary>
        public static string FormatKeyName(int vKeyRaw)
        {
            string prefix = (vKeyRaw & ShiftFlag) != 0 ? "SHIFT + " : "";
            int vKey = vKeyRaw & 0xFFFF;

            Key wpfKey = KeyInterop.KeyFromVirtualKey(vKey);
            string name = wpfKey.ToString();

            string core;
            if (name.StartsWith("D") && name.Length == 2 && char.IsDigit(name[1])) core = name[1].ToString();
            else if (name.StartsWith("NumPad")) core = "NUM " + name.Substring(6);
            else if (name == "Space") core = "SPC";
            else if (name == "Return") core = "ENTER";
            else if (name == "Next") core = "PGDN";
            else if (name == "Prior") core = "PGUP";
            else if (name == "Capital") core = "CAPS";
            else if (name == "Oem3") core = "`";
            else core = name.ToUpper();

            return prefix + core;
        }

        /// <summary>Moves an already opened Evidence window to its display; a Maps window takes it the next time it opens.</summary>
        public void ApplyWindowDisplays()
        {
            if (_evidenceWin != null && _evidenceWin.IsLoaded) DisplayService.CenterOn(_evidenceWin, EvidenceDisplayIndex);
        }

        /// <summary>Moves the overlay and its notification to the chosen monitor.</summary>
        public void ApplyDisplayChange(int index)
        {
            DisplayIndex = index;
            UpdateWindowPosition();

            if (_notifWin != null)
            {
                _notifWin.DisplayIndex = index;
                _notifWin.RepositionNow();
            }
        }

        private static bool OwnProcessForeground()
        {
            IntPtr hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hWnd, out uint processId);
            return processId == (uint)Environment.ProcessId;
        }

        private bool IsGameOrOverlayFocused()
        {
            IntPtr hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero) return false;

            GetWindowThreadProcessId(hWnd, out uint processId);

            if (processId == (uint)Environment.ProcessId)
            {
                return true;
            }

            if (_phasmoProcessId != 0 && processId == _phasmoProcessId)
            {
                return true;
            }

            if (hWnd == _lastOtherForeground && processId == _lastOtherProcessId) return false;

            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)processId);
                if (process.ProcessName.Equals("Phasmophobia", StringComparison.OrdinalIgnoreCase))
                {
                    _phasmoProcessId = processId;
                    return true;
                }
            }
            catch
            {
                return false;
            }

            _lastOtherForeground = hWnd;
            _lastOtherProcessId = processId;
            return false;
        }

        private void TriggerPulse(TextBlock target)
        {
            ColorAnimation pulse = new ColorAnimation();
            pulse.From = System.Windows.Media.Color.FromRgb(255, 51, 51);
            pulse.To = System.Windows.Media.Color.FromRgb(68, 0, 0);
            pulse.Duration = new Duration(TimeSpan.FromSeconds(1));

            System.Windows.Media.SolidColorBrush brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 51, 51));
            brush.BeginAnimation(SolidColorBrush.ColorProperty, pulse);
            target.Foreground = brush;
        }

        private void ResetPulse(TextBlock target)
        {
            target.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
        }

        // Base keys bound both plain and with Shift. Only those need a plain binding to reject
        // Shift; anything else would stop working while the player holds run.
        private static readonly HashSet<int> _contestedKeys = new();

        public static bool KeyHeld(int keyWithFlags, bool shiftDown)
        {
            bool pressed = (GetAsyncKeyState(keyWithFlags & 0xFFFF) & 0x8000) != 0;
            if (!pressed) return false;

            if ((keyWithFlags & ShiftFlag) != 0) return shiftDown;
            return !shiftDown || !_contestedKeys.Contains(keyWithFlags & 0xFFFF);
        }

        private readonly int[] _bindings = new int[19];
        private readonly int[] _bindingsSeen = new int[19];
        private bool _contestedBuilt;

        // Recomputed from the live bindings, so rebinding two actions onto one key restores the exact-Shift
        // rule for that key alone.
        private void RefreshContestedKeys()
        {
            int[] bindings = _bindings;
            bindings[0] = KeySmudge; bindings[1] = KeyCooldown; bindings[2] = KeyHunt; bindings[3] = KeyObambo;
            bindings[4] = KeySpeedReset; bindings[5] = KeyBloodMoon; bindings[6] = KeyCursedHunt;
            bindings[7] = KeySpeedTap; bindings[8] = KeySettings; bindings[9] = KeyEvidence; bindings[10] = KeyClear;
            bindings[11] = KeyToggleEv; bindings[12] = KeyEv1; bindings[13] = KeyEv2; bindings[14] = KeyEv3;
            bindings[15] = KeyEv4; bindings[16] = KeyEv5; bindings[17] = KeyEv6; bindings[18] = KeyEv7;

            // Called every tick, but the answer only changes when a binding does.
            if (_contestedBuilt && bindings.AsSpan().SequenceEqual(_bindingsSeen)) return;
            bindings.CopyTo(_bindingsSeen, 0);
            _contestedBuilt = true;

            _contestedKeys.Clear();
            for (int i = 0; i < bindings.Length; i++)
            {
                int baseKey = bindings[i] & 0xFFFF;
                bool shifted = (bindings[i] & ShiftFlag) != 0;
                for (int j = 0; j < bindings.Length; j++)
                {
                    if (i == j || (bindings[j] & 0xFFFF) != baseKey) continue;
                    if (((bindings[j] & ShiftFlag) != 0) == shifted) continue;
                    _contestedKeys.Add(baseKey);
                    break;
                }
            }
        }

        public void ResetKeybinds()
        {
            KeySmudge = 0x70;
            KeyCooldown = 0x71;
            KeyHunt = 0x72;
            KeyObambo = 0x73;
            KeySpeedReset = 0x74;
            KeyBloodMoon = 0x75;
            KeyCursedHunt = 0x76;
            KeySpeedTap = 0x20;
            KeySettings = 0x24;

            KeyEvidence = 0x4F;
            KeyClear = 0x30;
            KeyToggleEv = 0xC0;
            KeyMap = 0x4D;
            KeyMapHold = 0x4D;

            KeyEv1 = 0x70 | ShiftFlag;
            KeyEv2 = 0x71 | ShiftFlag;
            KeyEv3 = 0x72 | ShiftFlag;
            KeyEv4 = 0x73 | ShiftFlag;
            KeyEv5 = 0x74 | ShiftFlag;
            KeyEv6 = 0x75 | ShiftFlag;
            KeyEv7 = 0x76 | ShiftFlag;
        }

        public void SyncKeybind(string target, int code)
        {
            if (target == "Smudge") { KeySmudge = code; _k1Last = true; }
            else if (target == "Cooldown") { KeyCooldown = code; _k2Last = true; }
            else if (target == "Hunt") { KeyHunt = code; _k3Last = true; }
            else if (target == "Obambo") { KeyObambo = code; _k4Last = true; }
            else if (target == "SpeedReset") { KeySpeedReset = code; _k5Last = true; }
            else if (target == "BloodMoon") { KeyBloodMoon = code; _k6Last = true; }
            else if (target == "CursedHunt") { KeyCursedHunt = code; _k7Last = true; }
            else if (target == "SpeedTap") { KeySpeedTap = code; _spaceLast = true; }
            else if (target == "Settings") { KeySettings = code; _homeLast = true; }
            else if (target == "Evidence") { KeyEvidence = code; _kEvidenceLast = true; }
            else if (target == "Clear") { KeyClear = code; _kClearLast = true; }
            else if (target == "ToggleEv") { KeyToggleEv = code; _kToggleEvLast = true; }
            else if (target == "Map") { KeyMap = code; _kMapLast = true; }
            else if (target == "MapHold") { KeyMapHold = code & 0xFFFF; _kMapHoldLast = true; _mapHoldArmed = false; }
            else if (target == "Ev1") { KeyEv1 = code; _kEv1Last = true; }
            else if (target == "Ev2") { KeyEv2 = code; _kEv2Last = true; }
            else if (target == "Ev3") { KeyEv3 = code; _kEv3Last = true; }
            else if (target == "Ev4") { KeyEv4 = code; _kEv4Last = true; }
            else if (target == "Ev5") { KeyEv5 = code; _kEv5Last = true; }
            else if (target == "Ev6") { KeyEv6 = code; _kEv6Last = true; }
            else if (target == "Ev7") { KeyEv7 = code; _kEv7Last = true; }
        }

        /// <summary><paramref name="changed"/>, if put on Auto, flashes up alone as feedback.</summary>
        public void ApplyModuleModes(ModuleMode[] modes, ModuleId? changed = null)
        {
            for (int i = 0; i < ModuleModes.Length && i < modes.Length; i++) ModuleModes[i] = modes[i];

            if (changed is ModuleId id && ModuleModes[(int)id] == ModuleMode.Auto)
                _modulePreview[(int)id] = DateTime.Now;

            RefreshCompactModeVisuals(true);
        }

        /// <summary>Puts every module on one mode, within what each module offers.</summary>
        public void ApplyModulePreset(ModuleMode mode)
        {
            for (int i = 0; i < ModuleModes.Length; i++) ModuleModes[i] = mode;
            NormaliseModuleModes();
            RefreshCompactModeVisuals(true);
        }

        /// <summary>The panels have no Auto and the modifiers no Off, so those modes never stick.</summary>
        private void NormaliseModuleModes()
        {
            if (ModuleModes[(int)ModuleId.Evidence] == ModuleMode.Auto) ModuleModes[(int)ModuleId.Evidence] = ModuleMode.Always;
            if (ModuleModes[(int)ModuleId.Ghosts] == ModuleMode.Auto) ModuleModes[(int)ModuleId.Ghosts] = ModuleMode.Always;
            if (ModuleModes[(int)ModuleId.BloodMoon] == ModuleMode.Off) ModuleModes[(int)ModuleId.BloodMoon] = ModuleMode.Auto;
            if (ModuleModes[(int)ModuleId.Cursed] == ModuleMode.Off) ModuleModes[(int)ModuleId.Cursed] = ModuleMode.Auto;
        }

        private bool ModulePreviewActive(ModuleId id)
            => _modulePreview[(int)id] != DateTime.MinValue
               && (DateTime.Now - _modulePreview[(int)id]).TotalSeconds < ModulePreviewSeconds;

        /// <summary>Clears any lapsed per-module preview. True when one just ended.</summary>
        private bool ExpireModulePreviews()
        {
            bool ended = false;
            for (int i = 0; i < _modulePreview.Length; i++)
            {
                if (_modulePreview[i] == DateTime.MinValue) continue;
                if ((DateTime.Now - _modulePreview[i]).TotalSeconds < ModulePreviewSeconds) continue;

                _modulePreview[i] = DateTime.MinValue;
                ended = true;
            }
            return ended;
        }

        public bool HasAnyEvidenceSet()
        {
            if (_evidenceWin == null) return false;
            for (int i = 1; i <= 7; i++)
            {
                if (_evidenceWin.GetEvidenceState(i) != null) return true;
            }
            return false;
        }

        public void SyncEvidenceUI()
        {
            if (_evidenceWin == null) return;
            UpdateEvText(Ev1Text, _evidenceWin.GetEvidenceState(1), _evidenceWin.IsEvidenceSelectable(1));
            UpdateEvText(Ev2Text, _evidenceWin.GetEvidenceState(2), _evidenceWin.IsEvidenceSelectable(2));
            UpdateEvText(Ev3Text, _evidenceWin.GetEvidenceState(3), _evidenceWin.IsEvidenceSelectable(3));
            UpdateEvText(Ev4Text, _evidenceWin.GetEvidenceState(4), _evidenceWin.IsEvidenceSelectable(4));
            UpdateEvText(Ev5Text, _evidenceWin.GetEvidenceState(5), _evidenceWin.IsEvidenceSelectable(5));
            UpdateEvText(Ev6Text, _evidenceWin.GetEvidenceState(6), _evidenceWin.IsEvidenceSelectable(6));
            UpdateEvText(Ev7Text, _evidenceWin.GetEvidenceState(7), _evidenceWin.IsEvidenceSelectable(7));

            RefreshCompactModeVisuals();
        }

        private void UpdateEvText(TextBlock tb, bool? state, bool selectable)
        {
            tb.Opacity = state == null && !selectable ? 0.3 : 1.0;
            if (state == true)
            {
                tb.Foreground = GetBrush("#FFB455FF");
                tb.TextDecorations = null;
            }
            else if (state == false)
            {
                tb.Foreground = GetBrush("#FFFF5555");
                tb.TextDecorations = TextDecorations.Strikethrough;
            }
            else
            {
                tb.Foreground = GetBrush("#FFAAAAAA");
                tb.TextDecorations = null;
            }
        }

        private string _overlayGhostSignature = "";

        /// <summary>
        /// An unchanged list must not repaint: rebuilding the cards makes the compositor push the whole
        /// layered overlay again, a visible hitch over a running game.
        /// </summary>
        public void UpdatePossibleGhostsUI(IEnumerable<GhostData> ghosts)
        {
            if (OverlayGhostList == null) return;

            var materialised = ghosts as IList<GhostData> ?? ghosts.ToList();
            bool speedFiltered = _recentTaps.Count > 1;
            _possibleGhostCount = materialised.Count(g => !(speedFiltered && g.SpeedFit == SpeedFit.Out));
            string signature = BuildOverlayGhostSignature(materialised);
            if (signature == _overlayGhostSignature) return;
            _overlayGhostSignature = signature;

            UpdatePossibleGhostsUICore(materialised);
        }

        private string BuildOverlayGhostSignature(IList<GhostData> ghosts)
        {
            bool isSpeedActive = _recentTaps.Count > 1;
            var builder = new System.Text.StringBuilder(256);
            int shown = 0;

            foreach (var ghost in ghosts)
            {
                if (isSpeedActive && ghost.SpeedFit == SpeedFit.Out) continue;
                shown++;
            }

            bool showTags = ShouldShowEvidenceTags();
            builder.Append(shown).Append(isSpeedActive ? '1' : '0').Append(showTags ? '1' : '0');

            foreach (var ghost in ghosts)
            {
                if (isSpeedActive && ghost.SpeedFit == SpeedFit.Out) continue;
                string name = ghost.Name ?? "";
                string fact = ghost.ShortFact ?? "";
                builder.Append('|').Append(name.Length).Append(':').Append(name)
                    .Append(isSpeedActive ? (char)('0' + (int)ghost.SpeedFit) : '-')
                    .Append(fact.Length).Append(':').Append(fact);
                if (!showTags) continue;
                foreach (var icon in ghost.EvidenceIcons)
                {
                    string fullName = icon.FullName ?? "";
                    string label = icon.Label ?? "";
                    builder.Append(';').Append(fullName.Length).Append(':').Append(fullName)
                        .Append(label.Length).Append(':').Append(label)
                        .Append((char)('0' + icon.State));
                }
            }
            return builder.ToString();
        }

        private bool ShouldShowEvidenceTags()
        {
            int requiredConfirmed = EvidenceLimit switch
            {
                1 => 0,
                2 => 1,
                3 => 2,
                _ => int.MaxValue
            };

            if (requiredConfirmed == 0) return true;
            if (_evidenceWin == null || requiredConfirmed == int.MaxValue) return false;

            int confirmed = 0;
            for (int i = 1; i <= 7; i++)
            {
                if (_evidenceWin.GetEvidenceState(i) == true && ++confirmed >= requiredConfirmed)
                    return true;
            }
            return false;
        }

        private void UpdatePossibleGhostsUICore(IEnumerable<GhostData> ghosts)
        {
            OverlayGhostList.Children.Clear();

            bool isSpeedActive = _recentTaps.Count > 1;

            var shown = new List<GhostData>();
            foreach (var g in ghosts)
            {
                if (isSpeedActive && g.SpeedFit == SpeedFit.Out) continue;
                shown.Add(g);
            }

            bool showTags = ShouldShowEvidenceTags();

            foreach (var ghost in shown)
            {
                bool fits = isSpeedActive && ghost.SpeedFit != SpeedFit.All;

                Border ghostCard = new Border
                {
                    Background = _ghostCardBrush,
                    BorderBrush = GetBrush(fits ? "#FFB455FF" : "#FF2A2A2E"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 5, 6),
                    Cursor = System.Windows.Input.Cursors.Hand
                };

                StackPanel innerStack = new StackPanel { Orientation = Orientation.Vertical };

                TextBlock ghostName = new TextBlock
                {
                    Text = ghost.Name,
                    Foreground = fits ? ThemeService.Resource("TextStrongBrush") : GetBrush("#FFDDDDDD"),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 2)
                };

                DockPanel nameRow = new DockPanel { LastChildFill = true };
                string? speedTag = !isSpeedActive ? null : ghost.SpeedFit switch
                {
                    SpeedFit.Los => "LOS",
                    SpeedFit.MidChase => "MID-CHASE",
                    _ => null
                };
                if (speedTag != null)
                {
                    Border tagBorder = new Border
                    {
                        Background = GetBrush("#33B455FF"),
                        CornerRadius = new CornerRadius(3),
                        Padding = new Thickness(4, 1, 4, 1),
                        Margin = new Thickness(6, 0, 0, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = speedTag,
                            Foreground = GetBrush("#FFB455FF"),
                            FontSize = 9,
                            FontWeight = FontWeights.Bold
                        }
                    };
                    DockPanel.SetDock(tagBorder, Dock.Right);
                    nameRow.Children.Add(tagBorder);
                }
                nameRow.Children.Add(ghostName);

                TextBlock ghostFact = new TextBlock
                {
                    Text = ghost.ShortFact,
                    Foreground = GetBrush("#FF888888"),
                    FontSize = 11,
                    FontStyle = FontStyles.Italic,
                    TextWrapping = TextWrapping.Wrap
                };

                innerStack.Children.Add(nameRow);
                innerStack.Children.Add(ghostFact);

                if (showTags) innerStack.Children.Add(BuildEvidenceTagRow(ghost));

                ghostCard.Child = innerStack;

                ghostCard.MouseLeftButtonDown += (s, e) =>
                {
                    if (_evidenceWin != null)
                    {
                        _evidenceWin.Show();
                        _evidenceWin.ExpandGhostView(ghost.Name);
                    }
                };
                OverlayGhostScroller.ScrollToTop();
                OverlayGhostList.Children.Add(ghostCard);
            }

            if (HdrGhosts != null) HdrGhosts.Text = $"POSSIBLE GHOSTS: {shown.Count}";

            RefreshCompactModeVisuals();
        }

        private WrapPanel BuildEvidenceTagRow(GhostData ghost)
        {
            WrapPanel row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };

            foreach (var ev in ghost.EvidenceIcons)
            {
                // The tracker's tints, with dimmer neutral text.
                string? bg = ev.State == 1 ? "#33B455FF" : ev.State == 2 ? "#33FF5555" : null;
                string fg = ev.State == 1 ? "#FFB455FF" : ev.State == 2 ? "#FFFF5555" : "#FFAAAAAA";

                Border tag = new Border
                {
                    Background = bg is null ? _ghostTagBrush : GetBrush(bg),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(0, 0, 3, 3),
                    ToolTip = ev.FullName,
                    Child = new TextBlock
                    {
                        Text = ev.Label,
                        Foreground = GetBrush(fg),
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        TextDecorations = ev.State == 2 ? TextDecorations.Strikethrough : null
                    }
                };
                row.Children.Add(tag);
            }

            return row;
        }

        /// <summary>Whether a module is on screen. A preview shows Auto modules but never an Off one.</summary>
        private bool ShowModule(ModuleId id, bool live, bool isPreviewing) => ModeOf(id) switch
        {
            ModuleMode.Off => false,
            ModuleMode.Always => true,
            _ => live || isPreviewing || ModulePreviewActive(id)
        };

        public void RefreshCompactModeVisuals(bool instant = false, bool noDelay = false)
        {
            bool isPreviewing = LastSettingsPreviewTime != DateTime.MinValue && (DateTime.Now - LastSettingsPreviewTime).TotalSeconds < 2.0;

            bool smudge = ShowModule(ModuleId.Smudge, _isSmudgeActive, isPreviewing);
            bool cooldown = ShowModule(ModuleId.Cooldown, _isCooldownActive, isPreviewing);
            bool hunt = ShowModule(ModuleId.Hunt, _isHuntActive, isPreviewing);
            bool obambo = ShowModule(ModuleId.Obambo, _isObamboActive, isPreviewing);
            bool speed = ShowModule(ModuleId.SpeedTap, _recentTaps.Count > 1, isPreviewing);

            bool evidence = ShowModule(ModuleId.Evidence, HasAnyEvidenceSet(), isPreviewing);
            bool ghostsList = ShowModule(ModuleId.Ghosts, OverlayGhostList.Children.Count > 0, isPreviewing);

            if (IsOverlayEvHidden && !isPreviewing)
            {
                evidence = false;
                ghostsList = false;
            }

            // The welcome flow controls its own modules; evidence panels stay hidden until setup ends.
            if (IsTutorialActive)
            {
                evidence = TutorialShowsEvidence && IsModuleOn(ModuleId.Evidence);
                ghostsList = TutorialShowsEvidence ? IsModuleOn(ModuleId.Ghosts) : ghostsList && TutorialShowsGhosts;
            }

            bool timersActive = smudge || cooldown || hunt || obambo || speed;

            bool showBloodMoonIcon = ShowModule(ModuleId.BloodMoon, IsBloodMoonActive, isPreviewing);
            bool showCursedIcon = ShowModule(ModuleId.Cursed, IsCursedHunt, isPreviewing);
            bool rightActive = showBloodMoonIcon || showCursedIcon;

            bool anyActive = timersActive || evidence || ghostsList || rightActive;

            SetModuleDisplay(ModSmudge, smudge, instant, noDelay);
            SetModuleDisplay(ModCooldown, cooldown, instant, noDelay);
            SetModuleDisplay(ModHunt, hunt, instant, noDelay);
            SetModuleDisplay(ModObambo, obambo, instant, noDelay);
            SetModuleDisplay(ModSpeed, speed, instant, noDelay);
            SetModuleDisplay(ModEvidence, evidence, instant, noDelay);
            SetModuleDisplay(ModGhosts, ghostsList, instant, noDelay);

            SetModuleDisplay(ModBloodMoon, showBloodMoonIcon, instant, noDelay);
            SetModuleDisplay(ModCursed, showCursedIcon, instant, noDelay);

            SetModuleDisplay(TimersPanel, timersActive, instant, noDelay);
            SetModuleDisplay(EvidenceColumnBorder, evidence || ghostsList, instant, noDelay);
            SetModuleDisplay(RightColumnBorder, rightActive, instant, noDelay);

            if (anyActive && MainContainer.Visibility != Visibility.Visible)
            {
                MainContainer.Visibility = Visibility.Visible;
                MainContainer.Opacity = 1;
            }
            else if (!anyActive)
            {
                MainContainer.Visibility = Visibility.Collapsed;
                MainContainer.Opacity = 0;
            }
        }

        private void UpdateDynamicLayout()
        {
            if (ModSmudge == null) return;

            bool timersVisible = ModSmudge.Visibility == Visibility.Visible || ModCooldown.Visibility == Visibility.Visible || ModHunt.Visibility == Visibility.Visible || ModObambo.Visibility == Visibility.Visible || ModSpeed.Visibility == Visibility.Visible;
            bool modifiersVisible = ModBloodMoon.Visibility == Visibility.Visible || ModCursed.Visibility == Visibility.Visible;

            if (modifiersVisible && timersVisible)
            {
                RightColumnBorder.BorderThickness = new Thickness(1, 0, 0, 0);
                RightColumnBorder.Margin = new Thickness(15, 0, 0, 0);
                RightColumnBorder.Padding = new Thickness(15, 0, 0, 0);
            }
            else
            {
                RightColumnBorder.BorderThickness = new Thickness(0);
                RightColumnBorder.Margin = new Thickness(0);
                RightColumnBorder.Padding = new Thickness(0);
            }

            if (!timersVisible && !modifiersVisible)
            {
                TopCenterBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                TopCenterBorder.Visibility = Visibility.Visible;
            }

            ResolvePanelClash();

            if (OverlayPosition == 0)
            {
                TopCenterBorder.HorizontalAlignment = HorizontalAlignment.Left;
                TopCenterBorder.Margin = new Thickness(15, 10, 0, 0);
            }
            else if (OverlayPosition == 2)
            {
                TopCenterBorder.HorizontalAlignment = HorizontalAlignment.Right;
                TopCenterBorder.Margin = new Thickness(0, 10, 15, 0);
            }
            else
            {
                TopCenterBorder.HorizontalAlignment = HorizontalAlignment.Center;
                TopCenterBorder.Margin = new Thickness(0, 10, 0, 0);
            }

            if (EvidencePosition == 1)
            {
                EvidenceColumnBorder.HorizontalAlignment = HorizontalAlignment.Center;
                EvidenceColumnBorder.Margin = new Thickness(0, 10, 0, 0);
            }
            else
            {
                bool left = EvidencePosition == 0;
                EvidenceColumnBorder.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                EvidenceColumnBorder.Margin = left ? new Thickness(15, 10, 0, 0) : new Thickness(0, 10, 15, 0);
            }
        }

        /// <summary>The panels never share a spot; a clash puts the evidence opposite the timers, as before it could be moved.</summary>
        public void ResolvePanelClash()
        {
            OverlayPosition = Math.Clamp(OverlayPosition, 0, 2);
            EvidencePosition = Math.Clamp(EvidencePosition, 0, 2);
            if (EvidencePosition == OverlayPosition) EvidencePosition = DefaultEvidenceSpot(OverlayPosition);
        }

        public static int DefaultEvidenceSpot(int timers) => timers == 2 ? 0 : 2;

        private void SetModuleDisplay(FrameworkElement element, bool shouldBeVisible, bool instant, bool noDelay)
        {
            if (element.Tag is bool currentTarget && currentTarget == shouldBeVisible && !instant)
                return;

            element.Tag = shouldBeVisible;

            TransformGroup? renderTransform = element.RenderTransform as TransformGroup;
            ScaleTransform? renderScale = null;
            TranslateTransform? renderTranslate = null;

            if (renderTransform != null)
            {
                renderScale = renderTransform.Children[0] as ScaleTransform;
                renderTranslate = renderTransform.Children[1] as TranslateTransform;
            }

            bool canAnimate = renderScale != null && renderTranslate != null && element.Name != "MainContainer";

            double outY = -15;
            double outX = 0;

            if (shouldBeVisible)
            {
                element.Visibility = Visibility.Visible;
                UpdateDynamicLayout();

                if (instant)
                {
                    element.BeginAnimation(OpacityProperty, null);
                    if (canAnimate && renderScale != null && renderTranslate != null)
                    {
                        renderScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                        renderScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                        renderTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                        renderTranslate.BeginAnimation(TranslateTransform.XProperty, null);

                        renderScale.ScaleX = 1; renderScale.ScaleY = 1;
                        renderTranslate.Y = 0; renderTranslate.X = 0;
                    }
                    element.Opacity = 1;
                }
                else
                {
                    IEasingFunction ease = EaseOutQuart;

                    if (canAnimate && renderScale != null && renderTranslate != null)
                    {
                        renderTranslate.Y = outY;
                        renderTranslate.X = outX;
                        renderScale.ScaleX = 0.8; renderScale.ScaleY = 0.8;

                        DoubleAnimation renderScaleIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(150) };
                        DoubleAnimation renderSlideYIn = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(150) };
                        DoubleAnimation renderSlideXIn = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(150) };
                        DoubleAnimation fadeIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(150) };

                        renderScale.BeginAnimation(ScaleTransform.ScaleXProperty, renderScaleIn);
                        renderScale.BeginAnimation(ScaleTransform.ScaleYProperty, renderScaleIn);
                        renderTranslate.BeginAnimation(TranslateTransform.YProperty, renderSlideYIn);
                        renderTranslate.BeginAnimation(TranslateTransform.XProperty, renderSlideXIn);
                        element.BeginAnimation(OpacityProperty, fadeIn);
                    }
                    else
                    {
                        DoubleAnimation fadeIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease };
                        element.BeginAnimation(OpacityProperty, fadeIn);
                    }
                }
            }
            else
            {
                if (instant)
                {
                    element.BeginAnimation(OpacityProperty, null);
                    if (canAnimate && renderScale != null && renderTranslate != null)
                    {
                        renderScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                        renderScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                        renderTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                        renderTranslate.BeginAnimation(TranslateTransform.XProperty, null);

                        renderScale.ScaleX = 0; renderScale.ScaleY = 0;
                    }
                    element.Opacity = 0;
                    element.Visibility = Visibility.Collapsed;
                    UpdateDynamicLayout();
                }
                else
                {
                    IEasingFunction easeIn = EaseInQuart;
                    double initialDelay = noDelay ? 0 : 0.75;

                    if (canAnimate && renderScale != null && renderTranslate != null)
                    {
                        DoubleAnimation fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn, BeginTime = TimeSpan.FromSeconds(initialDelay) };
                        DoubleAnimation renderScaleOut = new DoubleAnimation(0.8, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn, BeginTime = TimeSpan.FromSeconds(initialDelay) };
                        DoubleAnimation renderSlideYOut = new DoubleAnimation(outY, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn, BeginTime = TimeSpan.FromSeconds(initialDelay) };
                        DoubleAnimation renderSlideXOut = new DoubleAnimation(outX, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn, BeginTime = TimeSpan.FromSeconds(initialDelay) };

                        fadeOut.Completed += (s, e) => {
                            if (element.Tag is bool target && !target)
                            {
                                element.Visibility = Visibility.Collapsed;
                                UpdateDynamicLayout();
                            }
                        };

                        element.BeginAnimation(OpacityProperty, fadeOut);
                        renderScale.BeginAnimation(ScaleTransform.ScaleXProperty, renderScaleOut);
                        renderScale.BeginAnimation(ScaleTransform.ScaleYProperty, renderScaleOut);
                        renderTranslate.BeginAnimation(TranslateTransform.YProperty, renderSlideYOut);
                        renderTranslate.BeginAnimation(TranslateTransform.XProperty, renderSlideXOut);
                    }
                    else
                    {
                        DoubleAnimation fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = easeIn, BeginTime = TimeSpan.FromSeconds(initialDelay) };
                        fadeOut.Completed += (s, e) => {
                            if (element.Tag is bool target && !target)
                            {
                                element.Visibility = Visibility.Collapsed;
                                UpdateDynamicLayout();
                            }
                        };
                        element.BeginAnimation(OpacityProperty, fadeOut);
                    }
                }
            }
        }

        public void PlayAudio(string fileNameKey)
        {
            string alias = "audio_" + Guid.NewGuid().ToString("N");
            string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", fileNameKey + ".mp3");

            mciSendString($"open \"{filePath}\" type mpegvideo alias {alias}", null, 0, IntPtr.Zero);

            double baseVolume = fileNameKey is "alert" or "alert_close" ? 0.75 : 1.0;
            int vol = (int)(baseVolume * MasterVolume * 1000);
            mciSendString($"setaudio {alias} volume to {vol}", null, 0, IntPtr.Zero);

            mciSendString($"play {alias}", null, 0, IntPtr.Zero);

            DispatcherTimer killTimer = new DispatcherTimer();
            killTimer.Interval = TimeSpan.FromSeconds(4);
            killTimer.Tick += (s, e) =>
            {
                killTimer.Stop();
                mciSendString($"close {alias}", null, 0, IntPtr.Zero);
            };
            killTimer.Start();
        }

        public void TestAudio()
        {
            PlayAudio("alert");
        }

        private DateTime _lastEvSoundTime = DateTime.MinValue;

        private void HandleEvidenceShortcut(int index)
        {
            if (_evidenceWin != null)
            {
                string? notificationText = _evidenceWin.CycleEvidence(index);
                if (notificationText != null)
                {
                    if ((DateTime.Now - _lastEvSoundTime).TotalMilliseconds > 100)
                    {
                        PlayAudio("alert");
                        _lastEvSoundTime = DateTime.Now;
                    }

                    if (!IsModuleOn(ModuleId.Evidence) && notificationText.Length > 0)
                    {
                        ShowNotification(notificationText);
                    }
                }
            }
        }

        public void ShowNotification(string message)
        {
            _notifWin?.ShowMessage(message);
        }

        /// <summary>
        /// Reads ModuleModes, or migrates CompactMode, ModulesActive and AlwaysShowEvidence from an
        /// older config.
        /// </summary>
        private void LoadModuleModes(Dictionary<string, string> dict)
        {
            if (dict.TryGetValue("ModuleModes", out string? modes))
            {
                for (int i = 0; i < ModuleModes.Length; i++)
                {
                    ModuleModes[i] = i < modes.Length && modes[i] is '0' or '1' or '2'
                        ? (ModuleMode)(modes[i] - '0')
                        : ModuleMode.Auto;
                }
                NormaliseModuleModes();
                return;
            }

            bool compact = !dict.TryGetValue("CompactMode", out string? compactStr) || compactStr == "1";
            string active = dict.TryGetValue("ModulesActive", out string? activeStr) ? activeStr : "";

            for (int i = 0; i < ModuleModes.Length; i++)
            {
                bool on = i >= active.Length || active[i] == '1';
                ModuleModes[i] = on ? (compact ? ModuleMode.Auto : ModuleMode.Always) : ModuleMode.Off;
            }

            if (dict.TryGetValue("AlwaysShowEvidence", out string? alwaysEv) && alwaysEv == "1"
                && ModuleModes[(int)ModuleId.Evidence] != ModuleMode.Off)
                ModuleModes[(int)ModuleId.Evidence] = ModuleMode.Always;

            NormaliseModuleModes();
        }

        /// <summary>The modes as settings.txt stores them, one digit per module.</summary>
        public string ModuleModesString()
        {
            var sb = new System.Text.StringBuilder(ModuleModes.Length);
            foreach (var m in ModuleModes) sb.Append((char)('0' + (int)m));
            return sb.ToString();
        }

        private void LoadSettings()
        {
            string appDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhasOverlay");
            Directory.CreateDirectory(appDataFolder);
            string configPath = Path.Combine(appDataFolder, "settings.txt");

            string oldConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
            if (File.Exists(oldConfigPath))
            {
                try { File.Delete(oldConfigPath); } catch { }
            }

            bool isFirstRun = !File.Exists(configPath);
            _wasFirstRun = isFirstRun;

            if (!isFirstRun)
            {
                try
                {
                    string rawText = File.ReadAllText(configPath);

                    if (rawText.Contains("=") && !rawText.StartsWith("0|") && !rawText.StartsWith("1|"))
                    {
                        var dict = new Dictionary<string, string>();
                        foreach (var line in File.ReadAllLines(configPath))
                        {
                            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("[")) continue;
                            var parts = line.Split(new[] { '=' }, 2);
                            if (parts.Length == 2) dict[parts[0].Trim()] = parts[1].Trim();
                        }

                        // Clamped so a hand-edited or corrupt index can't blow up the huntTimes lookup.
                        int mapIdx = Math.Clamp(ReadInt(dict, "MapSize", 0), 0, 2);
                        int spdIdx = ReadInt(dict, "GhostSpeed", 2);
                        int durIdx = Math.Clamp(ReadInt(dict, "HuntDuration", 1), 0, 2);

                        MapSizeIndex = mapIdx;
                        DifficultyIndex = ReadInt(dict, "Difficulty", DifficultyIndex);
                        CustomDurationIndex = ReadInt(dict, "CustomDuration", CustomDurationIndex);

                        // Pre-Weekly, index 5 meant Custom. Old files (no SettingsVersion) remap 5 -> 6.
                        if (!dict.ContainsKey("SettingsVersion") && DifficultyIndex == DiffWeekly)
                            DifficultyIndex = DiffCustom;

                        BgOpacity = ReadDouble(dict, "Opacity", DefaultBgOpacity);
                        double scale = Math.Clamp(ReadDouble(dict, "Scale", 1.0), 0.5, 1.5);
                        OverlayScale.ScaleX = scale;
                        OverlayScale.ScaleY = scale;

                        if (spdIdx == 0) SpeedMultiplierSetting = 0.5;
                        else if (spdIdx == 1) SpeedMultiplierSetting = 0.75;
                        else if (spdIdx == 2) SpeedMultiplierSetting = 1.0;
                        else if (spdIdx == 3) SpeedMultiplierSetting = 1.25;
                        else if (spdIdx == 4) SpeedMultiplierSetting = 1.5;
                        else SpeedMultiplierSetting = 1.0;

                        OverlayPosition = ReadInt(dict, "Position", OverlayPosition);
                        EvidencePosition = ReadInt(dict, "EvidenceSpot", DefaultEvidenceSpot(OverlayPosition));
                        DisplayIndex = ReadInt(dict, "Display", DisplayIndex);
                        EvidenceDisplay = ReadInt(dict, "EvidenceDisplay", -1);
                        MapDisplay = ReadInt(dict, "MapDisplay", -1);

                        LoadModuleModes(dict);
                        MasterVolume = Math.Clamp(ReadDouble(dict, "Volume", MasterVolume), 0.0, 1.0);
                        EvidenceLimit = ReadInt(dict, "EvidenceLimit", EvidenceLimit);
                        KeySmudge = ReadInt(dict, "KeySmudge", KeySmudge);
                        KeyCooldown = ReadInt(dict, "KeyCooldown", KeyCooldown);
                        KeyHunt = ReadInt(dict, "KeyHunt", KeyHunt);
                        KeyObambo = ReadInt(dict, "KeyObambo", KeyObambo);
                        KeySpeedReset = ReadInt(dict, "KeySpeedReset", KeySpeedReset);
                        KeyBloodMoon = ReadInt(dict, "KeyBloodMoon", KeyBloodMoon);
                        KeyCursedHunt = ReadInt(dict, "KeyCursedHunt", KeyCursedHunt);
                        KeySpeedTap = ReadInt(dict, "KeySpeedTap", KeySpeedTap);
                        KeySettings = ReadInt(dict, "KeySettings", KeySettings);

                        KeyEvidence = ReadInt(dict, "KeyEvidence", KeyEvidence);
                        KeyClear = ReadInt(dict, "KeyClear", KeyClear);
                        KeyToggleEv = ReadInt(dict, "KeyToggleEv", KeyToggleEv);
                        KeyMap = ReadInt(dict, "KeyMap", KeyMap);
                        KeyMapHold = ReadInt(dict, "KeyMapHold", KeyMapHold) & 0xFFFF;

                        KeyEv1 = ReadInt(dict, "KeyEv1", KeyEv1);
                        KeyEv2 = ReadInt(dict, "KeyEv2", KeyEv2);
                        KeyEv3 = ReadInt(dict, "KeyEv3", KeyEv3);
                        KeyEv4 = ReadInt(dict, "KeyEv4", KeyEv4);
                        KeyEv5 = ReadInt(dict, "KeyEv5", KeyEv5);
                        KeyEv6 = ReadInt(dict, "KeyEv6", KeyEv6);
                        KeyEv7 = ReadInt(dict, "KeyEv7", KeyEv7);

                        double[,] huntTimes = new double[,] {
                            { 15.0, 30.0, 40.0 },
                            { 20.0, 40.0, 50.0 },
                            { 30.0, 50.0, 60.0 }
                        };
                        BaseHuntDuration = huntTimes[durIdx, mapIdx];

                        // A saved Weekly re-applies the current challenge; falls back to Insanity if none.
                        if (DifficultyIndex == DiffWeekly)
                        {
                            var weekly = WeeklyDataService.GetWeekly();
                            if (weekly != null) ApplyWeekly(weekly);
                            else { DifficultyIndex = 4; RecomputeHuntDuration(); }
                        }
                        ApplyPresetEvidence();
                        Customs.Start(DifficultyIndex == DiffCustom, CurrentCustomValues);
                    }
                    else
                    {
                        string[] settings = rawText.Split('|');
                        if (settings.Length >= 22) OverlayPosition = int.Parse(settings[21], System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                catch { }
            }

            if (isFirstRun)
            {
                IsTutorialActive = true;
                WelcomeWindow welcome = new WelcomeWindow(this, FullTutorialLessons(), firstRun: true);
                welcome.Closed += (s, e) => {
                    IsTutorialActive = false;
                    ((App)Application.Current).ShowTrayIntroduction();
                };
                welcome.Begin();
            }

            RefreshCompactModeVisuals(true);
        }

        private void OpenSettings()
        {
            if (_settingsWin == null)
            {
                _settingsWin = new SettingsWindow(this);
                _settingsWin.Closed += (s, e) => _settingsWin = null;
                _settingsWin.Show();
            }
        }

        internal void OpenSettingsFromTray()
        {
            if (IsTutorialActive) return;

            if (_settingsWin == null)
            {
                OpenSettings();
                return;
            }

            if (_settingsWin.WindowState == WindowState.Minimized)
                _settingsWin.WindowState = WindowState.Normal;

            _settingsWin.Show();
            _settingsWin.Activate();
        }

        internal void ToggleOverlayFromTray()
        {
            if (IsTutorialActive) return;

            if (IsVisible)
            {
                Hide();
                return;
            }

            Show();
            UpdateWindowPosition();
        }

        internal void ExitApplication()
        {
            _settingsWin?.SaveBeforeAppExit();
            Application.Current.Shutdown();
        }

        private void GameLoop_Tick(object? sender, EventArgs e)
        {
            bool shiftDown = (GetAsyncKeyState(0x10) & 0x8000) != 0; // VK_SHIFT
            RefreshContestedKeys();
            TickDiagnostics();

            bool k1 = KeyHeld(KeySmudge, shiftDown);
            bool k2 = KeyHeld(KeyCooldown, shiftDown);
            bool k3 = KeyHeld(KeyHunt, shiftDown);
            bool k4 = KeyHeld(KeyObambo, shiftDown);
            bool k5 = KeyHeld(KeySpeedReset, shiftDown);
            bool k6 = KeyHeld(KeyBloodMoon, shiftDown);
            bool k7 = KeyHeld(KeyCursedHunt, shiftDown);
            bool space = KeyHeld(KeySpeedTap, shiftDown);
            bool home = KeyHeld(KeySettings, shiftDown);
            bool kEv = KeyHeld(KeyEvidence, shiftDown);
            bool kClr = KeyHeld(KeyClear, shiftDown);
            bool kToggleEv = KeyHeld(KeyToggleEv, shiftDown);
            bool kMap = KeyHeld(KeyMap, shiftDown);

            bool kEv1 = KeyHeld(KeyEv1, shiftDown);
            bool kEv2 = KeyHeld(KeyEv2, shiftDown);
            bool kEv3 = KeyHeld(KeyEv3, shiftDown);
            bool kEv4 = KeyHeld(KeyEv4, shiftDown);
            bool kEv5 = KeyHeld(KeyEv5, shiftDown);
            bool kEv6 = KeyHeld(KeyEv6, shiftDown);
            bool kEv7 = KeyHeld(KeyEv7, shiftDown);

            bool pageUp = (GetAsyncKeyState(0x21) & 0x8000) != 0;
            bool pageDown = (GetAsyncKeyState(0x22) & 0x8000) != 0;

            // A binding must never fire while its own letter is being typed into a field. Gated on
            // this app being foreground, so a stale focused field can never deaden hotkeys in game.
            // The held-key bookkeeping below still runs, so releasing the key is not a fresh press.
            bool typing = OwnProcessForeground()
                && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;
            bool isAppFocused = !typing && IsGameOrOverlayFocused();

            if (!IsTutorialActive && home && !_homeLast && isAppFocused)
            {
                if (_settingsWin == null) OpenSettings();
                else _settingsWin.Close();
            }

            if (!IsTutorialActive && isAppFocused)
            {
                if (k1 && !_k1Last && IsModuleOn(ModuleId.Smudge)) ToggleSmudge();
                if (k2 && !_k2Last && IsModuleOn(ModuleId.Cooldown)) ToggleCooldown();
                if (k3 && !_k3Last && IsModuleOn(ModuleId.Hunt)) ToggleHunt();
                if (k4 && !_k4Last && IsModuleOn(ModuleId.Obambo)) ToggleObambo();
                if (k5 && !_k5Last && IsModuleOn(ModuleId.SpeedTap)) ResetSpeedTap(false);
                if (space && !_spaceLast && IsModuleOn(ModuleId.SpeedTap)) RecordSpeedTap();

                if (k6 && !_k6Last) ToggleBloodMoon();
                if (k7 && !_k7Last) ToggleCursedHunt();

                if (kEv && !_kEvidenceLast) ToggleEvidenceWindow();
                if (kMap && !_kMapLast && (KeyMap & 0xFFFF) != (KeyMapHold & 0xFFFF)) ToggleMapWindow();
                if (kClr && !_kClearLast) ClearAll();

                if (kToggleEv && !_kToggleEvLast)
                {
                    IsOverlayEvHidden = !IsOverlayEvHidden;
                    RefreshCompactModeVisuals();
                    PlayAudio("alert");
                    ShowNotification(IsOverlayEvHidden ? "Overlay Evidence: Hidden" : "Overlay Evidence: Visible");
                }

                if (kEv1 && !_kEv1Last) HandleEvidenceShortcut(1);
                if (kEv2 && !_kEv2Last) HandleEvidenceShortcut(2);
                if (kEv3 && !_kEv3Last) HandleEvidenceShortcut(3);
                if (kEv4 && !_kEv4Last) HandleEvidenceShortcut(4);
                if (kEv5 && !_kEv5Last) HandleEvidenceShortcut(5);
                if (kEv6 && !_kEv6Last) HandleEvidenceShortcut(6);
                if (kEv7 && !_kEv7Last) HandleEvidenceShortcut(7);

                if (pageUp && !typing) { BgOpacity += 0.05; }
                if (pageDown && !typing) { BgOpacity -= 0.05; }
            }

            // Outside the focus gate so letting go always hides the map, even after alt-tabbing mid-hold.
            bool kMapHold = (GetAsyncKeyState(KeyMapHold & 0xFFFF) & 0x8000) != 0;
            UpdateMapHold(kMapHold, kMap, (!IsTutorialActive || TutorialMapHold) && isAppFocused);
            _kMapHoldLast = kMapHold;

            _k1Last = k1; _k2Last = k2; _k3Last = k3; _k4Last = k4;
            _k5Last = k5; _k6Last = k6; _k7Last = k7; _spaceLast = space; _homeLast = home;
            _kEvidenceLast = kEv; _kClearLast = kClr; _kToggleEvLast = kToggleEv; _kMapLast = kMap;

            _kEv1Last = kEv1; _kEv2Last = kEv2; _kEv3Last = kEv3;
            _kEv4Last = kEv4; _kEv5Last = kEv5; _kEv6Last = kEv6; _kEv7Last = kEv7;

            if (LastSettingsPreviewTime != DateTime.MinValue)
            {
                if ((DateTime.Now - LastSettingsPreviewTime).TotalSeconds > 2.0)
                {
                    LastSettingsPreviewTime = DateTime.MinValue;
                    RefreshCompactModeVisuals();
                }
            }

            if (ExpireModulePreviews()) RefreshCompactModeVisuals();

            // Keep the shared evidence/ghosts headers in step with their content columns so
            // the single underline spans exactly the columns that are currently visible.
            if (HdrEvidence != null) HdrEvidence.Visibility = ModEvidence.Visibility;
            if (HdrGhosts != null) HdrGhosts.Visibility = ModGhosts.Visibility;

            UpdateOverlayInputState();
            UpdateTimers();
        }

        public bool IsEvidenceWindowOpen => _evidenceWin != null && _evidenceWin.Visibility == Visibility.Visible;

        public void StartEvidenceTutorial(IReadOnlyList<string> lessonIds, Action<bool> finished)
        {
            if (_evidenceWin == null) _evidenceWin = new EvidenceWindow(this);
            _evidenceWin.StartTutorial(lessonIds, finished);
        }

        public void ToggleEvidenceWindow()
        {
            if (_evidenceWin == null)
            {
                _evidenceWin = new EvidenceWindow(this);
                _evidenceWin.Show();
            }
            else
            {
                if (_evidenceWin.Visibility == Visibility.Visible)
                {
                    _evidenceWin.Hide();
                }
                else
                {
                    _evidenceWin.Show();
                }
            }
        }

        // On a shared key a short press toggles the Maps window on release and a long one shows the map.
        // The hold key ignores Shift so the map still opens while running.
        private void UpdateMapHold(bool holdDown, bool tapDown, bool canStart)
        {
            bool shared = (KeyMap & 0xFFFF) == (KeyMapHold & 0xFFFF);

            if (holdDown && !_kMapHoldLast && canStart)
            {
                _mapHoldArmed = true;
                _mapHoldTap = shared && tapDown && !IsTutorialActive;
                _mapHoldStart = DateTime.UtcNow;
            }

            if (holdDown && _mapHoldArmed && !_mapHoldShown
                && (!shared || (DateTime.UtcNow - _mapHoldStart).TotalMilliseconds >= MapTapMaxMs))
            {
                _mapHoldShown = true;
                _mapOverlay ??= new MapOverlayWindow();
                if (!_mapOverlay.ShowSelection(DisplayIndex))
                    ShowNotification("No map selected. Pick one in the Maps window.");

                // An arrow already down when the map appears is not a press.
                _kLeftLast = _kRightLast = _kUpLast = _kDownLast = true;
            }

            if (_mapHoldShown && _mapOverlay != null && _mapOverlay.IsVisible)
            {
                bool left = (GetAsyncKeyState(0x25) & 0x8000) != 0;
                bool up = (GetAsyncKeyState(0x26) & 0x8000) != 0;
                bool right = (GetAsyncKeyState(0x27) & 0x8000) != 0;
                bool down = (GetAsyncKeyState(0x28) & 0x8000) != 0;

                if (left && !_kLeftLast) _mapOverlay.CycleFloor(-1);
                if (right && !_kRightLast) _mapOverlay.CycleFloor(1);
                if (up && !_kUpLast) _mapOverlay.CycleVersion(-1);
                if (down && !_kDownLast) _mapOverlay.CycleVersion(1);

                _kLeftLast = left; _kRightLast = right; _kUpLast = up; _kDownLast = down;

                if (GetCursorPos(out NativePoint mapCursor)) _mapOverlay.UpdateHover(mapCursor.X, mapCursor.Y, CursorVisible());
            }

            if (!holdDown && _kMapHoldLast)
            {
                if (_mapHoldShown) _mapOverlay?.HideOverlay();
                else if (_mapHoldArmed && _mapHoldTap) ToggleMapWindow();

                _mapHoldArmed = _mapHoldShown = _mapHoldTap = false;
            }
        }

        /// <summary>True while the held map is actually on screen.</summary>
        public bool IsMapHeld => _mapHoldShown && _mapOverlay != null && _mapOverlay.IsVisible;

        private MapWindow EnsureMapWindow()
        {
            if (_mapWin == null)
            {
                _mapWin = new MapWindow(this);
                _mapWin.Closed += (s, e) => _mapWin = null;
            }
            return _mapWin;
        }

        public void StartMapTutorial(Action<bool> finished)
        {
            if (!_mapDemo) _mapDemoSelection = MapSelection.Saved;
            _mapDemo = true;
            var win = EnsureMapWindow();
            win.StartTutorial(finished);
            win.Show();
            win.Activate();
        }

        /// <summary>Puts away everything the maps lesson left behind and gives back the map selected before it.</summary>
        public void EndMapDemo()
        {
            if (!_mapDemo) return;
            _mapDemo = false;

            _mapOverlay?.HideOverlay();
            _mapWin?.Close();
            if (_mapDemoSelection.Map.Length == 0) MapSelection.Clear();
            else MapSelection.Save(_mapDemoSelection.Map, _mapDemoSelection.Version, "");
        }

        public void ToggleMapWindow()
        {
            if (_mapWin == null)
            {
                EnsureMapWindow().Show();
            }
            else if (_mapWin.Visibility == Visibility.Visible)
            {
                _mapWin.Hide();
            }
            else
            {
                _mapWin.SyncSelection();
                _mapWin.Show();
                _mapWin.Activate();
            }
        }

        public void ClearAll()
        {
            _isSmudgeActive = false;
            _isCooldownActive = false;
            _isHuntActive = false;
            _isObamboActive = false;

            SmudgeText.Text = "0:00";
            CooldownText.Text = "0:00";
            HuntText.Text = "0:00";
            ObamboText.Text = "0:00";

            SmudgeTitle.Foreground = GetBrush("#FFDDDDDD");
            CooldownTitle.Foreground = GetBrush("#FFDDDDDD");
            HuntTitle.Foreground = GetBrush("#FFDDDDDD");
            ObamboLabel.Foreground = GetBrush("#FFDDDDDD");
            SpeedLabel.Foreground = GetBrush("#FFDDDDDD");

            ResetPulse(SmudgeText);
            ResetPulse(CooldownText);
            ResetPulse(HuntText);

            ResetSpeedTap(false);
            // Local timers and modifiers clear now; the shared board waits for the room's own reset.
            _evidenceWin?.ResetTracker();

            IsBloodMoonActive = false;
            IsCursedHunt = false;

            SpeedText.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
            BloodMoonIcon.Fill = GetBrush("#FF2A2A2E");
            CursedIcon.Fill = GetBrush("#FF2A2A2E");

            UpdateSpeedDisplay();
            RefreshCompactModeVisuals(false, true);
            PlayAudio("alert");
        }

        private void UpdateSpeedDisplay()
        {
            if (SpeedLabel != null)
            {
                double effectiveSpeed = SpeedMultiplierSetting + (IsBloodMoonActive ? 0.15 : 0.0);
                SpeedLabel.Text = $"SPEED ({Math.Round(effectiveSpeed * 100)}%)";
            }
        }

        public void ToggleBloodMoon()
        {
            IsBloodMoonActive = !IsBloodMoonActive;

            PlayAudio(IsBloodMoonActive ? "moonenabled" : "moondisabled");

            if (IsBloodMoonActive)
            {
                SpeedLabel.Foreground = GetBrush("#FFFF5555");
                SpeedText.Foreground = GetBrush("#FFFF5555");
                BloodMoonIcon.Fill = GetBrush("#FFFF5555");
            }
            else
            {
                SpeedLabel.Foreground = _recentTaps.Count > 0 ? GetBrush("#FFB455FF") : GetBrush("#FFDDDDDD");
                SpeedText.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
                BloodMoonIcon.Fill = GetBrush("#FF2A2A2E");
            }

            UpdateSpeedDisplay();
            RefreshCompactModeVisuals(false, !IsBloodMoonActive);

            if (ModBloodMoon.Visibility != Visibility.Visible)
            {
                ShowNotification("Blood Moon: " + (IsBloodMoonActive ? "Enabled" : "Disabled"));
            }
        }

        public void ToggleCursedHunt()
        {
            IsCursedHunt = !IsCursedHunt;

            PlayAudio(IsCursedHunt ? "cursedenabled" : "curseddisabled");

            if (IsCursedHunt)
            {
                CursedIcon.Fill = GetBrush("#FFB455FF");
            }
            else
            {
                CursedIcon.Fill = GetBrush("#FF2A2A2E");
            }

            RefreshCompactModeVisuals(false, !IsCursedHunt);

            if (ModCursed.Visibility != Visibility.Visible)
            {
                ShowNotification("Cursed Hunt: " + (IsCursedHunt ? "Enabled" : "Disabled"));
            }
        }

        // The slowest step that still counts as one walk: Deogen's 0.4 m/s at the current multiplier, plus room
        // for a slow tapper. A flat 2.5 s dropped every such sample at a 50% Speed Multiplier.
        private const double SlowestGhostSpeed = 0.4;
        private const double SlowTapAllowance = 0.6;
        private const double MinTapGapSeconds = 2.5;

        private double TapGapSeconds()
        {
            double multiplier = SpeedMultiplierSetting + (IsBloodMoonActive ? 0.15 : 0.0);
            double slowestInterval = 1.0 / (SlowestGhostSpeed * multiplier) - 0.075;
            return Math.Max(MinTapGapSeconds, slowestInterval + SlowTapAllowance);
        }

        public void RecordSpeedTap()
        {
            DateTime now = DateTime.Now;

            if (_recentTaps.Count > 0 && (now - _recentTaps[_recentTaps.Count - 1]).TotalSeconds > TapGapSeconds())
            {
                _recentTaps.Clear();
            }

            _recentTaps.Add(now);
            _evidenceWin?.RecordSpeedTap(now, SpeedMultiplierSetting, IsBloodMoonActive);

            if (!IsBloodMoonActive) SpeedLabel.Foreground = GetBrush("#FFB455FF");

            if (_recentTaps.Count > 1)
            {
                double totalSeconds = (now - _recentTaps[0]).TotalSeconds;
                int intervals = _recentTaps.Count - 1;
                double avgSecondsBetweenSteps = totalSeconds / intervals;

                double effectiveSpeedSetting = SpeedMultiplierSetting + (IsBloodMoonActive ? 0.15 : 0.0);

                double rawSpeed = 1.0 / (avgSecondsBetweenSteps + 0.075);
                double trueSpeed = rawSpeed / effectiveSpeedSetting;

                SpeedText.Text = trueSpeed.ToString("0.00");
            }
            else
            {
                SpeedText.Text = "...";
            }

            if (_recentTaps.Count > 6)
            {
                _recentTaps.RemoveAt(0);
            }

            RefreshCompactModeVisuals();
        }

        public void ResetSpeedTap(bool autoTimeout)
        {
            _recentTaps.Clear();
            SpeedText.Text = "-";

            if (!IsBloodMoonActive) SpeedLabel.Foreground = GetBrush("#FFDDDDDD");

            if (!autoTimeout)
            {
                _evidenceWin?.ClearSpeedHighlight();
            }

            RefreshCompactModeVisuals(false, !autoTimeout);
        }

        public void ToggleSmudge()
        {
            if (_isSmudgeActive)
            {
                _isSmudgeActive = false;
                SmudgeText.Text = "0:00";
                SmudgeTitle.Foreground = GetBrush("#FFDDDDDD");
                ResetPulse(SmudgeText);
                PlayAudio("alert_close");
                RefreshCompactModeVisuals(false, true);
            }
            else
            {
                _smudgeEndTime = DateTime.Now.AddSeconds(180);
                _smudgeDemon = false; _warnedDemon = false;
                _smudgeStandard = false; _warnedStandard = false;
                _smudgeSpirit = false; _warnedSpirit = false;
                _smudgeTick = 0;
                _isSmudgeActive = true;
                SmudgeTitle.Foreground = GetBrush("#FFB455FF");
                PlayAudio("alert");
                RefreshCompactModeVisuals();
            }
        }

        public void ToggleCooldown()
        {
            if (_isCooldownActive)
            {
                _isCooldownActive = false;
                CooldownText.Text = "0:00";
                CooldownTitle.Foreground = GetBrush("#FFDDDDDD");
                ResetPulse(CooldownText);
                PlayAudio("alert_close");
                RefreshCompactModeVisuals(false, true);
            }
            else
            {
                _cooldownEndTime = DateTime.Now.AddSeconds(25);
                _cdDemonWarned = false; _cdDemonAlert = false;
                _cdStandardWarned = false;
                _cooldownTick = 26;
                _isCooldownActive = true;
                CooldownTitle.Foreground = GetBrush("#FFB455FF");
                PlayAudio("alert");
                RefreshCompactModeVisuals();
            }
        }

        public void ToggleHunt()
        {
            if (_isHuntActive)
            {
                _isHuntActive = false;
                HuntText.Text = "0:00";
                HuntTitle.Foreground = GetBrush("#FFDDDDDD");
                ResetPulse(HuntText);
                PlayAudio("alert_close");
                RefreshCompactModeVisuals(false, true);
            }
            else
            {
                double duration = BaseHuntDuration + (IsCursedHunt ? 20 : 0);
                _huntEndTime = DateTime.Now.AddSeconds(duration);
                _huntWarned = false;
                _huntTick = (int)duration + 1;
                _isHuntActive = true;
                HuntTitle.Foreground = GetBrush("#FFB455FF");
                PlayAudio("alert");
                RefreshCompactModeVisuals();
            }
        }

        public void ToggleObambo()
        {
            if (_isObamboActive)
            {
                _isObamboActive = false;
                ObamboText.Text = "0:00";
                ObamboLabel.Text = "OBAMBO";
                ObamboLabel.Foreground = GetBrush("#FFDDDDDD");
                PlayAudio("alert");
                RefreshCompactModeVisuals(false, true);
            }
            else
            {
                _obamboStartTime = DateTime.Now;
                _obamboNextTargetTime = _obamboStartTime.AddSeconds(60);
                _obamboIsFast = false;
                _isObamboActive = true;
                ObamboLabel.Text = "OBAMBO (1.45m/s)";
                ObamboLabel.Foreground = GetBrush("#FFB455FF");
                PlayAudio("alert");
                RefreshCompactModeVisuals();
            }
        }

        private string FormatTime(double seconds, bool isCountdown = true)
        {
            double displaySeconds = isCountdown ? Math.Ceiling(Math.Max(0, seconds)) : Math.Max(0, seconds);
            return TimeSpan.FromSeconds(displaySeconds).ToString(@"m\:ss");
        }

        private void UpdateTimers()
        {
            DateTime now = DateTime.Now;

            if (_isSmudgeActive)
            {
                double remaining = (_smudgeEndTime - now).TotalSeconds;
                int currentSec = (int)Math.Ceiling(remaining);

                if (remaining <= 126.5 && !_warnedDemon) { _warnedDemon = true; PlayAudio("demonsmudge"); }
                if (currentSec <= 125 && currentSec > 120 && currentSec != _smudgeTick)
                {
                    PlayAudio((currentSec - 120).ToString());
                    _smudgeTick = currentSec;
                    TriggerPulse(SmudgeText);
                }
                if (remaining <= 120 && !_smudgeDemon)
                {
                    _smudgeDemon = true;
                    PlayAudio("alert_close");
                    ResetPulse(SmudgeText);
                }

                if (remaining <= 96.5 && !_warnedStandard) { _warnedStandard = true; PlayAudio("standardsmudge"); }
                if (currentSec <= 95 && currentSec > 90 && currentSec != _smudgeTick)
                {
                    PlayAudio((currentSec - 90).ToString());
                    _smudgeTick = currentSec;
                    TriggerPulse(SmudgeText);
                }
                if (remaining <= 90 && !_smudgeStandard)
                {
                    _smudgeStandard = true;
                    PlayAudio("alert_close");
                    ResetPulse(SmudgeText);
                }

                if (remaining <= 6.5 && !_warnedSpirit) { _warnedSpirit = true; PlayAudio("spiritsmudge"); }
                if (currentSec <= 5 && currentSec > 0 && currentSec != _smudgeTick)
                {
                    PlayAudio(currentSec.ToString());
                    _smudgeTick = currentSec;
                    TriggerPulse(SmudgeText);
                }
                if (remaining <= 0 && !_smudgeSpirit)
                {
                    _smudgeSpirit = true;
                    PlayAudio("alert_close");
                    _isSmudgeActive = false;
                    SmudgeTitle.Foreground = GetBrush("#FFDDDDDD");
                    RefreshCompactModeVisuals();
                    ResetPulse(SmudgeText);
                }

                if (_isSmudgeActive) { SmudgeText.Text = FormatTime(remaining); }
                else { SmudgeText.Text = "0:00"; }
            }

            if (_isCooldownActive)
            {
                double remaining = (_cooldownEndTime - now).TotalSeconds;
                int currentSec = (int)Math.Ceiling(remaining);

                if (remaining <= 11.5 && !_cdDemonWarned) { _cdDemonWarned = true; PlayAudio("demoncooldown"); }
                if (currentSec <= 10 && currentSec > 5 && currentSec != _cooldownTick)
                {
                    PlayAudio((currentSec - 5).ToString());
                    _cooldownTick = currentSec;
                    TriggerPulse(CooldownText);
                }
                if (remaining <= 5 && !_cdDemonAlert)
                {
                    _cdDemonAlert = true;
                    PlayAudio("alert_close");
                    ResetPulse(CooldownText);
                }

                if (remaining <= 6.5 && !_cdStandardWarned) { _cdStandardWarned = true; PlayAudio("standardcooldown"); }
                if (currentSec <= 5 && currentSec > 0 && currentSec != _cooldownTick)
                {
                    PlayAudio(currentSec.ToString());
                    _cooldownTick = currentSec;
                    TriggerPulse(CooldownText);
                }

                if (remaining <= 0)
                {
                    _isCooldownActive = false;
                    PlayAudio("alert_close");
                    CooldownTitle.Foreground = GetBrush("#FFDDDDDD");
                    CooldownText.Text = "0:00";
                    RefreshCompactModeVisuals();
                    ResetPulse(CooldownText);
                }
                else { CooldownText.Text = FormatTime(remaining); }
            }

            if (_isHuntActive)
            {
                double remaining = (_huntEndTime - now).TotalSeconds;
                int currentSec = (int)Math.Ceiling(remaining);

                if (remaining <= 6.5 && !_huntWarned) { _huntWarned = true; PlayAudio("huntending"); }
                if (currentSec <= 5 && currentSec > 0 && currentSec != _huntTick)
                {
                    PlayAudio(currentSec.ToString());
                    _huntTick = currentSec;
                    TriggerPulse(HuntText);
                }

                if (remaining <= 0)
                {
                    _isHuntActive = false;
                    PlayAudio("alert_close");
                    HuntTitle.Foreground = GetBrush("#FFDDDDDD");
                    HuntText.Text = "0:00";
                    RefreshCompactModeVisuals();
                    ResetPulse(HuntText);
                }
                else { HuntText.Text = FormatTime(remaining); }
            }

            if (_isObamboActive)
            {
                double elapsed = (now - _obamboStartTime).TotalSeconds;
                double remainingToShift = (_obamboNextTargetTime - now).TotalSeconds;

                if (remainingToShift <= 0)
                {
                    _obamboIsFast = !_obamboIsFast;
                    ObamboLabel.Text = _obamboIsFast ? "OBAMBO (1.96m/s)" : "OBAMBO (1.45m/s)";
                    ObamboLabel.Foreground = GetBrush(_obamboIsFast ? "#FFFF5555" : "#FFB455FF");
                    _obamboNextTargetTime = _obamboNextTargetTime.AddSeconds(120);
                    PlayAudio("alert");
                }

                ObamboText.Text = FormatTime(elapsed, false);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            StopDiagnostics();
            StopDiscordStatus();
            base.OnClosed(e);
            Application.Current.Shutdown();
        }
    }
}
