using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace PhasOverlay
{
    public class SpeedOption
    {
        public string Display { get; set; } = string.Empty;
        public double Value { get; set; } = 0;
        public bool IsClickable { get; set; } = false;
    }

    public class EvidenceIcon
    {
        /// <summary>Short tag shown on the ghost card (e.g. "DOTS"). Space is tight there.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Full evidence name, surfaced as the tooltip so the tag is never ambiguous.</summary>
        public string FullName { get; set; } = string.Empty;

        public bool IsForcedVisible { get; set; } = false;

        /// <summary>0 unset, 1 confirmed by the user, 2 ruled out by the user.</summary>
        public int State { get; set; } = 0;
    }

    public class BehaviorItem
    {
        public string Prefix { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ActionText { get; set; } = string.Empty;
        public string TargetGhost { get; set; } = string.Empty;
        public int ActionType { get; set; } = 0; // 1 for Mark, 2 for Rule Out
    }

    public class GhostData : INotifyPropertyChanged
    {
        public string Name { get; set; } = string.Empty;
        public string ShortFact { get; set; } = string.Empty;
        public string Sanity { get; set; } = string.Empty;
        public string Tell { get; set; } = string.Empty;
        public string LosSpeedup { get; set; } = "Yes";
        public string LosTooltip { get; set; } = "LOS speedup is when a ghost gradually speeds up as it has continuous line of sight of you.";
        public List<string> EvidencePool { get; set; } = new List<string>();
        public string ForcedEvidence { get; set; } = string.Empty;

        private bool _showForcedUnderline = false;
        public bool ShowForcedUnderline
        {
            get { return _showForcedUnderline; }
            set
            {
                if (_showForcedUnderline != value)
                {
                    _showForcedUnderline = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EvidenceIcons));
                }
            }
        }

        private Visibility _cardVisibility = Visibility.Visible;
        /// <summary>Filtered-out cards are collapsed rather than removed, so a filter change never rebuilds a card.</summary>
        public Visibility CardVisibility
        {
            get { return _cardVisibility; }
            set { if (_cardVisibility != value) { _cardVisibility = value; OnPropertyChanged(); } }
        }

        private bool _isSpeedHighlighted = false;
        public bool IsSpeedHighlighted
        {
            get { return _isSpeedHighlighted; }
            set { _isSpeedHighlighted = value; OnPropertyChanged(); }
        }

        public SpeedFit SpeedFit { get; set; } = SpeedFit.All;
        public string SpeedText { get; set; } = string.Empty;

        private List<string> _confirmedEvidence = new List<string>();
        private List<string> _ruledOutEvidence = new List<string>();

        /// <summary>
        /// Below 3 evidence a ghost can hide evidence, so a ghost that is still possible may carry a
        /// ruled-out tag.
        /// </summary>
        public void SetEvidenceStates(List<string> confirmed, List<string> ruledOut)
        {
            // Every filter pass calls this for every ghost; an unchanged state must not rebuild the tags.
            if (_confirmedEvidence.SequenceEqual(confirmed) && _ruledOutEvidence.SequenceEqual(ruledOut)) return;
            _confirmedEvidence = confirmed;
            _ruledOutEvidence = ruledOut;
            OnPropertyChanged(nameof(EvidenceIcons));
        }

        public List<EvidenceIcon> EvidenceIcons
        {
            get
            {
                var icons = new List<EvidenceIcon>();
                foreach (var ev in EvidencePool)
                {
                    if (Name == "The Mimic" && ev == "Ghost Orb")
                        continue;

                    bool isForced = (ev == ForcedEvidence && ShowForcedUnderline);

                    int state = 0;
                    if (_confirmedEvidence.Contains(ev)) state = 1;
                    else if (_ruledOutEvidence.Contains(ev)) state = 2;

                    icons.Add(new EvidenceIcon
                    {
                        Label = ShortEvidenceLabel(ev),
                        FullName = ev,
                        IsForcedVisible = isForced,
                        State = state
                    });
                }
                return icons;
            }
        }

        /// <summary>
        /// Only EMF, DOTS and UV are shortened; "BOX" and "BOOK" were not clear enough. An unknown
        /// evidence type falls back to its own name.
        /// </summary>
        private static string ShortEvidenceLabel(string evidence)
        {
            switch (evidence)
            {
                case "EMF Level 5": return "EMF";
                case "D.O.T.S Projector": return "DOTS";
                case "Ultraviolet": return "UV";
                case "Freezing Temperatures": return "FREEZING";
                case "Ghost Orb": return "ORBS";
                case "Ghost Writing": return "WRITING";
                case "Spirit Box": return "SPIRIT BOX";
                default: return evidence.ToUpperInvariant();
            }
        }

        public List<SpeedOption> Speeds { get; set; } = new List<SpeedOption>();

        public double GraphBase { get; set; } = 1.7;
        public double GraphMax { get; set; } = 2.805;
        public double GraphTimeToMax { get; set; } = 13.0;
        public List<BehaviorDto> Behaviors { get; set; } = new List<BehaviorDto>();
        public bool HideBehaviorScroll { get; set; } = false;

        public bool CanBeSlow { get; set; } = false;
        public bool CanBeNormal { get; set; } = false;
        public bool CanBeFast { get; set; } = false;

        public bool CanHuntVeryEarly { get; set; } = false;
        public bool CanHuntEarly { get; set; } = false;
        public bool CanHuntNormal { get; set; } = false;
        public bool CanHuntLate { get; set; } = false;

        private int _visibleLineLimit = 2;
        public int VisibleLineLimit
        {
            get { return _visibleLineLimit; }
            set
            {
                if (_visibleLineLimit != value)
                {
                    _visibleLineLimit = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(TruncatedTell));
                }
            }
        }

        public string TruncatedTell
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Tell)) return string.Empty;
                var lines = Tell.Split('\n');
                var result = new List<string>();

                foreach (var line in lines)
                {
                    if (line.Trim().StartsWith("•"))
                    {
                        result.Add(line.Trim());
                        if (result.Count == VisibleLineLimit) break;
                    }
                }

                return result.Count > 0 ? string.Join("\n\n", result) : (lines.Length > 0 ? lines[0] : Tell);
            }
        }

        private int _cardState = 0;
        public int CardState
        {
            get { return _cardState; }
            set { _cardState = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public partial class EvidenceWindow : Window
    {
        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        private static extern long mciSendString(string command, string? returnValue, int returnLength, IntPtr winHandle);

        private MainWindow _main;
        private List<GhostData> _masterGhostList = new List<GhostData>();
        public int RosterCount => _masterGhostList.Count;
        private List<GhostData> _visibleGhosts = new List<GhostData>();
        // Bound once to the whole roster; a filter pass only shows and hides cards instead of rebuilding them.
        private readonly System.Collections.ObjectModel.ObservableCollection<GhostData> _ghostView = new();
        private int _evidenceGivenLimit = 3;

        private System.Windows.Threading.DispatcherTimer _playbackDurationTimer;
        private double _currentPlayingSpeed = 0;
        private DateTime _lastClickTime = DateTime.MinValue;

        private CancellationTokenSource? _footstepCancelToken;
        private const int AUDIO_POOL_SIZE = 16;
        private string[] _mciAliases = new string[AUDIO_POOL_SIZE];
        private int _currentAliasIndex = 0;
        private bool _aliasesLoaded = false;

        private enum EvidenceTutorialStep
        {
            ConfirmEvidence,
            RuleOutEvidence,
            HideGhost,
            ExpandGhost,
            CloseGhost,
            ResetTracker,
            GameSettings,
            ZeroPickCustom,
            ZeroSetEvidence,
            ZeroAnswer
        }

        private static readonly Dictionary<string, EvidenceTutorialStep[]> TutorialLessonSteps = new()
        {
            ["confirm"] = new[] { EvidenceTutorialStep.ConfirmEvidence },
            ["rule-out"] = new[] { EvidenceTutorialStep.RuleOutEvidence, EvidenceTutorialStep.HideGhost },
            ["details"] = new[] { EvidenceTutorialStep.ExpandGhost, EvidenceTutorialStep.CloseGhost },
            ["reset"] = new[] { EvidenceTutorialStep.ResetTracker },
            ["game-settings"] = new[] { EvidenceTutorialStep.GameSettings },
            ["zero-evidence"] = new[] { EvidenceTutorialStep.ZeroPickCustom, EvidenceTutorialStep.ZeroSetEvidence, EvidenceTutorialStep.ZeroAnswer },
        };

        private const int TutorialDifficultyProfessional = 2, TutorialDifficultyNightmare = 3;

        private bool _tutorialMode = false;
        private EvidenceTutorialStep _tutorialStep;
        private Action<bool>? _tutorialFinished;
        private FrameworkElement? _tutorialTarget;
        private bool _tutorialTargetEmphasised;
        private object _tutorialTargetEnabledValue = DependencyProperty.UnsetValue;
        private object _tutorialTargetOpacityValue = DependencyProperty.UnsetValue;
        private object _tutorialTargetEffectValue = DependencyProperty.UnsetValue;
        private object _tutorialTargetStyleValue = DependencyProperty.UnsetValue;
        private object _tutorialCloseEnabledValue = DependencyProperty.UnsetValue;
        private object _tutorialCloseOpacityValue = DependencyProperty.UnsetValue;
        private object _tutorialCloseCursorValue = DependencyProperty.UnsetValue;
        private int _tutorialRun = 0;
        private int _tutorialOriginalMapSize;
        private List<(string Lesson, EvidenceTutorialStep Step)> _tutorialQueue = new();
        private List<string> _tutorialLessons = new();
        private int _tutorialIndex;
        private bool _tutorialSkipping;
        private bool _tutorialFinishedShown;
        private string? _tutorialCheckId;
        private (int Difficulty, int EvidenceLimit, int CustomDuration, double Speed, WeeklyEntry? Weekly) _tutorialMatch;
        private Dictionary<string, string> _tutorialAnswers = new();
        private bool?[] _tutorialEvidenceSnapshot = Array.Empty<bool?>();
        private bool[] _tutorialHuntSnapshot = Array.Empty<bool>();
        private bool[] _tutorialSpeedSnapshot = Array.Empty<bool>();
        private Dictionary<string, int> _tutorialGhostSnapshot = new Dictionary<string, int>();
        private string _tutorialHideName = "";
        private readonly Dictionary<FrameworkElement, (object IsEnabled, object Opacity)> _tutorialControlSnapshot =
            new Dictionary<FrameworkElement, (object, object)>();
        private readonly Dictionary<ContentPresenter, (object Opacity, object IsHitTestVisible)> _tutorialGhostVisualSnapshot =
            new Dictionary<ContentPresenter, (object, object)>();

        public EvidenceWindow(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            _playbackDurationTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _playbackDurationTimer.Tick += (s, e) => StopFootstepPlayback();
            _evidenceGivenLimit = _main.EvidenceLimit;
            ChkOrb.SizeChanged += (s, e) => SizeChecksScroller();
            LoadGhostData();
            ApplyFilteringEngine();

            // Re-synced on every reshow, since the weekly and the room can change while it is hidden.
            RefreshWeeklyComboItem();
            SyncMatchControls();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    RefreshWeeklyComboItem();
                    SyncMatchControls();
                }
                else
                {
                    EndNaming();
                    // The evidence hotkey hides the window without Close_Click or OnClosing, so playback
                    // would carry on from a hidden window.
                    StopGraphPlayback();
                    StopFootstepPlayback();
                }
            };

            _ = RefreshGhostDataAsync();
            _main.WeeklyDataStateChanged += OnWeeklyDataStateChanged;

            WindowFit.Attach(this, () => _main.EvidenceDisplayIndex);
        }

        public void StartTutorial(IReadOnlyList<string> lessonIds, Action<bool> finished)
        {
            if (_tutorialMode) return;

            _tutorialQueue = lessonIds
                .Where(id => TutorialLessonSteps.ContainsKey(id) && (id != "zero-evidence" || HasZeroEvidenceChecks))
                .SelectMany(id => TutorialLessonSteps[id].Select(step => (id, step)))
                .ToList();
            if (_tutorialQueue.Count == 0)
            {
                finished(true);
                return;
            }
            _tutorialLessons = _tutorialQueue.Select(q => q.Lesson).Distinct().ToList();
            _tutorialIndex = 0;

            EndNaming();
            _tutorialMode = true;
            _tutorialFinished = finished;
            _tutorialRun++;
            _tutorialOriginalMapSize = _main.MapSizeIndex;
            _tutorialMatch = (_main.DifficultyIndex, _main.EvidenceLimit, _main.CustomDurationIndex, _main.SpeedMultiplierSetting, _main.ActiveWeekly);
            _tutorialAnswers = new Dictionary<string, string>(_checkAnswers);
            _tutorialEvidenceSnapshot = Enumerable.Range(1, 7).Select(GetEvidenceState).ToArray();
            _tutorialHuntSnapshot = new[]
            {
                TglHuntVeryEarly.IsChecked == true,
                TglHuntEarly.IsChecked == true,
                TglHuntNormal.IsChecked == true,
                TglHuntLate.IsChecked == true
            };
            _tutorialSpeedSnapshot = new[]
            {
                TglSpeedSlow.IsChecked == true,
                TglSpeedNormal.IsChecked == true,
                TglSpeedFast.IsChecked == true
            };
            _tutorialGhostSnapshot = _masterGhostList.ToDictionary(g => g.Name, g => g.CardState);
            CaptureTutorialControlState();
            _tutorialCloseEnabledValue = BtnCloseWindow.ReadLocalValue(UIElement.IsEnabledProperty);
            _tutorialCloseOpacityValue = BtnCloseWindow.ReadLocalValue(UIElement.OpacityProperty);
            _tutorialCloseCursorValue = BtnCloseWindow.ReadLocalValue(FrameworkElement.CursorProperty);

            ResetTracker();
            BtnCloseWindow.IsEnabled = false;
            BtnCloseWindow.Opacity = 0.28;
            BtnCloseWindow.Cursor = Cursors.Arrow;
            GhostModalOverlay.Visibility = Visibility.Collapsed;
            TutorialCoach.Visibility = Visibility.Visible;
            EnterTutorialStep();

            if (!IsVisible) Show();
            Activate();
        }

        // Sets up what a step needs. Separate from ShowTutorialStep, which SyncMatchControls re-runs.
        private void EnterTutorialStep()
        {
            _tutorialStep = _tutorialQueue[_tutorialIndex].Step;

            if (_tutorialStep is EvidenceTutorialStep.ConfirmEvidence or EvidenceTutorialStep.RuleOutEvidence && _evidenceGivenLimit == 0)
            {
                // At 0 evidence the list these steps point at is replaced by the checklist.
                SetTutorialMatch(TutorialDifficultyProfessional);
            }
            else if (_tutorialStep == EvidenceTutorialStep.GameSettings)
            {
                ResetTracker();
                SetTutorialMatch(TutorialDifficultyProfessional);
            }
            else if (_tutorialStep == EvidenceTutorialStep.ZeroPickCustom)
            {
                ResetTracker();
                if (_main.DifficultyIndex is MainWindow.DiffCustom or MainWindow.DiffWeekly) SetTutorialMatch(TutorialDifficultyProfessional);
            }
            else if (_tutorialStep == EvidenceTutorialStep.ZeroAnswer)
            {
                _checkAnswers.Clear();
                _tutorialCheckId = (_checks.FirstOrDefault(c => c.Id == "los-speedup") ?? _checks.FirstOrDefault())?.Id;
                ApplyFilteringEngine();
            }

            ShowTutorialStep();
        }

        private void SetTutorialMatch(int difficulty)
        {
            _main.ActiveWeekly = null;
            _main.DifficultyIndex = difficulty;
            _main.ApplyPresetEvidence();
            _main.RecomputeHuntDuration();
            SyncMatchControls();
        }

        private void ShowTutorialStep()
        {
            ClearTutorialTarget();
            RestoreGhostTutorialVisuals();
            DimTutorialControls();

            int number = _tutorialLessons.IndexOf(_tutorialQueue[_tutorialIndex].Lesson) + 1;
            TutorialStepText.Text = $"{number} OF {_tutorialLessons.Count}";
            TutorialBody.Visibility = Visibility.Visible;
            BtnTutorialSkip.Content = "Skip";
            BtnTutorialSkip.SetResourceReference(ForegroundProperty, "B_FF888888");
            TutorialCoach.VerticalAlignment = VerticalAlignment.Top;
            TutorialCoach.Margin = new Thickness(0, 18, 0, 0);

            switch (_tutorialStep)
            {
                case EvidenceTutorialStep.ConfirmEvidence:
                    TutorialTitle.Text = "Confirm Evidence";
                    TutorialBody.Text = "Click EMF Level 5 once to confirm it. Watch the possible ghost list narrow immediately.";
                    AllowTutorialTarget(ChkEmf);
                    break;

                case EvidenceTutorialStep.RuleOutEvidence:
                    TutorialTitle.Text = "Rule Out Evidence";
                    TutorialBody.Text = "Right-click D.O.T.S Projector to rule it out in one click.";
                    AllowTutorialTarget(ChkDots);
                    break;

                case EvidenceTutorialStep.HideGhost:
                    TutorialTitle.Text = "Hide A Ghost";
                    // Not Dayan: the next tutorial opens Dayan's details.
                    _tutorialHideName = (_visibleGhosts.FirstOrDefault(g => g.Name != "Dayan" && g.CardState != HiddenCard) ?? _visibleGhosts.FirstOrDefault())?.Name ?? "";
                    TutorialBody.Text = $"Middle-click {_tutorialHideName} to take it off the list. Show Hidden or Reset Tracker brings it back.";
                    GhostScrollViewer.IsEnabled = true;
                    GhostScrollViewer.Opacity = 1.0;
                    DimGhostsExcept(_tutorialHideName);
                    if (FindGhostCard(_tutorialHideName) is { } hideCard) AllowTutorialTarget(hideCard);
                    else
                    {
                        string hideName = _tutorialHideName;
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!_tutorialMode || _tutorialStep != EvidenceTutorialStep.HideGhost) return;
                            if (FindGhostCard(hideName) is { } delayedCard) AllowTutorialTarget(delayedCard);
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                    break;

                case EvidenceTutorialStep.ExpandGhost:
                    TutorialTitle.Text = "Inspect A Ghost";
                    string ghostName = (_visibleGhosts.FirstOrDefault(g => g.Name == "Dayan") ?? _visibleGhosts.FirstOrDefault())?.Name ?? "";
                    TutorialBody.Text = $"Use the plus button on {ghostName} to open its full information.";
                    GhostScrollViewer.IsEnabled = true;
                    GhostScrollViewer.Opacity = 1.0;
                    DimGhostsExcept(ghostName);

                    Button? expandButton = FindGhostExpandButton(ghostName);
                    if (expandButton != null)
                    {
                        AllowTutorialTarget(expandButton, true);
                    }
                    else
                    {
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!_tutorialMode || _tutorialStep != EvidenceTutorialStep.ExpandGhost) return;
                            Button? delayedTarget = FindGhostExpandButton(ghostName);
                            if (delayedTarget != null) AllowTutorialTarget(delayedTarget, true);
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                    break;

                case EvidenceTutorialStep.CloseGhost:
                    TutorialTitle.Text = "Read The Details";
                    TutorialBody.Text = "This view shows the ghost's evidence, speed, hunt sanity and identifying behaviours. Close it when you are ready.";
                    AllowTutorialTarget(BtnCloseGhostModal);
                    break;

                case EvidenceTutorialStep.ResetTracker:
                    TutorialTitle.Text = "Reset The Tracker";
                    TutorialBody.Text = "Reset the tracker when a new investigation begins.";
                    AllowTutorialTarget(BtnResetTracker);
                    break;

                case EvidenceTutorialStep.GameSettings:
                    TutorialTitle.Text = "Game Settings";
                    TutorialBody.Text = "These are your game settings. Your Difficulty setting influences your Evidence Given. Select Nightmare from the drop-down menu. On 2 evidence or less, an underlined evidence means the ghost is forced to show that evidence.";
                    TutorialCoach.VerticalAlignment = VerticalAlignment.Bottom;
                    TutorialCoach.Margin = new Thickness(0, 0, 0, 18);
                    AllowTutorialTarget(CtxDifficulty);
                    break;

                case EvidenceTutorialStep.ZeroPickCustom:
                    TutorialTitle.Text = "Custom Difficulty";
                    TutorialBody.Text = "Custom unlocks every game setting, including 0 evidence. Select Custom from the drop-down menu.";
                    TutorialCoach.VerticalAlignment = VerticalAlignment.Bottom;
                    TutorialCoach.Margin = new Thickness(0, 0, 0, 18);
                    AllowTutorialTarget(CtxDifficulty);
                    break;

                case EvidenceTutorialStep.ZeroSetEvidence:
                    TutorialTitle.Text = "No Evidence, No Problem";
                    TutorialBody.Text = "Set Evidence Given to 0. The evidence list turns into yes or no questions.";
                    TutorialCoach.VerticalAlignment = VerticalAlignment.Bottom;
                    TutorialCoach.Margin = new Thickness(0, 0, 0, 18);
                    AllowTutorialTarget(CtxEvidenceGiven);
                    break;

                case EvidenceTutorialStep.ZeroAnswer:
                    string question = _checks.FirstOrDefault(c => c.Id == _tutorialCheckId)?.Question ?? "";
                    TutorialTitle.Text = "Answer What You See";
                    TutorialBody.Text = $"Answer Yes to \"{question}\" A yes rules out only the ghosts it's certain about.";
                    TutorialCoach.VerticalAlignment = VerticalAlignment.Bottom;
                    TutorialCoach.Margin = new Thickness(0, 0, 0, 18);
                    if (_tutorialCheckId != null && _checkRows.TryGetValue(_tutorialCheckId, out var targetRow))
                    {
                        AllowTutorialTarget(targetRow.Yes);
                        // The checklist has only just appeared, so it cannot scroll until it has been laid out.
                        _ = Dispatcher.BeginInvoke(new Action(() => ((targetRow.Yes.Parent as FrameworkElement)?.Parent as FrameworkElement)?.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                    break;
            }
        }

        private FrameworkElement[] GetTutorialControls()
        {
            return new FrameworkElement[]
            {
                ChkEmf, ChkDots, ChkUv, ChkFreezing, ChkOrb, ChkWriting, ChkBox,
                TglHuntVeryEarly, TglHuntEarly, TglHuntNormal, TglHuntLate,
                TglSpeedSlow, TglSpeedNormal, TglSpeedFast,
                BtnResetTracker, BtnLink, GhostScrollViewer,
                CtxDifficulty, CtxEvidenceGiven, CtxMap, CtxHunt, CtxSpeed
            };
        }

        private void CaptureTutorialControlState()
        {
            _tutorialControlSnapshot.Clear();
            foreach (FrameworkElement control in GetTutorialControls())
            {
                _tutorialControlSnapshot[control] =
                    (control.ReadLocalValue(UIElement.IsEnabledProperty), control.ReadLocalValue(UIElement.OpacityProperty));
            }
        }

        private void DimTutorialControls()
        {
            foreach (FrameworkElement control in GetTutorialControls())
            {
                control.IsEnabled = false;
                control.Opacity = 0.42;
            }
        }

        private void RestoreTutorialControlState()
        {
            foreach (KeyValuePair<FrameworkElement, (object IsEnabled, object Opacity)> entry in _tutorialControlSnapshot)
            {
                RestoreLocalValue(entry.Key, UIElement.IsEnabledProperty, entry.Value.IsEnabled);
                RestoreLocalValue(entry.Key, UIElement.OpacityProperty, entry.Value.Opacity);
            }
            _tutorialControlSnapshot.Clear();
        }

        private void AllowTutorialTarget(FrameworkElement target, bool emphasise = false)
        {
            _tutorialTargetEnabledValue = target.ReadLocalValue(UIElement.IsEnabledProperty);
            _tutorialTargetOpacityValue = target.ReadLocalValue(UIElement.OpacityProperty);
            _tutorialTargetEffectValue = target.ReadLocalValue(UIElement.EffectProperty);
            target.IsEnabled = true;
            target.Opacity = 1.0;
            if (emphasise && target is Button button)
            {
                _tutorialTargetStyleValue = button.ReadLocalValue(FrameworkElement.StyleProperty);
                button.Style = (Style)FindResource("TutorialExpandButtonStyle");
            }
            target.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = ThemeService.MapColor(emphasise ? "#FFC66BFF" : "#FFB455FF"),
                BlurRadius = emphasise ? 36 : 18,
                ShadowDepth = 0,
                Opacity = emphasise ? 1.0 : 0.9
            };
            _tutorialTarget = target;
            _tutorialTargetEmphasised = emphasise;
        }

        private Button? FindGhostExpandButton(string ghostName)
        {
            GhostData? ghost = _visibleGhosts.FirstOrDefault(g => g.Name == ghostName);
            if (ghost == null) return null;

            GhostItemsControl.UpdateLayout();
            if (GhostItemsControl.ItemContainerGenerator.ContainerFromItem(ghost) is not ContentPresenter presenter)
            {
                return null;
            }

            DataTemplate? template = presenter.ContentTemplate ?? GhostItemsControl.ItemTemplate;
            return template?.FindName("ExpandGhostButton", presenter) as Button;
        }

        private Border? FindGhostCard(string ghostName)
        {
            GhostData? ghost = _visibleGhosts.FirstOrDefault(g => g.Name == ghostName);
            if (ghost == null) return null;
            GhostItemsControl.UpdateLayout();
            if (GhostItemsControl.ItemContainerGenerator.ContainerFromItem(ghost) is not ContentPresenter presenter) return null;
            DataTemplate? template = presenter.ContentTemplate ?? GhostItemsControl.ItemTemplate;
            return template?.FindName("CardBorder", presenter) as Border;
        }

        private void DimGhostsExcept(string ghostName)
        {
            GhostItemsControl.UpdateLayout();
            _tutorialGhostVisualSnapshot.Clear();
            foreach (object item in GhostItemsControl.Items)
            {
                if (item is not GhostData ghost
                    || GhostItemsControl.ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter presenter)
                {
                    continue;
                }

                _tutorialGhostVisualSnapshot[presenter] =
                    (presenter.ReadLocalValue(UIElement.OpacityProperty),
                     presenter.ReadLocalValue(UIElement.IsHitTestVisibleProperty));
                bool isTarget = ghost.Name == ghostName;
                presenter.Opacity = isTarget ? 1.0 : 0.25;
                presenter.IsHitTestVisible = isTarget;
            }
        }

        private void RestoreGhostTutorialVisuals()
        {
            foreach (KeyValuePair<ContentPresenter, (object Opacity, object IsHitTestVisible)> entry
                     in _tutorialGhostVisualSnapshot)
            {
                RestoreLocalValue(entry.Key, UIElement.OpacityProperty, entry.Value.Opacity);
                RestoreLocalValue(entry.Key, UIElement.IsHitTestVisibleProperty, entry.Value.IsHitTestVisible);
            }
            _tutorialGhostVisualSnapshot.Clear();
        }

        private void ClearTutorialTarget()
        {
            if (_tutorialTarget != null)
            {
                RestoreLocalValue(_tutorialTarget, UIElement.IsEnabledProperty, _tutorialTargetEnabledValue);
                RestoreLocalValue(_tutorialTarget, UIElement.OpacityProperty, _tutorialTargetOpacityValue);
                RestoreLocalValue(_tutorialTarget, UIElement.EffectProperty, _tutorialTargetEffectValue);
                if (_tutorialTargetEmphasised && _tutorialTarget is Button button)
                {
                    RestoreLocalValue(button, FrameworkElement.StyleProperty, _tutorialTargetStyleValue);
                }
            }
            _tutorialTarget = null;
            _tutorialTargetEmphasised = false;
            _tutorialTargetEnabledValue = DependencyProperty.UnsetValue;
            _tutorialTargetOpacityValue = DependencyProperty.UnsetValue;
            _tutorialTargetEffectValue = DependencyProperty.UnsetValue;
            _tutorialTargetStyleValue = DependencyProperty.UnsetValue;
        }

        private static void RestoreLocalValue(DependencyObject target, DependencyProperty property, object value)
        {
            if (value == DependencyProperty.UnsetValue) target.ClearValue(property);
            else target.SetValue(property, value);
        }

        private void AdvanceTutorial()
        {
            if (!_tutorialMode) return;
            _tutorialIndex++;
            if (_tutorialIndex >= _tutorialQueue.Count) CompleteTutorial();
            else EnterTutorialStep();
        }

        private void TutorialSkip_Click(object sender, RoutedEventArgs e)
        {
            if (!_tutorialMode) return;
            if (_tutorialFinishedShown)
            {
                EndTutorial(true);
                return;
            }

            string lesson = _tutorialQueue[_tutorialIndex].Lesson;
            while (_tutorialIndex + 1 < _tutorialQueue.Count && _tutorialQueue[_tutorialIndex + 1].Lesson == lesson) _tutorialIndex++;

            _tutorialSkipping = true;
            if (GhostModalOverlay.Visibility == Visibility.Visible) CloseGhostModal();
            _tutorialSkipping = false;

            AdvanceTutorial();
        }

        private void CompleteTutorial()
        {
            if (!_tutorialMode) return;

            ClearTutorialTarget();
            DimTutorialControls();
            _tutorialFinishedShown = true;
            BtnTutorialSkip.Content = "Continue";
            BtnTutorialSkip.SetResourceReference(ForegroundProperty, "B_FFB455FF");
            TutorialStepText.Text = "DONE";
            bool basics = _tutorialLessons.Contains("confirm");
            TutorialTitle.Text = basics ? "Evidence Basics Complete" : "Tutorial Complete";
            TutorialBody.Text = basics
                ? "You can now narrow the ghost list, inspect candidates and keep each investigation configured correctly."
                : "";
            TutorialBody.Visibility = basics ? Visibility.Visible : Visibility.Collapsed;
        }

        private void EndTutorial(bool completed)
        {
            if (!_tutorialMode) return;

            Action<bool>? finished = _tutorialFinished;
            _tutorialMode = false;
            _tutorialFinishedShown = false;
            _tutorialFinished = null;
            _tutorialRun++;

            ClearTutorialTarget();
            RestoreGhostTutorialVisuals();
            RestoreLocalValue(BtnCloseWindow, UIElement.IsEnabledProperty, _tutorialCloseEnabledValue);
            RestoreLocalValue(BtnCloseWindow, UIElement.OpacityProperty, _tutorialCloseOpacityValue);
            RestoreLocalValue(BtnCloseWindow, FrameworkElement.CursorProperty, _tutorialCloseCursorValue);
            _tutorialCloseEnabledValue = DependencyProperty.UnsetValue;
            _tutorialCloseOpacityValue = DependencyProperty.UnsetValue;
            _tutorialCloseCursorValue = DependencyProperty.UnsetValue;
            TutorialCoach.Visibility = Visibility.Collapsed;
            GhostModalOverlay.Visibility = Visibility.Collapsed;
            RestoreTutorialControlState();

            if (_tutorialEvidenceSnapshot.Length == 7)
            {
                ChkEmf.IsChecked = _tutorialEvidenceSnapshot[0];
                ChkDots.IsChecked = _tutorialEvidenceSnapshot[1];
                ChkUv.IsChecked = _tutorialEvidenceSnapshot[2];
                ChkFreezing.IsChecked = _tutorialEvidenceSnapshot[3];
                ChkOrb.IsChecked = _tutorialEvidenceSnapshot[4];
                ChkWriting.IsChecked = _tutorialEvidenceSnapshot[5];
                ChkBox.IsChecked = _tutorialEvidenceSnapshot[6];
            }
            if (_tutorialHuntSnapshot.Length == 4)
            {
                TglHuntVeryEarly.IsChecked = _tutorialHuntSnapshot[0];
                TglHuntEarly.IsChecked = _tutorialHuntSnapshot[1];
                TglHuntNormal.IsChecked = _tutorialHuntSnapshot[2];
                TglHuntLate.IsChecked = _tutorialHuntSnapshot[3];
            }
            if (_tutorialSpeedSnapshot.Length == 3)
            {
                TglSpeedSlow.IsChecked = _tutorialSpeedSnapshot[0];
                TglSpeedNormal.IsChecked = _tutorialSpeedSnapshot[1];
                TglSpeedFast.IsChecked = _tutorialSpeedSnapshot[2];
            }
            foreach (GhostData ghost in _masterGhostList)
            {
                if (_tutorialGhostSnapshot.TryGetValue(ghost.Name, out int state)) ghost.CardState = state;
            }

            _checkAnswers.Clear();
            foreach (var answer in _tutorialAnswers) _checkAnswers[answer.Key] = answer.Value;

            _main.MapSizeIndex = _tutorialOriginalMapSize;
            _main.ActiveWeekly = _tutorialMatch.Weekly;
            _main.DifficultyIndex = _tutorialMatch.Difficulty;
            _main.EvidenceLimit = _tutorialMatch.EvidenceLimit;
            _main.CustomDurationIndex = _tutorialMatch.CustomDuration;
            _main.SpeedMultiplierSetting = _tutorialMatch.Speed;
            _main.RecomputeHuntDuration();
            SyncMatchControls();
            ApplyFilteringEngine();
            Hide();
            finished?.Invoke(completed);
        }

        /// <summary>Shows the Weekly combo item with its label only when a weekly is cached.</summary>
        private void RefreshWeeklyComboItem()
        {
            var w = WeeklyDataService.GetWeekly();
            if (w != null)
            {
                // The full outdated label is too wide for the header chip, so its date moves to the tooltip.
                ItemWeekly.Content = w.IsOutdated ? "Weekly (outdated)" : w.Label;
                ItemWeekly.ToolTip = w.IsOutdated ? $"{w.Label}\n{w.Tooltip}" : w.Tooltip;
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
            RefreshStaleDataNotice();
            if (result != WeeklyUpdateResult.Updated) return;

            RefreshWeeklyComboItem();
            if (_main.DifficultyIndex == MainWindow.DiffWeekly && LinkRoom?.IsLinked != true)
            {
                SyncMatchControls();
            }
        }

        private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) this.DragMove();
        }

        public bool? GetEvidenceState(int index)
        {
            switch (index)
            {
                case 1: return ChkEmf.IsChecked;
                case 2: return ChkDots.IsChecked;
                case 3: return ChkUv.IsChecked;
                case 4: return ChkFreezing.IsChecked;
                case 5: return ChkOrb.IsChecked;
                case 6: return ChkWriting.IsChecked;
                case 7: return ChkBox.IsChecked;
                default: return null;
            }
        }

        /// <summary>False when the filtering engine has locked an unset box, usually because the evidence limit is reached.</summary>
        public bool IsEvidenceSelectable(int index)
        {
            if (_tutorialMode) return true;
            return index switch
            {
                1 => ChkEmf.IsEnabled,
                2 => ChkDots.IsEnabled,
                3 => ChkUv.IsEnabled,
                4 => ChkFreezing.IsEnabled,
                5 => ChkOrb.IsEnabled,
                6 => ChkWriting.IsEnabled,
                7 => ChkBox.IsEnabled,
                _ => true
            };
        }

        public string? CycleEvidence(int index)
        {
            CheckBox? cb = null;
            switch (index)
            {
                case 1: cb = ChkEmf; break;
                case 2: cb = ChkDots; break;
                case 3: cb = ChkUv; break;
                case 4: cb = ChkFreezing; break;
                case 5: cb = ChkOrb; break;
                case 6: cb = ChkWriting; break;
                case 7: cb = ChkBox; break;
            }

            if (cb == null || !cb.IsEnabled) return null;
            // Empty means sent but not yet authoritative: the caller still gives audio feedback,
            // without a notification claiming a state the room has not agreed to.
            if (LinkOwnsEvidence(cb)) return "";

            if (cb.IsChecked == null) cb.IsChecked = true;
            else if (cb.IsChecked == true) cb.IsChecked = false;
            else cb.IsChecked = null;

            ApplyFilteringEngine();

            string status = cb.IsChecked == true ? "Selected" : cb.IsChecked == false ? "Ruled Out" : "Deselected";
            return $"{cb.Content}: {status}";
        }

        private List<SpeedOption> ParseSpeeds(string raw)
        {
            var list = new List<SpeedOption>();
            if (raw == "Varies")
            {
                list.Add(new SpeedOption { Display = "Varies", IsClickable = false });
                return list;
            }

            string separator = "";
            if (raw.Contains(" - "))
            {
                separator = " - ";
            }
            else if (raw.Contains(" / "))
            {
                separator = " / ";
            }

            if (!string.IsNullOrEmpty(separator))
            {
                var parts = raw.Split(new string[] { separator }, StringSplitOptions.None);
                for (int i = 0; i < parts.Length; i++)
                {
                    list.Add(new SpeedOption { Display = parts[i], Value = double.Parse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture), IsClickable = true });

                    if (i < parts.Length - 1)
                    {
                        list.Add(new SpeedOption { Display = separator, IsClickable = false });
                    }
                }
            }
            else
            {
                list.Add(new SpeedOption { Display = raw, Value = double.Parse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture), IsClickable = true });
            }

            return list;
        }

        private void LoadGhostData()
        {
            _masterGhostList = new List<GhostData>();

            GhostFileDto? file = null;
            try
            {
                file = JsonSerializer.Deserialize<GhostFileDto>(GhostDataService.GetGhostJson(), GhostDataService.Json);
                if (file?.Ghosts != null)
                {
                    foreach (var dto in file.Ghosts)
                        _masterGhostList.Add(MapGhost(dto));
                }
            }
            catch (Exception ex) { AppLog.Error($"Loading ghost data failed after {_masterGhostList.Count} ghosts", ex); }

            LoadChecks(file);

            _tapProfiles = null;
            _tapRun = null;

            GhostItemsControl.ItemsSource = _ghostView;
            SyncGhostView(_masterGhostList);
        }

        // A ghost middle-clicked off the list. Shared in a room like a rule out; the engine and the evidence locks never see it.
        public const int HiddenCard = 3;

        private void SyncGhostView(List<GhostData> target)
        {
            if (_ghostView.Count != _masterGhostList.Count || !_ghostView.SequenceEqual(_masterGhostList))
            {
                _ghostView.Clear();
                foreach (var ghost in _masterGhostList) _ghostView.Add(ghost);
            }

            var keep = new HashSet<GhostData>(target);
            foreach (var ghost in _ghostView)
                ghost.CardVisibility = keep.Contains(ghost) && ghost.CardState != HiddenCard ? Visibility.Visible : Visibility.Collapsed;
        }

        private GhostData MapGhost(GhostDto dto)
        {
            var canBe = dto.CanBe ?? new List<string>();
            var canHunt = dto.CanHunt ?? new List<string>();

            var g = new GhostData
            {
                Name = dto.Name,
                ShortFact = dto.ShortFact,
                Speeds = ParseSpeeds(dto.Speed),
                SpeedText = dto.Speed ?? string.Empty,
                Sanity = dto.Sanity,
                Tell = dto.Tell,
                LosSpeedup = string.IsNullOrEmpty(dto.LosSpeedup) ? "Yes" : dto.LosSpeedup,
                EvidencePool = dto.Evidence ?? new List<string>(),
                ForcedEvidence = dto.ForcedEvidence ?? string.Empty,
                CanBeSlow = canBe.Contains("slow"),
                CanBeNormal = canBe.Contains("normal"),
                CanBeFast = canBe.Contains("fast"),
                CanHuntVeryEarly = canHunt.Contains("veryearly"),
                CanHuntEarly = canHunt.Contains("early"),
                CanHuntNormal = canHunt.Contains("normal"),
                CanHuntLate = canHunt.Contains("late")
            };
            if (!string.IsNullOrEmpty(dto.LosTooltip)) g.LosTooltip = dto.LosTooltip;

            g.Behaviors = dto.Behaviors ?? new List<BehaviorDto>();
            g.HideBehaviorScroll = dto.HideBehaviorScroll == true;
            if (dto.SpeedGraph != null)
            {
                g.GraphBase = dto.SpeedGraph.Base;
                g.GraphMax = dto.SpeedGraph.Max;
                g.GraphTimeToMax = dto.SpeedGraph.TimeToMax;
            }
            return g;
        }

        private async Task RefreshGhostDataAsync()
        {
            bool changed = await GhostDataService.CheckForUpdatesAsync();

            Dispatcher.Invoke(() =>
            {
                // Runs even when nothing changed: a refused too-new file also reports "not changed".
                RefreshStaleDataNotice();
                if (!changed) return;

                LoadGhostData();
                ApplyFilteringEngine();
            });
        }

        /// <summary>
        /// Shown when remote data declares a schema this build can't read. The last good copy stays in use.
        /// </summary>
        private void RefreshStaleDataNotice()
        {
#if !PORTABLE
            bool ghosts = GhostDataService.DataTooNew;
            bool weekly = WeeklyDataService.DataTooNew;
            if (!ghosts && !weekly)
            {
                StaleDataBar.Visibility = Visibility.Collapsed;
                return;
            }

            string what = ghosts && weekly ? "Ghost and weekly challenge data"
                        : ghosts ? "Ghost data"
                        : "Weekly challenge data";

            StaleDataText.Text = $"{what} needs a newer version of PhasOverlay. "
                               + "You're still seeing the last version this build can read.";
            StaleDataBar.Visibility = Visibility.Visible;
#endif
        }

        private void StaleData_Click(object sender, RoutedEventArgs e)
        {
#if !PORTABLE
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(UpdateService.DefaultReleasesUrl) { UseShellExecute = true });
            }
            catch { }
