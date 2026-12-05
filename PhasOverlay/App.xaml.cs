using System.Linq;
using System.Windows;

namespace PhasOverlay
{
    public partial class App : Application
    {
        private TrayIconService? _trayIcon;
        private WeeklyRefreshCoordinator? _weeklyRefresh;

        // One overlay per Windows session: two would each answer every hotkey, so F1 would start smudge in
        // one and stop it in the other. A second launch asks the first to say it is running, then exits.
        private const string InstanceName = @"Local\PhasOverlay.Instance";
        private const string ShowSignalName = @"Local\PhasOverlay.AlreadyRunning";
        private System.Threading.Mutex? _instance;
        private System.Threading.EventWaitHandle? _showSignal;
        private System.Threading.RegisteredWaitHandle? _showWait;

        // A run of the same failure in a short time means the app cannot recover, so it is allowed to close.
        private int _recentFailures;
        private System.DateTime _failureWindowStart = System.DateTime.MinValue;

        internal const string LinkServiceUrl = "https://phasoverlay-link.phasoverlay-link-worker.workers.dev";

        /// <summary>Owned here, not by a window, since the room outlives every window's visibility.</summary>
        public Link.LinkCoordinator? Link { get; private set; }

        internal void InitializeTray(MainWindow mainWindow)
        {
            _trayIcon ??= new TrayIconService(mainWindow);
        }

        internal void InitializeLink(MainWindow mainWindow)
        {
            Link ??= new Link.LinkCoordinator(
                new System.Uri(LinkServiceUrl),
                new Link.LinkStorage(),
                action => mainWindow.Dispatcher.Invoke(action));
        }

        internal void InitializeWeeklyRefresh(MainWindow mainWindow)
        {
            if (_weeklyRefresh != null) return;

            _weeklyRefresh = new WeeklyRefreshCoordinator();
            _weeklyRefresh.StateChanged += result =>
            {
                if (mainWindow.Dispatcher.HasShutdownStarted) return;
                mainWindow.Dispatcher.BeginInvoke(() => mainWindow.ApplyWeeklyRefreshResult(result));
            };
            _weeklyRefresh.Start();
        }

        internal void ShowTrayIntroduction()
        {
            _trayIcon?.ShowIntroduction();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            _instance = new System.Threading.Mutex(true, InstanceName, out bool firstInstance);
            if (!firstInstance)
            {
                try
                {
                    using var signal = System.Threading.EventWaitHandle.OpenExisting(ShowSignalName);
                    signal.Set();
                }
                catch { }
                // Exit before WPF builds the main window, its tray icon and its file handles.
                System.Environment.Exit(0);
            }
            _showSignal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ShowSignalName);
            _showWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
            {
                AppLog.Info("A second launch was turned away");
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowNotification("PhasOverlay is already running"));
            }, null, -1, false);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            System.AppDomain.CurrentDomain.UnhandledException += (s, args) =>
                AppLog.Error("Unhandled exception, closing", args.ExceptionObject as System.Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                AppLog.Warn("Unobserved task exception", args.Exception);
                args.SetObserved();
            };

            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            var displays = string.Join(", ", DisplayService.GetDisplays().Select(d => $"{d.PixelWidth}x{d.PixelHeight} work {d.WorkArea.Width:0}x{d.WorkArea.Height:0} DIP"));
            AppLog.Info($"PhasOverlay {version} starting. Windows {System.Environment.OSVersion.Version}, {System.Globalization.CultureInfo.CurrentCulture.Name}, displays: {displays}");

            ThemeService.Initialize();
#if !PORTABLE
            _ = ThemeService.RefreshRemoteAsync();
#endif
            base.OnStartup(e);
        }

        /// <summary>Keeps the overlay running through a one-off failure in a click or timer handler, which would
        /// otherwise close it mid-match, and records it. Repeated failures still close the app.</summary>
        private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            var now = System.DateTime.UtcNow;
            if ((now - _failureWindowStart).TotalSeconds > 10)
            {
                _failureWindowStart = now;
                _recentFailures = 0;
            }
            _recentFailures++;
            bool recover = _recentFailures <= 3;
            AppLog.Error(recover ? "Unhandled UI exception, recovered" : "Unhandled UI exception repeating, closing", e.Exception);
            e.Handled = recover;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            AppLog.Info($"PhasOverlay exiting ({e.ApplicationExitCode})");
            _showWait?.Unregister(null);
            _showSignal?.Dispose();
            if (_instance != null)
            {
                try { _instance.ReleaseMutex(); } catch { }
                _instance.Dispose();
            }
            _trayIcon?.Dispose();
            _trayIcon = null;
            Link?.Dispose();
            Link = null;
            _weeklyRefresh?.Dispose();
            _weeklyRefresh = null;
            base.OnExit(e);
        }
    }

}
