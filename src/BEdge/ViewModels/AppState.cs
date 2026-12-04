using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BEdge.Core;
using BEdge.Helpers;

namespace BEdge.ViewModels
{
    public enum NavPage
    {
        Dashboard,
        Wizard,
        InternetExplorer,
        Leftovers,
        Registry,
        Protection,
        Recovery,
        Reports,
        Settings,
        About
    }

    public sealed class AppState : ObservableObject
    {
        private ScanResult _scan;
        private bool _isBusy;
        private string _busyMessage = "Ready";
        private double _busyPercent;
        private OperationRecord _lastOperation;
        private VerificationResult _lastVerification;
        private CancellationTokenSource _cts;
        private NavPage _activePage = NavPage.Dashboard;

        private UpdateCheckResult _latestUpdate;
        private BroadcastNotification _latestBroadcast;
        private string _downloadedUpdatePath;
        private string _downloadedUpdateVersion;
        private bool _isCheckingUpdate;
        private bool _isCheckingBroadcast;
        private bool _isUpdating;
        private double _updateProgressPercent;
        private string _updateProgressMessage;
        private string _updateStatusSummary = "Not checked this session.";
        private DispatcherTimer _startupUpdateTimer;
        private DispatcherTimer _periodicUpdateTimer;
        private DispatcherTimer _startupBroadcastTimer;
        private DispatcherTimer _periodicBroadcastTimer;

        public static AppState Instance { get; } = new AppState();

        public ObservableCollection<LogEntry> Logs { get; } = new ObservableCollection<LogEntry>();
        public ObservableCollection<OperationRecord> Operations { get; } = new ObservableCollection<OperationRecord>();

        public event Action ScanCompleted;
        public event Action<NavPage> NavigationRequested;
        public event Action<UpdateCheckResult, bool> UpdateNotificationRequested;
        public event Action<BroadcastNotification> BroadcastNotificationRequested;

        public ScanResult Scan { get => _scan; set { if (Set(ref _scan, value)) OnPropertyChanged(nameof(HasScan)); } }
        public bool HasScan => _scan != null;
        public bool IsBusy { get => _isBusy; set => Set(ref _isBusy, value); }
        public string BusyMessage { get => _busyMessage; set => Set(ref _busyMessage, value); }
        public double BusyPercent { get => _busyPercent; set => Set(ref _busyPercent, value); }
        public OperationRecord LastOperation { get => _lastOperation; set => Set(ref _lastOperation, value); }
        public VerificationResult LastVerification { get => _lastVerification; set => Set(ref _lastVerification, value); }
        public NavPage ActivePage { get => _activePage; set => Set(ref _activePage, value); }

        public UpdateCheckResult LatestUpdate
        {
            get => _latestUpdate;
            set { if (Set(ref _latestUpdate, value)) OnPropertyChanged(nameof(HasAvailableUpdate)); }
        }
        public bool HasAvailableUpdate => _latestUpdate != null && _latestUpdate.UpdateAvailable;
        public BroadcastNotification LatestBroadcast
        {
            get => _latestBroadcast;
            set { if (Set(ref _latestBroadcast, value)) OnPropertyChanged(nameof(HasActiveBroadcast)); }
        }
        public bool HasActiveBroadcast => _latestBroadcast != null && _latestBroadcast.Active;
        public bool IsCheckingUpdate { get => _isCheckingUpdate; set => Set(ref _isCheckingUpdate, value); }
        public bool IsUpdating { get => _isUpdating; set => Set(ref _isUpdating, value); }
        public double UpdateProgressPercent { get => _updateProgressPercent; set => Set(ref _updateProgressPercent, value); }
        public string UpdateProgressMessage { get => _updateProgressMessage; set => Set(ref _updateProgressMessage, value); }
        public string UpdateStatusSummary { get => _updateStatusSummary; set => Set(ref _updateStatusSummary, value); }

        private AppState()
        {
            LoggingService.EntryWritten += entry =>
            {
                var disp = Application.Current?.Dispatcher;
                if (disp == null) return;
                disp.BeginInvoke(new Action(() =>
                {
                    Logs.Add(entry);
                    while (Logs.Count > 2000) Logs.RemoveAt(0);
                }));
            };
        }

        public void Navigate(NavPage page)
        {
            ActivePage = page;
            NavigationRequested?.Invoke(page);
        }

        public CancellationToken BeginWork(string message)
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            IsBusy = true;
            BusyPercent = 0;
            BusyMessage = message;
            return _cts.Token;
        }

        public void ReportProgress(ProgressInfo p)
        {
            var disp = Application.Current?.Dispatcher;
            if (disp == null) return;
            disp.BeginInvoke(new Action(() =>
            {
                BusyPercent = p.Percent;
                BusyMessage = p.Message;
            }));
        }

