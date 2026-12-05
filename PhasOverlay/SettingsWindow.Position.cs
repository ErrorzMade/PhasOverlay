using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace PhasOverlay
{
    public partial class SettingsWindow
    {
        private const double SlotGap = 8;
        private static readonly System.Windows.Media.DoubleCollection SlotDashes = new() { 4, 3 };
        private static readonly IEasingFunction SlotEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        private readonly Rectangle[] _slots = new Rectangle[3];
        private Border _timersBlock = null!, _evidenceBlock = null!;
        private Border? _dragBlock;
        private double _grabX;
        private int _dragTarget = -1;
        private (int timers, int evidence) _dragStart;

        private double SlotWidth => Math.Max(0, (PosStrip.ActualWidth - 2 * SlotGap) / 3);
        private double SlotLeft(int slot) => slot * (SlotWidth + SlotGap);

        private void BuildPositionSpots()
        {
            for (int i = 0; i < 3; i++)
            {
                var slot = new Rectangle { Height = 36, RadiusX = 5, RadiusY = 5, StrokeThickness = 1, StrokeDashArray = SlotDashes };
                PosStrip.Children.Add(slot);
                _slots[i] = slot;
            }

            _timersBlock = Block("Timers");
            _evidenceBlock = Block("Evidence");
            PosStrip.IsVisibleChanged += (_, _) => LayoutBlocks(false);
            StyleStrip();
        }

        private Border Block(string text)
        {
            var label = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextStrongBrush");
            var block = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Child = label,
                Cursor = Cursors.SizeWE,
                Focusable = true,
                FocusVisualStyle = null
            };
            AutomationProperties.SetName(block, text);
            block.MouseLeftButtonDown += Block_MouseDown;
            block.MouseMove += Block_MouseMove;
            block.MouseLeftButtonUp += Block_MouseUp;
            block.LostMouseCapture += (_, _) => { if (_dragBlock == block) EndBlockDrag(); };
            block.KeyDown += Block_KeyDown;
            block.MouseEnter += (_, _) => StyleStrip();
            block.MouseLeave += (_, _) => StyleStrip();
            block.GotKeyboardFocus += (_, _) => StyleStrip();
            block.LostKeyboardFocus += (_, _) => StyleStrip();
            PosStrip.Children.Add(block);
            return block;
        }

        private void PosStrip_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutBlocks(false);

        private bool EvidenceShown => _overlay != null && (_overlay.IsModuleOn(ModuleId.Evidence) || _overlay.IsModuleOn(ModuleId.Ghosts));

        private void LayoutBlocks(bool animate)
        {
            if (_overlay == null || _timersBlock == null) return;
            for (int i = 0; i < 3; i++)
            {
                _slots[i].Width = SlotWidth;
                Canvas.SetLeft(_slots[i], SlotLeft(i));
            }
            _timersBlock.Width = _evidenceBlock.Width = SlotWidth;
            _evidenceBlock.Visibility = EvidenceShown ? Visibility.Visible : Visibility.Collapsed;
            if (_dragBlock != _timersBlock) MoveBlock(_timersBlock, SlotLeft(_overlay.OverlayPosition), animate);
            if (_dragBlock != _evidenceBlock) MoveBlock(_evidenceBlock, SlotLeft(_overlay.EvidencePosition), animate);
        }

        private static void MoveBlock(Border block, double left, bool animate)
        {
            double from = Canvas.GetLeft(block);
            block.BeginAnimation(Canvas.LeftProperty, null);
            Canvas.SetLeft(block, left);
            if (!animate || double.IsNaN(from) || Math.Abs(from - left) < 0.5) return;
            block.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(from, left, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = SlotEase,
                FillBehavior = FillBehavior.Stop
            });
        }

        // Both blocks look alike; the accent only marks the one in hand, as it marks a selection everywhere else.
        private void StyleStrip()
        {
            foreach (var block in new[] { _timersBlock, _evidenceBlock })
            {
                bool held = block == _dragBlock || block.IsKeyboardFocused;
                block.SetResourceReference(Border.BackgroundProperty, held || block.IsMouseOver ? "B_FF3E3E42" : "B_FF2D2D30");
                block.SetResourceReference(Border.BorderBrushProperty,
                    held ? "AccentBrush" : block.IsMouseOver ? "B_FF77777C" : "B_FF3F3F46");
            }
            for (int i = 0; i < 3; i++)
                _slots[i].SetResourceReference(Shape.StrokeProperty, _dragBlock != null && i == _dragTarget ? "AccentBrush" : "B_FF3F3F46");
        }

        private void Block_MouseDown(object sender, MouseButtonEventArgs e)
        {
            var block = (Border)sender;
            StartBlockDrag(block, e.GetPosition(block).X);
            block.CaptureMouse();
            e.Handled = true;
        }

        private void Block_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragBlock != sender) return;
            DragBlockTo(e.GetPosition(PosStrip).X - _grabX);
        }

        private void Block_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragBlock != sender) return;
            _dragBlock.ReleaseMouseCapture();
            EndBlockDrag();
            e.Handled = true;
        }

        private void Block_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Left or Key.Right) || _overlay == null || _dragBlock != null) return;
            var block = (Border)sender;
            int from = block == _timersBlock ? _overlay.OverlayPosition : _overlay.EvidencePosition;
            int to = Math.Clamp(from + (e.Key == Key.Left ? -1 : 1), 0, 2);
            e.Handled = true;
            if (to == from) return;
            double was = Canvas.GetLeft(block);
            StartBlockDrag(block, 0);
            DragBlockTo(SlotLeft(to));
            Canvas.SetLeft(block, was);
            EndBlockDrag();
        }

        private void StartBlockDrag(Border block, double grabX)
        {
            if (_overlay == null) return;
            _dragBlock = block;
            _grabX = grabX;
            _dragStart = (_overlay.OverlayPosition, _overlay.EvidencePosition);
            _dragTarget = block == _timersBlock ? _dragStart.timers : _dragStart.evidence;
            block.BeginAnimation(Canvas.LeftProperty, null);
            Panel.SetZIndex(block, 2);
            Panel.SetZIndex(block == _timersBlock ? _evidenceBlock : _timersBlock, 1);
            StyleStrip();
        }

        /// <summary>Moves the dragged block to a left edge; the slot under its centre is taken, and the other block is pushed to the nearest free slot.</summary>
        private void DragBlockTo(double left)
        {
            if (_overlay == null || _dragBlock == null) return;
            left = Math.Clamp(left, 0, SlotLeft(2));
            Canvas.SetLeft(_dragBlock, left);

            int target = (int)Math.Round(left / (SlotWidth + SlotGap));
            bool timers = _dragBlock == _timersBlock;
            int origin = timers ? _dragStart.timers : _dragStart.evidence;
            int other = timers ? _dragStart.evidence : _dragStart.timers;
            if (other == target) other = NearestFree(target, origin);

            if (target != _dragTarget)
            {
                _dragTarget = target;
                StyleStrip();
            }

            int t = timers ? target : other, ev = timers ? other : target;
            if (t == _overlay.OverlayPosition && ev == _overlay.EvidencePosition) return;
            _overlay.OverlayPosition = t;
            _overlay.EvidencePosition = ev;
            LayoutBlocks(true);
            _overlay.LastSettingsPreviewTime = DateTime.Now;
            _overlay.RefreshCompactModeVisuals(true);
        }

        // Of two free slots equally near, the one in the direction of the drag, so the dragged block pushes the other along.
        private static int NearestFree(int taken, int origin) =>
            Enumerable.Range(0, 3).Where(s => s != taken)
                .OrderBy(s => Math.Abs(s - taken))
                .ThenBy(s => Math.Sign(s - taken) == Math.Sign(taken - origin) ? 0 : 1)
                .First();

        private void EndBlockDrag()
        {
            _dragBlock = null;
            _dragTarget = -1;
            LayoutBlocks(true);
            StyleStrip();
        }
    }
}
