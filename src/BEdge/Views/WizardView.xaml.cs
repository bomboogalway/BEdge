using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;
using Microsoft.Win32;

namespace BEdge.Views
{
    public partial class WizardView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private int _step = 1;
        private int _previousStep = 1;
        private int _maxReachedStep = 1;
        private OperationRecord _op;
        private VerificationResult _verify;
        private List<SafetyCheck> _safetyChecks = new List<SafetyCheck>();

        public WizardView()
        {
            InitializeComponent();
            _state.PropertyChanged += State_PropertyChanged;
            _state.ScanCompleted += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshFromState();
                if (_step == 1 && IsVisible)
                {
                    UiAnimations.StaggerReveal(new FrameworkElement[] { Step1TileOs, Step1TileChannels, Step1TileWebView2, Step1TileLeftovers }, 50, 10, 220);
                    UpdateEdgeRemovedNotice(animate: true);
                }
            }));
            LoggingService.EntryWritten += entry =>
            {
                if (_step != 5) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    WizardLiveLog.AppendText(entry.ToString() + Environment.NewLine);
                    WizardLiveLog.ScrollToEnd();
                }));
            };
            SetStep(1, animate: false);
        }

        private void State_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(AppState.IsBusy)) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool scanning = _state.IsBusy && _step == 1;
                WizardScanBtn.IsEnabled = !_state.IsBusy;
                ScanSweepRing.Opacity = scanning ? 0.95 : 0.0;
                UiAnimations.SetSpin(ScanSweepRing, scanning, 1000);
                UiAnimations.SetSpin(ScanBtnGlyph, scanning, 900);
                UiAnimations.SetPulse(ScanHaloRing, scanning, 0.25, 0.78, 1.12, 950);
            }));
        }

        public async void OnEnteredAsync()
        {
            if (_step != 1) return;
            ApplyConfiguredDefaults();
            if (AppSettings.Current.AutoScanOnWizardEnter && !_state.IsBusy)
            {
                Step1SummaryTitle.Text = "Scanning system…";
                Step1SummaryBody.Text = "Checking whether Microsoft Edge browser channels are currently installed…";
                await _state.RunScanAsync();
            }
            else if (_state.Scan != null)
            {
                UpdateEdgeRemovedNotice(animate: true);
            }
        }

        private void ApplyConfiguredDefaults()
        {
            ChkRestorePoint.IsChecked = AppSettings.Current.CreateRestorePoint;
            if (string.Equals(AppSettings.Current.DefaultCleanupMode, "Advanced", StringComparison.OrdinalIgnoreCase))
                RadWizAdv.IsChecked = true;
            else
                RadWizSafe.IsChecked = true;
        }

        private void UpdateEdgeRemovedNotice(bool animate)
        {
            var s = _state.Scan;
            if (s == null || _step != 1)
            {
                EdgeRemovedNoticeBanner.Visibility = Visibility.Collapsed;
                Step1BottomBanner.Visibility = Visibility.Visible;
                UiAnimations.SetPulse(EdgeRemovedHalo, false);
                return;
            }

            if (!s.AnyBrowserInstalled)
            {
                bool wasCollapsed = EdgeRemovedNoticeBanner.Visibility != Visibility.Visible;
                EdgeRemovedNoticeBanner.Visibility = Visibility.Visible;
                Step1BottomBanner.Visibility = Visibility.Collapsed;

                EdgeRemovedNoticeDesc.Text = s.Leftovers.Count > 0
                    ? $"Fresh scan confirmed no Microsoft Edge browser installation remains. {s.Leftovers.Count} leftover item(s) ({Format.Bytes(s.LeftoverBytes)}) can still be cleaned, and WebView2 Runtime remains protected."
                    : "Fresh scan confirmed no active Edge browser channels (Stable, Beta, Dev, or Canary) are installed on this PC. WebView2 Runtime and Windows components remain protected.";

                if (animate && wasCollapsed)
                {
                    UiAnimations.SlideFadeIn(EdgeRemovedNoticeBanner, 0, 14, 280);
                    UiAnimations.PopScale(EdgeRemovedOrb, 0.72, 280);
                }
                else if (animate)
                {
                    UiAnimations.PopScale(EdgeRemovedOrb, 0.85, 220);
                }
                UiAnimations.SetPulse(EdgeRemovedHalo, true, 0.25, 0.78, 1.15, 1100);
            }
            else
            {
                EdgeRemovedNoticeBanner.Visibility = Visibility.Collapsed;
                Step1BottomBanner.Visibility = Visibility.Visible;
                UiAnimations.SetPulse(EdgeRemovedHalo, false);
                Step1BottomBanner.SetResourceReference(StyleProperty, "CalloutWarningStyle");
                Step1BottomGlyph.Text = "\uE7BA";
                Step1BottomGlyph.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            }
        }

        public void PlayEntranceAnimation()
        {
            if (_step == 1)
            {
                UiAnimations.SlideFadeIn(PanelStep1, 0, 12, 240);
                UiAnimations.StaggerReveal(new FrameworkElement[] { Step1TileOs, Step1TileChannels, Step1TileWebView2, Step1TileLeftovers }, 55, 14, 240);
            }
            else
            {
                var panel = GetStepPanel(_step);
                if (panel != null) UiAnimations.SlideFadeIn(panel, 0, 14, 240);
            }
        }

        public void RefreshFromState()
        {
            var s = _state.Scan;
            if (s == null)
            {
                Step1SummaryTitle.Text = "No scan data yet";
                Step1SummaryBody.Text = "Click 'Run Fresh System Scan' to inspect your Windows environment.";
                KpiOsVal.Text = "Waiting…";
                KpiChannelsVal.Text = "—";
                KpiWebView2Val.Text = "—";
                KpiLeftoversVal.Text = "—";
                return;
            }

            var installed = s.InstalledBrowsers.ToList();
            Step1SummaryTitle.Text = $"Scanned {s.Time:HH:mm:ss} ({s.Duration.TotalSeconds:0.0}s)";

            // Step 1 KPI Bento
            KpiOsVal.Text = $"{s.System.FriendlyName} ({s.System.Architecture})";
            KpiOsSub.Text = s.System.IsAdministrator
                ? $"Build {s.System.Build}.{s.System.Ubr} · Administrator"
                : $"Build {s.System.Build}.{s.System.Ubr} · Standard User";

            KpiChannelsVal.Text = installed.Count == 0
                ? "None installed"
                : $"{installed.Count} {(installed.Count == 1 ? "channel" : "channels")} found";
            KpiChannelsSub.Text = installed.Count == 0
                ? "No removable Edge browser present"
                : string.Join(", ", installed.Select(i => i.Channel.ToString()));

            KpiWebView2Val.Text = s.WebView2.StatusText;
            KpiWebView2Sub.Text = s.WebView2.Installed
                ? $"v{s.WebView2.Version} · {s.WebView2.Dependents.Count} dependent {(s.WebView2.Dependents.Count == 1 ? "app" : "apps")}"
                : "Windows components guarded";

            KpiLeftoversVal.Text = $"{s.Leftovers.Count} {(s.Leftovers.Count == 1 ? "item" : "items")}";
            KpiLeftoversSub.Text = $"{Format.Bytes(s.LeftoverBytes)} · Backed up before cleanup";

            Step1SummaryBody.Text = installed.Count == 0
                ? $"System scan complete ({s.Leftovers.Count} leftover candidates found). WebView2 Runtime and Windows components are protected."
                : $"Detected {installed.Count} removable Edge installation(s) and {s.Leftovers.Count} leftover item(s). Click Next → to review components.";

            UpdateEdgeRemovedNotice(animate: false);

            // Step 2 Review & Protected Tiles
            ReviewInstallsGrid.ItemsSource = s.Installations;
            ReviewCountText.Text = $"{installed.Count} installed · {s.Installations.Count} checked";
            ReviewLeftoverNote.Text = $"Leftover candidates found: {s.Leftovers.Count} item(s) ({Format.Bytes(s.LeftoverBytes)}).";

            ProtWebView2Title.Text = s.WebView2.Installed ? $"{s.WebView2.StatusText} (v{s.WebView2.Version})" : s.WebView2.StatusText;
            ProtWebView2Sub.Text = $"{s.WebView2.Dependents.Count} dependent app(s) preserved";
            ProtEdgeUpdateTitle.Text = s.EdgeUpdate.Installed ? $"v{s.EdgeUpdate.Version} · Active" : "Not Installed";
            ProtEdgeUpdateSub.Text = s.EdgeUpdate.Installed ? "Preserved for WebView2 updates" : "Shared updater not present";
            ProtWindowsTitle.Text = $"{s.ProtectedComponents.Count} Guarded Features";
            ProtWindowsSub.Text = string.Join(", ", s.ProtectedComponents.Select(c => c.Name));

            // Step 3 Channel Badges
            UpdateChannelBadge(ChStableBadge, s.Installations, EdgeChannel.Stable);
            UpdateChannelBadge(ChBetaBadge, s.Installations, EdgeChannel.Beta);
            UpdateChannelBadge(ChDevBadge, s.Installations, EdgeChannel.Dev);
            UpdateChannelBadge(ChCanaryBadge, s.Installations, EdgeChannel.Canary);

            if (_step == 4) RunSafetyEvaluation();
        }

        private static void UpdateChannelBadge(TextBlock target, List<EdgeInstallation> installs, EdgeChannel channel)
        {
            var hit = installs.FirstOrDefault(i => i.Channel == channel && i.IsInstalled);
            if (hit != null)
            {
                target.Text = $"Installed · v{hit.Version}";
                target.SetResourceReference(TextBlock.ForegroundProperty, "BrandBrush");
            }
            else
            {
                target.Text = "Not installed";
                target.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            }
        }

        private FrameworkElement GetStepPanel(int step) => step switch
        {
            1 => PanelStep1,
            2 => PanelStep2,
            3 => PanelStep3,
            4 => PanelStep4,
            5 => PanelStep5,
            6 => PanelStep6,
            7 => PanelStep7,
            _ => PanelStep1
        };

        private void SetStep(int step, bool animate = true)
        {
            _previousStep = _step;
            _step = step;
            if (step <= 4 && step > _maxReachedStep) _maxReachedStep = step;
            if (step == 1 && _previousStep == 7) _maxReachedStep = 1;

            PanelStep1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep4.Visibility = step == 4 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep5.Visibility = step == 5 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep6.Visibility = step == 6 ? Visibility.Visible : Visibility.Collapsed;
            PanelStep7.Visibility = step == 7 ? Visibility.Visible : Visibility.Collapsed;

            string[] names = {
                "Step 1 of 7 — System Scan",
                "Step 2 of 7 — Component Review",
                "Step 3 of 7 — Removal Configuration",
                "Step 4 of 7 — Safety Verification",
                "Step 5 of 7 — Removal Process",
                "Step 6 of 7 — Post-Removal Verification",
                "Step 7 of 7 — Final Report"
            };
            StepSubtitle.Text = names[step - 1];
            StepPillText.Text = $"Step {step} / 7";

            TextBlock[] headers = { St1, St2, St3, St4, St5, St6, St7 };
            Border[] nodes = { Node1, Node2, Node3, Node4, Node5, Node6, Node7 };
            TextBlock[] nodeTexts = { Node1Text, Node2Text, Node3Text, Node4Text, Node5Text, Node6Text, Node7Text };
            Ellipse[] halos = { Halo1, Halo2, Halo3, Halo4, Halo5, Halo6, Halo7 };
            StackPanel[] stepBtns = { StepBtn1, StepBtn2, StepBtn3, StepBtn4, StepBtn5, StepBtn6, StepBtn7 };

            for (int i = 0; i < headers.Length; i++)
            {
                bool active = (i + 1 == step);
                bool done = (i + 1 < step);
                bool canClick = _step <= 4 && (i + 1) <= _maxReachedStep && (i + 1) != _step && (i + 1) <= 4;

                stepBtns[i].Cursor = canClick ? Cursors.Hand : Cursors.Arrow;
                headers[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                headers[i].SetResourceReference(TextBlock.ForegroundProperty,
                    active ? "TextPrimaryBrush" : done ? "GoodBrush" : "TextMutedBrush");

                nodeTexts[i].Text = done ? "✓" : (i + 1).ToString();
                nodes[i].SetResourceReference(Border.BackgroundProperty,
                    active ? "BrandSurfaceBrush" : done ? "GoodSurfaceBrush" : "SubtleSurfaceBrush");
                nodes[i].SetResourceReference(Border.BorderBrushProperty,
                    active ? "BrandBrush" : done ? "GoodBrush" : "BorderBrushSubtle");
                nodeTexts[i].SetResourceReference(TextBlock.ForegroundProperty,
                    active ? "BrandBrush" : done ? "GoodBrush" : "TextMutedBrush");

                halos[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                UiAnimations.SetPulse(halos[i], active && animate, 0.25, 0.72, 1.14, 1150);

                if (animate && (active || (done && i + 1 == _previousStep)))
                    UiAnimations.PopScale(nodes[i], 0.86, 220);
            }

            // Smooth stepper connector rail fill
            double progressRatio = (step - 1) / 6.0;
            UiAnimations.AnimateScaleX(RailFill, progressRatio, animate ? 340 : 0);

            BtnBack.Visibility = (step > 1 && step != 5 && step != 6 && step != 7) ? Visibility.Visible : Visibility.Collapsed;
            BtnNext.Visibility = (step != 5) ? Visibility.Visible : Visibility.Collapsed;
            BtnNext.Content = step switch
            {
                4 => "Start Edge Removal",
                7 => "Finish (Dashboard)",
                _ => "Next →"
            };
            BtnNext.SetResourceReference(StyleProperty, step == 4 ? "DangerButtonStyle" : "PrimaryButtonStyle");
            FooterHintText.Visibility = step <= 4 && _maxReachedStep > 1 ? Visibility.Visible : Visibility.Collapsed;

            if (step == 4) RunSafetyEvaluation();

            if (animate)
            {
                double slideX = step >= _previousStep ? 28 : -28;
                UiAnimations.SlideFadeIn(GetStepPanel(step), slideX, 0, 250);

                if (step == 1)
                    UiAnimations.StaggerReveal(new FrameworkElement[] { Step1TileOs, Step1TileChannels, Step1TileWebView2, Step1TileLeftovers }, 45, 10, 220);
                else if (step == 7)
                    UiAnimations.StaggerReveal(new FrameworkElement[] { KpiFinalSucceeded, KpiFinalSkipped, KpiFinalFailed, KpiFinalFreed }, 55, 14, 240);
            }
        }

        private void StepNode_Click(object sender, MouseButtonEventArgs e)
        {
            if (_step > 4 || _state.IsBusy) return;
            if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int target))
            {
                if (target < 1 || target > 4 || target == _step || target > _maxReachedStep) return;
                SetStep(target);
            }
        }

        private RemovalOptions BuildOptions()
        {
            var opts = new RemovalOptions
            {
                StopProcesses = ChkStopProcesses.IsChecked == true,
                CreateRestorePoint = ChkRestorePoint.IsChecked == true,
                CleanLeftoversAfter = ChkCleanLeftovers.IsChecked == true,
                BlockReinstall = ChkBlockReinstall.IsChecked == true,
                CleanupMode = RadWizSafe.IsChecked == true ? CleanupMode.Safe : RadWizAdv.IsChecked == true ? CleanupMode.Advanced : CleanupMode.Custom
            };
            if (ChkStable.IsChecked == true) opts.Channels.Add(EdgeChannel.Stable);
            if (ChkBeta.IsChecked == true) opts.Channels.Add(EdgeChannel.Beta);
            if (ChkDev.IsChecked == true) opts.Channels.Add(EdgeChannel.Dev);
            if (ChkCanary.IsChecked == true) opts.Channels.Add(EdgeChannel.Canary);

            if (CatInstall.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.InstallRemnants);
            if (CatCache.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.Cache);
            if (CatLogs.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.Logs);
            if (CatCrash.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.CrashReports);
            if (CatShortcuts.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.Shortcuts);
            if (CatStartup.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.StartupEntries);
            if (CatTasks.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.ScheduledTasks);
            if (CatRegistry.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.Registry);
            if (CatUserData.IsChecked == true) opts.CleanupCategories.Add(CleanupCategory.UserData);
            return opts;
        }

        private void RunSafetyEvaluation()
        {
            var opts = BuildOptions();
            _safetyChecks = EdgeRemovalEngine.EvaluateSafety(_state.Scan, opts);
            SafetyChecksGrid.ItemsSource = _safetyChecks;

            int passed = _safetyChecks.Count(c => c.Passed);
            int total = _safetyChecks.Count;
            bool blocked = _safetyChecks.Any(c => c.Blocking);
            bool needAdmin = _safetyChecks.Any(c => c.Name == "Administrator Privileges" && !c.Passed);

            WizardElevateBtn.Visibility = needAdmin ? Visibility.Visible : Visibility.Collapsed;
            UiAnimations.SetPulse(WizardElevateBtn, needAdmin, 0.72, 1.0, 1.03, 950);

            SafetySummaryText.Text = $"{passed} / {total} Checks Passed";
            string tone = blocked ? "Critical" : passed < total ? "Warning" : "Good";
            SafetySummaryPill.SetResourceReference(Border.BackgroundProperty, $"{tone}SurfaceBrush");
            SafetySummaryPill.SetResourceReference(Border.BorderBrushProperty, $"{tone}BorderBrush");
            SafetySummaryText.SetResourceReference(TextBlock.ForegroundProperty, $"{tone}Brush");

            SafetyBanner.SetResourceReference(StyleProperty, blocked ? "CalloutWarningStyle" : passed < total ? "CalloutWarningStyle" : "CalloutGoodStyle");
            SafetyBannerGlyph.Text = blocked || passed < total ? "\uE7BA" : "\uE73E";
            SafetyBannerGlyph.SetResourceReference(TextBlock.ForegroundProperty, $"{tone}Brush");
            SafetyBannerText.Text = blocked
                ? "Blocking checks failed. Review the items marked Blocked below before starting removal."
                : passed < total
                    ? "Non-blocking warnings detected. Review details below before confirming."
                    : "All pre-flight safety checks passed. WebView2 Runtime and Windows components are verified protected.";
        }

        private async void WizardScan_Click(object sender, RoutedEventArgs e)
        {
            await _state.RunScanAsync();
            RefreshFromState();
        }

        private void ChannelCard_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            UiAnimations.PopScale(sender as FrameworkElement, 0.96, 170);
        }

        private void LeftoverToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || WizardCleanupOpts == null) return;
            bool enabled = ChkCleanLeftovers.IsChecked == true;
            WizardCleanupOpts.IsEnabled = enabled;
            WizardCleanupOpts.Opacity = enabled ? 1.0 : 0.45;
        }

        private void WizMode_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || WizCustomCats == null) return;
            UiAnimations.PopScale(sender as FrameworkElement, 0.97, 170);
            UiAnimations.RevealSection(WizCustomCats, RadWizCustom.IsChecked == true, -6);
        }

        private void RecheckSafety_Click(object sender, RoutedEventArgs e)
        {
            RunSafetyEvaluation();
            UiAnimations.PopScale(SafetySummaryPill, 0.90, 200);
        }

        private void WizardElevate_Click(object sender, RoutedEventArgs e)
        {
            if (Elevation.RelaunchElevated()) Application.Current.Shutdown();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_step > 1) SetStep(_step - 1);
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_step == 1)
            {
                if (_state.Scan == null) await _state.RunScanAsync();
                RefreshFromState();
                SetStep(2);
            }
            else if (_step == 2)
            {
                SetStep(3);
            }
            else if (_step == 3)
            {
                var opts = BuildOptions();
                if (opts.Channels.Count == 0 && !opts.CleanLeftoversAfter)
                {
                    MessageBox.Show("Select at least one Edge channel or enable leftover cleanup.", "Configuration Required", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                SetStep(4);
            }
            else if (_step == 4)
            {
                RunSafetyEvaluation();
                if (_safetyChecks.Any(c => c.Blocking))
                {
                    MessageBox.Show("One or more blocking safety checks failed. Resolve them (for example, restart as Administrator) before continuing.", "Safety Check Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (ChkConfirmRemoval.IsChecked != true)
                {
                    MessageBox.Show("Please check the confirmation box to proceed.", "Confirmation Required", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                await ExecuteRemovalAsync();
            }
            else if (_step == 6)
            {
                SetStep(7);
            }
            else if (_step == 7)
            {
                SetStep(1);
                _state.Navigate(NavPage.Dashboard);
            }
        }

        private async System.Threading.Tasks.Task ExecuteRemovalAsync()
        {
            SetStep(5);
            WizardLiveLog.Clear();
            WizardCancelBtn.IsEnabled = true;
            WizardOpPercent.Text = "0%";
            WizardOpProgress.Value = 0;

            UiAnimations.SetSpin(RemovalSpinnerRing, true, 900);
            UiAnimations.SetPulse(LiveLogDot, true, 0.2, 1.0, 1.25, 700);

            var opts = BuildOptions();
            var ct = _state.BeginWork("Removing Microsoft Edge safely…");

            try
            {
                var prog = new Progress<ProgressInfo>(p =>
                {
                    _state.ReportProgress(p);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UiAnimations.AnimateProgress(WizardOpProgress, p.Percent, 260);
                        WizardOpPercent.Text = $"{Math.Round(p.Percent):0}%";
                        WizardOpStatus.Text = p.Message;
                    }));
                });

                var (op, verification, postScan) = await EdgeRemovalEngine.RemoveAsync(_state.Scan, opts, prog, ct);
                _op = op;
                _verify = verification;
                _state.LastOperation = op;
                _state.LastVerification = verification;
                _state.Scan = postScan;
                _state.RefreshOperations();
                _state.EndWork($"Removal finished ({op.Summary})");

                VerifyGrid.ItemsSource = verification.Checks;
                int vPassed = verification.Checks.Count(c => c.Passed);
                bool allVerified = verification.AllPassed;
                VerifyBanner.SetResourceReference(StyleProperty, allVerified ? "CalloutGoodStyle" : "CalloutWarningStyle");
                VerifyBannerGlyph.Text = allVerified ? "\uE73E" : "\uE7BA";
                VerifyBannerGlyph.SetResourceReference(TextBlock.ForegroundProperty, allVerified ? "GoodBrush" : "WarningBrush");
                VerifyBannerTitle.Text = allVerified ? "Post-Removal Verification Passed" : "Post-Removal Verification Needs Attention";
                VerifyBannerTitle.SetResourceReference(TextBlock.ForegroundProperty, allVerified ? "GoodBrush" : "WarningBrush");
                VerifyBannerSub.Text = $"{vPassed} of {verification.Checks.Count} post-removal checks passed · WebView2 Runtime and Windows components verified.";

                FinalActionsGrid.ItemsSource = op.Actions;
                FinalSucceededVal.Text = op.Succeeded.ToString();
                FinalSkippedVal.Text = op.Skipped.ToString();
                FinalFailedVal.Text = op.Failed.ToString();
                FinalFailedVal.SetResourceReference(TextBlock.ForegroundProperty, op.Failed > 0 ? "CriticalBrush" : "GoodBrush");
                FinalFreedVal.Text = Format.Bytes(op.BytesFreed);
                FinalSummaryText.Text = $"Operation {op.Id} — {op.Status} · {op.Succeeded} succeeded, {op.Failed} failed, {op.Skipped} skipped/blocked · Space reclaimed: {Format.Bytes(op.BytesFreed)}";
                SetStep(6);
            }
            catch (Exception ex)
            {
                LoggingService.Error("Wizard removal error", ex);
                _state.EndWork("Removal error: " + ex.Message);
                MessageBox.Show("An error occurred: " + ex.Message, "Removal Error", MessageBoxButton.OK, MessageBoxImage.Error);
                SetStep(4);
            }
            finally
            {
                UiAnimations.SetSpin(RemovalSpinnerRing, false);
                UiAnimations.SetPulse(LiveLogDot, false);
            }
        }

        private void WizardCancel_Click(object sender, RoutedEventArgs e)
        {
            WizardCancelBtn.IsEnabled = false;
            _state.CancelWork();
        }

        private void ExportHtml_Click(object sender, RoutedEventArgs e) => Export("html", "HTML Report|*.html");
        private void ExportTxt_Click(object sender, RoutedEventArgs e) => Export("txt", "Text Report|*.txt");
        private void ExportJson_Click(object sender, RoutedEventArgs e) => Export("json", "JSON Report|*.json");

        private void Export(string ext, string filter)
        {
            var dlg = new SaveFileDialog { Filter = filter, FileName = $"BEdge_Report_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}" };
            if (dlg.ShowDialog() == true)
            {
                ReportGenerator.Export(dlg.FileName, ext, _state.Scan, _op, _verify);
                MessageBox.Show("Report exported to:\n" + dlg.FileName, "Report Exported", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OpenRecovery_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Recovery);
        private void GoLeftovers_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.Leftovers);
        private void GoIe_Click(object sender, RoutedEventArgs e) => _state.Navigate(NavPage.InternetExplorer);
    }
}
