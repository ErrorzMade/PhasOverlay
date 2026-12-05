using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace PhasOverlay
{
    public enum WhatsNewChoice { Later, Skip, Start }

    public partial class WhatsNewWindow : Window
    {
        public WhatsNewChoice Choice { get; private set; } = WhatsNewChoice.Later;

        public WhatsNewWindow(IReadOnlyList<Lesson> lessons, int monitorIndex)
        {
            InitializeComponent();
            WindowFit.Attach(this, () => monitorIndex);

            TitleText.Text = $"What's New In {LessonPlan.NewestSince(lessons)}";
            StartButton.Content = lessons.Count == 1 ? "START TUTORIAL" : "START TUTORIALS";
            LessonList.ItemsSource = lessons;
        }

        private void Finish(WhatsNewChoice choice)
        {
            Choice = choice;
            Close();
        }

        private void Skip_Click(object sender, RoutedEventArgs e) => Finish(WhatsNewChoice.Skip);

        private void Later_Click(object sender, RoutedEventArgs e) => Finish(WhatsNewChoice.Later);

        private void Start_Click(object sender, RoutedEventArgs e) => Finish(WhatsNewChoice.Start);

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Finish(WhatsNewChoice.Later);
        }

        private void Title_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) DragMove();
        }
    }
}
