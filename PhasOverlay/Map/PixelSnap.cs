using System.Windows;
using System.Windows.Media;

namespace PhasOverlay
{
    internal static class PixelSnap
    {
        /// <summary>
        /// Moves a point inside <paramref name="parent"/> so it lands on a whole device pixel of its window.
        /// An element with an effect is drawn as a bitmap, so a fractional screen position blurs all of it.
        /// </summary>
        public static Point Snap(Visual parent, Point local)
        {
            var source = PresentationSource.FromVisual(parent);
            if (source?.RootVisual == null || source.CompositionTarget == null) return local;

            var toRoot = parent.TransformToAncestor(source.RootVisual);
            var toDevice = source.CompositionTarget.TransformToDevice;
            Point device = toDevice.Transform(toRoot.Transform(local));
            var snapped = new Point(System.Math.Round(device.X), System.Math.Round(device.Y));

            var fromDevice = source.CompositionTarget.TransformFromDevice;
            return toRoot.Inverse?.Transform(fromDevice.Transform(snapped)) ?? local;
        }
    }
}