        public void EndWork(string message = "Ready")
        {
            IsBusy = false;
            BusyPercent = 0;
            BusyMessage = message;
        }

        public void CancelWork()
        {
            try { _cts?.Cancel(); } catch { }
            BusyMessage = "Cancelling safely…";
        }

        public async Task RunScanAsync()
        {
            if (IsBusy) return;
            var ct = BeginWork("Scanning system for Microsoft Edge, WebView2, and leftovers…");
            try
            {
                var result = await EdgeDetectionEngine.ScanAsync(new Progress<ProgressInfo>(ReportProgress), ct);
                Scan = result;
                AppSettings.Current.LastScan = result.Time;
                AppSettings.Current.LastScanSummary = $"{result.InstalledBrowsers.Count()} browser(s), {result.Leftovers.Count} leftover(s)";
                AppSettings.Current.Save();
                RefreshOperations();
                ScanCompleted?.Invoke();
                EndWork($"Last scan: {result.Time:HH:mm:ss} ({result.Duration.TotalSeconds:0.0}s)");
            }
            catch (OperationCanceledException)
            {
                LoggingService.Warn("System scan cancelled.");
                EndWork("Scan cancelled");
            }
            catch (Exception ex)
            {
                LoggingService.Error("Scan failed", ex);
                EndWork("Scan failed: " + ex.Message);
            }
        }

        public void RefreshOperations()
        {
            var ops = RecoveryManager.LoadOperations();
            Operations.Clear();
            foreach (var o in ops) Operations.Add(o);
        }

        public void StartUpdateMonitor()
        {
            var disp = Application.Current?.Dispatcher;
            if (disp == null) return;

            RestartUpdateTimer();
            StartBroadcastMonitor(disp);

            if (!AppSettings.Current.CheckForUpdates)
                return;

            _startupUpdateTimer?.Stop();
            _startupUpdateTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
            {
                Interval = TimeSpan.FromSeconds(2.5)
            };
            _startupUpdateTimer.Tick += async (_, __) =>
            {
                _startupUpdateTimer.Stop();
                if (AppSettings.Current.CheckForUpdates)
                    await CheckForUpdatesAsync(manual: false);
            };
            _startupUpdateTimer.Start();
        }

        private void StartBroadcastMonitor(Dispatcher disp)
        {
            _startupBroadcastTimer?.Stop();
            _startupBroadcastTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
            {
                Interval = TimeSpan.FromSeconds(4.0)
            };
            _startupBroadcastTimer.Tick += async (_, __) =>
            {
                _startupBroadcastTimer.Stop();
                if (AppSettings.Current.EnableUpdateNotifications)
                    await CheckForBroadcastNotificationsAsync();
            };
            _startupBroadcastTimer.Start();

            _periodicBroadcastTimer?.Stop();
            _periodicBroadcastTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
            {
                Interval = TimeSpan.FromMinutes(2)
            };
            _periodicBroadcastTimer.Tick += async (_, __) =>
            {
                if (AppSettings.Current.EnableUpdateNotifications)
                    await CheckForBroadcastNotificationsAsync();
            };
            _periodicBroadcastTimer.Start();
        }

        public void RestartUpdateTimer()
        {
            var disp = Application.Current?.Dispatcher;
            if (disp == null) return;

            _periodicUpdateTimer?.Stop();
            if (!AppSettings.Current.CheckForUpdates) return;

            int hours = Math.Max(1, AppSettings.Current.UpdateCheckIntervalHours);
            _periodicUpdateTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
            {
                Interval = TimeSpan.FromHours(hours)
            };
            _periodicUpdateTimer.Tick += async (_, __) =>
            {
                if (AppSettings.Current.CheckForUpdates && !IsUpdating)
                    await CheckForUpdatesAsync(manual: false);
            };
            _periodicUpdateTimer.Start();
        }

        public void StopUpdateMonitor()
        {
            _startupUpdateTimer?.Stop();
            _periodicUpdateTimer?.Stop();
            _startupBroadcastTimer?.Stop();
            _periodicBroadcastTimer?.Stop();
        }

