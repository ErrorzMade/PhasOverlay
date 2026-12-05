using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace PhasOverlay
{
    public partial class UpdateWindow : Window
    {
        private readonly UpdateInfo? _info;
        private readonly Velopack.UpdateInfo? _download;
        private readonly string _releasesUrl = UpdateService.DefaultReleasesUrl;
        private CancellationTokenSource? _cancel;
        private bool _busy;

        private DispatcherTimer? _barTimer;
        private double _shown, _reported;

        public UpdateWindow(UpdateInfo info, Velopack.UpdateInfo? download, int monitorIndex)
        {
            InitializeComponent();
            _info = info;
            _download = download;
            _releasesUrl = info.Url;

            WindowFit.Attach(this, () => monitorIndex);

            var missed = info.ReleasesSince(UpdateService.CurrentVersion);
            if (missed.Count > 1 && info.Url == UpdateService.DefaultReleasesUrl) _releasesUrl = UpdateService.AllReleasesUrl;
            NotesList.ItemsSource = missed.Select((r, i) => new ReleaseView(r, missed.Count > 1, i > 0)).ToList();
            NotesCard.Visibility = missed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            ShowAvailable();
        }

        /// <summary>The window shown once after Velopack restarts the app onto a new version.</summary>
        public UpdateWindow(string updatedTo, int monitorIndex)
        {
            InitializeComponent();
            WindowFit.Attach(this, () => monitorIndex);

            SetTitle("Updated");
            VersionLine.Inlines.Clear();
            VersionLine.Inlines.Add(new Run("PhasOverlay is now on "));
            VersionLine.Inlines.Add(new Run("v" + updatedTo) { FontWeight = FontWeights.SemiBold });
            VersionLine.Inlines.Add(new Run("."));
            ProgressPanel.Visibility = Visibility.Visible;
            DrawBar(100);
            CloseBtn.Visibility = Visibility.Collapsed;
            ShowButtons(done: true);
        }

        private string CurrentLabel
        {
            get
            {
                var v = UpdateService.CurrentVersion;
                return $"v{v.Major}.{v.Minor}.{v.Build}";
            }
        }

        private void SetTitle(string title)
        {
            Title = title;
            TitleText.Text = title;
        }

        private void ShowButtons(bool skip = false, bool cancel = false, bool manual = false, bool later = false, bool update = false, bool done = false)
        {
            SkipBtn.Visibility = skip ? Visibility.Visible : Visibility.Collapsed;
            CancelBtn.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
            ManualBtn.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            LaterBtn.Visibility = later ? Visibility.Visible : Visibility.Collapsed;
            UpdateBtn.Visibility = update ? Visibility.Visible : Visibility.Collapsed;
            DoneBtn.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowAvailable()
        {
            _busy = false;
            SetTitle("Update Available");
            VersionLine.Text = _download != null
                ? $"PhasOverlay {_info!.VersionLabel} is ready to install. You're on {CurrentLabel}."
                : $"PhasOverlay {_info!.VersionLabel} is available. You're on {CurrentLabel}.";
            NotesCard.Visibility = NotesList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Collapsed;
            CloseBtn.Visibility = Visibility.Visible;
            UpdateBtn.Content = _download != null ? "UPDATE" : "DOWNLOAD";
            UpdateBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            ShowButtons(skip: true, later: true, update: true);
        }

        private void ShowFailed()
        {
            _busy = false;
            StopBar();
            SetTitle("Update Failed");
            VersionLine.Inlines.Clear();
            var failed = new Run($"{_info!.VersionLabel} couldn't be downloaded.");
            failed.SetResourceReference(TextElement.ForegroundProperty, "DangerBrush");
            VersionLine.Inlines.Add(failed);
            VersionLine.Inlines.Add(new Run($" PhasOverlay is still on {CurrentLabel}."));
            ProgressPanel.Visibility = Visibility.Collapsed;
            CloseBtn.Visibility = Visibility.Visible;
            UpdateBtn.Content = "TRY AGAIN";
            ShowButtons(manual: true, later: true, update: true);
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            if (_info == null) return;
            if (_download == null)
            {
                OpenReleases();
                Close();
                return;
            }

            _busy = true;
            SetTitle("Updating");
            VersionLine.Text = $"Downloading {_info.VersionLabel}.";
            NotesCard.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;
            CloseBtn.Visibility = Visibility.Collapsed;
            _shown = _reported = 0;
            DrawBar(0);
            ShowButtons(cancel: true);
            AppLog.Info($"Downloading {_download.TargetFullRelease.Version}");

            _cancel = new CancellationTokenSource();
            try
            {
                await AppUpdater.DownloadAsync(_download, p => Dispatcher.BeginInvoke(() => Report(p)), _cancel.Token);
            }
            catch (OperationCanceledException)
            {
                AppLog.Info("Update download cancelled");
                StopBar();
                ShowAvailable();
                return;
            }
            catch (Exception ex)
            {
                AppLog.Warn("Update download failed", ex);
                ShowFailed();
                return;
            }

            Report(100);
            while (_shown < 100) await Task.Delay(50);
            CancelBtn.IsEnabled = false;
            VersionLine.Text = "Restarting to finish the update.";
            await Task.Delay(1500);

            try { AppUpdater.InstallAfterExit(_download); }
            catch (Exception ex)
            {
                AppLog.Warn("Starting the update failed", ex);
                ShowFailed();
                return;
            }
            _busy = false;
            (Application.Current.MainWindow as MainWindow)?.ExitApplication();
        }

        // Velopack jumps to about 70% and then rebuilds the package for seconds; easing the bar on stops it looking frozen.
        private void Report(int percent)
        {
            if (!_busy) return;
            _reported = Math.Max(_reported, percent);
            if (_reported >= 70 && _reported < 100 && _info != null)
                VersionLine.Text = $"Preparing {_info.VersionLabel}.";

            if (_barTimer != null) return;
            _barTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _barTimer.Tick += (_, _) =>
            {
                double target = _reported >= 100 ? 100 : _reported >= 70 ? 96 : _reported;
                double step = _reported >= 100 ? 8 : _shown < _reported ? 6 : 0.22;
                if (_shown >= target) return;
                _shown = Math.Min(target, _shown + step);
                DrawBar(_shown);
            };
            _barTimer.Start();
        }

        private void StopBar()
        {
            _barTimer?.Stop();
            _barTimer = null;
        }

        private void DrawBar(double percent)
        {
            percent = Math.Clamp(percent, 0, 100);
            BarDone.Width = new GridLength(percent, GridUnitType.Star);
            BarLeft.Width = new GridLength(100 - percent, GridUnitType.Star);
            PercentText.Text = ((int)percent).ToString(CultureInfo.CurrentCulture) + "%";
        }

        private void OpenReleases()
        {
            try { Process.Start(new ProcessStartInfo(_releasesUrl) { UseShellExecute = true }); }
            catch { }
        }

        private void OpenReleases_Click(object sender, RoutedEventArgs e)
        {
            OpenReleases();
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            if (_info != null) UpdateService.SkipVersion(_info.Version);
            Close();
        }

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy) Close();
        }

        private void Done_Click(object sender, RoutedEventArgs e) => Close();

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_busy) Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_busy) e.Cancel = true;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _cancel?.Cancel();
            StopBar();
            base.OnClosed(e);
        }

        public class ReleaseView
        {
            public ReleaseView(ReleaseNote note, bool showHeader, bool separated)
            {
                Label = note.VersionLabel;
                Date = note.Date?.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "";
                Notes = note.Notes;
                HeaderVisibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
                SeparatorVisibility = separated ? Visibility.Visible : Visibility.Collapsed;
                NotesVisibility = note.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (note.Additions.Count > 0) Groups.Add(new GroupView("ADDITIONS", note.Additions));
                if (note.Improvements.Count > 0) Groups.Add(new GroupView("IMPROVEMENTS", note.Improvements));
                if (note.Changes.Count > 0) Groups.Add(new GroupView("CHANGES", note.Changes));
            }

            public string Label { get; }
            public string Date { get; }
            public string Notes { get; }
            public Visibility HeaderVisibility { get; }
            public Visibility SeparatorVisibility { get; }
            public Visibility NotesVisibility { get; }
            public List<GroupView> Groups { get; } = new();
        }

        public record GroupView(string Title, List<string> Items);
    }
}
