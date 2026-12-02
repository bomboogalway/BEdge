using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class ProtectionView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private List<SafetyCheck> _wvChecks = new List<SafetyCheck>();
        private bool _runningWv;

        public ProtectionView()
        {
            InitializeComponent();
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(Bind));
            LoggingService.EntryWritten += entry =>
            {
                if (!_runningWv) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    WvLiveLogBox.AppendText(entry.ToString() + Environment.NewLine);
                    WvLiveLogBox.ScrollToEnd();
                }));
            };
            Loaded += (_, __) => { if (_state.Scan != null) Bind(); };
        }

        private void Bind()
        {
            var s = _state.Scan;
            if (s == null) return;

            WvBadge.Text = s.WebView2.StatusText;
            var (bg, border, fg) = s.WebView2.Status switch
            {
                WebView2Status.Protected => ("GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush"),
                WebView2Status.Installed => ("GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush"),
                WebView2Status.RequiresAttention => ("CriticalSurfaceBrush", "CriticalBorderBrush", "CriticalBrush"),
                _ => ("NeutralSurfaceBrush", "NeutralBorderBrush", "NeutralBrush")
            };
            WvPill.SetResourceReference(Border.BackgroundProperty, bg);
            WvPill.SetResourceReference(Border.BorderBrushProperty, border);
            WvBadge.SetResourceReference(TextBlock.ForegroundProperty, fg);

            WvVersionVal.Text = s.WebView2.Installed ? $"v{s.WebView2.Version}" : "Not Detected";
            WvScopeVal.Text = s.WebView2.Installed ? $"{s.WebView2.Scope} ({s.WebView2.SizeText})" : "—";
            WvUpdaterVal.Text = s.EdgeUpdate.Installed ? $"v{s.EdgeUpdate.Version}" : "Not Installed";
            WvDepsVal.Text = $"{s.WebView2.Dependents.Count} app(s)";

            WvDetails.Text = s.WebView2.Installed
                ? $"Path: {s.WebView2.ApplicationDir} · {string.Join(" ", s.WebView2.Notes)}"
                : string.Join(" ", s.WebView2.Notes);

            WvDependentsGrid.ItemsSource = s.WebView2.Dependents;
            WinCompGrid.ItemsSource = s.ProtectedComponents;
            ProcGrid.ItemsSource = s.Processes;
            TaskGrid.ItemsSource = s.Tasks;
            ServiceGrid.ItemsSource = s.Services;
            StartupGrid.ItemsSource = s.StartupEntries;
            PolicyGrid.ItemsSource = s.Policies;

            EvaluateWebView2Safety();
        }

        private void EvaluateWebView2Safety()
        {
            if (_state.Scan == null || !IsLoaded) return;
            _wvChecks = WebView2RemovalEngine.EvaluateSafety(
                _state.Scan,
                ChkWvStopProcs.IsChecked == true,
                ChkWvRestorePoint.IsChecked == true);
            WvSafetyGrid.ItemsSource = _wvChecks;

            bool needAdmin = _wvChecks.Any(c => c.Name == "Administrator Privileges" && !c.Passed);
            BtnWvElevate.Visibility = needAdmin ? Visibility.Visible : Visibility.Collapsed;
            UiAnimations.SetPulse(BtnWvElevate, needAdmin, 0.72, 1.0, 1.03, 950);

            int passed = _wvChecks.Count(c => c.Passed);
            int total = _wvChecks.Count;
            bool blocked = _wvChecks.Any(c => c.Blocking);
            string tone = blocked ? "Critical" : passed < total ? "Warning" : "Good";
            WvSafetyPillText.Text = blocked ? $"Blocked · {passed}/{total} Passed" : $"{passed} / {total} Checks Passed";
            WvSafetyPill.SetResourceReference(Border.BackgroundProperty, $"{tone}SurfaceBrush");
            WvSafetyPill.SetResourceReference(Border.BorderBrushProperty, $"{tone}BorderBrush");
            WvSafetyPillText.SetResourceReference(TextBlock.ForegroundProperty, $"{tone}Brush");
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await _state.RunScanAsync();

        private void OpenRemoveTab_Click(object sender, RoutedEventArgs e)
        {
            ProtectionTabs.SelectedItem = TabRemoveWebView2;
            EvaluateWebView2Safety();
            UiAnimations.SlideFadeIn(WvNoticeBanner, 0, 10, 220);
        }

        private void RecheckWv_Click(object sender, RoutedEventArgs e)
        {
            EvaluateWebView2Safety();
            UiAnimations.PopScale(WvSafetyPill, 0.90, 200);
        }

        private void WvOption_Changed(object sender, RoutedEventArgs e) => EvaluateWebView2Safety();

        private void WvElevate_Click(object sender, RoutedEventArgs e)
        {
            if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
        }

        private void OpenOfficialDownload_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(WebView2RemovalEngine.OfficialDownloadUrl) { UseShellExecute = true }); }
            catch { }
        }

        private async void UninstallWv_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsBusy) return;
            EvaluateWebView2Safety();
            if (_wvChecks.Any(c => c.Blocking))
            {
                MessageBox.Show("One or more blocking safety checks failed. Review the WebView2 Pre-Flight Safety Verification list before continuing.", "Safety Check Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (ChkWvConfirm.IsChecked != true)
            {
                MessageBox.Show("Please check the confirmation checkbox to proceed.", "Confirmation Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int deps = _state.Scan?.WebView2?.Dependents?.Count ?? 0;
            if (MessageBox.Show($"Proceed with removing Microsoft Edge WebView2 Runtime?\n\nDetected dependent apps: {deps}.\nBEdge will run Microsoft's official setup.exe uninstaller cleanly without altering core Windows files.", "Confirm WebView2 Runtime Removal", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _runningWv = true;
            UiAnimations.RevealSection(WvProgressCard, true, -10);
            WvLiveLogBox.Clear();
            WvVerifyGrid.ItemsSource = null;
            WvOpProgress.Value = 0;
            WvOpPercent.Text = "0%";
            BtnUninstallWv.IsEnabled = false;
            BtnCancelWv.Visibility = Visibility.Visible;
            BtnCancelWv.IsEnabled = true;

            UiAnimations.SetSpin(WvOpSpinner, true, 900);
            UiAnimations.SetPulse(WvLiveDot, true, 0.2, 1.0, 1.25, 700);

            var ct = _state.BeginWork("Safely uninstalling Microsoft Edge WebView2 Runtime…");
            try
            {
                var prog = new Progress<ProgressInfo>(p =>
                {
                    _state.ReportProgress(p);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UiAnimations.AnimateProgress(WvOpProgress, p.Percent, 260);
                        WvOpPercent.Text = $"{Math.Round(p.Percent):0}%";
                        WvOpStatusText.Text = p.Message;
                    }));
                });

                var (op, verification, postScan) = await WebView2RemovalEngine.UninstallAsync(
                    _state.Scan,
                    ChkWvStopProcs.IsChecked == true,
                    ChkWvRestorePoint.IsChecked == true,
                    silent: true,
                    prog,
                    ct);

                _state.LastOperation = op;
                _state.LastVerification = verification;
                _state.Scan = postScan;
                _state.RefreshOperations();
                _state.EndWork($"WebView2 removal finished ({op.Summary})");

                WvVerifyGrid.ItemsSource = verification.Checks;
                Bind();
            }
            catch (Exception ex)
            {
                LoggingService.Error("WebView2 uninstall failed", ex);
                _state.EndWork("Error: " + ex.Message);
                MessageBox.Show("Error: " + ex.Message, "WebView2 Removal Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _runningWv = false;
                UiAnimations.SetSpin(WvOpSpinner, false);
                UiAnimations.SetPulse(WvLiveDot, false);
                BtnUninstallWv.IsEnabled = true;
                BtnCancelWv.Visibility = Visibility.Collapsed;
            }
        }

        private void CancelWv_Click(object sender, RoutedEventArgs e)
        {
            BtnCancelWv.IsEnabled = false;
            _state.CancelWork();
        }
    }
}
