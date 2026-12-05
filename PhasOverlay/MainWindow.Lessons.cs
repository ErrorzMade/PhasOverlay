using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace PhasOverlay
{
    public partial class MainWindow
    {
        private DispatcherTimer? _lessonOffer;
        private WhatsNewWindow? _whatsNewWin;

        internal bool LessonAvailable(Lesson lesson) => lesson.Id switch
        {
            "zero-evidence" => _evidenceWin == null || _evidenceWin.HasZeroEvidenceChecks,
            "evidence-keys" => IsModuleOn(ModuleId.Evidence) && IsModuleOn(ModuleId.Ghosts),
            _ => true
        };

        public void TutorialEvidenceKey(int index) => HandleEvidenceShortcut(index);

        internal void BeginEvidenceKeyLesson()
        {
            TutorialShowsEvidence = true;
            _evidenceWin?.BeginHotkeyLesson();
        }

        internal void EndEvidenceKeyLesson()
        {
            TutorialShowsEvidence = false;
            _evidenceWin?.EndHotkeyLesson();
        }

        internal IReadOnlyList<Lesson> MenuLessons() => LessonPlan.ForMenu(Lessons.All, LessonStore.Switch, LessonAvailable);

        internal IReadOnlyList<Lesson> FullTutorialLessons() => LessonPlan.ForNewPlayer(Lessons.All, LessonStore.Switch, LessonAvailable);

        internal void MarkEveryLessonSeen() => LessonStore.MarkSeen(MenuLessons().Select(l => l.Id));

        private async Task StartupChecksAsync()
        {
#if PORTABLE
            await Task.Yield();
#else
            await CheckForAppUpdateAsync();
#endif
            if (_wasFirstRun) return;

#if !PORTABLE
            await LessonStore.RefreshSwitchAsync();
#endif
            if (!LessonStore.Switch.WhatsNew) return;
            if (LessonPlan.ForUpdate(Lessons.All, LessonStore.Record, LessonStore.Switch, LessonAvailable).Count == 0) return;

            _lessonOffer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _lessonOffer.Tick += (s, e) => OfferNewLessons();
            _lessonOffer.Start();
            OfferNewLessons();
        }

        // Waits for a moment the player is not busy: never over the game, an update, Settings or a Link room.
        private void OfferNewLessons()
        {
            if (
#if !PORTABLE
                _updateWin != null ||
#endif
                _settingsWin != null || IsTutorialActive || IsEvidenceWindowOpen) return;
            if (((App)Application.Current).Link?.IsLinked == true || GameIsRunning()) return;

            _lessonOffer?.Stop();
            _lessonOffer = null;

            var lessons = LessonPlan.ForUpdate(Lessons.All, LessonStore.Record, LessonStore.Switch, LessonAvailable);
            if (lessons.Count == 0) return;

            _whatsNewWin = new WhatsNewWindow(lessons, DisplayIndex);
            _whatsNewWin.Closed += (s, e) =>
            {
                var choice = _whatsNewWin.Choice;
                _whatsNewWin = null;
                if (choice == WhatsNewChoice.Skip) LessonStore.MarkSeen(lessons.Select(l => l.Id));
                else if (choice == WhatsNewChoice.Start)
                    PlayLessons(lessons, () => ShowNotification("You're all caught up!"));
            };
            _whatsNewWin.Show();
        }

        private static bool GameIsRunning()
        {
            var found = Process.GetProcessesByName("Phasmophobia");
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }

        internal void PlayLessonsFromSettings(IReadOnlyList<Lesson> lessons)
        {
            _settingsWin?.Close();
            PlayLessons(lessons, () =>
            {
                OpenSettings();
                _settingsWin?.ShowTutorialsPage();
            });
        }

        internal void PlayLessons(IReadOnlyList<Lesson> lessons, Action? finished)
        {
            var queue = lessons.ToList();

            // The held map has nothing to show without a selection, so the lesson that picks one goes first.
            if (MapSelection.Current() == null && queue.Any(l => l.Id == "map-hold") && queue.All(l => l.Id != "maps"))
            {
                var maps = Lessons.All.FirstOrDefault(l => l.Id == "maps");
                if (maps != null) queue.Insert(queue.FindIndex(l => l.Id == "map-hold"), maps);
            }

            IsTutorialActive = true;
            var window = new WelcomeWindow(this, queue, firstRun: false);
            window.Closed += (s, e) =>
            {
                IsTutorialActive = false;
                RefreshCompactModeVisuals(true);
                finished?.Invoke();
            };
            window.Begin();
        }
    }
}
