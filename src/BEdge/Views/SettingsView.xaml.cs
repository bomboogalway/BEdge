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
            UpdateCurrentMetaText.Text = $"Running BEdge v{BackupManager.AppVersion} · {arch} {deploy} · SHA-256 verified updates";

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
                or nameof(AppState.HasDownloadedUpdate)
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
            _loading = false;
        }

        private void SyncUpdateUi()
        {
            bool busy = _state.IsCheckingUpdate || _state.IsUpdating;
            BtnUpdate.IsEnabled = !busy;
            BtnUpdate.Content = _state.IsUpdating
                ? "Downloading…"
                : (_state.IsCheckingUpdate ? "Checking…" : "Update");

            if (_state.IsUpdating)
            {
                SetStatusPill("Downloading", "WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush");
                UpdateStatusText.Text = _state.UpdateProgressMessage ?? "Downloading update…";
            }
            else if (_state.IsCheckingUpdate)
            {
                SetStatusPill("Checking…", "WarningSurfaceBrush", "WarningBorderBrush", "WarningBrush");
                UpdateStatusText.Text = _state.UpdateStatusSummary;
            }
            else if (_state.HasDownloadedUpdate)
            {
                var upd = _state.LatestUpdate;
                SetStatusPill($"v{upd.LatestVersion} Ready", "GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush");
                UpdateStatusText.Text = $"BEdge v{upd.LatestVersion} is downloaded and verified. Click Update to install.";
                ShowReleaseBanner(upd);
            }
            else if (_state.HasAvailableUpdate)
            {
                var upd = _state.LatestUpdate;
                SetStatusPill($"v{upd.LatestVersion} Available", "BrandSurfaceBrush", "BrandBorderBrush", "BrandBrush");
                UpdateStatusText.Text = _state.UpdateStatusSummary;
                ShowReleaseBanner(upd);
            }
            else
            {
                UpdateAvailableBanner.Visibility = Visibility.Collapsed;
                if (_state.LatestUpdate != null && string.IsNullOrEmpty(_state.LatestUpdate.Error))
                {
                    SetStatusPill("Up to Date", "GoodSurfaceBrush", "GoodBorderBrush", "GoodBrush");
                    UpdateStatusText.Text = _state.UpdateStatusSummary;
                }
                else
                {
                    SetStatusPill("Ready", "NeutralSurfaceBrush", "NeutralBorderBrush", "TextSecondaryBrush");
                    UpdateStatusText.Text = _state.UpdateStatusSummary == "Not checked this session."
                        ? "Click Update to check and download the latest version."
                        : _state.UpdateStatusSummary;
                }
            }

            UpdateDownloadProgressPanel.Visibility = _state.IsUpdating ? Visibility.Visible : Visibility.Collapsed;
            if (_state.IsUpdating)
            {
                UiAnimations.AnimateProgress(UpdateDownloadProgressBar, _state.UpdateProgressPercent, 180);
                UpdateDownloadProgressText.Text = _state.UpdateProgressMessage ?? "Downloading…";
            }
        }

        private void ShowReleaseBanner(UpdateCheckResult upd)
        {
            UpdateAvailableBanner.Visibility = Visibility.Visible;
            var kindLabel = KnownPaths.IsPortable ? "Portable Update" : "Installer Update";
            var sizeText = upd.PackageSizeBytes > 0 ? $" · {Format.Bytes(upd.PackageSizeBytes)}" : "";
            UpdateReleaseTitle.Text = $"BEdge v{upd.LatestVersion} ({kindLabel}{sizeText})";
            UpdateReleaseNotesText.Text = string.IsNullOrWhiteSpace(upd.ReleaseNotes)
                ? "Verified update package ready to download and install."
                : upd.ReleaseNotes.Trim();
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

            bool updateScheduleChanged = s.CheckForUpdates != (ChkAutoCheckUpdates.IsChecked == true);
            s.CheckForUpdates = ChkAutoCheckUpdates.IsChecked == true;
            s.EnableUpdateNotifications = ChkPushNotifications.IsChecked == true;
            s.Save();

            UiAnimations.Enabled = s.EnableAnimations;
            if (updateScheduleChanged)
                _state.RestartUpdateTimer();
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

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsCheckingUpdate || _state.IsUpdating) return;
            UiAnimations.PopScale(BtnUpdate, 0.94, 160);

            // Step 1: If already downloaded & verified, go straight to the install prompt.
            if (_state.HasDownloadedUpdate)
            {
                PromptAndInstall(_state.DownloadedUpdatePath, _state.LatestUpdate);
                return;
            }

            // Step 2: Check GitHub Releases (and live broadcasts).
            var check = await _state.CheckForUpdatesAsync(manual: true);
            _ = _state.CheckForBroadcastNotificationsAsync();

            if (!string.IsNullOrEmpty(check.Error))
            {
                MessageBox.Show(check.Error, "Update Check Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!check.UpdateAvailable)
            {
                MessageBox.Show($"You are already running the latest version of BEdge (v{check.CurrentVersion}).", "Up to Date", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Step 3: Download & SHA-256 verify the update package.
            var dl = await _state.DownloadUpdateAsync(check);
            if (!dl.Success)
            {
                MessageBox.Show(dl.Message, "Update Download Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Step 4: Ask the user before installing.
            PromptAndInstall(dl.LocalPath, dl.Update);
        }

        private void PromptAndInstall(string localPath, UpdateCheckResult update)
        {
            var ver = update?.LatestVersion ?? "latest";
            var notes = string.IsNullOrWhiteSpace(update?.ReleaseNotes)
                ? ""
                : $"\n\nWhat's new:\n{update.ReleaseNotes.Trim()}";

            var answer = MessageBox.Show(
                $"BEdge v{ver} has finished downloading and passed SHA-256 verification.{notes}\n\nDo you want to install it now?\nBEdge will close briefly to apply the update and reopen automatically.",
                "Install BEdge Update",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes) return;

            var install = _state.InstallDownloadedUpdate(localPath, update, silentInstaller: true);
            if (!install.Success)
            {
                MessageBox.Show(install.Message, "Install Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
