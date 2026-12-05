using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace PhasOverlay
{
    /// <summary>
    /// The 0 evidence checklist. Each answer may only rule ghosts out, and only those whose data
    /// names that answer. It takes the evidence list's place and exactly its height, so nothing
    /// else in the window moves.
    /// </summary>
    public partial class EvidenceWindow
    {
        private sealed class CheckRow
        {
            public ToggleButton Yes = null!;
            public ToggleButton No = null!;
            public TextBlock RuledOut = null!;
        }

        private ZeroEvidenceChecks _zeroChecks = new ZeroEvidenceChecks();
        private IReadOnlyList<CheckDto> _checks => _zeroChecks.Checks;
        private readonly Dictionary<string, string> _checkAnswers = new Dictionary<string, string>();
        private readonly Dictionary<string, CheckRow> _checkRows = new Dictionary<string, CheckRow>();

        private bool InLinkRoom => ((App)Application.Current)?.Link?.IsLinked == true;

        // A room requires every player to hold the same ghosts.json, so answers are shared only while
        // the checks come from that file. Checks borrowed from the bundled copy are this build's alone.
        private bool ChecksShareable => !_zeroChecks.FromBundled;

        private bool ChecksApply => _evidenceGivenLimit == 0 && (!InLinkRoom || ChecksShareable);

        private bool ChecksEditable
        {
            get
            {
                if ((_tutorialMode && _tutorialStep != EvidenceTutorialStep.ZeroAnswer) || !ChecksApply) return false;
                var link = ((App)Application.Current)?.Link;
                return link == null || !link.IsLinked || link.CanEditShared;
            }
        }

        private bool RuledOutByChecks(GhostData ghost) =>
            ChecksApply && _checkAnswers.Count > 0 && _zeroChecks.RulesOut(ghost.Name, _checkAnswers);

        private void LoadChecks(GhostFileDto? file)
        {
            _zeroChecks = ZeroEvidenceChecks.Build(file, ReadBundledGhostFile);
            foreach (string problem in _zeroChecks.Ignored) AppLog.Warn("Ignored a 0 evidence check rule: " + problem);

            var ids = new HashSet<string>(_checks.Select(c => c.Id));
            foreach (string stale in _checkAnswers.Keys.Where(id => !ids.Contains(id)).ToList()) _checkAnswers.Remove(stale);
            BuildCheckList();
        }

        private static GhostFileDto? ReadBundledGhostFile()
        {
            try
            {
                return JsonSerializer.Deserialize<GhostFileDto>(File.ReadAllText(GhostDataService.BundledPath), GhostDataService.Json);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Reading checks from the bundled ghost data failed", ex);
                return null;
            }
        }

        private void BuildCheckList()
        {
            ZeroChecksPanel.Children.Clear();
            _checkRows.Clear();

            string? group = null;
            foreach (var check in _checks)
            {
                if (check.Group != group)
                {
                    group = check.Group;
                    var header = new TextBlock
                    {
                        Text = (group ?? "").ToUpperInvariant(),
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, ZeroChecksPanel.Children.Count == 0 ? 0 : 10, 0, 2)
                    };
                    header.SetResourceReference(TextBlock.ForegroundProperty, "B_FF888888");
                    ZeroChecksPanel.Children.Add(header);
                }

                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                var question = new TextBlock { Text = check.Question, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                question.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                var ruledOut = new TextBlock
                {
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    TextDecorations = TextDecorations.Strikethrough,
                    Visibility = Visibility.Collapsed
                };
                ruledOut.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                text.Children.Add(question);
                text.Children.Add(ruledOut);

                var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var yes = AnswerButton(check.Id, "yes", "YES");
                var no = AnswerButton(check.Id, "no", "NO");
                buttons.Children.Add(yes);
                buttons.Children.Add(no);
                Grid.SetColumn(buttons, 1);

                row.Children.Add(text);
                row.Children.Add(buttons);
                ZeroChecksPanel.Children.Add(row);
                _checkRows[check.Id] = new CheckRow { Yes = yes, No = no, RuledOut = ruledOut };
            }
        }

        private ToggleButton AnswerButton(string id, string answer, string label)
        {
            var button = new ToggleButton
            {
                Content = label,
                Tag = (id, answer),
                Width = 38,
                Height = 26,
                FontSize = 10,
                Style = (Style)FindResource("SegmentedPill")
            };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{label} {id}");
            button.Click += CheckAnswer_Click;
            return button;
        }

        private void CheckAnswer_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleButton button || button.Tag is not ValueTuple<string, string> tag) return;
            if (!ChecksEditable)
            {
                RefreshZeroEvidenceMode();
                return;
            }

            (string id, string answer) = tag;
            if (_tutorialMode && (id != _tutorialCheckId || answer != "yes"))
            {
                RefreshZeroEvidenceMode();
                return;
            }
            string? next = _checkAnswers.TryGetValue(id, out string? current) && current == answer ? null : answer;
            if (LinkOwnsCheck(id, next))
            {
                RefreshZeroEvidenceMode();
                return;
            }
            if (next == null) _checkAnswers.Remove(id);
            else _checkAnswers[id] = next;

            ApplyFilteringEngine();

            if (_tutorialMode && next == "yes") AdvanceTutorial();
        }

        internal bool HasZeroEvidenceChecks => _checks.Count > 0;

        /// <summary>Six rows of the evidence list under Ghost Orb, so the checklist fills exactly the space the seven switches had.</summary>
        private void SizeChecksScroller()
        {
            double pitch = ChkOrb.ActualHeight + ChkOrb.Margin.Top + ChkOrb.Margin.Bottom;
            if (pitch > 0) ZeroChecksScroller.Height = pitch * 6;
        }

        private void RefreshZeroEvidenceMode()
        {
            bool zero = _evidenceGivenLimit == 0;
            var others = zero ? Visibility.Collapsed : Visibility.Visible;
            foreach (var box in new[] { ChkEmf, ChkDots, ChkUv, ChkFreezing, ChkWriting, ChkBox }) box.Visibility = others;
            ZeroChecksScroller.Visibility = zero ? Visibility.Visible : Visibility.Collapsed;
            EvidenceHeading.Text = zero ? "Checks" : "Evidence";
            if (!zero) return;

            SizeChecksScroller();
            bool editable = ChecksEditable;
            foreach (var check in _checks)
            {
                if (!_checkRows.TryGetValue(check.Id, out var row)) continue;
                _checkAnswers.TryGetValue(check.Id, out string? answer);
                row.Yes.IsChecked = answer == "yes";
                row.No.IsChecked = answer == "no";
                row.Yes.IsEnabled = editable && (!_tutorialMode || check.Id == _tutorialCheckId);
                row.No.IsEnabled = editable && !_tutorialMode;

                var removed = answer == null ? new List<string>()
                    : _zeroChecks.RemovedBy(check.Id, answer, _masterGhostList.Select(g => g.Name)).ToList();
                row.RuledOut.Text = string.Join(", ", removed);
                row.RuledOut.Visibility = removed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}
