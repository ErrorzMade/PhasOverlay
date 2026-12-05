using System;
using Microsoft.Win32;

namespace PhasOverlay
{
    /// <summary>Logging only. Records extended style changes made by anything but ApplyClickThrough (without
    /// WS_EX_LAYERED the overlay is invisible while it keeps running), lock, power and display changes, and
    /// every close request the overlay window receives.</summary>
    public partial class MainWindow
    {
        private const int WS_EX_LAYERED = 0x80000;
        private const int DiagnosticCheckTicks = 100;

        private int _exStyleWritten;
        private int _exStyleSeen;
        private int _diagnosticTicks;

        private const int WM_CLOSE = 0x0010;
        private const int WM_QUERYENDSESSION = 0x0011;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_CLOSE = 0xF060;

        private void StartDiagnostics()
        {
            System.Windows.Interop.HwndSource.FromHwnd(_hwnd)?.AddHook(LogCloseRequests);
            // The overlay starts click-through, so ApplyClickThrough may never write; take the start as the baseline.
            if (_exStyleWritten == 0 && _hwnd != IntPtr.Zero) NoteExStyleWritten(GetWindowLong(_hwnd, GWL_EXSTYLE));
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void StopDiagnostics()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        }

        private IntPtr LogCloseRequests(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLOSE) AppLog.Diag("Overlay received WM_CLOSE");
            else if (msg == WM_QUERYENDSESSION) AppLog.Diag("Overlay received WM_QUERYENDSESSION");
            else if (msg == WM_SYSCOMMAND && ((int)wParam.ToInt64() & 0xFFF0) == SC_CLOSE) AppLog.Diag("Overlay received SC_CLOSE");
            return IntPtr.Zero;
        }

        /// <summary>Called with the value ApplyClickThrough just wrote.</summary>
        private void NoteExStyleWritten(int value)
        {
            _exStyleWritten = value;
            _exStyleSeen = value;
        }

        /// <summary>Logs the style once per change when it no longer matches what was last written.</summary>
        private void CheckExStyle(string when)
        {
            if (_hwnd == IntPtr.Zero || _exStyleWritten == 0) return;
            int now = GetWindowLong(_hwnd, GWL_EXSTYLE);
            if (now == _exStyleWritten || now == _exStyleSeen) return;
            _exStyleSeen = now;
            AppLog.Diag($"Overlay style changed outside the app ({when}): wrote 0x{_exStyleWritten:X}, now 0x{now:X}"
                + ((now & WS_EX_LAYERED) == 0 ? ", WS_EX_LAYERED missing" : ""));
        }

        /// <summary>From the game loop: a cheap style read every five seconds, so a change is caught even
        /// when the cursor never crosses the evidence panel.</summary>
        private void TickDiagnostics()
        {
            if (++_diagnosticTicks < DiagnosticCheckTicks) return;
            _diagnosticTicks = 0;
            CheckExStyle("periodic check");
        }

        // SystemEvents call back on their own thread, so the overlay is read on its dispatcher.
        private void LogSystemEvent(string what) => Dispatcher.BeginInvoke(() =>
        {
            int style = _hwnd == IntPtr.Zero ? 0 : GetWindowLong(_hwnd, GWL_EXSTYLE);
            AppLog.Diag($"{what}; overlay visible={IsVisible} style=0x{style:X}" + ((style & WS_EX_LAYERED) == 0 ? " WS_EX_LAYERED missing" : ""));
            CheckExStyle(what);
        });

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => LogSystemEvent($"Session {e.Reason}");

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => LogSystemEvent($"Power {e.Mode}");

        private void OnDisplaySettingsChanged(object? sender, EventArgs e) => LogSystemEvent("Display settings changed");
    }
}