        public async Task<BroadcastNotification> CheckForBroadcastNotificationsAsync(bool forceShow = false, CancellationToken ct = default)
        {
            if (_isCheckingBroadcast) return LatestBroadcast;
            _isCheckingBroadcast = true;
            try
            {
                var item = await BroadcastNotificationManager.CheckAsync(AppSettings.Current.BroadcastFeedUrl, ct);
                LatestBroadcast = item;
                if (item == null) return null;

                var seen = AppSettings.Current.SeenNotificationIds ?? (AppSettings.Current.SeenNotificationIds = new System.Collections.Generic.List<string>());
                bool alreadySeen = seen.Any(id => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase));

                if (forceShow || !alreadySeen)
                {
                    if (!alreadySeen)
                    {
                        seen.Add(item.Id);
                        while (seen.Count > 50) seen.RemoveAt(0);
                        AppSettings.Current.Save();
                    }

                    BroadcastNotificationRequested?.Invoke(item);
                    if (AppSettings.Current.EnableUpdateNotifications)
                        PushNotificationService.ShowUpdateNotification(item.Title, item.Message, item.IsWarningOrCritical);
                }
                return item;
            }
            catch
            {
                return null;
            }
            finally
            {
                _isCheckingBroadcast = false;
            }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool manual = false, CancellationToken ct = default)
        {
            if (IsCheckingUpdate) return LatestUpdate;
            IsCheckingUpdate = true;
            if (manual)
                UpdateStatusSummary = "Checking for signed BEdge updates…";

            try
            {
                var res = await UpdateManager.CheckForUpdatesAsync(AppSettings.Current.UpdateManifestUrl, ct);
                AppSettings.Current.LastUpdateCheck = res.CheckedAt;
                AppSettings.Current.Save();

                if (!string.IsNullOrEmpty(res.Error))
                {
                    if (manual)
                    {
                        UpdateStatusSummary = res.Error;
                    }
                    else
                    {
                        UpdateStatusSummary = $"Offline / unreachable (last checked {res.CheckedAt:HH:mm}).";
                    }
                    return res;
                }

                LatestUpdate = res;
                if (res.UpdateAvailable)
                {
                    var notes = string.IsNullOrWhiteSpace(res.ReleaseNotes) ? "" : " — " + res.ReleaseNotes.Trim();
                    UpdateStatusSummary = $"Update available: v{res.LatestVersion} (installed: v{res.CurrentVersion}){notes}";

                    bool skipped = string.Equals(res.LatestVersion, AppSettings.Current.SkippedUpdateVersion, StringComparison.OrdinalIgnoreCase);
                    if (manual || !skipped)
                    {
                        UpdateNotificationRequested?.Invoke(res, false);
                        if (AppSettings.Current.EnableUpdateNotifications)
                        {
                            var body = string.IsNullOrWhiteSpace(res.ReleaseNotes)
                                ? $"Click to download and install v{res.LatestVersion}."
                                : res.ReleaseNotes.Trim();
                            PushNotificationService.ShowUpdateNotification($"BEdge v{res.LatestVersion} Available", body);
                        }
                    }
                }
                else
                {
                    UpdateStatusSummary = $"You are running the latest version (v{res.CurrentVersion}). Checked {res.CheckedAt:HH:mm:ss}.";
                }

                return res;
            }
            catch (Exception ex)
            {
                LoggingService.Warn("Background update check error: " + ex.Message);
                if (manual) UpdateStatusSummary = "Update check failed: " + ex.Message;
                return new UpdateCheckResult { CurrentVersion = BackupManager.AppVersion, Error = ex.Message };
            }
            finally
            {
                IsCheckingUpdate = false;
            }
        }

        public bool HasDownloadedUpdate =>
            !string.IsNullOrWhiteSpace(_downloadedUpdatePath)
            && System.IO.File.Exists(_downloadedUpdatePath)
            && _latestUpdate != null
            && string.Equals(_downloadedUpdateVersion, _latestUpdate.LatestVersion, StringComparison.OrdinalIgnoreCase);
        public string DownloadedUpdatePath => _downloadedUpdatePath;

        public async Task<(bool Success, string LocalPath, UpdateCheckResult Update, string Message)> DownloadUpdateAsync(
            UpdateCheckResult update = null,
            CancellationToken ct = default)
        {
            var target = update ?? LatestUpdate;
            if (target == null || !target.UpdateAvailable)
                return (false, null, target, "No update is currently available.");
            if (IsUpdating)
                return (false, null, target, "An update download is already in progress.");

            // Reuse already-downloaded & verified package for this version if user chose "Install later"
            if (!string.IsNullOrWhiteSpace(_downloadedUpdatePath)
                && System.IO.File.Exists(_downloadedUpdatePath)
                && string.Equals(_downloadedUpdateVersion, target.LatestVersion, StringComparison.OrdinalIgnoreCase))
            {
                return (true, _downloadedUpdatePath, target, $"BEdge v{target.LatestVersion} is already downloaded and verified.");
            }

            IsUpdating = true;
            UpdateProgressPercent = 5;
            UpdateProgressMessage = $"Downloading BEdge v{target.LatestVersion}…";
            BusyMessage = UpdateProgressMessage;
            BusyPercent = 5;

            try
            {
                var progress = new Progress<ProgressInfo>(p =>
                {
                    var disp = Application.Current?.Dispatcher;
                    if (disp == null) return;
                    disp.BeginInvoke(new Action(() =>
                    {
                        UpdateProgressPercent = p.Percent;
                        UpdateProgressMessage = p.Message;
                        BusyPercent = p.Percent;
                        BusyMessage = p.Message;
                    }));
                });

                // Mandatory HTTPS + SHA-256 verification against the GitHub release manifest.
                var dl = await UpdateManager.DownloadAndVerifyAsync(target, progress, ct, requireAuthenticode: false);
                if (!dl.Ready)
                {
                    var err = string.IsNullOrWhiteSpace(dl.Error) ? "Verification failed." : dl.Error;
                    UpdateStatusSummary = "Update failed: " + err;
                    UpdateProgressMessage = UpdateStatusSummary;
                    LoggingService.Warn(UpdateStatusSummary);
                    return (false, null, target, UpdateStatusSummary);
                }

                _downloadedUpdatePath = dl.LocalPath;
                _downloadedUpdateVersion = target.LatestVersion;
                OnPropertyChanged(nameof(HasDownloadedUpdate));
                UpdateProgressPercent = 100;
                UpdateProgressMessage = $"BEdge v{target.LatestVersion} downloaded and verified — ready to install.";
                UpdateStatusSummary = UpdateProgressMessage;
                LoggingService.Success($"Downloaded and verified BEdge v{target.LatestVersion}: {dl.LocalPath}");
                return (true, dl.LocalPath, target, UpdateProgressMessage);
            }
            catch (Exception ex)
            {
                var msg = "Update download error: " + ex.Message;
                UpdateStatusSummary = msg;
                UpdateProgressMessage = msg;
                LoggingService.Error("Update download failed", ex);
                return (false, null, target, msg);
            }
            finally
            {
                IsUpdating = false;
                BusyPercent = 0;
                BusyMessage = "Ready";
            }
        }

        public (bool Success, string Message) InstallDownloadedUpdate(
            string verifiedPackagePath = null,
            UpdateCheckResult update = null,
            bool silentInstaller = true)
        {
            var path = verifiedPackagePath ?? _downloadedUpdatePath;
            var target = update ?? LatestUpdate;
            if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
                return (false, "Downloaded update file could not be found. Click Update to download it again.");

            UpdateStatusSummary = "Launching installer…";
            UpdateProgressMessage = "Launching installer…";

            var apply = UpdateManager.ApplyVerifiedUpdate(path, target, silentInstaller, requireAuthenticode: false);
            if (!apply.Launched)
            {
                var err = apply.Error ?? "Failed to launch update installer.";
                UpdateStatusSummary = err;
                UpdateProgressMessage = err;
                LoggingService.Error("Self-update launch failed: " + err);
                return (false, err);
            }

            UpdateProgressPercent = 100;
            UpdateProgressMessage = apply.Message;
            UpdateStatusSummary = apply.Message;

            if (apply.ShouldExitApp)
            {
                var disp = Application.Current?.Dispatcher;
                disp?.BeginInvoke(new Action(async () =>
                {
                    await Task.Delay(350);
                    PushNotificationService.Dispose();
                    Application.Current?.Shutdown();
                }));
            }

            return (true, apply.Message);
        }

        public async Task<(bool Success, string Message)> DownloadAndApplyUpdateAsync(
            UpdateCheckResult update = null,
            bool silentInstaller = true,
            CancellationToken ct = default)
        {
            var dl = await DownloadUpdateAsync(update, ct);
            if (!dl.Success) return (false, dl.Message);
            return InstallDownloadedUpdate(dl.LocalPath, dl.Update, silentInstaller);
        }

        public void SkipUpdateVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return;
            AppSettings.Current.SkippedUpdateVersion = version.Trim().TrimStart('v', 'V');
            AppSettings.Current.Save();
            UpdateStatusSummary = $"Skipped update notification for v{AppSettings.Current.SkippedUpdateVersion}.";
        }

        public void TriggerTestNotification()
        {
            string nextVer = "1.6.1";
            if (Version.TryParse(BackupManager.AppVersion, out var cur))
            {
                int patch = Math.Max(1, cur.Build + 1);
                nextVer = $"{cur.Major}.{cur.Minor}.{patch}";
            }

            var preview = new UpdateCheckResult
            {
                UpdateAvailable = true,
                CurrentVersion = BackupManager.AppVersion,
                LatestVersion = nextVer,
                ReleaseNotes = "Preview push notification — Windows Notification Center & in-app update banner are active.",
                CheckedAt = DateTime.Now
            };

            PushNotificationService.ShowUpdateNotification(
                $"BEdge v{preview.LatestVersion} Available (Preview)",
                preview.ReleaseNotes);
            UpdateNotificationRequested?.Invoke(preview, true);
        }
    }
}
