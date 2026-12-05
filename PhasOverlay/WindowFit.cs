using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace PhasOverlay
{
    /// <summary>Keeps a window designed at a fixed size usable on any screen. When the display's work area
    /// is smaller than the design, the content is scaled down evenly, so nothing is clipped or reflowed,
    /// and the window is kept on screen when it grows.</summary>
    public static class WindowFit
    {
        private const double ScreenGap = 8;
        private const double MinScale = 0.5;

        public static void Attach(Window window, Func<int> displayIndex)
        {
            if (window.Content is not FrameworkElement root) return;

            double designWidth = window.Width, designHeight = window.Height;
            bool autoWidth = window.SizeToContent is SizeToContent.Width or SizeToContent.WidthAndHeight;
            bool autoHeight = window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight;
            var margin = root.Margin;
            double edgeX = margin.Left + margin.Right, edgeY = margin.Top + margin.Bottom;
            double scale = 1;
            bool fitting = false;

            Rect WorkArea()
            {
                // The display the window sits on, so a window dragged to another monitor fits that one.
                if (window.ActualWidth > 0 && !double.IsNaN(window.Left))
                {
                    var centre = new Point(window.Left + window.ActualWidth / 2, window.Top + window.ActualHeight / 2);
                    var host = DisplayService.GetDisplays().FirstOrDefault(d => d.WorkArea.Contains(centre));
                    if (host != null) return host.WorkArea;
                }
                return DisplayService.WorkAreaFor(displayIndex());
            }

            void Fit()
            {
                if (fitting || !window.IsLoaded) return;
                fitting = true;
                try
                {
                    // ActualWidth and ActualHeight are before the scale, so this is the design's real size.
                    double naturalW = root.ActualWidth, naturalH = root.ActualHeight;
                    if (naturalW <= 0 || naturalH <= 0) return;
                    var wa = WorkArea();
                    double s = Math.Min(1, Math.Min((wa.Width - ScreenGap * 2 - edgeX) / naturalW, (wa.Height - ScreenGap * 2 - edgeY) / naturalH));
                    s = Math.Max(MinScale, Math.Floor(s * 100) / 100);
                    if (Math.Abs(s - scale) >= 0.01)
                    {
                        scale = s;
                        root.LayoutTransform = s >= 1 ? Transform.Identity : new ScaleTransform(s, s);
                        if (!autoWidth && !double.IsNaN(designWidth)) window.Width = (designWidth - edgeX) * s + edgeX;
                        if (!autoHeight && !double.IsNaN(designHeight)) window.Height = (designHeight - edgeY) * s + edgeY;
                        window.UpdateLayout();
                    }
                    KeepOnScreen(wa);
                }
                finally { fitting = false; }
            }

            void KeepOnScreen(Rect wa)
            {
                double w = window.ActualWidth, h = window.ActualHeight;
                if (w <= 0 || h <= 0 || double.IsNaN(window.Left) || double.IsNaN(window.Top)) return;
                if (window.Left + w > wa.Right) window.Left = wa.Right - w;
                if (window.Top + h > wa.Bottom) window.Top = wa.Bottom - h;
                if (window.Left < wa.Left) window.Left = wa.Left;
                if (window.Top < wa.Top) window.Top = wa.Top;
            }

            // CenterScreen re-centres a SizeToContent window on the primary monitor after it loads, whatever
            // display was chosen, so placement is done here.
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            try
            {
                var start = DisplayService.WorkAreaFor(displayIndex());
                double w = double.IsNaN(designWidth) ? 600 : designWidth, h = double.IsNaN(designHeight) ? 600 : designHeight;
                window.Left = start.Left + Math.Max(0, (start.Width - w) / 2);
                window.Top = start.Top + Math.Max(0, (start.Height - h) / 2);
            }
            catch { }

            window.Loaded += (s, e) =>
            {
                Fit();
                DisplayService.CenterOn(window, displayIndex());
                KeepOnScreen(WorkArea());
            };
            root.SizeChanged += (s, e) => Fit();
            window.IsVisibleChanged += (s, e) =>
            {
                if (window.IsVisible) window.Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Loaded);
            };
            window.SizeChanged += (s, e) =>
            {
                if (!fitting && window.IsLoaded) KeepOnScreen(WorkArea());
            };
        }
    }
}
