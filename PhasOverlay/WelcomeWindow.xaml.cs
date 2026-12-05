using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Input;

namespace PhasOverlay
{
    public partial class WelcomeWindow : Window
    {
        private MainWindow _main;
        private DispatcherTimer _inputTimer;
        private bool _isLoaded = false;

        private class TeachStep
        {
            public string LessonId = "";
            public string[] Walkthrough = Array.Empty<string>();
            public string Subtitle = "";
            public string Title = "";
            public string Body = "";
            public string Hint = "";
            public string HintTail = "";
            public string Note = "";
            public int PressesEach = 1;
            public string CountLabel = "presses";
            public bool PlaysTutorialFootsteps = false;
            public bool RampsFootsteps = false;
            public bool ShowsOverlayGhosts = false;
            public bool ShowsOverlayEvidence = false;
            public bool StartsEvidenceTutorial = false;
            public bool StartsMapTutorial = false;
            public bool HoldsMap = false;
            public string FollowUpHint = "";
            public string FollowUpHintTail = "";
            public (string Name, string Line)[] Board = Array.Empty<(string, string)>();
            public (Func<MainWindow, int> Key, Action<MainWindow> Act)? FollowUp = null;
            public string ThenHint = "";
            public string ThenHintTail = "";
            public (Func<MainWindow, int> Key, Action<MainWindow> Act)? ThenFollowUp = null;
            public (Func<MainWindow, int> Key, Action<MainWindow> Act)[] Inputs =
                Array.Empty<(Func<MainWindow, int>, Action<MainWindow>)>();
        }

        // What a Keys lesson from Lessons.cs teaches, by lesson id.
        private static readonly Dictionary<string, TeachStep> KeyLessons = new()
        {
            ["timers"] = new TeachStep
            {
                Subtitle = "TIMERS",
                Title = "Timers",
                Body = "Press each one to trigger the timer, press it again to cancel it.",
                Hint = "Press each key",
                Board = new[]
                {
                    ("Smudge", "Start as you smudge, tells you when the ghost can hunt again."),
                    ("Cooldown", "Start after a hunt ends or after it burned a crucifix, shows time left until it can hunt again."),
                    ("Hunt", "Start when it begins hunting. Shows the time left."),
                    ("Obambo", "Start as you open the front door to track its state.")
                },
                FollowUpHint = "Now press",
                FollowUpHintTail = "again to cancel Smudge",
                FollowUp = (m => m.KeySmudge, m => m.ToggleSmudge()),
                ThenHint = "Press",
                ThenHintTail = "to clear every timer at once",
                ThenFollowUp = (m => m.KeyClear, m => m.ClearAll()),
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[]
                {
                    (m => m.KeySmudge, m => m.ToggleSmudge()),
                    (m => m.KeyCooldown, m => m.ToggleCooldown()),
                    (m => m.KeyHunt, m => m.ToggleHunt()),
                    (m => m.KeyObambo, m => m.ToggleObambo())
                }
            },
            ["modifiers"] = new TeachStep
            {
                Subtitle = "MODIFIERS",
                Title = "Environmental Modifiers",
                Body = "A Blood Moon makes the ghost faster while a cursed hunt increases the duration of a hunt. Toggle these modifiers to make sure the overlay keeps track of them.",
                Hint = "Press", HintTail = "to toggle both",
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[]
                {
                    (m => m.KeyBloodMoon, m => m.ToggleBloodMoon()),
                    (m => m.KeyCursedHunt, m => m.ToggleCursedHunt())
                }
            },
            ["speed"] = new TeachStep
            {
                Subtitle = "GHOST SPEED",
                Title = "Identify Ghost Speeds",
                Body = "Use tap to speed to help identify the speed of a ghost during a hunt, allowing you to narrow down the possible ghost list even further.",
                Note = "Ghosts that match your tapped speed are marked with footsteps in the evidence tracker.",
                Hint = "Tap", HintTail = "in rhythm, ten times",
                PressesEach = 10,
                CountLabel = "taps",
                PlaysTutorialFootsteps = true,
                FollowUpHint = "Reading locked. Press",
                FollowUpHintTail = "to clear the speed",
                FollowUp = (m => m.KeySpeedReset, m => m.ResetSpeedTap(false)),
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[] { (m => m.KeySpeedTap, m => m.RecordSpeedTap()) }
            },
            ["evidence-keys"] = new TeachStep
            {
                Subtitle = "EVIDENCE HOTKEYS",
                Title = "Mark Evidence In A Match",
                Body = "Each evidence has its own key, so you can mark it without leaving the game. The overlay narrows the possible ghosts as you go.",
                Note = "Each possible ghost has a behaviour listed to help you figure out what the last ghost might be.",
                Hint = "Press each key",
                Board = new[]
                {
                    ("EMF Level 5", ""),
                    ("Ultraviolet", ""),
                    ("Ghost Orb", "")
                },
                ShowsOverlayEvidence = true,
                FollowUpHint = "Now press",
                FollowUpHintTail = "to clear the evidence",
                FollowUp = (m => m.KeyClear, m => m.ClearAll()),
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[]
                {
                    (m => m.KeyEv1, m => m.TutorialEvidenceKey(1)),
                    (m => m.KeyEv3, m => m.TutorialEvidenceKey(3)),
                    (m => m.KeyEv5, m => m.TutorialEvidenceKey(5))
                }
            },
            ["map-hold"] = new TeachStep
            {
                Subtitle = "MAP OVERLAY",
                Title = "Bring Up The Map",
                Body = "Holding the key shows your selected map over the whole screen, even while you are running. Let go and it disappears.",
                Note = "While the map is up, the left and right arrow keys change floor.",
                Hint = "Hold", HintTail = "to bring up the map",
                HoldsMap = true,
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[] { (m => m.KeyMapHold, m => { }) }
            },
            ["chase-tap"] = new TeachStep
            {
                Subtitle = "GHOST SPEED",
                Title = "Tap Through A Chase",
                Body = "A ghost that sees you speeds up. Keep tapping as the footsteps get faster and the list narrows to ghosts that can move like that. LOS marks a ghost that only fits with line of sight.",
                Hint = "Tap", HintTail = "along with the footsteps",
                PressesEach = 48,
                CountLabel = "taps",
                PlaysTutorialFootsteps = true,
                RampsFootsteps = true,
                ShowsOverlayGhosts = true,
                FollowUpHint = "Reading locked. Press",
                FollowUpHintTail = "to clear the speed",
                FollowUp = (m => m.KeySpeedReset, m => m.ResetSpeedTap(false)),
                Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[] { (m => m.KeySpeedTap, m => m.RecordSpeedTap()) }
            }
        };

