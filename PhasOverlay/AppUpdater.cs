using Velopack;
using Velopack.Sources;

namespace PhasOverlay
{
    /// <summary>Velopack updates from the data repo's GitHub Releases. Only an installed copy can update itself.</summary>
    public static class AppUpdater
    {
        public const string RepoUrl = "https://github.com/ErrorzMade/PhasOverlay-data";

        /// <summary>Set by the startup hook when Velopack has just restarted the app onto a new version.</summary>
        public static string? JustUpdatedTo { get; internal set; }

        private static UpdateManager? _manager;

        private static UpdateManager Manager => _manager ??= new UpdateManager(new GithubSource(RepoUrl, null, false));

        public static bool IsInstalled
        {
            get
            {
                try { return Manager.IsInstalled; }
                catch { return false; }
            }
        }

        /// <summary>The newest release on GitHub, or null when up to date, offline, or not installed.</summary>
        public static async Task<Velopack.UpdateInfo?> FindAsync()
        {
            if (!IsInstalled) return null;
            try { return await Manager.CheckForUpdatesAsync().ConfigureAwait(false); }
            catch (Exception ex)
            {
                AppLog.Warn("Checking GitHub for an update failed", ex);
                return null;
            }
        }

        /// <summary>Progress is 0 to 100 and arrives on a worker thread.</summary>
        public static Task DownloadAsync(Velopack.UpdateInfo update, Action<int> progress, CancellationToken cancel) =>
            Manager.DownloadUpdatesAsync(update, progress, cancel);

        /// <summary>Velopack swaps the install once this process exits, then restarts it. The caller must exit the app.</summary>
        public static void InstallAfterExit(Velopack.UpdateInfo update)
        {
            AppLog.Info($"Installing {update.TargetFullRelease.Version} after exit");
            Manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: true);
        }
    }
}
