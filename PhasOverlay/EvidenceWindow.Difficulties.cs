using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PhasOverlay
{
    public partial class EvidenceWindow
    {
        private const int BuiltInDifficulties = MainWindow.DiffCustom + 1;

        private bool _naming;
        private SavedDifficulty? _renaming;

        private CustomDifficulties Customs => _main.Customs;
        private bool OnCustom => _main.DifficultyIndex == MainWindow.DiffCustom;

        /// <summary>The saved difficulty shown in the Difficulty box, or null for a built-in one.</summary>
        private SavedDifficulty? PickedSaved => (CtxDifficulty.SelectedItem as ComboBoxItem)?.Tag as SavedDifficulty;

        private int PickedDifficulty => PickedSaved != null ? MainWindow.DiffCustom : CtxDifficulty.SelectedIndex;

        /// <summary>False for a guest, and for the host while the connection is down.</summary>
        private bool OwnsMatchSettings
        {
            get
            {
                var link = LinkRoom;
                return link == null || !link.IsLinked || (link.IsHost && link.CanEditShared);
            }
        }

        /// <summary>Rebuilds the saved rows under Custom and selects the difficulty in use. Callers suppress the change handler.</summary>
        private void ShowDifficulty()
        {
            var saved = _tutorialMode ? new() : Customs.Saved.ToList();
            var rows = CtxDifficulty.Items.Cast<ComboBoxItem>().Skip(BuiltInDifficulties).ToList();
            var shown = rows.Where(r => r.Tag is SavedDifficulty).ToList();

            if (!saved.SequenceEqual(shown.Select(r => (SavedDifficulty)r.Tag))
                || shown.Any(r => (string)r.Content != ((SavedDifficulty)r.Tag).Name))
            {
                foreach (var row in rows) CtxDifficulty.Items.Remove(row);
                if (saved.Count > 0)
                    CtxDifficulty.Items.Add(new ComboBoxItem { Style = (Style)Resources["DifficultyDivider"] });
                foreach (var entry in saved)
                {
                    var row = new ComboBoxItem { Content = entry.Name, Tag = entry, Style = (Style)Resources["SavedDifficultyItem"] };
                    row.PreviewMouseLeftButtonUp += SavedRow_PreviewMouseLeftButtonUp;
                    CtxDifficulty.Items.Add(row);
                }
            }

            object? selected = null;
            if (OnCustom && !_tutorialMode && Customs.Selected != null)
                selected = CtxDifficulty.Items.Cast<ComboBoxItem>().FirstOrDefault(r => r.Tag == Customs.Selected);
            CtxDifficulty.SelectedItem = selected ?? CtxDifficulty.Items[Math.Clamp(_main.DifficultyIndex, 0, MainWindow.DiffCustom)];
        }

        private void RefreshSaveDifficulty()
        {
            if (_naming && (_tutorialMode || !OwnsMatchSettings || (_renaming == null && !OnCustom))) EndNaming();
            BtnSaveDifficulty.Visibility = !_naming && !_tutorialMode && OwnsMatchSettings && Customs.CanSave(OnCustom, _main.CurrentCustomValues)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        // Picking the row already in use raises no selection change, but must still undo changes made on top of it.
        private void SavedRow_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBoxItem { IsSelected: true } || IsInButton(e.OriginalSource as DependencyObject)) return;
            CtxMatch_Changed(CtxDifficulty, new SelectionChangedEventArgs(Selector.SelectionChangedEvent, Array.Empty<object>(), Array.Empty<object>()));
        }

        private static bool IsInButton(DependencyObject? d)
        {
            for (; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : null)
                if (d is Button) return true;
            return false;
        }

        private void SaveDifficulty_Click(object sender, RoutedEventArgs e)
        {
            if (_tutorialMode || !OwnsMatchSettings || !Customs.CanSave(OnCustom, _main.CurrentCustomValues)) return;
            StartNaming(null, Customs.Selected?.Name ?? "");
        }

        private void RenameDifficulty_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not SavedDifficulty entry || _tutorialMode || !OwnsMatchSettings) return;
            CtxDifficulty.IsDropDownOpen = false;
            StartNaming(entry, entry.Name);
        }

        private void DeleteDifficulty_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not SavedDifficulty entry || _tutorialMode || !OwnsMatchSettings) return;
            Customs.Delete(entry, _main.CurrentCustomValues);
            SyncMatchControls();
        }

        private void StartNaming(SavedDifficulty? renaming, string name)
        {
            _naming = true;
            _renaming = renaming;
            CtxDifficulty.Visibility = Visibility.Hidden;
            DifficultyNameBorder.Visibility = Visibility.Visible;
            DifficultyNameBox.Text = name;
            DifficultyNameBorder.Tag = null;
            RefreshSaveDifficulty();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!_naming) return;
                DifficultyNameBox.Focus();
                DifficultyNameBox.SelectAll();
            });
        }

        private void EndNaming()
        {
            if (!_naming) return;
            _naming = false;
            _renaming = null;
            DifficultyNameBorder.Visibility = Visibility.Collapsed;
            CtxDifficulty.Visibility = Visibility.Visible;
            Keyboard.ClearFocus();
            if (IsVisible) Focus();
            RefreshSaveDifficulty();
        }

        private void CommitName()
        {
            if (!_naming || _tutorialMode || !OwnsMatchSettings || (_renaming == null && !OnCustom)) return;

            bool ok = _renaming != null
                ? Customs.TryRename(_renaming, DifficultyNameBox.Text)
                : Customs.TrySave(DifficultyNameBox.Text, _main.CurrentCustomValues);
            if (!ok)
            {
                DifficultyNameBorder.Tag = "invalid";
                DifficultyNameBox.Focus();
                return;
            }
            EndNaming();
            SyncMatchControls();
        }

        private void DifficultyName_TextChanged(object sender, TextChangedEventArgs e) => DifficultyNameBorder.Tag = null;
        private void DifficultyNameSave_Click(object sender, RoutedEventArgs e) => CommitName();
        private void DifficultyNameCancel_Click(object sender, RoutedEventArgs e) => EndNaming();

        private void DifficultyName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            CommitName();
            e.Handled = true;
        }
    }
}