        private readonly bool _firstRun;
        private readonly List<TeachStep> _steps;
        private readonly List<(Border Cap, TextBlock Text)> _inputCaps = new();
        private bool _finished;

        private int _stepIndex = -1;              // -1 = welcome screen
        private int[] _pressCounts = Array.Empty<int>();
        private bool[] _keyLast = Array.Empty<bool>();
        private bool _stepSatisfied = false;
        private bool _awaitingFollowUp = false;
        private bool _followUpKeyLast = false;
        private bool _onThenFollowUp = false;
        private bool _evidenceTutorialRunning = false;
        private bool _mapTutorialRunning = false;
        private bool _mapHoldSeen = false;
        private bool _capturingSettingsKey = false;
        private CancellationTokenSource? _tutorialFootstepCancel;
        private bool _tutorialFootstepLoaded = false;
        private const string TutorialFootstepAlias = "welcome_footstep";

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        private static extern long mciSendString(string command, string? returnValue, int returnLength, IntPtr winHandle);

        public WelcomeWindow(MainWindow main, IReadOnlyList<Lesson> lessons, bool firstRun)
        {
            InitializeComponent();
            _main = main;
            _firstRun = firstRun;
            _steps = BuildSteps(lessons);

            _inputTimer = new DispatcherTimer();
            _inputTimer.Interval = TimeSpan.FromMilliseconds(50);
            _inputTimer.Tick += InputTimer_Tick;
            _inputTimer.Start();

            // Only the first run may push this window's default settings onto the overlay.
            if (_firstRun)
            {
                _isLoaded = true;
                UpdateSliderLabels();
                RefreshSetupSettingsKey();
                RefreshWeeklyComboItem();

                Difficulty_SelectionChanged(null, null);
                _main.WeeklyDataStateChanged += OnWeeklyDataStateChanged;
            }

            WindowFit.Attach(this, () => _main.DisplayIndex);
            this.Closed += (s, e) =>
            {
                // Closed some other way (Alt+F4) mid-step: stop its timers and give back the map it picked.
                if (!_finished) CleanUpDemo();
                _main.WeeklyDataStateChanged -= OnWeeklyDataStateChanged;
                _inputTimer.Stop();
                _main.TutorialMapHold = false;
                _main.TutorialShowsGhosts = false;
                _main.EndEvidenceKeyLesson();
                CloseTutorialFootsteps();
            };
        }

        private static List<TeachStep> BuildSteps(IReadOnlyList<Lesson> lessons)
        {
            var steps = new List<TeachStep>();
            for (int i = 0; i < lessons.Count; i++)
            {
                Lesson lesson = lessons[i];
                if (lesson.Surface == LessonSurface.Keys)
                {
                    if (KeyLessons.TryGetValue(lesson.Id, out var step))
                    {
                        step.LessonId = lesson.Id;
                        steps.Add(step);
                    }
                    else
                    {
                        AppLog.Warn($"Lesson {lesson.Id} has no steps and was left out");
                    }
                    continue;
                }

                var together = new List<string> { lesson.Id };
                while (i + 1 < lessons.Count && lessons[i + 1].Surface == lesson.Surface) together.Add(lessons[++i].Id);
                steps.Add(lesson.Surface == LessonSurface.Evidence ? EvidenceGate(together) : MapsGate(together));
            }
            return steps;
        }

        private static TeachStep EvidenceGate(List<string> lessons) => new TeachStep
        {
            Walkthrough = lessons.ToArray(),
            Subtitle = "EVIDENCE",
            Title = "Learn The Evidence Tracker",
            Body = "The evidence tracker narrows down possible ghosts using evidence, hunt behaviour and speed. Open it for a short guided walkthrough of the basics.",
            Hint = "Press", HintTail = "to begin the walkthrough",
            StartsEvidenceTutorial = true,
            Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[] { (m => m.KeyEvidence, m => { }) }
        };

