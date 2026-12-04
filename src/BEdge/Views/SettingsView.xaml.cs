using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BEdge.Core;
using BEdge.Helpers;
using BEdge.ViewModels;

namespace BEdge.Views
{
    public partial class SettingsView : UserControl
    {
        private readonly AppState _state = AppState.Instance;
        private bool _loading = true;

        public SettingsView()
        {
            InitializeComponent();
            StorageModeText.Text = KnownPaths.IsPortable ? "Portable Mode" : "Installed Mode";
            DataPathText.Text = KnownPaths.DataRoot;
            var arch = Environment.Is64BitProcess ? "64-bit (x64)" : "32-bit (x86)";
            var deploy = KnownPaths.IsPortable ? "Portable" : "Installed";
            UpdateCurrentMetaText.Text = $"Running BEdge v{BackupManager.AppVersion} · {arch} {deploy} · Works fully offline";

            Loaded += (_, __) =>
            {
                LoadSettings();
                SyncUpdateUi();
            };
            IsVisibleChanged += (_, __) =>
            {
                if (IsVisible)
                {
                    LoadSettings();
                    SyncUpdateUi();
                }
            };

            _state.PropertyChanged += State_PropertyChanged;
        }

        public void PlayEntranceAnimation()
        {
            UiAnimations.StaggerReveal(new FrameworkElement[] { CardAppearance, CardScanning, CardSafety, CardUpdates }, 45, 10, 220);
        }

