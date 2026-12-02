using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class InternetExplorerView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private List<SafetyCheck> _checks = new List<SafetyCheck>();
        private bool _running;

        public InternetExplorerView()
        {
            InitializeComponent();
            _state.PropertyChanged += State_PropertyChanged;
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshFromState();
                if (IsVisible && !_running)
                    UiAnimations.StaggerReveal(new FrameworkElement[] { IeTileVersion, IeTileFeature, IeTileCap, IeTileProc }, 50, 10, 220);
            }));
            LoggingService.EntryWritten += entry =>
            {
                if (!_running) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    LiveLogBox.AppendText(entry.ToString() + Environment.NewLine);
                    LiveLogBox.ScrollToEnd();
                }));
            };
            Loaded += (_, __) => { if (_state.Scan != null) RefreshFromState(); };
        }

        private void State_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(AppState.IsBusy)) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool scanning = _state.IsBusy && !_running;
                IeRefreshBtn.IsEnabled = !_state.IsBusy;
                UiAnimations.SetSpin(IeRefreshGlyph, scanning, 900);
                if (scanning || _running)
                {
                    IeStatusSpinner.Opacity = 0.95;
                    UiAnimations.SetSpin(IeStatusSpinner, true, 1000);
                }
                else
                {
                    IeStatusSpinner.Opacity = 0;
                    UiAnimations.SetSpin(IeStatusSpinner, false);
                }
            }));
        }

        public void PlayEntranceAnimation()
        {
            UiAnimations.StaggerReveal(new FrameworkElement[] { HeroCard, ArchCard, MethodCard, SafetyCard }, 55, 14, 240);
            UiAnimations.StaggerReveal(new FrameworkElement[] { IeTileVersion, IeTileFeature, IeTileCap, IeTileProc }, 45, 10, 220);
        }

        public void RefreshFromState()
        {
            var s = _state.Scan;
            if (s == null) return;
            var ie = s.InternetExplorer ?? new InternetExplorerInfo();

            IeBadge.Text = ie.StatusText;
            var (bg, border, fg) = ie.RestartPending
                ? ("WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush")
                : ie.CanSafelyUninstall
                    ? ("WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush")
                    : ("GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush");

            IePill.SetResourceReference(Border.BackgroundProperty, bg);
            IePill.SetResourceReference(Border.BorderBrushProperty, border);
            IeBadge.SetResourceReference(TextBlock.ForegroundProperty, fg);
            IePillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, fg);

            // Hero Status Orb & Headline
            IeStatusOrb.SetResourceReference(Border.BackgroundProperty, bg);
            IeStatusOrb.SetResourceReference(Border.BorderBrushProperty, border);
            IeStatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, fg);
            IeStatusHalo.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, fg);

            if (ie.RestartPending)
            {
                IeBrandHeroImg.Visibility = Visibility.Collapsed;
                IeStatusGlyph.Visibility = Visibility.Visible;
                IeStatusGlyph.Text = "\uE777";
                IeHeroTitle.Text = "Restart Pending to Complete IE 11 Removal";
            }
            else if (ie.CanSafelyUninstall)
            {
                IeBrandHeroImg.Visibility = Visibility.Visible;
                IeStatusGlyph.Visibility = Visibility.Collapsed;
                IeStatusOrb.SetResourceReference(Border.BackgroundProperty, "SubtleSurfaceBrush");
                IeHeroTitle.Text = "Internet Explorer 11 is Enabled on This System";
            }
            else
            {
                IeBrandHeroImg.Visibility = Visibility.Collapsed;
                IeStatusGlyph.Visibility = Visibility.Visible;
                IeStatusGlyph.Text = "\uE73E";
                IeHeroTitle.Text = "Internet Explorer 11 Standalone Browser Removed";
            }
            UiAnimations.SetPulse(IeStatusHalo, ie.CanSafelyUninstall || ie.RestartPending, 0.25, 0.72, 1.12, 1200);

            bool sysnative = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess;
            DismArchText.Text = sysnative ? "DISM via Sysnative · x86→x64" : $"DISM Native · {s.System.Architecture}";

            // KPI Tiles
            IeVersionVal.Text = string.IsNullOrEmpty(ie.Version) ? "Not Present" : ie.Version;
            IeVersionSub.Text = ie.ExePresent64 || ie.ExePresent32
                ? (ie.ExePresent64 && ie.ExePresent32 ? "64-bit & 32-bit present" : ie.ExePresent64 ? "64-bit binary present" : "32-bit binary present")
                : "Standalone binary absent";
            IeDotVersion.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, (ie.ExePresent64 || ie.ExePresent32) ? "WarningBrush" : "GoodBrush");

            IeFeatureVal.Text = ie.FeatureState;
            IeDotFeature.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ie.FeatureEnabled ? "WarningBrush" : "GoodBrush");

            IeCapVal.Text = ie.CapabilityState;
            IeDotCap.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ie.CapabilityInstalled ? "WarningBrush" : "GoodBrush");

            IeProcVal.Text = $"{ie.SizeText} · {ie.RunningProcessCount} running";
            IeDotProc.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ie.RunningProcessCount > 0 ? "WarningBrush" : "NeutralBrush");

            IeDetailsText.Text = ie.Notes.Count > 0
                ? string.Join(" ", ie.Notes)
                : "DISM Optional Feature and Capability inspection completed.";

            UpdateImpactPreview(animate: false);
            EvaluateSafety();
        }

        private IeRemovalMethod SelectedMethod =>
            RadCapability.IsChecked == true ? IeRemovalMethod.RemoveCapability : IeRemovalMethod.DisableOptionalFeature;

        private void UpdateImpactPreview(bool animate)
        {
            if (ImpactPreviewBar == null) return;
            bool isFeature = SelectedMethod == IeRemovalMethod.DisableOptionalFeature;
            bool is64 = _state.Scan?.System?.Is64BitOS ?? Environment.Is64BitOperatingSystem;
            string featureName = is64 ? "Internet-Explorer-Optional-amd64" : "Internet-Explorer-Optional-x86";

            if (isFeature)
            {
                ImpactReversibleVal.Text = "Offline via DISM";
                ImpactReversibleVal.SetResourceReference(TextBlock.ForegroundProperty, "GoodBrush");
                ImpactIeModeVal.Text = "Preserved";
                ImpactIeModeVal.SetResourceReference(TextBlock.ForegroundProperty, "GoodBrush");
                ImpactCmdVal.Text = $"dism /online /disable-feature /featurename:{featureName} /norestart";
            }
            else
            {
                ImpactReversibleVal.Text = "Requires Windows Update";
                ImpactReversibleVal.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
                ImpactIeModeVal.Text = "Disabled";
                ImpactIeModeVal.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
                ImpactCmdVal.Text = "dism /online /remove-capability /capabilityname:Browser.InternetExplorer~~~~0.0.11.0 /norestart";
            }

            if (animate)
                UiAnimations.SlideFadeIn(ImpactPreviewBar, 16, 0, 200);
        }

        private void EvaluateSafety()
        {
            if (_state.Scan == null || !IsLoaded) return;
            _checks = InternetExplorerEngine.EvaluateSafety(
                _state.Scan,
                SelectedMethod,
                ChkStopIe.IsChecked == true,
                ChkRestorePoint.IsChecked == true);
            SafetyGrid.ItemsSource = _checks;

            bool needAdmin = !_state.Scan.System.IsAdministrator;
            BtnElevate.Visibility = needAdmin ? Visibility.Visible : Visibility.Collapsed;
            UiAnimations.SetPulse(BtnElevate, needAdmin, 0.72, 1.0, 1.03, 950);

            int passed = _checks.Count(c => c.Passed);
            int total = _checks.Count;
            bool blocked = _checks.Any(c => c.Blocking);
            string tone = blocked ? "Critical" : passed < total ? "Warning" : "Good";
            IeSafetySummaryText.Text = $"{passed} / {total} Checks Passed";
            IeSafetySummaryPill.SetResourceReference(Border.BackgroundProperty, $"{tone}SurfaceBrush");
            IeSafetySummaryPill.SetResourceReference(Border.BorderBrushProperty, $"{tone}BorderBrush");
            IeSafetySummaryText.SetResourceReference(TextBlock.ForegroundProperty, $"{tone}Brush");
        }

        private void Method_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            UiAnimations.PopScale(sender as FrameworkElement, 0.97, 170);
            UpdateImpactPreview(animate: true);
            EvaluateSafety();
        }

        private void Option_Changed(object sender, RoutedEventArgs e) => EvaluateSafety();

        private void Recheck_Click(object sender, RoutedEventArgs e)
        {
            EvaluateSafety();
            UiAnimations.PopScale(IeSafetySummaryPill, 0.90, 200);
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await _state.RunScanAsync();

        private void Elevate_Click(object sender, RoutedEventArgs e)
        {
            if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
        }

        private async void Uninstall_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsBusy) return;
            EvaluateSafety();
            if (_checks.Any(c => c.Blocking))
            {
                MessageBox.Show("One or more blocking safety checks failed. Review the Pre-Flight Safety Verification list first.", "Safety Check Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (ChkConfirm.IsChecked != true)
            {
                MessageBox.Show("Please check the confirmation checkbox before proceeding.", "Confirmation Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var methodDesc = SelectedMethod == IeRemovalMethod.DisableOptionalFeature
                ? "Disable the Internet Explorer 11 Windows Optional Feature (reversible offline)"
                : "Uninstall the Internet Explorer 11 Optional Capability (disables Edge IE Mode)";
            if (MessageBox.Show($"Proceed with Internet Explorer servicing?\n\nMethod: {methodDesc}\n\nShared Windows DLLs (mshtml.dll, ieframe.dll, wininet.dll, urlmon.dll) and WebView2 Runtime will remain protected.", "Confirm Internet Explorer Removal", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            _running = true;
            UiAnimations.RevealSection(ProgressCard, true, -10);
            RestartBanner.Visibility = Visibility.Collapsed;
            LiveLogBox.Clear();
            VerifyGrid.ItemsSource = null;
            OpProgress.Value = 0;
            IeOpPercent.Text = "0%";
            BtnUninstallIe.IsEnabled = false;
            BtnCancel.Visibility = Visibility.Visible;
            BtnCancel.IsEnabled = true;

            UiAnimations.SetSpin(IeOpSpinner, true, 900);
            UiAnimations.SetPulse(IeLiveDot, true, 0.2, 1.0, 1.25, 700);

            var ct = _state.BeginWork("Safely uninstalling Internet Explorer via Windows DISM…");
            try
            {
                var prog = new Progress<ProgressInfo>(p =>
                {
                    _state.ReportProgress(p);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UiAnimations.AnimateProgress(OpProgress, p.Percent, 260);
                        IeOpPercent.Text = $"{Math.Round(p.Percent):0}%";
                        OpStatusText.Text = p.Message;
                    }));
                });

                var (op, verification, postScan) = await InternetExplorerEngine.UninstallAsync(
                    _state.Scan,
                    SelectedMethod,
                    ChkStopIe.IsChecked == true,
                    ChkRestorePoint.IsChecked == true,
                    ChkRemoveShortcuts.IsChecked == true,
                    prog,
                    ct);

                _state.LastOperation = op;
                _state.LastVerification = verification;
                _state.Scan = postScan;
                _state.RefreshOperations();
                _state.EndWork($"Internet Explorer operation finished ({op.Summary})");

                VerifyGrid.ItemsSource = verification.Checks;
                UiAnimations.RevealSection(RestartBanner, op.RestartRequired, -8);
                RefreshFromState();
            }
            catch (Exception ex)
            {
                LoggingService.Error("Internet Explorer uninstall failed", ex);
                _state.EndWork("Error: " + ex.Message);
                MessageBox.Show("Error: " + ex.Message, "Internet Explorer Removal Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _running = false;
                UiAnimations.SetSpin(IeOpSpinner, false);
                UiAnimations.SetPulse(IeLiveDot, false);
                IeStatusSpinner.Opacity = 0;
                UiAnimations.SetSpin(IeStatusSpinner, false);
                BtnUninstallIe.IsEnabled = true;
                BtnCancel.Visibility = Visibility.Collapsed;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            BtnCancel.IsEnabled = false;
            _state.CancelWork();
        }

        private void Recovery_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Recovery);
    }
}