        private static TeachStep MapsGate(List<string> lessons) => new TeachStep
        {
            Walkthrough = lessons.ToArray(),
            Subtitle = "MAPS",
            Title = "Find Your Way Around",
            Body = "Every map has a floor plan showing where each cursed possession spawns and where the power boxes are. Open the maps to take a look.",
            Hint = "Press", HintTail = "to open the maps",
            StartsMapTutorial = true,
            Inputs = new (Func<MainWindow, int>, Action<MainWindow>)[] { (m => m.KeyMap, m => { }) }
        };

        /// <summary>The first run opens on the welcome screen. Anything else goes straight to its first lesson.</summary>
        public void Begin()
        {
            if (_firstRun)
            {
                Show();
                return;
            }

            Opacity = 0;
            Show();
            Step1.Visibility = Visibility.Collapsed;
            StepTeach.Visibility = Visibility.Visible;
            TxtProgress.Visibility = Visibility.Collapsed;
            if (_steps.Count == 0) FinishLessons();
            else ShowStep(0);
        }

        private void UpdateSliderLabels()
        {
            if (ScaleValueLabel != null) ScaleValueLabel.Text = $"{Math.Round(SldScale.Value * 100)}%";
            if (OpacityValueLabel != null) OpacityValueLabel.Text = $"{Math.Round(SldOpacity.Value * 100)}%";
        }

        private void RefreshSetupSettingsKey()
        {
            BtnSetupSettingsKey.Content = $"[ {MainWindow.FormatKeyName(_main.KeySettings)} ]  CHANGE KEY";
            BtnSetupSettingsKey.ClearValue(Control.ForegroundProperty);
        }

        private void SetupSettingsKey_Click(object sender, RoutedEventArgs e)
        {
            _capturingSettingsKey = true;
            BtnSetupSettingsKey.Content = "[ PRESS ANY KEY ]";
            BtnSetupSettingsKey.Foreground = GetBrush("#FFB455FF");
            BtnSetupSettingsKey.Focus();
        }

        private void SetupShortcut_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturingSettingsKey) return;