        private void State_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(AppState.IsCheckingUpdate)
                or nameof(AppState.IsUpdating)
                or nameof(AppState.LatestUpdate)
                or nameof(AppState.HasAvailableUpdate)
                or nameof(AppState.UpdateProgressPercent)
                or nameof(AppState.UpdateProgressMessage)
                or nameof(AppState.UpdateStatusSummary))
            {
                Dispatcher.BeginInvoke(new Action(SyncUpdateUi));
            }
        }

        private void LoadSettings()
        {
            _loading = true;
            var s = AppSettings.Current;
            ChkAnimations.IsChecked = s.EnableAnimations;
            ChkAutoScanStartup.IsChecked = s.AutoScanOnStartup;
            ChkAutoScanWizard.IsChecked = s.AutoScanOnWizardEnter;
            ChkQuarantine.IsChecked = s.QuarantineFiles;
            ChkSysRestore.IsChecked = s.CreateRestorePoint;
            bool adv = string.Equals(s.DefaultCleanupMode, "Advanced", StringComparison.OrdinalIgnoreCase);
            RadDefSafe.IsChecked = !adv;
            RadDefAdv.IsChecked = adv;

            ChkAutoCheckUpdates.IsChecked = s.CheckForUpdates;
            ChkPushNotifications.IsChecked = s.EnableUpdateNotifications;
            ChkRequireAuthenticode.IsChecked = s.RequireAuthenticodeSignature;

            RadInt1h.IsChecked = s.UpdateCheckIntervalHours == 1;
            RadInt24h.IsChecked = s.UpdateCheckIntervalHours == 24;
            RadInt168h.IsChecked = s.UpdateCheckIntervalHours == 168;
            if (s.UpdateCheckIntervalHours != 1 && s.UpdateCheckIntervalHours != 24 && s.UpdateCheckIntervalHours != 168)
                RadInt6h.IsChecked = true;

            ManifestUrlBox.Text = s.UpdateManifestUrl ?? UpdateManager.DefaultManifestUrl;
            _loading = false;
        }

        private void SyncUpdateUi()
        {
            BtnCheckUpdate.IsEnabled = !_state.IsCheckingUpdate && !_state.IsUpdating;
            BtnInstallUpdate.IsEnabled = !_state.IsCheckingUpdate && !_state.IsUpdating;

            if (_state.IsCheckingUpdate)
            {
                SetStatusPill("Checking…", "WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush");
                UpdateStatusText.Text = _state.UpdateStatusSummary;
            }
            else if (_state.HasAvailableUpdate)
            {
                var upd = _state.LatestUpdate;
                SetStatusPill($"v{upd.LatestVersion} Available", "BrandSurfaceBrush", "BrandBorderBrush", "BrandBrush");
                UpdateStatusText.Text = _state.UpdateStatusSummary;
                BtnInstallUpdate.Visibility = Visibility.Visible;
                BtnInstallUpdate.Content = _state.IsUpdating ? "Updating…" : $"Install v{upd.LatestVersion}";

                UpdateAvailableBanner.Visibility = Visibility.Visible;
                var kindLabel = KnownPaths.IsPortable ? "Portable Update" : "Installer Update";
                var sizeText = upd.PackageSizeBytes > 0 ? $" · {Format.Bytes(upd.PackageSizeBytes)}" : "";
                UpdateReleaseTitle.Text = $"BEdge v{upd.LatestVersion} ({kindLabel}{sizeText})";
                UpdateReleaseNotesText.Text = string.IsNullOrWhiteSpace(upd.ReleaseNotes)
                    ? "Verified update package ready for download."
                    : upd.ReleaseNotes.Trim();

                if (!string.IsNullOrWhiteSpace(upd.ReleaseUrl))
                {
                    BtnReleaseNotesLink.Tag = upd.ReleaseUrl;
                    BtnReleaseNotesLink.Visibility = Visibility.Visible;
                }
                else
                {
                    BtnReleaseNotesLink.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                UpdateAvailableBanner.Visibility = Visibility.Collapsed;

                if (_state.LatestUpdate != null && string.IsNullOrEmpty(_state.LatestUpdate.Error))
                {
                    SetStatusPill("Up to Date", "GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush");
                }
                else if (AppSettings.Current.LastUpdateCheck.HasValue && _state.UpdateStatusSummary == "Not checked this session.")
                {
                    SetStatusPill("Standby", "NeutralSurfaceBrush", "NeutralBorderBrush", "TextSecondaryBrush");
                    UpdateStatusText.Text = $"Last checked: {AppSettings.Current.LastUpdateCheck.Value:g}.";
                    return;
                }
                else
                {
                    SetStatusPill("Standby", "NeutralSurfaceBrush", "NeutralBorderBrush", "TextSecondaryBrush");
                }
                UpdateStatusText.Text = _state.UpdateStatusSummary;
            }

            UpdateDownloadProgressPanel.Visibility = _state.IsUpdating ? Visibility.Visible : Visibility.Collapsed;
            if (_state.IsUpdating)
            {
                UiAnimations.AnimateProgress(UpdateDownloadProgressBar, _state.UpdateProgressPercent, 180);
                UpdateDownloadProgressText.Text = _state.UpdateProgressMessage ?? "Working…";
            }
        }

        private void SetStatusPill(string text, string bgKey, string borderKey, string fgKey)
        {
            UpdateStatusPillText.Text = text;
            UpdateStatusPill.SetResourceReference(Border.BackgroundProperty, bgKey);
            UpdateStatusPill.SetResourceReference(Border.BorderBrushProperty, borderKey);
            UpdateStatusPillText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        }

        private void Opt_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var s = AppSettings.Current;
            s.EnableAnimations = ChkAnimations.IsChecked == true;
            s.AutoScanOnStartup = ChkAutoScanStartup.IsChecked == true;
            s.AutoScanOnWizardEnter = ChkAutoScanWizard.IsChecked == true;
            s.QuarantineFiles = ChkQuarantine.IsChecked == true;
            s.CreateRestorePoint = ChkSysRestore.IsChecked == true;
            s.DefaultCleanupMode = RadDefAdv.IsChecked == true ? "Advanced" : "Safe";

            bool updateScheduleChanged =
                s.CheckForUpdates != (ChkAutoCheckUpdates.IsChecked == true)
                || s.UpdateCheckIntervalHours != GetSelectedIntervalHours();

            s.CheckForUpdates = ChkAutoCheckUpdates.IsChecked == true;
            s.EnableUpdateNotifications = ChkPushNotifications.IsChecked == true;
            s.RequireAuthenticodeSignature = ChkRequireAuthenticode.IsChecked == true;
            s.UpdateCheckIntervalHours = GetSelectedIntervalHours();
            s.Save();

            UiAnimations.Enabled = s.EnableAnimations;
            if (updateScheduleChanged)
                _state.RestartUpdateTimer();
        }

        private int GetSelectedIntervalHours()
        {
            if (RadInt1h.IsChecked == true) return 1;
            if (RadInt24h.IsChecked == true) return 24;
            if (RadInt168h.IsChecked == true) return 168;
            return 6;
        }

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(KnownPaths.DataRoot);
                Process.Start(new ProcessStartInfo("explorer.exe", KnownPaths.DataRoot) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open data folder: " + ex.Message, "Open Folder Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Reset all BEdge settings back to defaults?", "Reset Settings", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            AppSettings.Current.ResetToDefaults();
            UiAnimations.Enabled = AppSettings.Current.EnableAnimations;
            LoadSettings();
            _state.RestartUpdateTimer();
            UiAnimations.PopScale(BtnResetDefaults, 0.92, 200);
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            AppSettings.Current.UpdateManifestUrl = string.IsNullOrWhiteSpace(ManifestUrlBox.Text)
                ? UpdateManager.DefaultManifestUrl
                : ManifestUrlBox.Text.Trim();
            AppSettings.Current.Save();

            await _state.CheckForUpdatesAsync(manual: true);
            await _state.CheckForBroadcastNotificationsAsync();
        }

        private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (!_state.HasAvailableUpdate) return;
            var res = await _state.DownloadAndApplyUpdateAsync(_state.LatestUpdate);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "BEdge Update Blocked", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void TestNotification_Click(object sender, RoutedEventArgs e)
        {
            UiAnimations.PopScale(BtnTestNotification, 0.93, 200);
            _state.TriggerTestNotification();
        }

        private void ResetManifestUrl_Click(object sender, RoutedEventArgs e)
        {
            ManifestUrlBox.Text = UpdateManager.DefaultManifestUrl;
            AppSettings.Current.UpdateManifestUrl = UpdateManager.DefaultManifestUrl;
            AppSettings.Current.Save();
            UiAnimations.PopScale(BtnResetManifestUrl, 0.93, 180);
        }

        private void OpenReleaseNotes_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { }
            }
        }
    }
}