#endif
        }

        private List<TapSpeedProfile>? _tapProfiles;
        private TapSpeedRun? _tapRun;
        private DateTime _tapRunStart;

        /// <summary>Feeds one speed tap to the tap judge and marks which ghosts can still be moving like that.</summary>
        public void RecordSpeedTap(DateTime at, double multiplier, bool bloodMoon)
        {
            _tapProfiles ??= _masterGhostList.Select(g => TapSpeed.BuildProfile(g.Name, g.SpeedText, g.LosSpeedup)).ToList();
            // Times from the start of the run: a whole clock time in milliseconds is too large a double
            // to keep gaps exact.
            if (_tapRun?.LastTap is double last && ((at - _tapRunStart).TotalMilliseconds - last) / 1000 > TapSpeed.TapGapSeconds(multiplier, bloodMoon)) _tapRun = null;
            if (_tapRun == null)
            {
                _tapRun = new TapSpeedRun(_tapProfiles);
                _tapRunStart = at;
            }
            _tapRun.Tap((at - _tapRunStart).TotalMilliseconds, multiplier, bloodMoon, false);
            ApplySpeedFits();
            PushPossibleGhostsToOverlay();
        }

        // When nothing but The Mimic fits, the taps most likely started mid-chase; the ghosts whose
        // line-of-sight range covers the reading are offered instead, marked as such.
        private void ApplySpeedFits()
        {
            bool judged = _tapRun != null && _tapRun.Readings.Count > 0;
            HashSet<string>? mid = null;
            if (judged && _masterGhostList.All(g => _tapRun!.Fit(g.Name) is SpeedFit.Out or SpeedFit.Any))
                mid = _tapRun!.MidChase();
            foreach (var ghost in _masterGhostList)
            {
                var fit = judged ? _tapRun!.Fit(ghost.Name) : SpeedFit.All;
                if (mid != null && fit == SpeedFit.Out && mid.Contains(ghost.Name)) fit = SpeedFit.MidChase;
                ghost.SpeedFit = fit;
                ghost.IsSpeedHighlighted = fit is SpeedFit.Walk or SpeedFit.Los or SpeedFit.Any or SpeedFit.MidChase;
            }
        }

        public void ClearSpeedHighlight()
        {
            _tapRun = null;
            ApplySpeedFits();
            PushPossibleGhostsToOverlay();
        }

        private void Evidence_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is CheckBox cb)
            {
                e.Handled = true;
                if (!cb.IsEnabled) return;
                if (_tutorialMode && !(_tutorialStep == EvidenceTutorialStep.ConfirmEvidence && cb == ChkEmf))
                {
                    return;
                }

                if (LinkOwnsEvidence(cb)) return;

                if (cb.IsChecked == null) cb.IsChecked = true;
                else if (cb.IsChecked == true) cb.IsChecked = false;
                else cb.IsChecked = null;

                ApplyFilteringEngine();

                if (_tutorialMode && _tutorialStep == EvidenceTutorialStep.ConfirmEvidence
                    && cb == ChkEmf && cb.IsChecked == true)
                {
                    AdvanceTutorial();
                }
            }
        }

        /// <summary>Right-click rules an evidence out, or clears it when it is already ruled out.</summary>
        private void Evidence_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not CheckBox cb) return;
            e.Handled = true;
            if (!cb.IsEnabled) return;
            bool tutorialRuleOut = _tutorialMode && _tutorialStep == EvidenceTutorialStep.RuleOutEvidence && cb == ChkDots;
            if (_tutorialMode && !tutorialRuleOut) return;

            bool? next = cb.IsChecked == false ? null : false;
            if (LinkOwnsEvidence(cb, next == false ? 2 : 0)) return;

            cb.IsChecked = next;
            ApplyFilteringEngine();

            if (tutorialRuleOut)
            {
                if (cb.IsChecked == false) AdvanceTutorial();
                else ShowTutorialStep();
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || _tutorialMode) return;
            if (CtxDifficulty.IsDropDownOpen || CtxMap.IsDropDownOpen || CtxHunt.IsDropDownOpen || CtxSpeed.IsDropDownOpen) return;

            if (_naming) EndNaming();
            else if (LinkConfirmOverlay.Visibility == Visibility.Visible) CloseConfirm(false);
            else if (LinkOverlay.Visibility == Visibility.Visible) LinkClose_Click(this, new RoutedEventArgs());
            else if (GhostModalOverlay.Visibility == Visibility.Visible) CloseGhostModal();
            else return;
            e.Handled = true;
        }

        private void CtxEvidenceGiven_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingMatch || _main == null || CtxEvidenceGiven.SelectedIndex < 0) return;

            int requested = CtxEvidenceGiven.SelectedIndex;
            if (requested == _evidenceGivenLimit) return;

            if (LinkOwnsEvidenceGiven(requested))
            {
                SyncEvidenceGiven();
                return;
            }

            _evidenceGivenLimit = requested;
            _main.EvidenceLimit = _evidenceGivenLimit;
            if (!_tutorialMode)
            {
                SaveEvidenceLimitToSettings();
                if (OnCustom) Customs.Use(Customs.Selected, _main.CurrentCustomValues);
            }

            ApplyFilteringEngine();
            RefreshSaveDifficulty();

            if (_tutorialMode && _tutorialStep == EvidenceTutorialStep.ZeroSetEvidence && requested == 0) AdvanceTutorial();
        }


        private void SaveEvidenceLimitToSettings()
        {
            try
            {
                SettingsFile.Update(new Dictionary<string, string> { ["EvidenceLimit"] = _evidenceGivenLimit.ToString() });
            }
            catch (Exception ex) { AppLog.Warn("Saving Evidence Given failed", ex); }
        }

        private struct FilterCriteria
        {
            public bool Speed, Slow, Normal, Fast;
            public bool Hunt, HuntVeryEarly, HuntEarly, HuntNormal, HuntLate;
        }

        /// <summary>
        /// Also used by AnyGhostPossibleWith, so the impossible-evidence test runs the same rules as the
        /// filter, the Mimic's fake orb and forced evidence included.
        /// </summary>
        private bool GhostPassesFilters(GhostData ghost, List<string> confirmed, List<string> ruledOut, FilterCriteria f)
        {
            foreach (var ev in confirmed)
            {
                if (!ghost.EvidencePool.Contains(ev)) return false;
            }

            foreach (var ev in ruledOut)
            {
                if (_evidenceGivenLimit == 3)
                {
                    if (ghost.EvidencePool.Contains(ev)) return false;
                }
                else
                {
                    if (ghost.ForcedEvidence == ev) return false;
                }
            }

            int actualCountForGhost = confirmed.Count;
            if (ghost.Name == "The Mimic" && confirmed.Contains("Ghost Orb"))
            {
                actualCountForGhost--;
            }
            if (actualCountForGhost > _evidenceGivenLimit) return false;

            if (RuledOutByChecks(ghost)) return false;

            if (_evidenceGivenLimit > 0 && _evidenceGivenLimit < 3 && !string.IsNullOrEmpty(ghost.ForcedEvidence) && ghost.Name != "The Mimic")
            {
                if (actualCountForGhost >= _evidenceGivenLimit && !confirmed.Contains(ghost.ForcedEvidence)) return false;
            }

            // Every picked speed was observed, so the ghost must be able to do all of them.
            if (f.Speed)
            {
                if (f.Slow && !ghost.CanBeSlow) return false;
                if (f.Normal && !ghost.CanBeNormal) return false;
                if (f.Fast && !ghost.CanBeFast) return false;
            }

            // A hunt at some sanity is possible for any ghost whose threshold is at or above it, so bands are cumulative.
            if (f.Hunt)
            {
                bool veryEarly = ghost.CanHuntVeryEarly;
                bool early = veryEarly || ghost.CanHuntEarly;
                bool normal = early || ghost.CanHuntNormal;

                if (f.HuntVeryEarly && !veryEarly) return false;
                if (f.HuntEarly && !early) return false;
                if (f.HuntNormal && !normal) return false;
            }

            return true;
        }

        /// <summary>Would confirming this evidence still leave at least one ghost alive?</summary>
        private bool AnyGhostPossibleWith(string evidence, List<string> confirmed, List<string> ruledOut, FilterCriteria f)
        {
            var test = new List<string>(confirmed) { evidence };

            foreach (var ghost in _masterGhostList)
            {
                if (GhostPassesFilters(ghost, test, ruledOut, f)) return true;
            }
            return false;
        }

        // Ruled out by the engine, kept apart so undoing them never clears a rule-out the user set.
        private readonly HashSet<CheckBox> _autoRuledOut = new();

        private void ApplyFilteringEngine()
        {
            // Recomputed from scratch every pass, so releasing a constraint unlocks them again.
            foreach (var cb in _autoRuledOut) cb.IsChecked = null;
            _autoRuledOut.Clear();

            var confirmed = new List<string>();
            var ruledOut = new List<string>();
            var confirmedBoxes = new List<CheckBox>();

            CheckBox[] allBoxes = { ChkEmf, ChkDots, ChkUv, ChkFreezing, ChkOrb, ChkWriting, ChkBox };

            foreach (var cb in allBoxes)
            {
                if (cb.IsChecked == true)
                {
                    confirmed.Add(cb.Content.ToString()!);
                    confirmedBoxes.Add(cb);
                }
                else if (cb.IsChecked == false)
                {
                    ruledOut.Add(cb.Content.ToString()!);
                }
            }

            bool filterSpeed = TglSpeedSlow.IsChecked == true || TglSpeedNormal.IsChecked == true || TglSpeedFast.IsChecked == true;
            bool filterSlow = TglSpeedSlow.IsChecked == true;
            bool filterNormal = TglSpeedNormal.IsChecked == true;
            bool filterFast = TglSpeedFast.IsChecked == true;

            bool filterHunt = TglHuntVeryEarly.IsChecked == true || TglHuntEarly.IsChecked == true || TglHuntNormal.IsChecked == true || TglHuntLate.IsChecked == true;
            bool filterHuntVeryEarly = TglHuntVeryEarly.IsChecked == true;
            bool filterHuntEarly = TglHuntEarly.IsChecked == true;
            bool filterHuntNormal = TglHuntNormal.IsChecked == true;
            bool filterHuntLate = TglHuntLate.IsChecked == true;

            var criteria = new FilterCriteria
            {
                Speed = filterSpeed,
                Slow = filterSlow,
                Normal = filterNormal,
                Fast = filterFast,
                Hunt = filterHunt,
                HuntVeryEarly = filterHuntVeryEarly,
                HuntEarly = filterHuntEarly,
                HuntNormal = filterHuntNormal,
                HuntLate = filterHuntLate
            };

            var visibleGhosts = new List<GhostData>();
            bool mimicIsValid = false;

            foreach (var ghost in _masterGhostList)
            {
                ghost.ShowForcedUnderline = _evidenceGivenLimit <= 2;
                ghost.SetEvidenceStates(confirmed, ruledOut);

                if (!GhostPassesFilters(ghost, confirmed, ruledOut, criteria)) continue;

                if (ghost.Name == "The Mimic") mimicIsValid = true;
                visibleGhosts.Add(ghost);
            }

            int dynamicLineLimit = 2;
            if (visibleGhosts.Count <= 3) dynamicLineLimit = 10;
            else if (visibleGhosts.Count <= 6) dynamicLineLimit = 4;
            else dynamicLineLimit = 2;

            foreach (var ghost in visibleGhosts)
            {
                ghost.VisibleLineLimit = dynamicLineLimit;
            }

            SyncGhostView(visibleGhosts);

            int limit = _evidenceGivenLimit;
            int currentTotal = confirmed.Count;

            List<string> mimicEvidence = new List<string> { "Spirit Box", "Ultraviolet", "Freezing Temperatures", "Ghost Orb" };

            foreach (var cb in allBoxes)
            {
                if (cb.IsChecked != null)
                {
                    cb.IsEnabled = true;
                    cb.Opacity = 1.0;
                }
                else
                {
                    bool canEnable = false;
                    string evName = cb.Content?.ToString() ?? "";

                    if (currentTotal < limit)
                    {
                        canEnable = true;
                    }
                    else if (currentTotal == limit)
                    {
                        bool isBoxMimicEv = mimicEvidence.Contains(evName);
                        bool willContainOrb = confirmed.Contains("Ghost Orb") || evName == "Ghost Orb";

                        if (mimicIsValid && isBoxMimicEv && willContainOrb)
                        {
                            canEnable = true;
                        }
                    }

                    // Only at 3 evidence. Below that a ghost can hide evidence, so "no ghost has
                    // this" is not the same as "it cannot be this" and locking it would be wrong.
                    if (canEnable && _evidenceGivenLimit == 3
                        && !AnyGhostPossibleWith(evName, confirmed, ruledOut, criteria))
                    {
                        cb.IsChecked = false;
                        _autoRuledOut.Add(cb);
                        canEnable = false;
                    }

                    cb.IsEnabled = canEnable;
                    cb.Opacity = canEnable ? 1.0 : 0.3;
                    GhostScrollViewer.ScrollToTop();
                }
            }

            _visibleGhosts = visibleGhosts;
            RefreshZeroEvidenceMode();
            _main?.SyncEvidenceUI();
            PushPossibleGhostsToOverlay();
        }

        private static Brush CountAccentBrush => ThemeService.Resource("G_headline_FFB455FF");
        private static Brush CountDangerBrush => ThemeService.Brush("#FFFF5555");

        /// <summary>
        /// Manually ruled out ghosts are dropped here rather than in the filtering engine, so the
        /// tracker keeps the struck through card that un-rules them.
        /// </summary>
        private void PushPossibleGhostsToOverlay()
        {
            var possible = _visibleGhosts.Where(g => g.CardState is not (2 or HiddenCard)).ToList();
            UpdateGhostCount(possible.Count);
            int hidden = _masterGhostList.Count(g => g.CardState == HiddenCard);
            BtnShowHidden.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
            BtnShowHidden.Content = $"SHOW {hidden} HIDDEN";
            NoMatchText.Visibility = _visibleGhosts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _main?.UpdatePossibleGhostsUI(possible);
        }

        private static readonly double[] SpeedMults = { 0.5, 0.75, 1.0, 1.25, 1.5 };
        private static int SpeedMultToIndex(double m)
        {
            for (int i = 0; i < SpeedMults.Length; i++) if (Math.Abs(SpeedMults[i] - m) < 0.001) return i;
            return 2; // 100%
        }

        private bool _loadingMatch = false;

        public void SyncMatchControls()
        {
            if (CtxDifficulty == null || _main == null) return;

            _loadingMatch = true;
            ShowDifficulty();
            CtxMap.SelectedIndex = Math.Clamp(_main.MapSizeIndex, 0, 2);
            CtxSpeed.SelectedIndex = SpeedMultToIndex(_main.SpeedMultiplierSetting);

            bool custom = _main.DifficultyIndex == MainWindow.DiffCustom;
            bool weekly = _main.DifficultyIndex == MainWindow.DiffWeekly;

            CtxHunt.IsEnabled = custom;
            CtxHunt.SelectedIndex = _main.ResolveHuntTier();

            CtxSpeed.IsEnabled = custom;
            if (!custom && !weekly) CtxSpeed.SelectedIndex = 2;

            CtxMap.IsEnabled = !weekly;
            _loadingMatch = false;

            int prevLimit = _evidenceGivenLimit;
            _evidenceGivenLimit = _main.EvidenceLimit;
            SyncEvidenceGiven();
            if (_evidenceGivenLimit != prevLimit) ApplyFilteringEngine();
            RefreshSaveDifficulty();
            if (_tutorialMode) ShowTutorialStep();
        }

        /// <summary>Reflects the evidence-given limit into its dropdown. Only Custom leaves it editable:
        /// presets and the Weekly decide how much evidence the game gives.</summary>
        private void SyncEvidenceGiven()
        {
            bool wasLoading = _loadingMatch;
            _loadingMatch = true;
            CtxEvidenceGiven.SelectedIndex = Math.Clamp(_evidenceGivenLimit, 0, 3);
            _loadingMatch = wasLoading;
            CtxEvidenceGiven.IsEnabled = _main.DifficultyIndex == MainWindow.DiffCustom;
        }

        private void CtxMatch_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingMatch || _main == null) return;

            var pickedSaved = PickedSaved;
            CustomValues? picked = null;
            if (sender == CtxDifficulty && !_tutorialMode)
            {
                if (OnCustom) Customs.RememberIfUnknown(_main.CurrentCustomValues);
                if (PickedDifficulty == MainWindow.DiffCustom) picked = pickedSaved != null ? pickedSaved.Values : Customs.Last;
            }
            if (picked != null)
            {
                _loadingMatch = true;
                CtxHunt.SelectedIndex = picked.Hunt;
                CtxSpeed.SelectedIndex = picked.Speed;
                _loadingMatch = false;
            }
            if (LinkOwnsMatchSettings(picked)) return;

            if (!_tutorialMode && PickedDifficulty != MainWindow.DiffCustom) Customs.Leave();

            if (CtxDifficulty.SelectedIndex == MainWindow.DiffWeekly)
            {
                var w = WeeklyDataService.GetWeekly();
                if (w != null)
                {
                    _main.ApplyWeekly(w);
                    SyncMatchControls();
                    if (!_tutorialMode) SaveMatchSettings();
                    return;
                }
                _loadingMatch = true;
                CtxDifficulty.SelectedIndex = 4;
                _loadingMatch = false;
            }

            _main.ActiveWeekly = null;
            _main.DifficultyIndex = PickedDifficulty >= 0 ? PickedDifficulty : 1;
            _main.MapSizeIndex = CtxMap.SelectedIndex >= 0 ? CtxMap.SelectedIndex : 0;

            int prevLimit = _evidenceGivenLimit;
            _main.ApplyPresetEvidence();
            if (picked != null) _main.EvidenceLimit = picked.Evidence;
            _evidenceGivenLimit = _main.EvidenceLimit;

            CtxMap.IsEnabled = true;
            SyncEvidenceGiven();

            bool custom = _main.DifficultyIndex == MainWindow.DiffCustom;

            CtxSpeed.IsEnabled = custom;
            if (!custom && CtxSpeed.SelectedIndex != 2)
            {
                _loadingMatch = true;
                CtxSpeed.SelectedIndex = 2;
                _loadingMatch = false;
            }
            _main.SpeedMultiplierSetting = SpeedMults[Math.Clamp(CtxSpeed.SelectedIndex, 0, 4)];

            CtxHunt.IsEnabled = custom;
            if (custom && CtxHunt.SelectedIndex >= 0) _main.CustomDurationIndex = CtxHunt.SelectedIndex;

            _main.RecomputeHuntDuration();

            if (!custom)
            {
                _loadingMatch = true;
                CtxHunt.SelectedIndex = _main.ResolveHuntTier();
                _loadingMatch = false;
            }

            if (_evidenceGivenLimit != prevLimit) ApplyFilteringEngine();

            if (!_tutorialMode)
            {
                SaveMatchSettings();
                if (custom) Customs.Use(pickedSaved, _main.CurrentCustomValues);
                RefreshSaveDifficulty();
            }
            else if ((_tutorialStep == EvidenceTutorialStep.GameSettings && CtxDifficulty.SelectedIndex == TutorialDifficultyNightmare)
                     || (_tutorialStep == EvidenceTutorialStep.ZeroPickCustom && CtxDifficulty.SelectedIndex == MainWindow.DiffCustom))
            {
                AdvanceTutorial();
            }
            else
            {
                ShowTutorialStep();
            }
        }

        private void SaveMatchSettings()
        {
            try
            {
                var updates = new Dictionary<string, string>
                {
                    // Required: without it a tracker-selected Weekly (Difficulty=5) mis-migrates to Custom.
                    ["SettingsVersion"] = "2",
                    ["Difficulty"] = _main.DifficultyIndex.ToString(),
                    ["MapSize"] = _main.MapSizeIndex.ToString(),
                    ["CustomDuration"] = _main.CustomDurationIndex.ToString(),
                    ["HuntDuration"] = _main.ResolveHuntTier().ToString(),
                    ["GhostSpeed"] = CtxSpeed.SelectedIndex.ToString(),
                    ["EvidenceLimit"] = _main.EvidenceLimit.ToString(),
                };

                SettingsFile.Update(updates);
            }
            catch (Exception ex) { AppLog.Warn("Saving the game settings failed", ex); }
        }

        private void UpdateGhostCount(int count)
        {
            if (GhostCountText == null) return;

            GhostCountText.Text = count.ToString();
            GhostCountText.Foreground = count == 0 ? CountDangerBrush : CountAccentBrush;
            System.Windows.Automation.AutomationProperties.SetName(GhostCountText,
                count == 0 ? "No possible ghosts" : count == 1 ? "1 possible ghost" : $"{count} possible ghosts");
        }

        private void GhostCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_tutorialMode)
            {
                e.Handled = true;
                return;
            }

            if (sender is FrameworkElement element && element.DataContext is GhostData ghost)
            {
                int nextState = (ghost.CardState + 1) % 3;
                if (LinkOwnsCard(ghost.Name, nextState)) return;

                if (nextState == 1)
                {
                    foreach (var g in _masterGhostList)
                    {
                        if (g != ghost && g.CardState == 1)
                        {
                            g.CardState = 0;
                        }
                    }
                }

                ghost.CardState = nextState;

                // Ruling a ghost out (or back in) changes what the overlay should list.
                PushPossibleGhostsToOverlay();
            }
        }

        /// <summary>Middle-click takes a ghost off the list entirely, for a shorter list mid-hunt. A button that is never pressed by
        /// accident, unlike right-click's rule out. SHOW HIDDEN or Reset Tracker brings them back.</summary>
        private void GhostCard_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            if (sender is not FrameworkElement element || element.DataContext is not GhostData ghost) return;
            if (_tutorialMode)
            {
                if (_tutorialStep != EvidenceTutorialStep.HideGhost || ghost.Name != _tutorialHideName) return;
                _tutorialHideName = "";
                HideGhost(ghost.Name);
                ClearTutorialTarget();
                AdvanceAfterHide();
                return;
            }
            HideGhost(ghost.Name);
        }

        // A beat to see the ghost go and SHOW HIDDEN appear, since the next tutorial may start by resetting the tracker.
        private async void AdvanceAfterHide()
        {
            int run = _tutorialRun;
            await Task.Delay(1200);
            if (_tutorialMode && _tutorialRun == run && _tutorialStep == EvidenceTutorialStep.HideGhost) AdvanceTutorial();
        }

        public void HideGhost(string name)
        {
            var ghost = _masterGhostList.Find(g => g.Name == name);
            if (ghost == null || ghost.CardState == HiddenCard || LinkOwnsCard(name, HiddenCard)) return;
            ghost.CardState = HiddenCard;
            SyncGhostView(_visibleGhosts);
            PushPossibleGhostsToOverlay();
        }

        private void ShowHidden_Click(object sender, RoutedEventArgs e) => ShowHiddenGhosts();

        public void ShowHiddenGhosts()
        {
            bool changed = false;
            foreach (var ghost in _masterGhostList.Where(g => g.CardState == HiddenCard))
            {
                if (LinkOwnsCard(ghost.Name, 0)) continue;
                ghost.CardState = 0;
                changed = true;
            }
            if (!changed) return;
            SyncGhostView(_visibleGhosts);
            PushPossibleGhostsToOverlay();
        }

        /// <summary>Right-click rules a ghost out, or brings it back when it is already ruled out.</summary>
        private void GhostCard_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_tutorialMode) return;

            if (sender is FrameworkElement element && element.DataContext is GhostData ghost)
            {
                int nextState = ghost.CardState == 2 ? 0 : 2;
                if (LinkOwnsCard(ghost.Name, nextState)) return;

                ghost.CardState = nextState;
                PushPossibleGhostsToOverlay();
            }
        }

        private void ExpandGhost_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;

            if (sender is FrameworkElement element && element.DataContext is GhostData ghost)
            {
                if (_tutorialMode
                    && (_tutorialStep != EvidenceTutorialStep.ExpandGhost || ghost.Name != "Dayan"))
                {
                    return;
                }
                OpenModalForGhost(ghost);
                if (_tutorialMode) AdvanceTutorial();
            }
        }

        private void OpenModalForGhost(GhostData ghost)
        {
            ModalGhostName.Text = ghost.Name;
            ModalGhostSpeedControl.ItemsSource = ghost.Speeds;
            ModalGhostSanity.Text = ghost.Sanity;
            ModalGhostTell.Text = ghost.Tell;

            ModalGhostEvidence.Inlines.Clear();
            for (int i = 0; i < ghost.EvidencePool.Count; i++)
            {
                var ev = ghost.EvidencePool[i];

                string displayEv = ev;
                if (displayEv == "Freezing Temperatures") displayEv = "Freezing";
                else if (displayEv == "D.O.T.S Projector") displayEv = "D.O.T.S";

                var run = new Run(displayEv);

                if (ev == ghost.ForcedEvidence && ghost.ShowForcedUnderline)
                {
                    run.TextDecorations = TextDecorations.Underline;
                }

                ModalGhostEvidence.Inlines.Add(run);

                if (i < ghost.EvidencePool.Count - 1)
                {
                    ModalGhostEvidence.Inlines.Add(new Run(", "));
                }
            }

            var visibleGhosts = _visibleGhosts.ToList();

            // A tell can read differently while its ConditionGhost is still possible.
            var behaviors = new List<BehaviorItem>();
            foreach (var b in ghost.Behaviors)
            {
                string text = b.Text;
                if (!string.IsNullOrEmpty(b.ConditionGhost) && !string.IsNullOrEmpty(b.TextIfConditionValid)
                    && visibleGhosts != null && visibleGhosts.Exists(g => g.Name == b.ConditionGhost))
                {
                    text = b.TextIfConditionValid;
                }

                behaviors.Add(new BehaviorItem
                {
                    Prefix = b.Prefix,
                    Description = text,
                    ActionText = b.Type == "ruleout" ? "✕ Rule Out" : "✓ Mark Ghost",
                    TargetGhost = ghost.Name,
                    ActionType = b.Type == "ruleout" ? 2 : 1
                });
            }

            ModalBehaviorControl.ItemsSource = behaviors;

            if (behaviors.Count > 0)
            {
                BehaviorsTitle.Visibility = Visibility.Visible;
                BehaviorsScrollViewer.Visibility = Visibility.Visible;
                GraphDivider.Visibility = Visibility.Visible;

                BehaviorsScrollViewer.VerticalScrollBarVisibility =
                    ghost.HideBehaviorScroll ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            }
            else
            {
                BehaviorsTitle.Visibility = Visibility.Collapsed;
                BehaviorsScrollViewer.Visibility = Visibility.Collapsed;
                GraphDivider.Visibility = Visibility.Collapsed;
            }

            RightPanelBorder.Visibility = Visibility.Visible;

            DrawSpeedGraph(ghost.GraphBase, ghost.GraphMax, ghost.GraphTimeToMax);

            GhostModalOverlay.Visibility = Visibility.Visible;
        }



        public void ExpandGhostView(string ghostName)
        {
            var ghost = _masterGhostList.Find(g => g.Name == ghostName);
            if (ghost == null) return;

            OpenModalForGhost(ghost);
        }

        private void BehaviorAction_Click(object sender, RoutedEventArgs e)
        {
            if (_tutorialMode) return;

            if (sender is Button btn && btn.CommandParameter is BehaviorItem item)
            {
                var targetGhost = _masterGhostList.Find(g => g.Name == item.TargetGhost);
                if (targetGhost != null)
                {
                    if (LinkOwnsCard(targetGhost.Name, item.ActionType == 1 ? 1 : 2))
                    {
                        CloseGhostModal();
                        return;
                    }

                    if (item.ActionType == 1)
                    {
                        foreach (var g in _masterGhostList)
                        {
                            if (g != targetGhost && g.CardState == 1)
                            {
                                g.CardState = 0;
                            }
                        }
                        targetGhost.CardState = 1;
                        CloseGhostModal();
                    }
                    else if (item.ActionType == 2)
                    {
                        targetGhost.CardState = 2;
                        CloseGhostModal();
                    }

                    PushPossibleGhostsToOverlay();
                }
            }
        }

        private async void CloseGhostModal()
        {
            if (GhostModalOverlay.Visibility != Visibility.Visible) return;

            StopGraphPlayback();

            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new System.Windows.Media.Animation.QuarticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            var slideOut = new System.Windows.Media.Animation.DoubleAnimation(0, 40, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new System.Windows.Media.Animation.QuarticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }
            };
            var overlayFade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));

            GhostModalContent.BeginAnimation(OpacityProperty, fadeOut);

            var transform = new System.Windows.Media.TranslateTransform(0, 0);
            GhostModalContent.RenderTransform = transform;
            transform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slideOut);

            GhostModalOverlay.BeginAnimation(OpacityProperty, overlayFade);

            await Task.Delay(200);

            GhostModalOverlay.Visibility = Visibility.Collapsed;

            GhostModalContent.BeginAnimation(OpacityProperty, null);
            GhostModalOverlay.BeginAnimation(OpacityProperty, null);
            GhostModalContent.RenderTransform = new System.Windows.Media.TranslateTransform(0, 40);

            if (_tutorialMode && !_tutorialSkipping && _tutorialStep == EvidenceTutorialStep.CloseGhost)
            {
                AdvanceTutorial();
            }
        }

        private void GhostModalOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            CloseGhostModal();
        }

        private void ModalContent_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }

        private void CloseModal_Click(object sender, RoutedEventArgs e)
        {
            CloseGhostModal();
        }

        private void PlaySpeed_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (_tutorialMode) return;

            if ((DateTime.Now - _lastClickTime).TotalMilliseconds < 250) return;
            _lastClickTime = DateTime.Now;

            if (sender is Button btn && btn.CommandParameter is double baseSpeed)
            {
                double effectiveMultiplier = _main.SpeedMultiplierSetting + (_main.IsBloodMoonActive ? 0.15 : 0.0);
                double trueSpeed = baseSpeed * effectiveMultiplier;

                if (_currentPlayingSpeed == trueSpeed)
                {
                    StopFootstepPlayback();
                    return;
                }

                StopFootstepPlayback();

                _currentPlayingSpeed = trueSpeed;
                _playbackDurationTimer.Start();

                StartHighPrecisionMetronome(trueSpeed);
            }
        }

        private void EnsureFootstepAliases()
        {
            if (_aliasesLoaded) return;

            string filePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Audio", "footstep.mp3");
            if (!System.IO.File.Exists(filePath))
            {
                filePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "footstep.mp3");
            }

            for (int i = 0; i < AUDIO_POOL_SIZE; i++)
            {
                _mciAliases[i] = "fs_alias_" + i;
                mciSendString($"open \"{filePath}\" type mpegvideo alias {_mciAliases[i]}", null, 0, IntPtr.Zero);
            }
            _aliasesLoaded = true;
        }

        /// <summary>
        /// The tybayn cheat sheet's metronome, BPM = 60 / (1/speed - 0.075). Without the -75 ms offset the
        /// cadence is fast below 2.0 m/s and slow above it. RecordSpeedTap is its inverse; change both together.
        /// </summary>
        private static double FootstepIntervalMs(double speed)
        {
            if (speed < 0.1) speed = 0.1;
            double ms = (1000.0 / speed) - 75.0;
            return ms < 60.0 ? 60.0 : ms;
        }

        private void StartHighPrecisionMetronome(double speed)
        {
            EnsureFootstepAliases();

            _footstepCancelToken = new CancellationTokenSource();
            var token = _footstepCancelToken.Token;

            double intervalMs = FootstepIntervalMs(speed);
            TimeSpan interval = TimeSpan.FromMilliseconds(intervalMs);

            FireSingleFootstep();

            Task.Run(async () =>
            {
                try
                {
                    // MCI is thread-affine: a play call off the UI thread that opened the aliases is
                    // silently ignored.
                    using var timer = new PeriodicTimer(interval);
                    while (await timer.WaitForNextTickAsync(token))
                    {
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            if (!token.IsCancellationRequested)
                            {
                                FireSingleFootstep();
                            }
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, token);
        }

        private void FireSingleFootstep()
        {
            string alias = _mciAliases[_currentAliasIndex];
            _currentAliasIndex = (_currentAliasIndex + 1) % AUDIO_POOL_SIZE;

            mciSendString($"play {alias} from 0", null, 0, IntPtr.Zero);
        }

        private void StopFootstepPlayback()
        {
            _playbackDurationTimer?.Stop();
            _currentPlayingSpeed = 0;

            if (_footstepCancelToken != null)
            {
                _footstepCancelToken.Cancel();
                _footstepCancelToken.Dispose();
                _footstepCancelToken = null;
            }
        }

        private bool _rampPlaying = false;
        private CancellationTokenSource? _rampCancel;
        private System.Diagnostics.Stopwatch? _rampWatch;
        private EventHandler? _rampRenderHandler;

        private void PlayGraph_Click(object sender, RoutedEventArgs e)
        {
            if (_rampPlaying) { StopGraphPlayback(); return; }
            StartGraphPlayback();
        }

        private void StartGraphPlayback()
        {
            if (GraphCanvas.ActualWidth <= 0 || GraphCanvas.ActualHeight <= 0) return;

            StopFootstepPlayback();
            EnsureFootstepAliases();

            _rampPlaying = true;
            SetPlayIcon(true);

            _rampCancel = new CancellationTokenSource();
            _rampWatch = System.Diagnostics.Stopwatch.StartNew();

            _rampRenderHandler = (s, ev) => UpdateRampDot();
            CompositionTarget.Rendering += _rampRenderHandler;

            var token = _rampCancel.Token;
            var watch = _rampWatch;
            Task.Run(async () => await RampFootstepsAsync(watch, token), token);
        }

        private void UpdateRampDot()
        {
            if (!_rampPlaying || _rampWatch == null) return;

            double elapsed = _rampWatch.Elapsed.TotalSeconds;
            if (elapsed >= _graphMaxTime) { StopGraphPlayback(); return; }

            double width = GraphCanvas.ActualWidth;
            double height = GraphCanvas.ActualHeight;
            double speed = CalculateSpeedAtTime(elapsed);

            Canvas.SetLeft(EndPoint, (elapsed / _graphMaxTime) * width);
            Canvas.SetTop(EndPoint, height - (speed / _graphMaxSpeed) * height);
        }

        private async Task RampFootstepsAsync(System.Diagnostics.Stopwatch watch, CancellationToken token)
        {
            // Absolute schedule: sleeping a full interval after each step adds the ~10 ms MCI cost every time,
            // about 5% slow at 3.0 m/s. The play call must run on the UI thread, since MCI is thread-affine.
            double nextAtMs = 0;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    double elapsedSec = watch.Elapsed.TotalSeconds;
                    if (elapsedSec >= _graphMaxTime) break;

                    _ = Dispatcher.InvokeAsync(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            FireSingleFootstep();
                        }
                    });

                    double speed = CalculateSpeedAtTime(elapsedSec);

                    nextAtMs += FootstepIntervalMs(speed);
                    double remainMs = nextAtMs - watch.Elapsed.TotalMilliseconds;
                    if (remainMs > 1)
                    {
                        await Task.Delay((int)Math.Round(remainMs), token);
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        private void StopGraphPlayback()
        {
            if (!_rampPlaying) return;
            _rampPlaying = false;

            if (_rampRenderHandler != null)
            {
                CompositionTarget.Rendering -= _rampRenderHandler;
                _rampRenderHandler = null;
            }
            if (_rampCancel != null)
            {
                _rampCancel.Cancel();
                _rampCancel.Dispose();
                _rampCancel = null;
            }
            _rampWatch = null;

            SetPlayIcon(false);
            RestoreEndPoint();
        }

        private void RestoreEndPoint()
        {
            if (SpeedCurve.Points.Count == 0) return;
            Point last = SpeedCurve.Points[SpeedCurve.Points.Count - 1];
            Canvas.SetLeft(EndPoint, last.X);
            Canvas.SetTop(EndPoint, last.Y);
        }

        private void SetPlayIcon(bool playing)
        {
            if (PlayIcon == null) return;
            PlayIcon.Data = Geometry.Parse(playing ? "M6,6 H18 V18 H6 Z" : "M8,5 L19,12 L8,19 Z");
        }

        private void HuntPill_Click(object sender, RoutedEventArgs e)
        {
            if (sender is ToggleButton pill && LinkOwnsFilter("hunt", HuntKeyFor(pill), pill.IsChecked == true))
            {
                pill.IsChecked = !pill.IsChecked;
                return;
            }

            if (sender is ToggleButton clicked && clicked.IsChecked == true)
            {
                if (clicked != TglHuntVeryEarly) TglHuntVeryEarly.IsChecked = false;
                if (clicked != TglHuntEarly) TglHuntEarly.IsChecked = false;
                if (clicked != TglHuntNormal) TglHuntNormal.IsChecked = false;
                if (clicked != TglHuntLate) TglHuntLate.IsChecked = false;
            }

            ApplyFilteringEngine();
        }

        private void SpeedPill_Click(object sender, RoutedEventArgs e)
        {
            if (sender is ToggleButton pill && LinkOwnsFilter("speed", SpeedKeyFor(pill), pill.IsChecked == true))
            {
                pill.IsChecked = !pill.IsChecked;
                return;
            }

            ApplyFilteringEngine();
        }

        private bool _hotkeyLesson;

        /// <summary>The Evidence Hotkeys tutorial runs on a 3 evidence tracker whatever the match is set to. Nothing is saved.</summary>
        public void BeginHotkeyLesson()
        {
            if (_tutorialMode || InLinkRoom) return;

            _hotkeyLesson = true;
            _evidenceGivenLimit = 3;
            ResetTracker();
        }

        public void EndHotkeyLesson()
        {
            if (!_hotkeyLesson) return;

            _hotkeyLesson = false;
            _evidenceGivenLimit = _main.EvidenceLimit;
            ApplyFilteringEngine();
        }

        public void ResetTracker()
        {
            if (LinkOwnsReset())
            {
                ResetTrackerLocalEffects();
                return;
            }

            ChkEmf.IsChecked = null; ChkDots.IsChecked = null; ChkUv.IsChecked = null;
            ChkFreezing.IsChecked = null; ChkOrb.IsChecked = null; ChkWriting.IsChecked = null;
            ChkBox.IsChecked = null;

            TglHuntVeryEarly.IsChecked = false; TglHuntEarly.IsChecked = false; TglHuntNormal.IsChecked = false; TglHuntLate.IsChecked = false;
            TglSpeedSlow.IsChecked = false; TglSpeedNormal.IsChecked = false; TglSpeedFast.IsChecked = false;

            foreach (var ghost in _masterGhostList) ghost.CardState = 0;
            _checkAnswers.Clear();
            ApplyFilteringEngine();
            StopFootstepPlayback();
            _main.ResetSpeedTap(false);
        }

        private void ResetTracker_Click(object sender, RoutedEventArgs e)
        {
            ResetTracker();
            if (_tutorialMode && _tutorialStep == EvidenceTutorialStep.ResetTracker)
            {
                AdvanceTutorial();
            }
        }
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (_tutorialMode) return;

            StopGraphPlayback();
            StopFootstepPlayback();
            this.Hide();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            e.Cancel = true;
            if (_tutorialMode) return;

            StopGraphPlayback();
            StopFootstepPlayback();
            this.Hide();
        }

        private double _graphMaxTime = 15.0;
        private double _graphMaxSpeed = 4.0;
        private double _currentBaseSpeed = 1.7;
        private double _currentMaxSpeed = 2.805;
        private double _currentTimeToMax = 13.0;

        private void DrawSpeedGraph(double baseSpeed, double maxSpeed, double timeToMax)
        {
            _currentBaseSpeed = baseSpeed;
            _currentMaxSpeed = maxSpeed;
            _currentTimeToMax = timeToMax;

            double width = GraphCanvas.ActualWidth;
            double height = GraphCanvas.ActualHeight;

            if (width == 0 || height == 0) return;

            var curve = new PointCollection();
            for (double t = 0; t <= _graphMaxTime; t += 0.1)
            {
                double speed = CalculateSpeedAtTime(t);
                double xPixel = (t / _graphMaxTime) * width;
                double yPixel = height - ((speed / _graphMaxSpeed) * height);
                curve.Add(new Point(xPixel, yPixel));
            }
            SpeedCurve.Points = curve;

            var fill = new PointCollection(curve);
            fill.Add(new Point(width, height));
            fill.Add(new Point(0, height));
            SpeedFill.Points = fill;

            if (curve.Count > 0)
            {
                Point last = curve[curve.Count - 1];
                Canvas.SetLeft(EndPoint, last.X);
                Canvas.SetTop(EndPoint, last.Y);
            }
        }

        private double CalculateSpeedAtTime(double timeInSeconds)
        {
            if (timeInSeconds >= _currentTimeToMax) return _currentMaxSpeed;
            return _currentBaseSpeed + ((_currentMaxSpeed - _currentBaseSpeed) * (timeInSeconds / _currentTimeToMax));
        }

        private void GraphCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawSpeedGraph(_currentBaseSpeed, _currentMaxSpeed, _currentTimeToMax);
        }

        private void GraphCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            Point pos = e.GetPosition(GraphCanvas);
            double width = GraphCanvas.ActualWidth;
            double height = GraphCanvas.ActualHeight;

            if (width == 0 || height == 0) return;

            double hoveredTime = (pos.X / width) * _graphMaxTime;

            if (hoveredTime < 0) hoveredTime = 0;
            if (hoveredTime > _graphMaxTime) hoveredTime = _graphMaxTime;

            double currentSpeed = CalculateSpeedAtTime(hoveredTime);
            double curveYPixel = height - ((currentSpeed / _graphMaxSpeed) * height);

            HoverLine.Visibility = Visibility.Visible;
            HoverLine.X1 = pos.X;
            HoverLine.X2 = pos.X;

            HoverPoint.Visibility = Visibility.Visible;
            Canvas.SetLeft(HoverPoint, pos.X);
            Canvas.SetTop(HoverPoint, curveYPixel);

            HoverInfoBox.Visibility = Visibility.Visible;
            HoverTimeText.Text = $"Time: {hoveredTime:F1}s";
            HoverSpeedText.Text = $"Speed: {currentSpeed:F2} m/s";

            double boxWidth = HoverInfoBox.ActualWidth > 0 ? HoverInfoBox.ActualWidth : 80;
            double leftPos = pos.X + 15;
            if (leftPos + boxWidth > width) leftPos = pos.X - boxWidth - 15;

            Canvas.SetLeft(HoverInfoBox, leftPos);

            double topPos = pos.Y - 15;
            if (topPos < 0) topPos = 0;

            Canvas.SetTop(HoverInfoBox, topPos);
        }

        private void GraphCanvas_MouseLeave(object sender, MouseEventArgs e)
        {
            HoverLine.Visibility = Visibility.Collapsed;
            HoverPoint.Visibility = Visibility.Collapsed;
            HoverInfoBox.Visibility = Visibility.Collapsed;
        }
    }
}
