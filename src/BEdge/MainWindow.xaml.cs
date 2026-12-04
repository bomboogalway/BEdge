using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;

namespace BEdge
{
    public partial class MainWindow : Window
    {
        private readonly AppState _state = AppState.Instance;
        private UpdateCheckResult _toastUpdate;
        private BroadcastNotification _toastBroadcast;
        private bool _toastIsPreview;
        private WindowState _lastWindowState = WindowState.Normal;
        private bool _isMinimizing;
        private bool _bypassMinimizeAnim;
        private int _shellAnimToken;

        public MainWindow()
        {
            InitializeComponent();
            UiAnimations.Enabled = AppSettings.Current.EnableAnimations;
            var archTag = Environment.Is64BitProcess ? "x64" : "x86";
            VersionText.Text = KnownPaths.IsPortable
                ? $"v{BackupManager.AppVersion} · {archTag} Portable"
                : $"v{BackupManager.AppVersion} · {archTag}";

            UpdateTopBarFromSystem(EdgeDetectionEngine.GetSystemInfo());

            _state.PropertyChanged += State_PropertyChanged;
            _state.NavigationRequested += SwitchPage;
            _state.UpdateNotificationRequested += (upd, isTest) =>
                Dispatcher.BeginInvoke(new Action(() => ShowUpdateToast(upd, isTest)));
            _state.BroadcastNotificationRequested += msg =>
                Dispatcher.BeginInvoke(new Action(() => ShowBroadcastToast(msg)));
            PushNotificationService.NotificationActivated += () =>
                Dispatcher.BeginInvoke(new Action(OnNativePushNotificationClicked));
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_state.Scan?.System != null) UpdateTopBarFromSystem(_state.Scan.System);
                UpdateSidebarShield();
            }));

            SourceInitialized += MainWindow_SourceInitialized;
            StateChanged += MainWindow_StateChanged;
            Closed += (_, __) =>
            {
                _state.StopUpdateMonitor();
                PushNotificationService.Dispose();
            };
            Loaded += async (_, __) =>
            {
                UpdateMaximizedBounds();
                _state.StartUpdateMonitor();
                if (AppSettings.Current.AutoScanOnStartup)
                    await _state.RunScanAsync();
                if (ViewDashboard.Visibility == Visibility.Visible)
                    ViewDashboard.PlayEntranceAnimation();
            };
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            ApplyDwmWindowChrome();
            if (PresentationSource.FromVisual(this) is HwndSource src)
                src.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_GETMINMAXINFO = 0x0024;
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_MINIMIZE = 0xF020;

            if (msg == WM_GETMINMAXINFO)
            {
                AdjustMinMaxInfo(hwnd, lParam);
                handled = true;
            }
            else if (msg == WM_SYSCOMMAND
                     && (wParam.ToInt32() & 0xFFF0) == SC_MINIMIZE
                     && !_bypassMinimizeAnim
                     && UiAnimations.Enabled
                     && WindowState != WindowState.Minimized)
            {
                handled = true;
                AnimateMinimize();
            }
            return IntPtr.Zero;
        }

        private void AdjustMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);

            double dpiX = 1.0;
            double dpiY = 1.0;
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
            {
                var m = source.CompositionTarget.TransformToDevice;
                dpiX = m.M11;
                dpiY = m.M22;
            }

            int minW = (int)Math.Ceiling(MinWidth * dpiX);
            int minH = (int)Math.Ceiling(MinHeight * dpiY);

            var monitor = MonitorFromWindow(hwnd, 0x00000002 /* MONITOR_DEFAULTTONEAREST */);
            if (monitor != IntPtr.Zero)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var work = info.rcWork;
                    var bounds = info.rcMonitor;
                    int workW = Math.Abs(work.right - work.left);
                    int workH = Math.Abs(work.bottom - work.top);
                    mmi.ptMaxPosition.x = Math.Abs(work.left - bounds.left);
                    mmi.ptMaxPosition.y = Math.Abs(work.top - bounds.top);
                    mmi.ptMaxSize.x = workW;
                    mmi.ptMaxSize.y = workH;
                    minW = Math.Min(minW, workW);
                    minH = Math.Min(minH, workH);
                }
            }

            mmi.ptMinTrackSize.x = minW;
            mmi.ptMinTrackSize.y = minH;
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        public void ApplyDwmWindowChrome()
        {
            if (ShellShadow != null)
                ShellShadow.Opacity = 0.45;

            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int)); // Windows 10 pre-20H1 fallback
            }
            catch { }
        }

        private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRootClip();

        private void UpdateRootClip()
        {
            if (RootClip == null || RootGrid == null) return;
            bool max = WindowState == WindowState.Maximized;
            double radius = max ? 0 : 13;
            RootClip.RadiusX = radius;
            RootClip.RadiusY = radius;
            RootClip.Rect = new Rect(0, 0, Math.Max(0, RootGrid.ActualWidth), Math.Max(0, RootGrid.ActualHeight));
        }

        private void UpdateMaximizedBounds()
        {
            bool max = WindowState == WindowState.Maximized;
            var margin = max ? new Thickness(0) : new Thickness(12);
            OuterChromeBorder.Margin = margin;
            OuterChromeBorder.CornerRadius = max ? new CornerRadius(0) : new CornerRadius(14);
            OuterChromeBorder.BorderThickness = max ? new Thickness(0) : new Thickness(1);
            ShadowLayer.Margin = margin;
            ShadowLayer.CornerRadius = OuterChromeBorder.CornerRadius;
            ShadowLayer.Visibility = max ? Visibility.Collapsed : Visibility.Visible;

            if (AppWindowChrome != null)
            {
                AppWindowChrome.CaptionHeight = max ? 46 : 58;
                AppWindowChrome.ResizeBorderThickness = max ? new Thickness(0) : new Thickness(14);
                AppWindowChrome.CornerRadius = max ? new CornerRadius(0) : new CornerRadius(14);
            }

            MaximizeGlyph.Text = max ? "\uE923" : "\uE922";
            MaximizeBtn.ToolTip = max ? "Restore Down" : "Maximize";
            UpdateRootClip();
        }

        private void State_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (e.PropertyName == nameof(AppState.IsBusy))
                {
                    QuickScanButton.IsEnabled = !_state.IsBusy;
                    GlobalProgress.Visibility = _state.IsBusy ? Visibility.Visible : Visibility.Collapsed;
                    CancelGlobalButton.Visibility = _state.IsBusy ? Visibility.Visible : Visibility.Collapsed;
                    StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, _state.IsBusy ? "BrandBrush" : "GoodBrush");
                    UiAnimations.SetSpin(QuickScanGlyph, _state.IsBusy, 900);
                    UiAnimations.SetPulse(StatusDot, _state.IsBusy, 0.3, 1.0, 1.25, 700);
                }
                else if (e.PropertyName == nameof(AppState.BusyMessage))
                {
                    StatusText.Text = _state.BusyMessage;
                }
                else if (e.PropertyName == nameof(AppState.BusyPercent))
                {
                    GlobalProgress.Value = _state.BusyPercent;
                }
                else if (e.PropertyName == nameof(AppState.HasAvailableUpdate)
                         || e.PropertyName == nameof(AppState.LatestUpdate)
                         || e.PropertyName == nameof(AppState.HasActiveBroadcast)
                         || e.PropertyName == nameof(AppState.LatestBroadcast))
                {
                    bool hasUpd = _state.HasAvailableUpdate;
                    bool hasBroadcast = _state.HasActiveBroadcast;
                    bool showDot = hasUpd || hasBroadcast;
                    UpdateBadgeDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
                    UiAnimations.SetPulse(UpdateBadgeDot, showDot, 0.4, 1.0, 1.25, 1100);
                    UpdateBellButton.ToolTip = hasUpd
                        ? $"BEdge v{_state.LatestUpdate.LatestVersion} available — click to view update"
                        : (hasBroadcast
                            ? $"{_state.LatestBroadcast.Title} — click to view announcement"
                            : "Check update notifications & settings");
                }
                else if (e.PropertyName == nameof(AppState.IsUpdating))
                {
                    ToastProgressPanel.Visibility = _state.IsUpdating ? Visibility.Visible : Visibility.Collapsed;
                    ToastUpdateNowBtn.IsEnabled = !_state.IsUpdating;
                    ToastSkipBtn.IsEnabled = !_state.IsUpdating;
                    if (_state.IsUpdating)
                    {
                        ToastUpdateNowBtn.Content = "Downloading…";
                    }
                    else
                    {
                        ToastUpdateNowBtn.Content = _toastIsPreview ? "Open Updates" : "Update";
                    }
                }
                else if (e.PropertyName == nameof(AppState.UpdateProgressPercent))
                {
                    UiAnimations.AnimateProgress(ToastProgressBar, _state.UpdateProgressPercent, 180);
                }
                else if (e.PropertyName == nameof(AppState.UpdateProgressMessage))
                {
                    ToastProgressText.Text = _state.UpdateProgressMessage ?? "";
                }
            }));
        }

        private void OnNativePushNotificationClicked()
        {
            try
            {
                if (WindowState == WindowState.Minimized)
                    WindowState = WindowState.Normal;
                Activate();
                if (_state.HasAvailableUpdate)
                    ShowUpdateToast(_state.LatestUpdate, isTest: false);
                else if (_state.HasActiveBroadcast)
                    ShowBroadcastToast(_state.LatestBroadcast);
                else
                    _state.Navigate(NavPage.Settings);
            }
            catch { }
        }

        public void ShowBroadcastToast(BroadcastNotification msg)
        {
            if (msg == null) return;
            _toastBroadcast = msg;
            _toastUpdate = null;
            _toastIsPreview = false;

            ToastTitleText.Text = msg.Title;
            ToastVersionText.Text = string.Equals(msg.Severity, "critical", StringComparison.OrdinalIgnoreCase)
                ? "Alert"
                : (string.Equals(msg.Severity, "warning", StringComparison.OrdinalIgnoreCase) ? "Notice" : "Live");
            ToastSubheadText.Text = "BEdge Announcement";
            ToastBodyText.Text = msg.Message;

            ToastProgressPanel.Visibility = Visibility.Collapsed;
            bool hasAction = !string.IsNullOrWhiteSpace(msg.ActionUrl);
            ToastUpdateNowBtn.Content = hasAction
                ? (string.IsNullOrWhiteSpace(msg.ActionLabel) ? "Open Link" : msg.ActionLabel)
                : "Got It";
            ToastUpdateNowBtn.IsEnabled = true;
            ToastSettingsBtn.Visibility = Visibility.Collapsed;
            ToastSkipBtn.Visibility = Visibility.Collapsed;

            bool wasCollapsed = UpdateToastOverlay.Visibility != Visibility.Visible;
            UpdateToastOverlay.Visibility = Visibility.Visible;
            if (wasCollapsed)
                UiAnimations.SlideFadeIn(UpdateToastOverlay, 24, 10, 260);
            UiAnimations.PopScale(ToastIconBadge, 0.84, 240);
        }

        public void ShowUpdateToast(UpdateCheckResult update, bool isTest)
        {
            if (update == null) return;
            _toastBroadcast = null;
            _toastUpdate = update;
            _toastIsPreview = isTest;

            ToastTitleText.Text = isTest ? "Push Notification Active" : "BEdge Update Available";
            ToastVersionText.Text = $"v{update.LatestVersion}";
            ToastSubheadText.Text = isTest
                ? "Notification preview (Windows & in-app)"
                : (KnownPaths.IsPortable ? "Verified portable package ready" : "Verified installer ready");
            ToastBodyText.Text = string.IsNullOrWhiteSpace(update.ReleaseNotes)
                ? $"BEdge v{update.LatestVersion} is ready (current: v{update.CurrentVersion})."
                : update.ReleaseNotes.Trim();

            ToastProgressPanel.Visibility = _state.IsUpdating ? Visibility.Visible : Visibility.Collapsed;
            ToastUpdateNowBtn.Content = isTest ? "Open Updates" : "Update";
            ToastUpdateNowBtn.IsEnabled = !_state.IsUpdating;
            ToastSettingsBtn.Visibility = Visibility.Visible;
            ToastSkipBtn.Visibility = isTest ? Visibility.Collapsed : Visibility.Visible;

            bool wasCollapsed = UpdateToastOverlay.Visibility != Visibility.Visible;
            UpdateToastOverlay.Visibility = Visibility.Visible;
            if (wasCollapsed)
                UiAnimations.SlideFadeIn(UpdateToastOverlay, 24, 10, 260);
            UiAnimations.PopScale(ToastIconBadge, 0.84, 240);
        }

        private void HideUpdateToast()
        {
            UpdateToastOverlay.Visibility = Visibility.Collapsed;
        }

        private void UpdateBell_Click(object sender, RoutedEventArgs e)
        {
            UiAnimations.PopScale(UpdateBellButton, 0.9, 180);
            if (_state.HasAvailableUpdate)
            {
                if (UpdateToastOverlay.Visibility == Visibility.Visible)
                    HideUpdateToast();
                else
                    ShowUpdateToast(_state.LatestUpdate, isTest: false);
            }
            else if (_state.HasActiveBroadcast)
            {
                if (UpdateToastOverlay.Visibility == Visibility.Visible)
                    HideUpdateToast();
                else
                    ShowBroadcastToast(_state.LatestBroadcast);
            }
            else
            {
                _state.Navigate(NavPage.Settings);
            }
        }

        private async void ToastUpdateNow_Click(object sender, RoutedEventArgs e)
        {
            if (_toastBroadcast != null)
            {
                var actionUrl = BroadcastNotificationManager.SanitizeHttpsUrl(_toastBroadcast.ActionUrl);
                HideUpdateToast();
                if (!string.IsNullOrEmpty(actionUrl))
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(actionUrl) { UseShellExecute = true }); }
                    catch { }
                }
                return;
            }

            if (_toastIsPreview || _toastUpdate == null)
            {
                HideUpdateToast();
                _state.Navigate(NavPage.Settings);
                return;
            }

            ToastProgressPanel.Visibility = Visibility.Visible;
            var dl = await _state.DownloadUpdateAsync(_toastUpdate);
            if (!dl.Success)
            {
                ToastBodyText.Text = dl.Message;
                return;
            }

            var ver = dl.Update?.LatestVersion ?? "latest";
            var answer = MessageBox.Show(
                $"BEdge v{ver} has finished downloading and passed SHA-256 verification.\n\nDo you want to install it now?\nBEdge will close briefly to apply the update and reopen automatically.",
                "Install BEdge Update",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes)
            {
                var install = _state.InstallDownloadedUpdate(dl.LocalPath, dl.Update, silentInstaller: true);
                if (!install.Success)
                    ToastBodyText.Text = install.Message;
            }
            else
            {
                ToastBodyText.Text = $"BEdge v{ver} is downloaded and ready. Click Update when you want to install.";
            }
        }

        private void ToastDetails_Click(object sender, RoutedEventArgs e)
        {
            HideUpdateToast();
            _state.Navigate(NavPage.Settings);
        }

        private void ToastSkip_Click(object sender, RoutedEventArgs e)
        {
            if (!_toastIsPreview && _toastUpdate != null)
                _state.SkipUpdateVersion(_toastUpdate.LatestVersion);
            HideUpdateToast();
        }

        private void ToastDismiss_Click(object sender, RoutedEventArgs e) => HideUpdateToast();

        private void UpdateTopBarFromSystem(SystemInfo sys)
        {
            OsSummaryText.Text = sys.Summary;
            if (sys.IsAdministrator)
            {
                AdminBadgeText.Text = "Administrator";
                AdminBadge.SetResourceReference(Border.BackgroundProperty, "GoodSurfaceBrush");
                AdminBadge.SetResourceReference(Border.BorderBrushProperty, "GoodBorderBrush");
                AdminBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "GoodBrush");
                AdminDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "GoodBrush");
                ElevateButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                AdminBadgeText.Text = "Standard User";
                AdminBadge.SetResourceReference(Border.BackgroundProperty, "WarningSurfaceBrush");
                AdminBadge.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
                AdminBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
                AdminDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WarningBrush");
                ElevateButton.Visibility = Visibility.Visible;
            }
        }

        private void UpdateSidebarShield()
        {
            var wv = _state.Scan?.WebView2;
            if (wv == null) return;

            var (bg, border, fg) = wv.Status switch
            {
                WebView2Status.RequiresAttention => ("CriticalSurfaceBrush", "CriticalBorderBrush", "CriticalBrush"),
                WebView2Status.NotDetected => ("NeutralSurfaceBrush", "NeutralBorderBrush", "NeutralBrush"),
                _ => ("GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush")
            };
            SidebarShieldCard.SetResourceReference(Border.BackgroundProperty, bg);
            SidebarShieldCard.SetResourceReference(Border.BorderBrushProperty, border);
            SidebarShieldTitle.SetResourceReference(TextBlock.ForegroundProperty, fg);
            SidebarShieldDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, fg);
            SidebarShieldTitle.Text = wv.Installed ? $"WebView2 {wv.StatusText}" : "WebView2 Not Detected";
            SidebarShieldSub.Text = wv.Installed
                ? $"v{wv.Version} · {wv.Dependents.Count} dependent app(s)".Replace("dependent app(s)", wv.Dependents.Count == 1 ? "app" : "apps")
                : "Windows components protected";
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string tag && Enum.TryParse<NavPage>(tag, out var page))
            {
                _state.Navigate(page);
            }
        }

        public void SwitchPage(NavPage page)
        {
            ViewDashboard.Visibility = page == NavPage.Dashboard ? Visibility.Visible : Visibility.Collapsed;
            ViewWizard.Visibility = page == NavPage.Wizard ? Visibility.Visible : Visibility.Collapsed;
            ViewInternetExplorer.Visibility = page == NavPage.InternetExplorer ? Visibility.Visible : Visibility.Collapsed;
            ViewLeftovers.Visibility = page == NavPage.Leftovers ? Visibility.Visible : Visibility.Collapsed;
            ViewRegistry.Visibility = page == NavPage.Registry ? Visibility.Visible : Visibility.Collapsed;
            ViewProtection.Visibility = page == NavPage.Protection ? Visibility.Visible : Visibility.Collapsed;
            ViewRecovery.Visibility = page == NavPage.Recovery ? Visibility.Visible : Visibility.Collapsed;
            ViewReports.Visibility = page == NavPage.Reports ? Visibility.Visible : Visibility.Collapsed;
            ViewSettings.Visibility = page == NavPage.Settings ? Visibility.Visible : Visibility.Collapsed;
            ViewAbout.Visibility = page == NavPage.About ? Visibility.Visible : Visibility.Collapsed;

            NavDashboard.IsChecked = page == NavPage.Dashboard;
            NavWizard.IsChecked = page == NavPage.Wizard;
            NavInternetExplorer.IsChecked = page == NavPage.InternetExplorer;
            NavLeftovers.IsChecked = page == NavPage.Leftovers;
            NavRegistry.IsChecked = page == NavPage.Registry;
            NavProtection.IsChecked = page == NavPage.Protection;
            NavRecovery.IsChecked = page == NavPage.Recovery;
            NavReports.IsChecked = page == NavPage.Reports;
            NavSettings.IsChecked = page == NavPage.Settings;
            NavAbout.IsChecked = page == NavPage.About;

            if (page == NavPage.Dashboard)
                ViewDashboard.PlayEntranceAnimation();
            else if (page == NavPage.Wizard)
            {
                ViewWizard.RefreshFromState();
                ViewWizard.PlayEntranceAnimation();
                ViewWizard.OnEnteredAsync();
            }
            else if (page == NavPage.InternetExplorer)
            {
                ViewInternetExplorer.RefreshFromState();
                ViewInternetExplorer.PlayEntranceAnimation();
            }
            else if (page == NavPage.Settings)
            {
                ViewSettings.PlayEntranceAnimation();
            }
            else if (page == NavPage.About)
            {
                ViewAbout.PlayEntranceAnimation();
            }
            else
            {
                if (page == NavPage.Recovery) ViewRecovery.Refresh();
                FrameworkElement activeView = page switch
                {
                    NavPage.Leftovers => ViewLeftovers,
                    NavPage.Registry => ViewRegistry,
                    NavPage.Protection => ViewProtection,
                    NavPage.Recovery => ViewRecovery,
                    NavPage.Reports => ViewReports,
                    _ => null
                };
                if (activeView != null)
                    UiAnimations.SlideFadeIn(activeView, 0, 10, 200);
            }
        }

        private async void QuickScan_Click(object sender, RoutedEventArgs e) => await _state.RunScanAsync();
        private void CancelWork_Click(object sender, RoutedEventArgs e) => _state.CancelWork();
        private void SidebarShield_Click(object sender, MouseButtonEventArgs e) => _state.Navigate(NavPage.Protection);

        private void Elevate_Click(object sender, RoutedEventArgs e)
        {
            if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
        }

        private void AnimateMinimize()
        {
            if (_isMinimizing || WindowState == WindowState.Minimized) return;

            if (!UiAnimations.Enabled)
            {
                _bypassMinimizeAnim = true;
                try { WindowState = WindowState.Minimized; }
                finally { _bypassMinimizeAnim = false; }
                return;
            }

            _isMinimizing = true;
            int token = ++_shellAnimToken;
            UiAnimations.AnimateWindowMinimize(ShellRootGrid, ShellScale, ShellTranslate, () =>
            {
                if (token != _shellAnimToken) return;
                _isMinimizing = false;
                _bypassMinimizeAnim = true;
                try { WindowState = WindowState.Minimized; }
                finally { _bypassMinimizeAnim = false; }
            });
        }

        private void MainWindow_StateChanged(object sender, EventArgs e)
        {
            var prev = _lastWindowState;
            var curr = WindowState;
            _lastWindowState = curr;

            UpdateMaximizedBounds();

            if (curr == WindowState.Minimized)
            {
                _isMinimizing = false;
                return;
            }

            _isMinimizing = false;
            int token = ++_shellAnimToken;
            Action onDone = () =>
            {
                if (token == _shellAnimToken)
                    UiAnimations.ResetWindowTransform(ShellRootGrid, ShellScale, ShellTranslate);
            };

            if (prev == WindowState.Minimized)
            {
                UiAnimations.AnimateWindowRestore(ShellRootGrid, ShellScale, ShellTranslate, onDone);
            }
            else if (prev == WindowState.Normal && curr == WindowState.Maximized)
            {
                UiAnimations.AnimateWindowMaximizeTransition(ShellRootGrid, ShellScale, ShellTranslate, expanding: true, onDone);
            }
            else if (prev == WindowState.Maximized && curr == WindowState.Normal)
            {
                UiAnimations.AnimateWindowMaximizeTransition(ShellRootGrid, ShellScale, ShellTranslate, expanding: false, onDone);
            }
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => AnimateMinimize();
        private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Maximized == WindowState ? WindowState.Normal : WindowState.Maximized;
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
    }
}
