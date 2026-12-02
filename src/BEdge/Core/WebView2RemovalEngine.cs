using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    /// <summary>
    /// Safely uninstalls Microsoft Edge Evergreen WebView2 Runtime when explicitly requested by the user.
    /// Uses ONLY Microsoft's official WebView2 setup.exe uninstaller, respects OS NoRemove=1 protections,
    /// audits dependent applications and running processes first, and never manually deletes runtime files.
    /// </summary>
    public static class WebView2RemovalEngine
    {
        public const string OfficialDownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

        public static (string exe, string args) ResolveUninstaller(WebView2Info wv, bool silent = true)
        {
            if (wv == null) return (null, null);

            string exe = KnownPaths.ExtractExe(wv.UninstallString);
            if (!string.IsNullOrEmpty(exe) && (!File.Exists(exe) || !Path.GetFileName(exe).Equals("setup.exe", StringComparison.OrdinalIgnoreCase)))
                exe = null;

            if (exe == null && !string.IsNullOrEmpty(wv.ApplicationDir))
            {
                var candidate = Path.Combine(wv.ApplicationDir, "Installer", "setup.exe");
                if (File.Exists(candidate)) exe = candidate;
            }

            if (exe == null) return (null, null);

            var args = "--uninstall --msedgewebview --verbose-logging";
            if (wv.Scope == InstallScope.System) args += " --system-level";
            if (silent) args += " --silent";
            return (exe, args);
        }

        public static List<SafetyCheck> EvaluateSafety(ScanResult scan, bool stopProcesses, bool createRestorePoint)
        {
            var checks = new List<SafetyCheck>();
            if (scan == null || scan.System == null)
            {
                checks.Add(new SafetyCheck { Name = "System Scan", Passed = false, Blocking = true, Detail = "No system scan has been completed yet." });
                return checks;
            }

            var wv = scan.WebView2 ?? WebView2ProtectionEngine.Detect();

            // 1. OS & architecture compatibility
            bool osOk = scan.System.IsSupportedOS && scan.System.IsSupportedArchitecture;
            checks.Add(new SafetyCheck
            {
                Name = "Windows Compatibility",
                Passed = osOk,
                Blocking = !osOk,
                Detail = osOk ? scan.System.Summary : $"Unsupported platform: {scan.System.Summary}. Requires Windows 10 or Windows 11 (x64 or x86)."
            });

            // 2. Administrator privileges
            bool needsAdmin = (wv.Installed && wv.Scope == InstallScope.System) || createRestorePoint;
            bool adminOk = !needsAdmin || scan.System.IsAdministrator;
            checks.Add(new SafetyCheck
            {
                Name = "Administrator Privileges",
                Passed = adminOk,
                Blocking = !adminOk,
                Detail = adminOk
                    ? (scan.System.IsAdministrator ? "Running with administrator privileges." : "Per-user runtime (standard user elevation is sufficient).")
                    : "System-level WebView2 Runtime removal or System Restore creation requires administrator privileges."
            });

            // 3. WebView2 installation state, OS NoRemove protection & official setup.exe
            if (!wv.Installed)
            {
                checks.Add(new SafetyCheck
                {
                    Name = "WebView2 Runtime Target",
                    Passed = false,
                    Blocking = true,
                    Detail = "Evergreen WebView2 Runtime is not currently installed on this PC."
                });
            }
            else if (wv.NoRemove)
            {
                checks.Add(new SafetyCheck
                {
                    Name = "WebView2 Runtime Target",
                    Passed = false,
                    Blocking = true,
                    Detail = $"Windows marks WebView2 Runtime v{wv.Version} as OS-protected (NoRemove=1). BEdge respects servicing protections and will not bypass NoRemove or manually delete runtime files."
                });
            }
            else
            {
                var (exe, _) = ResolveUninstaller(wv);
                checks.Add(new SafetyCheck
                {
                    Name = "WebView2 Runtime Target",
                    Passed = exe != null,
                    Blocking = exe == null,
                    Detail = exe != null
                        ? $"Version {wv.Version} ({wv.Scope}, {wv.SizeText}) — official uninstaller verified at {exe}."
                        : $"Version {wv.Version} ({wv.Scope}) — could not locate official setup.exe uninstaller."
                });
            }

            // 4. Dependent applications impact (non-blocking advisory)
            int depCount = wv.Dependents?.Count ?? 0;
            if (depCount > 0)
            {
                var preview = string.Join(", ", wv.Dependents.Take(4).Select(d => d.Name));
                if (depCount > 4) preview += $", and {depCount - 4} more";
                checks.Add(new SafetyCheck
                {
                    Name = "Dependent Apps Advisory",
                    Passed = false,
                    Blocking = false,
                    Detail = $"{depCount} detected app(s) use WebView2 ({preview}). They may lose embedded web views until WebView2 is reinstalled."
                });
            }
            else
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Dependent Apps Advisory",
                    Passed = true,
                    Blocking = false,
                    Detail = "No running or registered WebView2-dependent applications were detected."
                });
            }

            // 5. Active msedgewebview2.exe processes
            var activeWvProcs = scan.Processes
                .Where(p => p.Category == ComponentCategory.WebView2)
                .ToList();
            checks.Add(new SafetyCheck
            {
                Name = "Running WebView2 Processes",
                Passed = activeWvProcs.Count == 0 || stopProcesses,
                Blocking = activeWvProcs.Count > 0 && !stopProcesses,
                Detail = activeWvProcs.Count == 0
                    ? "No active msedgewebview2.exe runtime processes detected."
                    : stopProcesses
                        ? $"{activeWvProcs.Count} msedgewebview2.exe process(es) will be closed gracefully before uninstalling."
                        : $"{activeWvProcs.Count} msedgewebview2.exe process(es) running and process closing is unchecked."
            });

            // 6. Backup & reinstall guidance storage
            bool opWrite = false;
            try
            {
                var probe = Path.Combine(KnownPaths.OperationsDir, ".wv_probe");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                opWrite = true;
            }
            catch { }

            checks.Add(new SafetyCheck
            {
                Name = "Logging & Restore Readiness",
                Passed = opWrite,
                Blocking = !opWrite,
                Detail = opWrite
                    ? $"Operation logs saved to {KnownPaths.OperationsDir}. Reinstall anytime from Microsoft ({OfficialDownloadUrl})."
                    : $"Cannot write to operations directory {KnownPaths.OperationsDir}."
            });

            return checks;
        }

        public static async Task<(OperationRecord Operation, VerificationResult Verification, ScanResult PostScan)> UninstallAsync(
            ScanResult scan,
            bool stopProcesses,
            bool createRestorePoint,
            bool silent,
            IProgress<ProgressInfo> progress,
            CancellationToken ct)
        {
            var op = BackupManager.CreateOperation("WebView2Removal", scan?.System);
            var checks = EvaluateSafety(scan, stopProcesses, createRestorePoint);
            if (checks.Any(c => c.Blocking))
            {
                var blockers = string.Join("; ", checks.Where(c => c.Blocking).Select(c => c.Detail));
                op.Actions.Add(new OperationAction
                {
                    Type = ActionType.RunUninstaller,
                    Target = "Microsoft Edge WebView2 Runtime",
                    Status = ActionStatus.Blocked,
                    Message = blockers,
                    RequiresManualRepair = true
                });
                BackupManager.CompleteOperation(op, "Blocked by safety check");
                return (op, new VerificationResult { Checks = checks }, scan);
            }

            try
            {
                if (createRestorePoint && scan.System.IsAdministrator)
                {
                    progress?.Report(new ProgressInfo(10, "Creating Windows System Restore point…"));
                    await Task.Run(() => op.Actions.Add(BackupManager.CreateRestorePoint("BEdge before WebView2 Runtime removal", op)), ct);
                }

                if (stopProcesses)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new ProgressInfo(28, "Closing active msedgewebview2.exe processes gracefully…"));
                    StopWebView2Processes(scan.Processes.Where(p => p.Category == ComponentCategory.WebView2).ToList(), op);
                }

                ct.ThrowIfCancellationRequested();
                var wv = scan.WebView2 ?? WebView2ProtectionEngine.Detect(ct);
                var (exe, args) = ResolveUninstaller(wv, silent: true);
                if (exe == null)
                {
                    op.Actions.Add(new OperationAction
                    {
                        Type = ActionType.RunUninstaller,
                        Target = "Microsoft Edge WebView2 Runtime",
                        Status = ActionStatus.Failed,
                        Message = "Could not locate official WebView2 setup.exe uninstaller.",
                        RequiresManualRepair = true
                    });
                    BackupManager.CompleteOperation(op, "Failed");
                }
                else
                {
                    progress?.Report(new ProgressInfo(52, "Running official Microsoft Edge WebView2 uninstaller…"));
                    LoggingService.Info($"Running WebView2 official uninstaller: \"{exe}\" {args}");
                    var res = await ProcessRunner.RunAsync(exe, args, TimeSpan.FromSeconds(180), ct);

                    bool ok = res.ExitCode == 0 || res.ExitCode == 3010;
                    if (res.ExitCode == 3010) op.RestartRequired = true;

                    op.Actions.Add(new OperationAction
                    {
                        Type = ActionType.RunUninstaller,
                        Target = $"Microsoft Edge WebView2 Runtime v{wv.Version}",
                        Status = ok ? ActionStatus.Succeeded : ActionStatus.Failed,
                        Bytes = ok ? wv.SizeBytes : 0,
                        RequiresManualRepair = true,
                        BackupPath = OfficialDownloadUrl,
                        Message = ok
                            ? $"Official setup.exe finished with exit code {res.ExitCode}. Reinstall anytime from {OfficialDownloadUrl}."
                            : $"Official setup.exe exited with code {res.ExitCode}. {res.Error ?? res.Output}"
                    });
                }

                progress?.Report(new ProgressInfo(82, "Verifying WebView2 state and Windows components…"));
                var postScan = await EdgeDetectionEngine.ScanAsync(null, ct);
                var verifyChecks = new List<SafetyCheck>
                {
                    new SafetyCheck
                    {
                        Name = "WebView2 Runtime Removed",
                        Passed = !postScan.WebView2.Installed,
                        Blocking = false,
                        Detail = !postScan.WebView2.Installed
                            ? "Evergreen WebView2 Runtime is no longer installed. Reinstall anytime from Microsoft."
                            : $"WebView2 Runtime is still detected ({postScan.WebView2.StatusText}). A restart or Windows servicing refresh may be pending."
                    },
                    new SafetyCheck
                    {
                        Name = "Protected Windows Components",
                        Passed = postScan.ProtectedComponents.All(c => c.Healthy),
                        Blocking = false,
                        Detail = $"{postScan.ProtectedComponents.Count(c => c.Healthy)} / {postScan.ProtectedComponents.Count} core Windows components verified healthy."
                    }
                };

                op.Notes.Add($"To reinstall WebView2 Runtime later, download the official Evergreen installer from {OfficialDownloadUrl}.");
                BackupManager.CompleteOperation(op, op.Failed > 0 ? "Completed with warnings" : "Completed");
                progress?.Report(new ProgressInfo(100, "WebView2 operation completed."));
                return (op, new VerificationResult { Checks = verifyChecks }, postScan);
            }
            catch (OperationCanceledException)
            {
                BackupManager.CompleteOperation(op, "Cancelled");
                throw;
            }
        }

        private static void StopWebView2Processes(List<EdgeProcessInfo> procs, OperationRecord op)
        {
            foreach (var pInfo in procs)
            {
                try
                {
                    var p = Process.GetProcessById(pInfo.Pid);
                    if (p.HasExited) continue;
                    p.CloseMainWindow();
                    if (!p.WaitForExit(1500))
                        p.Kill();
                    op.Actions.Add(new OperationAction
                    {
                        Type = ActionType.StopProcess,
                        Target = $"{pInfo.Name} (PID {pInfo.Pid})",
                        Status = ActionStatus.Succeeded,
                        Message = "Closed WebView2 runtime process gracefully."
                    });
                }
                catch (Exception ex)
                {
                    LoggingService.Debug($"Process {pInfo.Pid} already exited or skipped: {ex.Message}");
                }
            }
        }
    }
}
