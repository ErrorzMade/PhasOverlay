using System;
using System.Windows.Threading;

namespace PhasOverlay
{
    public partial class MainWindow
    {
        private static readonly string[] DifficultyNames =
            { "Amateur", "Intermediate", "Professional", "Nightmare", "Insanity", "Weekly", "Custom" };

        private DiscordPresence? _discord;
        private DispatcherTimer? _discordTimer;
        private int _possibleGhostCount = -1;

        public bool DiscordStatusEnabled { get; private set; }

        private void LoadDiscordStatus()
        {
            SetDiscordStatus(ThemeService.ReadUiValue("DiscordStatus") == "1", save: false);
        }

        public void SetDiscordStatus(bool enabled, bool save = true)
        {
            if (save) ThemeService.WriteUiValue("DiscordStatus", enabled ? "1" : "0");
            DiscordStatusEnabled = enabled;

            if (enabled && DiscordPresence.IsConfigured)
            {
                _discord ??= new DiscordPresence();
                if (_discordTimer == null)
                {
                    _discordTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
                    _discordTimer.Tick += (s, e) => PushDiscordStatus();
                    _discordTimer.Start();
                }
                PushDiscordStatus();
            }
            else
            {
                StopDiscordStatus();
            }
        }

        private void StopDiscordStatus()
        {
            _discordTimer?.Stop();
            _discordTimer = null;
            _discord?.Dispose();
            _discord = null;
        }

        private void PushDiscordStatus()
        {
            _discord?.Set(BuildDiscordActivity());
        }

        private PresenceActivity BuildDiscordActivity()
        {
            int roster = _evidenceWin?.RosterCount ?? 0;
            int ghosts = _possibleGhostCount;
            bool narrowed = ghosts >= 0 && roster > 0 && ghosts < roster;
            bool started = narrowed || _isCooldownActive || _isObamboActive || _recentTaps.Count > 1;

            string mode = DifficultyIndex == DiffWeekly && ActiveWeekly != null
                ? (string.IsNullOrWhiteSpace(ActiveWeekly.Title) ? "Weekly Challenge" : $"Weekly: {ActiveWeekly.Title}")
                : DifficultyNames[Math.Clamp(DifficultyIndex, 0, DifficultyNames.Length - 1)];
            string setup = $"{mode} · {EvidenceLimit} Evidence";

            int party = 0;
            var link = Link;
            if (link != null && link.IsLinked && link.Participants.Count > 0) party = link.Participants.Count;
            string where = party > 0 ? "Link Room" : mode;

            string details;
            DateTime? endsAt = null;
            if (_isHuntActive)
            {
                details = "Hunt in Progress";
                endsAt = _huntEndTime;
            }
            else if (_isSmudgeActive)
            {
                details = "Ghost Smudged";
                endsAt = _smudgeEndTime;
            }
            else if (!started)
            {
                details = "Getting Ready";
            }
            else
            {
                details = ghosts == 0 ? "No Ghosts Match" : "Investigating";
            }

            string state;
            if (!started) state = party > 0 ? $"Link Room · {EvidenceLimit} Evidence" : setup;
            else if (ghosts == 1) state = $"1 Ghost Left · {where}";
            else if (ghosts > 1) state = $"{ghosts} Ghosts Left · {where}";
            else state = where;

            return new PresenceActivity(details, state, endsAt, _isHuntActive, party, setup);
        }
    }
}
