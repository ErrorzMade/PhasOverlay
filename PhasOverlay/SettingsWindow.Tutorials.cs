using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PhasOverlay
{
    public partial class SettingsWindow
    {
        internal void ShowTutorialsPage() => NavTutorials.IsChecked = true;

        private void BuildTutorialsPage()
        {
            TutorialRows.Children.Clear();

            var lessons = _overlay.MenuLessons();
            string newest = LessonPlan.NewestSince(lessons);
            string? group = null;
            foreach (var lesson in lessons)
            {
                if (lesson.Group != group)
                {
                    group = lesson.Group;
                    TutorialRows.Children.Add(new TextBlock
                    {
                        Text = group.ToUpperInvariant(),
                        Style = (Style)FindResource("ModeGroupLabel"),
                        Margin = new Thickness(0, TutorialRows.Children.Count == 0 ? 0 : 10, 0, 6)
                    });
                }
                TutorialRows.Children.Add(TutorialRow(lesson, lesson.Since == newest));
            }
        }

        private UIElement TutorialRow(Lesson lesson, bool isNew)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock { Text = lesson.Name, Style = (Style)FindResource("ModeRowName") });
            if (isNew)
            {
                var since = new TextBlock { Text = lesson.Since, FontSize = 10, FontWeight = FontWeights.Bold };
                since.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                var tag = new Border { CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = since };
                tag.SetResourceReference(Border.BorderBrushProperty, "B_66B455FF");
                name.Children.Add(tag);
            }
            row.Children.Add(name);

            var play = new Button { Content = "PLAY", Style = (Style)FindResource("ModernButton"), Width = 60, Height = 24, FontSize = 10 };
            System.Windows.Automation.AutomationProperties.SetName(play, $"Play {lesson.Name}");
            play.Click += (s, e) => PlayLessons(new[] { lesson });
            Grid.SetColumn(play, 1);
            row.Children.Add(play);
            return row;
        }

        private void ReplayFullTutorial_Click(object sender, RoutedEventArgs e) => PlayLessons(_overlay.FullTutorialLessons());

        private void PlayLessons(IReadOnlyList<Lesson> lessons)
        {
            if (((App)Application.Current).Link?.IsLinked == true)
            {
                _overlay.ShowNotification("Leave the Link room to play a tutorial.");
                return;
            }
            _overlay.PlayLessonsFromSettings(lessons.ToList());
        }
    }
}