            e.Handled = true;
            if (e.Key == Key.Escape)
            {
                _capturingSettingsKey = false;
                RefreshSetupSettingsKey();
                return;
            }

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.LeftShift || key == Key.RightShift || key == Key.LeftCtrl || key == Key.RightCtrl
                || key == Key.LeftAlt || key == Key.RightAlt || key == Key.System)
            {
                return;
            }

            int newKey = KeyInterop.VirtualKeyFromKey(key);
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) newKey |= MainWindow.ShiftFlag;

            _main.SyncKeybind("Settings", newKey);
            _capturingSettingsKey = false;
            RefreshSetupSettingsKey();
        }

        /// <summary>Shows the Weekly combo item with its label only when a weekly is cached.</summary>
        private void RefreshWeeklyComboItem()
        {
            var w = WeeklyDataService.GetWeekly();
            if (w != null)
            {
                ItemWeekly.Content = w.Label;
                ItemWeekly.ToolTip = w.Tooltip;
                ItemWeekly.Visibility = Visibility.Visible;
            }
            else
            {
                ItemWeekly.Content = "Weekly";
                ItemWeekly.ToolTip = null;
                ItemWeekly.Visibility = Visibility.Collapsed;
            }
        }

        private void OnWeeklyDataStateChanged(WeeklyUpdateResult result)
        {
            if (result != WeeklyUpdateResult.Updated) return;

            RefreshWeeklyComboItem();
            if (CmbDifficulty.SelectedIndex == MainWindow.DiffWeekly)
                Difficulty_SelectionChanged(null, null);
        }

        private void NextStep_Click(object sender, RoutedEventArgs e)
        {
            Step1.Visibility = Visibility.Collapsed;
            StepTeach.Visibility = Visibility.Visible;
            TxtProgress.Visibility = Visibility.Collapsed;

            if (_steps.Count == 0) ShowSetup();
            else ShowStep(0);
        }

        private void MoveToNextStep()
        {
            if (_stepIndex + 1 < _steps.Count)
            {
                ShowStep(_stepIndex + 1);
                return;
            }

            if (_firstRun) ShowSetup();
            else FinishLessons();
        }

        private void FinishLessons()
        {
            if (_finished) return;

            _finished = true;
            CleanUpDemo();
            _inputTimer.Stop();
            Close();
        }

        private void ShowSetup()
        {
            CleanUpDemo();

            ProgressTrack.Visibility = Visibility.Hidden;
            StepTeach.Visibility = Visibility.Collapsed;
            Step3.Visibility = Visibility.Visible;
            StepSubtitle.Text = "YOUR SETUP";
            BtnFinish.Visibility = Visibility.Visible;
        }

        private void ShowStep(int index)
        {
            StopTutorialFootsteps();

            TeachStep s = _steps[index];

            // The lesson before it was skipped and no map is selected, so the held map has nothing to show.
            if (s.HoldsMap && MapSelection.Current() == null)
            {
                _stepIndex = index;
                LessonStore.MarkSeen(new[] { s.LessonId });
                MoveToNextStep();
                return;
            }

            _stepIndex = index;
            _stepSatisfied = false;
            _awaitingFollowUp = false;
            _followUpKeyLast = false;
            _onThenFollowUp = false;
            _mapHoldSeen = false;

            ShowProgress(index);

            if (!_firstRun && s.Walkthrough.Length > 0)
            {
                if (s.StartsEvidenceTutorial) StartEvidenceTutorial();
                else StartMapTutorial();
                return;
            }

            Opacity = 1;
            _main.TutorialShowsGhosts = s.ShowsOverlayGhosts;
            if (s.ShowsOverlayEvidence) _main.BeginEvidenceKeyLesson();
            else _main.EndEvidenceKeyLesson();

            _pressCounts = new int[s.Inputs.Length];
            _keyLast = new bool[s.Inputs.Length];
            bool shiftDown = (GetAsyncKeyState(0x10) & 0x8000) != 0;
            for (int i = 0; i < s.Inputs.Length; i++)
            {
                _keyLast[i] = MainWindow.KeyHeld(s.Inputs[i].Key(_main), shiftDown);
            }

            StepSubtitle.Text = s.Subtitle;
            TeachTitle.Text = s.Title;
            TeachBody.Text = s.Body;

            TeachNote.Text = s.Note;
            TeachNoteBox.Visibility = string.IsNullOrEmpty(s.Note) ? Visibility.Collapsed : Visibility.Visible;

            TeachHint.Text = s.Hint;
            TeachHintTail.Text = s.HintTail;
            TeachHint.Visibility = Visibility.Visible;
            TeachHintTail.Visibility = Visibility.Visible;

            ResetKeyCap(TeachKeyCap, TeachKeyText);
            ResetKeyCap(TeachKeyCap2, TeachKeyText2);
            BuildBoard(s);
            if (s.Board.Length == 0)
            {
                TeachKeyText.Text = MainWindow.FormatKeyName(s.Inputs[0].Key(_main));
                TeachKeyCap.Visibility = Visibility.Visible;

                bool twoKeys = s.Inputs.Length > 1;
                if (twoKeys) TeachKeyText2.Text = MainWindow.FormatKeyName(s.Inputs[1].Key(_main));
                TeachKeyCap2.Visibility = twoKeys ? Visibility.Visible : Visibility.Collapsed;
                _inputCaps.Add((TeachKeyCap, TeachKeyText));
                _inputCaps.Add((TeachKeyCap2, TeachKeyText2));
            }
            else
            {
                TeachKeyCap.Visibility = Visibility.Collapsed;
                TeachKeyCap2.Visibility = Visibility.Collapsed;
            }
            TeachHintTail.Visibility = string.IsNullOrEmpty(s.HintTail) ? Visibility.Collapsed : Visibility.Visible;

            TeachBox.Background = GetBrush("#14B455FF");
            TeachBox.BorderBrush = GetBrush("#40B455FF");

            RefreshProgressHint();

            if (s.PlaysTutorialFootsteps) StartTutorialFootsteps();
        }

        private void ShowProgress(int index)
        {
            ProgressTrack.Visibility = Visibility.Visible;
            ProgressDone.Width = new GridLength(index + 1, GridUnitType.Star);
            ProgressLeft.Width = new GridLength(_steps.Count - index - 1, GridUnitType.Star);
        }

        private void BuildBoard(TeachStep s)
        {
            _inputCaps.Clear();
            TeachBoard.Children.Clear();
            TeachBoard.Visibility = s.Board.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            for (int i = 0; i < s.Board.Length; i++)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock { Text = s.Board[i].Name, FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
                var line = new TextBlock { Text = s.Board[i].Line, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                line.SetResourceReference(TextBlock.ForegroundProperty, "B_FFAAAAAA");
                Grid.SetColumn(line, 1);

                var keyText = new TextBlock { Text = MainWindow.FormatKeyName(s.Inputs[i].Key(_main)), Style = (Style)FindResource("KeyCapText") };
                var cap = new Border { Style = (Style)FindResource("KeyCap"), Child = keyText };
                Grid.SetColumn(cap, 2);

                row.Children.Add(name);
                row.Children.Add(line);
                row.Children.Add(cap);

                var card = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(12, 7, 8, 7), Margin = new Thickness(0, 0, 0, 6), Child = row };
                row.Margin = new Thickness(0);
                card.SetResourceReference(Border.BackgroundProperty, "B_FF161618");
                card.SetResourceReference(Border.BorderBrushProperty, "B_FF252528");
                TeachBoard.Children.Add(card);
                _inputCaps.Add((cap, keyText));
            }
        }

        private void SkipLesson_Click(object sender, RoutedEventArgs e)
        {
            if (_stepIndex < 0 || _stepIndex >= _steps.Count) return;

            TeachStep s = _steps[_stepIndex];
            LessonStore.MarkSeen(s.Walkthrough.Length > 0 ? s.Walkthrough : new[] { s.LessonId });
            _stepSatisfied = true;
            CleanUpDemo();
            MoveToNextStep();
        }

        private void RefreshProgressHint()
        {
            TeachStep s = _steps[_stepIndex];
            bool counted = s.PressesEach > 1;

            if (!counted || _stepSatisfied)
            {
                TeachProgressHint.Visibility = Visibility.Collapsed;
                return;
            }

            TeachProgressHint.Text = $"{_pressCounts[0]} / {s.PressesEach} {s.CountLabel}";
            TeachProgressHint.Visibility = Visibility.Visible;
        }

        private void BeginFollowUp(TeachStep s, bool shiftDown)
        {
            if (!s.FollowUp.HasValue) return;

            _awaitingFollowUp = true;
            StopTutorialFootsteps();
            ShowFollowUp(s.FollowUp.Value, s.FollowUpHint, s.FollowUpHintTail, shiftDown);
        }

        private void ShowFollowUp((Func<MainWindow, int> Key, Action<MainWindow> Act) followUp, string hint, string tail, bool shiftDown)
        {
            _followUpKeyLast = MainWindow.KeyHeld(followUp.Key(_main), shiftDown);

            TeachBox.Background = GetBrush("#20B455FF");
            TeachBox.BorderBrush = GetBrush("#FFB455FF");
            ResetKeyCap(TeachKeyCap, TeachKeyText);
            ResetKeyCap(TeachKeyCap2, TeachKeyText2);
            TeachHint.Text = hint;
            TeachHintTail.Text = tail;
            TeachHintTail.Visibility = Visibility.Visible;
            TeachKeyText.Text = MainWindow.FormatKeyName(followUp.Key(_main));
            TeachKeyCap.Visibility = Visibility.Visible;
            TeachKeyCap2.Visibility = Visibility.Collapsed;
            TeachProgressHint.Visibility = Visibility.Collapsed;
        }

        private async void MarkStepSatisfied()
        {
            _stepSatisfied = true;
            int completedStep = _stepIndex;

            TeachStep s = _steps[_stepIndex];
            if (s.LessonId.Length > 0) LessonStore.MarkSeen(new[] { s.LessonId });
            TeachBox.Background = GetBrush("#20B455FF");
            TeachBox.BorderBrush = GetBrush("#FFB455FF");
            if (_awaitingFollowUp)
            {
                MarkKeyCapPressed(TeachKeyCap, TeachKeyText);
            }
            else
            {
                foreach (var (cap, text) in _inputCaps.Take(s.Inputs.Length)) MarkKeyCapPressed(cap, text);
            }

            RefreshProgressHint();

            await Task.Delay(TimeSpan.FromSeconds(0.8));
            if (!IsLoaded || _stepIndex != completedStep || !_stepSatisfied) return;

            CleanUpDemo();
            MoveToNextStep();
        }

        private static void ResetKeyCap(Border keyCap, TextBlock keyText)
        {
            keyCap.ClearValue(Border.BackgroundProperty);
            keyCap.ClearValue(Border.BorderBrushProperty);
            keyText.ClearValue(TextBlock.ForegroundProperty);
        }

        private static void MarkKeyCapPressed(Border keyCap, TextBlock keyText)
        {
            keyCap.Background = GetBrush("#FFB455FF");
            keyCap.BorderBrush = GetBrush("#FFD6A0FF");
            keyText.Foreground = GetBrush("#FF151515");
        }

        private static Brush GetBrush(string hex) => ThemeService.Brush(hex);

        private void InputTimer_Tick(object? sender, EventArgs e)
        {
            if (StepTeach.Visibility != Visibility.Visible || _stepIndex < 0) return;

            bool shiftDown = (GetAsyncKeyState(0x10) & 0x8000) != 0;
            TeachStep s = _steps[_stepIndex];

            _main.TutorialMapHold = s.HoldsMap && !_stepSatisfied;
            if (_stepSatisfied) return;

            if (s.HoldsMap)
            {
                PollMapHold();
                return;
            }

            if (_awaitingFollowUp && s.FollowUp.HasValue)
            {
                var followUp = _onThenFollowUp ? s.ThenFollowUp!.Value : s.FollowUp.Value;
                bool down = MainWindow.KeyHeld(followUp.Key(_main), shiftDown);
                if (down && !_followUpKeyLast)
                {
                    followUp.Act(_main);
                    if (!_onThenFollowUp && s.ThenFollowUp.HasValue)
                    {
                        _onThenFollowUp = true;
                        ShowFollowUp(s.ThenFollowUp.Value, s.ThenHint, s.ThenHintTail, shiftDown);
                        return;
                    }
                    _followUpKeyLast = down;
                    MarkStepSatisfied();
                    return;
                }

                _followUpKeyLast = down;
                return;
            }

            for (int i = 0; i < s.Inputs.Length; i++)
            {
                // KeyHeld, not raw GetAsyncKeyState: a binding can carry ShiftFlag in its high bits.
                bool down = MainWindow.KeyHeld(s.Inputs[i].Key(_main), shiftDown);

                if (down && !_keyLast[i] && _pressCounts[i] < s.PressesEach)
                {
                    _pressCounts[i]++;
                    if (_pressCounts[i] == s.PressesEach)
                    {
                        MarkKeyCapPressed(_inputCaps[i].Cap, _inputCaps[i].Text);
                    }

                    if (s.StartsEvidenceTutorial)
                    {
                        _keyLast[i] = down;
                        StartEvidenceTutorial();
                        return;
                    }

                    if (s.StartsMapTutorial)
                    {
                        _keyLast[i] = down;
                        StartMapTutorial();
                        return;
                    }

                    s.Inputs[i].Act(_main);
                    RefreshProgressHint();
                }
                _keyLast[i] = down;
            }

            foreach (int c in _pressCounts)
            {
                if (c < s.PressesEach) return;
            }

            if (s.FollowUp.HasValue)
            {
                BeginFollowUp(s, shiftDown);
                return;
            }

            MarkStepSatisfied();
        }

        private void StartEvidenceTutorial()
        {
            if (_evidenceTutorialRunning) return;

            _evidenceTutorialRunning = true;
            int openingStep = _stepIndex;
            HideForWalkthrough();

            _main.StartEvidenceTutorial(_steps[openingStep].Walkthrough, completed =>
            {
                Dispatcher.Invoke(() =>
                {
                    _evidenceTutorialRunning = false;
                    AfterWalkthrough(completed, openingStep);
                });
            });
        }

        private void StartMapTutorial()
        {
            if (_mapTutorialRunning) return;

            _mapTutorialRunning = true;
            int openingStep = _stepIndex;
            _main.TutorialMapHold = false;
            HideForWalkthrough();

            _main.StartMapTutorial(completed =>
            {
                Dispatcher.Invoke(() =>
                {
                    _mapTutorialRunning = false;
                    AfterWalkthrough(completed, openingStep);
                });
            });
        }

        // A cancelled lesson steps back to the step that opened it, or ends the run outside the first run.
        private void AfterWalkthrough(bool completed, int openingStep)
        {
            if (completed) LessonStore.MarkSeen(_steps[openingStep].Walkthrough);

            if (completed) MoveToNextStep();
            else if (_firstRun) ShowStep(openingStep);
            else FinishLessons();

            if (!_finished && !_evidenceTutorialRunning && !_mapTutorialRunning) ReturnFromWalkthrough();
        }

        /// <summary>
        /// The map key is handed to the real held map for this step. It passes once the map has been
        /// on screen and has been let go again.
        /// </summary>
        private void PollMapHold()
        {
            if (_main.IsMapHeld)
            {
                if (!_mapHoldSeen)
                {
                    _mapHoldSeen = true;
                    MarkKeyCapPressed(TeachKeyCap, TeachKeyText);
                }
                return;
            }

            if (_mapHoldSeen) MarkStepSatisfied();
        }

        private void HideForWalkthrough()
        {
            _inputTimer.Stop();
            Opacity = 0;
            UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
            Hide();
        }

        private void ReturnFromWalkthrough()
        {
            Show();
            UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
            Opacity = 1;
            Activate();
            _inputTimer.Start();
        }

        private bool EnsureTutorialFootstep()
        {
            if (_tutorialFootstepLoaded) return true;

            string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", "footstep.mp3");
            if (!File.Exists(filePath))
                filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "footstep.mp3");
            if (!File.Exists(filePath)) return false;

            long result = mciSendString($"open \"{filePath}\" type mpegvideo alias {TutorialFootstepAlias}", null, 0, IntPtr.Zero);
            _tutorialFootstepLoaded = result == 0;
            return _tutorialFootstepLoaded;
        }

        private void StartTutorialFootsteps()
        {
            StopTutorialFootsteps();
            if (!EnsureTutorialFootstep()) return;

            _tutorialFootstepCancel = new CancellationTokenSource();
            CancellationToken token = _tutorialFootstepCancel.Token;
            bool ramps = _steps[_stepIndex].RampsFootsteps;
            double multiplier = _main.SpeedMultiplierSetting + (_main.IsBloodMoonActive ? 0.15 : 0.0);

            FireTutorialFootstep();

            Task.Run(async () =>
            {
                try
                {
                    var clock = Stopwatch.StartNew();
                    double nextAtMs = 0;
                    while (true)
                    {
                        double speed = (ramps ? ChaseSpeed(clock.Elapsed.TotalSeconds) : WalkSpeed) * multiplier;
                        nextAtMs += (1000.0 / speed) - 75.0;
                        double waitMs = nextAtMs - clock.Elapsed.TotalMilliseconds;
                        if (waitMs > 0) await Task.Delay(TimeSpan.FromMilliseconds(waitMs), token);

                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            if (!token.IsCancellationRequested) FireTutorialFootstep();
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, token);
        }

        private const double WalkSpeed = 1.7;

        // A normal ghost: heard walking, then the line of sight climb to 1.65x over 13 seconds.
        private static double ChaseSpeed(double seconds)
            => WalkSpeed * (1.0 + 0.65 * Math.Clamp((seconds - 6.0) / 13.0, 0.0, 1.0));

        private static void FireTutorialFootstep()
        {
            mciSendString($"play {TutorialFootstepAlias} from 0", null, 0, IntPtr.Zero);
        }

        private void StopTutorialFootsteps()
        {
            if (_tutorialFootstepCancel == null) return;

            _tutorialFootstepCancel.Cancel();
            _tutorialFootstepCancel.Dispose();
            _tutorialFootstepCancel = null;
        }

        private void CloseTutorialFootsteps()
        {
            StopTutorialFootsteps();
            if (!_tutorialFootstepLoaded) return;

            mciSendString($"close {TutorialFootstepAlias}", null, 0, IntPtr.Zero);
            _tutorialFootstepLoaded = false;
        }

        /// <summary>Clears anything the walkthrough started so the real session begins clean.</summary>
        private void CleanUpDemo()
        {
            StopTutorialFootsteps();

            double originalVolume = _main.MasterVolume;
            _main.MasterVolume = 0;
            try
            {
                if (_main.IsEvidenceWindowOpen) _main.ToggleEvidenceWindow();
                _main.ClearAll();
                _main.TutorialMapHold = false;
                _main.TutorialShowsGhosts = false;
                _main.EndEvidenceKeyLesson();
                _main.EndMapDemo();
            }
            catch { }
            _main.MasterVolume = originalVolume;
        }

        private void Difficulty_SelectionChanged(object? sender, SelectionChangedEventArgs? e)
        {
            if (!_isLoaded || ColDifficulty == null) return;

            if (CmbDifficulty.SelectedIndex == MainWindow.DiffCustom)
            {
                ColDifficulty.Width = new GridLength(1, GridUnitType.Star);
                ColCustomGap.Width = new GridLength(10);
                ColCustomDur.Width = new GridLength(1, GridUnitType.Star);
                PanelCustomDuration.Visibility = Visibility.Visible;
                if (CmbCustomDuration.SelectedIndex == -1) CmbCustomDuration.SelectedIndex = 1;
            }
            else
            {
                ColDifficulty.Width = new GridLength(1, GridUnitType.Star);
                ColCustomGap.Width = new GridLength(0);
                ColCustomDur.Width = new GridLength(0);
                if (PanelCustomDuration != null) PanelCustomDuration.Visibility = Visibility.Collapsed;
            }

            if (CmbDifficulty.SelectedIndex == MainWindow.DiffWeekly)
            {
                var w = WeeklyDataService.GetWeekly();
                if (w != null) _main.ActiveWeekly = w;
                else { CmbDifficulty.SelectedIndex = 4; return; }
            }
            else
            {
                _main.ActiveWeekly = null;
            }

            ApplyDifficultyLocks();
            Setup_SelectionChanged(null, null);
        }

        /// <summary>Speed is editable only on Custom; map is locked only on Weekly.</summary>
        private void ApplyDifficultyLocks()
        {
            if (CmbSpeed == null || CmbMap == null) return;

            bool custom = CmbDifficulty.SelectedIndex == MainWindow.DiffCustom;
            bool weekly = CmbDifficulty.SelectedIndex == MainWindow.DiffWeekly;

            CmbSpeed.IsEnabled = custom;
            CmbSpeed.Opacity = custom ? 1.0 : 0.5;

            CmbMap.IsEnabled = !weekly;
            CmbMap.Opacity = weekly ? 0.5 : 1.0;

            if (weekly && _main.ActiveWeekly != null)
            {
                CmbMap.SelectedIndex = Math.Clamp(_main.ActiveWeekly.MapSizeIndex, 0, 2);
                int si = WeeklyDataService.SpeedToIndex(_main.ActiveWeekly.GhostSpeed);
                CmbSpeed.SelectedIndex = si >= 0 ? si : 2;
            }
            else if (!custom && CmbSpeed.SelectedIndex != 2)
            {
                CmbSpeed.SelectedIndex = 2;
            }
        }

        private int GetResolvedDurationIndex()
        {
            int diffIdx = CmbDifficulty.SelectedIndex;
            if (diffIdx == 0) return 0;
            if (diffIdx == 1) return 1;
            if (diffIdx >= 2 && diffIdx <= 4) return 2;
            if (diffIdx == MainWindow.DiffWeekly) return _main.ActiveWeekly?.HuntTier ?? 2;
            if (diffIdx == MainWindow.DiffCustom) return CmbCustomDuration.SelectedIndex >= 0 ? CmbCustomDuration.SelectedIndex : 1;
            return 1;
        }

        private void Setup_SelectionChanged(object? sender, SelectionChangedEventArgs? e)
        {
            if (!_isLoaded || _main == null) return;

            if (CmbDifficulty.SelectedIndex == MainWindow.DiffWeekly && _main.ActiveWeekly != null)
            {
                _main.ApplyWeekly(_main.ActiveWeekly);
                return;
            }

            double[,] huntTimes = new double[,] {
                { 15.0, 30.0, 40.0 },
                { 20.0, 40.0, 50.0 },
                { 30.0, 50.0, 60.0 }
            };

            int mapIdx = CmbMap.SelectedIndex >= 0 ? CmbMap.SelectedIndex : 0;
            int durIdx = GetResolvedDurationIndex();

            _main.BaseHuntDuration = huntTimes[durIdx, mapIdx];
            _main.MapSizeIndex = mapIdx;
            _main.DifficultyIndex = CmbDifficulty.SelectedIndex >= 0 ? CmbDifficulty.SelectedIndex : 1;
            _main.CustomDurationIndex = CmbCustomDuration.SelectedIndex >= 0 ? CmbCustomDuration.SelectedIndex : 1;
            _main.ApplyPresetEvidence();

            if (CmbSpeed.SelectedIndex == 0) _main.SpeedMultiplierSetting = 0.5;
            else if (CmbSpeed.SelectedIndex == 1) _main.SpeedMultiplierSetting = 0.75;
            else if (CmbSpeed.SelectedIndex == 2) _main.SpeedMultiplierSetting = 1.0;
            else if (CmbSpeed.SelectedIndex == 3) _main.SpeedMultiplierSetting = 1.25;
            else if (CmbSpeed.SelectedIndex == 4) _main.SpeedMultiplierSetting = 1.5;
        }

        private void SldScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isLoaded || _main == null) return;
            _main.OverlayScale.ScaleX = SldScale.Value;
            _main.OverlayScale.ScaleY = SldScale.Value;

            UpdateSliderLabels();
            _main.LastSettingsPreviewTime = DateTime.Now;
            _main.RefreshCompactModeVisuals(true);
        }

        private void SldOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isLoaded || _main == null) return;
            _main.BgOpacity = SldOpacity.Value;

            UpdateSliderLabels();
            _main.LastSettingsPreviewTime = DateTime.Now;
            _main.RefreshCompactModeVisuals(true);
        }

        private void SldPosition_ValueChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isLoaded || _main == null) return;

            if (CmbPosition.SelectedIndex >= 0)
            {
                _main.OverlayPosition = CmbPosition.SelectedIndex;
                _main.EvidencePosition = MainWindow.DefaultEvidenceSpot(_main.OverlayPosition);
                _main.UpdateWindowPosition();
            }

            _main.LastSettingsPreviewTime = DateTime.Now;
            _main.RefreshCompactModeVisuals(true);
        }

        private void ModulePreset_Checked(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded || _main == null) return;

            _main.LastSettingsPreviewTime = DateTime.Now;
            _main.ApplyModulePreset(RbModulesAlways.IsChecked == true ? ModuleMode.Always : ModuleMode.Auto);
        }

        private void SaveInitialSettings()
        {
            try
            {
                int finalDurIdx = GetResolvedDurationIndex();
                int diffIdx = CmbDifficulty.SelectedIndex >= 0 ? CmbDifficulty.SelectedIndex : 1;
                int customDurIdx = CmbCustomDuration.SelectedIndex >= 0 ? CmbCustomDuration.SelectedIndex : 1;
                int posIdx = CmbPosition.SelectedIndex >= 0 ? CmbPosition.SelectedIndex : 1;

                string[] lines = {
                    "[Game Settings]",
                    "SettingsVersion=2",
                    $"MapSize={CmbMap.SelectedIndex}",
                    $"Difficulty={diffIdx}",
                    $"CustomDuration={customDurIdx}",
                    $"HuntDuration={finalDurIdx}",
                    $"GhostSpeed={CmbSpeed.SelectedIndex}",
                    $"EvidenceLimit={_main.EvidenceLimit}",
                    "",
                    "[Overlay Display]",
                    $"Position={posIdx}",
                    $"EvidenceSpot={_main.EvidencePosition}",
                    $"Opacity={SettingsFile.Number(SldOpacity.Value)}",
                    $"Scale={SettingsFile.Number(SldScale.Value)}",
                    $"ModuleModes={_main.ModuleModesString()}",
                    "",
                    "[Audio]",
                    $"Volume={SettingsFile.Number(_main.MasterVolume)}",

                    "",
                    "[Keybinds]",
                    $"KeySmudge={_main.KeySmudge}",
                    $"KeyCooldown={_main.KeyCooldown}",
                    $"KeyHunt={_main.KeyHunt}",
                    $"KeyObambo={_main.KeyObambo}",
                    $"KeySpeedReset={_main.KeySpeedReset}",
                    $"KeyBloodMoon={_main.KeyBloodMoon}",
                    $"KeyCursedHunt={_main.KeyCursedHunt}",
                    $"KeySpeedTap={_main.KeySpeedTap}",
                    $"KeySettings={_main.KeySettings}",
                    $"KeyEvidence={_main.KeyEvidence}",
                    $"KeyMap={_main.KeyMap}",
                    $"KeyMapHold={_main.KeyMapHold}",
                    $"KeyClear={_main.KeyClear}"
                };

                SettingsFile.Write(lines);
            }
            catch (Exception ex) { AppLog.Error("Saving the first-run settings failed", ex); }
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            _finished = true;
            CleanUpDemo();
            _main.MarkEveryLessonSeen();
            SaveInitialSettings();
            _inputTimer.Stop();
            this.Close();
        }

        private void Finish_Click(object sender, RoutedEventArgs e)
        {
            _finished = true;
            CleanUpDemo();
            _main.MarkEveryLessonSeen();
            SaveInitialSettings();
            _inputTimer.Stop();
            this.Close();
        }
    }
}
