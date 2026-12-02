using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BEdge.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace BEdge.Helpers
{
    /// <summary>
    /// Dispatches native Windows Notification Center / Action Center push notifications
    /// using a transient shell NotifyIcon so both Installed and Portable builds work without MSIX identity.
    /// </summary>
    public static class PushNotificationService
    {
        private static WinForms.NotifyIcon _trayIcon;
        private static Drawing.Icon _trayIconHandle;
        private static DispatcherTimer _hideTimer;
        private static bool _disposed;

        public static event Action NotificationActivated;

        public static bool ShowUpdateNotification(string title, string message, bool isWarning = false)
        {
            var disp = Application.Current?.Dispatcher;
            if (disp == null) return false;

            try
            {
                if (disp.CheckAccess())
                {
                    return ShowOnUiThread(title, message, isWarning);
                }

                return disp.Invoke(() => ShowOnUiThread(title, message, isWarning));
            }
            catch (Exception ex)
            {
                LoggingService.Warn("Could not show Windows push notification: " + ex.Message);
                return false;
            }
        }

        private static bool ShowOnUiThread(string title, string message, bool isWarning)
        {
            try
            {
                _disposed = false;
                EnsureTrayIcon();
                if (_trayIcon == null) return false;

                _trayIcon.Visible = true;
                var icon = isWarning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info;
                var safeTitle = string.IsNullOrWhiteSpace(title) ? "BEdge Update" : title;
                var safeMsg = string.IsNullOrWhiteSpace(message) ? "A BEdge software update is available." : message;
                if (safeMsg.Length > 240) safeMsg = safeMsg.Substring(0, 237) + "…";

                _trayIcon.ShowBalloonTip(8000, safeTitle, safeMsg, icon);
                ScheduleAutoHide();
                return true;
            }
            catch (Exception ex)
            {
                LoggingService.Warn("NotifyIcon balloon failed: " + ex.Message);
                return false;
            }
        }

        private static void EnsureTrayIcon()
        {
            if (_trayIcon != null || _disposed) return;

            _trayIconHandle = LoadAppIcon();
            _trayIcon = new WinForms.NotifyIcon
            {
                Text = "BEdge – Microsoft Edge Removal Tool",
                Icon = _trayIconHandle ?? Drawing.SystemIcons.Information,
                Visible = false
            };

            _trayIcon.BalloonTipClicked += (_, __) => RaiseActivated();
            _trayIcon.MouseClick += (_, __) => RaiseActivated();
        }

        private static void RaiseActivated()
        {
            var disp = Application.Current?.Dispatcher;
            if (disp != null)
            {
                disp.BeginInvoke(new Action(() => NotificationActivated?.Invoke()));
            }
            else
            {
                NotificationActivated?.Invoke();
            }
        }

        private static void ScheduleAutoHide()
        {
            if (_hideTimer == null)
            {
                _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
                _hideTimer.Tick += (_, __) =>
                {
                    _hideTimer.Stop();
                    if (_trayIcon != null) _trayIcon.Visible = false;
                };
            }
            else
            {
                _hideTimer.Stop();
            }
            _hideTimer.Start();
        }

        private static Drawing.Icon LoadAppIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/BEdge;component/Assets/BEdge.ico", UriKind.Absolute);
                var streamInfo = Application.GetResourceStream(uri);
                if (streamInfo?.Stream != null)
                {
                    using var s = streamInfo.Stream;
                    return new Drawing.Icon(s);
                }
            }
            catch { }

            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                return Drawing.Icon.ExtractAssociatedIcon(exe);
            }
            catch
            {
                return Drawing.SystemIcons.Information;
            }
        }

        public static void Dispose()
        {
            _disposed = true;
            try
            {
                _hideTimer?.Stop();
                _hideTimer = null;
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
                _trayIconHandle?.Dispose();
                _trayIconHandle = null;
            }
            catch { }
        }
    }
}
