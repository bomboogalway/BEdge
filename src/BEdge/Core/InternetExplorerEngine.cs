using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    /// <summary>
    /// Detects and safely uninstalls Internet Explorer 11 using official Windows DISM servicing
    /// (Optional Feature disable or Feature-on-Demand capability removal), while protecting shared
    /// Windows rendering/networking DLLs (mshtml.dll, ieframe.dll, wininet.dll, urlmon.dll) and WebView2.
    /// </summary>
    public static class InternetExplorerEngine
    {
        public static string FeatureName => Environment.Is64BitOperatingSystem ? "Internet-Explorer-Optional-amd64" : "Internet-Explorer-Optional-x86";
        public const string CapabilityName = "Browser.InternetExplorer~~~~0.0.11.0";

        public static InternetExplorerInfo Detect(bool isAdmin, CancellationToken ct = default)
        {
            var info = new InternetExplorerInfo();

            const string ieKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Internet Explorer";
            info.Version = Reg.GetString(ieKey, "svcVersion") ?? Reg.GetString(ieKey, "Version") ?? "";

            var dir64 = Path.Combine(KnownPaths.ProgramFiles, "Internet Explorer");
            var dir32 = Path.Combine(KnownPaths.ProgramFilesX86, "Internet Explorer");
            info.ExePresent64 = File.Exists(Path.Combine(dir64, "iexplore.exe"));
            info.ExePresent32 = File.Exists(Path.Combine(dir32, "iexplore.exe"));

            long size = 0;
            if (Directory.Exists(dir64)) size += FsUtil.DirectorySize(dir64, ct);
            if (Directory.Exists(dir32)) size += FsUtil.DirectorySize(dir32, ct);
            info.SizeBytes = size;

            try
            {
                var procs = Process.GetProcessesByName("iexplore");
                info.RunningProcessCount = procs.Length;
                foreach (var p in procs) p.Dispose();
            }
            catch { }

            // 1. Query WMI Win32_OptionalFeature (fast, works without elevation)
            try
            {
                using var s = new ManagementObjectSearcher($"SELECT InstallState FROM Win32_OptionalFeature WHERE Name='{FeatureName}'");
                foreach (ManagementObject mo in s.Get())
                {
                    using (mo)
                    {
                        var st = Convert.ToInt32(mo["InstallState"]);
                        info.FeatureState = st switch
                        {
                            1 => "Enabled",
                            2 => "Disabled",
                            3 => "Absent",
                            _ => "Unknown"
                        };
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.Debug("Win32_OptionalFeature query failed: " + ex.Message);
            }

            // 2. Query DISM when elevated for authoritative feature + capability state
            if (isAdmin)
            {
                ct.ThrowIfCancellationRequested();
                var capRes = ProcessRunner.RunAsync(ProcessRunner.System32("dism.exe"), $"/Online /Get-CapabilityInfo /CapabilityName:{CapabilityName}", TimeSpan.FromSeconds(20), ct).GetAwaiter().GetResult();
                ct.ThrowIfCancellationRequested();
                var capState = ParseDismState(capRes.Output);
                if (!string.IsNullOrEmpty(capState)) info.CapabilityState = capState;

                if (info.FeatureState == "Unknown" || info.FeatureState == "Disabled" || info.FeatureState == "Enabled")
                {
                    // On some Windows builds, DISM reports "Disable Pending" whereas WMI still says Enabled.
                    var featRes = ProcessRunner.RunAsync(ProcessRunner.System32("dism.exe"), $"/Online /Get-FeatureInfo /FeatureName:{FeatureName}", TimeSpan.FromSeconds(20), ct).GetAwaiter().GetResult();
                    ct.ThrowIfCancellationRequested();
                    var featState = ParseDismState(featRes.Output);
                    if (!string.IsNullOrEmpty(featState)) info.FeatureState = featState;
                }
            }
            else
            {
                info.CapabilityState = "Requires administrator to query";
            }

            info.FeatureEnabled = string.Equals(info.FeatureState, "Enabled", StringComparison.OrdinalIgnoreCase);
            info.CapabilityInstalled = string.Equals(info.CapabilityState, "Installed", StringComparison.OrdinalIgnoreCase);
            info.RestartPending = (info.FeatureState?.IndexOf("Pending", StringComparison.OrdinalIgnoreCase) >= 0)
                               || (info.CapabilityState?.IndexOf("Pending", StringComparison.OrdinalIgnoreCase) >= 0);

            info.Detected = info.FeatureEnabled || info.CapabilityInstalled || info.ExePresent64 || info.ExePresent32;

            if (info.RestartPending)
            {
                info.StatusText = "Pending Restart (Removal Scheduled)";
                info.Notes.Add("A Windows restart is pending to finish applying Internet Explorer servicing changes.");
            }
            else if (info.FeatureEnabled)
            {
                info.StatusText = "Installed (Optional Feature)";
                info.Notes.Add("Internet Explorer 11 is enabled as a Windows Optional Feature. Disabling it via DISM safely removes iexplore.exe without breaking shared Windows DLLs.");
            }
            else if (info.CapabilityInstalled)
            {
                info.StatusText = "Capability Installed";
                info.Notes.Add("The Internet Explorer Feature-on-Demand capability is installed. Removing it fully removes the capability (note: this also disables Edge IE Mode).");
            }
            else if (info.ExePresent64 || info.ExePresent32)
            {
                info.StatusText = "Disabled / Partially Present";
                info.Notes.Add("Windows Optional Feature/Capability is disabled, though stub files remain (typical on Windows 11 or pending cleanup).");
            }
            else
            {
                info.StatusText = "Not Installed";
                info.Notes.Add("Internet Explorer 11 standalone browser is not installed/enabled on this system.");
            }

            info.Notes.Add("Shared Windows DLLs (mshtml.dll, ieframe.dll, wininet.dll, urlmon.dll) and WebView2 Runtime are always protected.");
            return info;
        }

        internal static string ParseDismState(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return null;
            var m = Regex.Match(output, @"^\s*State\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        public static List<SafetyCheck> EvaluateSafety(ScanResult scan, IeRemovalMethod method, bool stopProcesses, bool createRestorePoint)
        {
            var checks = new List<SafetyCheck>();
            if (scan == null || scan.System == null)
            {
                checks.Add(new SafetyCheck { Name = "System Scan", Passed = false, Blocking = true, Detail = "No system scan has been completed yet." });
                return checks;
            }

            // 1. OS compatibility
            bool osOk = scan.System.IsSupportedOS && scan.System.IsSupportedArchitecture;
            checks.Add(new SafetyCheck
            {
                Name = "Windows Compatibility",
                Passed = osOk,
                Blocking = !osOk,
                Detail = osOk ? scan.System.Summary : $"Unsupported platform: {scan.System.Summary}."
            });

            // 2. Administrator privileges (DISM requires elevation)
            checks.Add(new SafetyCheck
            {
                Name = "Administrator Privileges",
                Passed = scan.System.IsAdministrator,
                Blocking = !scan.System.IsAdministrator,
                Detail = scan.System.IsAdministrator
                    ? "Running with administrator privileges (required for Windows DISM servicing)."
                    : "DISM Optional Feature / Capability removal requires administrator privileges. Click 'Run as Administrator'."
            });

            // 3. IE availability & method match
            var ie = scan.InternetExplorer ?? new InternetExplorerInfo();
            if (ie.RestartPending)
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Internet Explorer Servicing State",
                    Passed = false,
                    Blocking = true,
                    Detail = $"A Windows restart is already pending ({ie.FeatureState} / {ie.CapabilityState}). Restart Windows before modifying Internet Explorer again."
                });
            }
            else if (method == IeRemovalMethod.DisableOptionalFeature)
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Internet Explorer Optional Feature",
                    Passed = ie.FeatureEnabled,
                    Blocking = !ie.FeatureEnabled,
                    Detail = ie.FeatureEnabled
                        ? $"Feature '{FeatureName}' is Enabled (IE {ie.Version}). Ready to disable safely via DISM."
                        : ie.CapabilityInstalled
                            ? $"Optional Feature is '{ie.FeatureState}', but Capability is Installed. Switch method to 'Uninstall Optional Capability' if you want to remove the capability."
                            : $"Optional Feature '{FeatureName}' is already {ie.FeatureState}."
                });
            }
            else
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Internet Explorer Capability",
                    Passed = ie.CapabilityInstalled,
                    Blocking = !ie.CapabilityInstalled,
                    Detail = ie.CapabilityInstalled
                        ? $"Capability '{CapabilityName}' is Installed (IE {ie.Version}). Ready to remove via DISM."
                        : ie.FeatureEnabled
                            ? $"Capability state is '{ie.CapabilityState}', while Optional Feature is Enabled. Switch method to 'Disable Optional Feature'."
                            : $"Capability '{CapabilityName}' is already {ie.CapabilityState}."
                });

                checks.Add(new SafetyCheck
                {
                    Name = "Edge IE Mode Advisory",
                    Passed = true,
                    Blocking = false,
                    Detail = "Removing the Internet Explorer capability also disables Microsoft Edge's built-in IE Mode. Re-adding it later may require Windows Update or Optional Features."
                });
            }

            // 4. Running iexplore.exe processes
            int running = ie.RunningProcessCount;
            checks.Add(new SafetyCheck
            {
                Name = "Running Internet Explorer Processes",
                Passed = running == 0 || stopProcesses,
                Blocking = running > 0 && !stopProcesses,
                Detail = running == 0
                    ? "No running iexplore.exe processes detected."
                    : stopProcesses
                        ? $"{running} iexplore.exe process(es) will be closed gracefully before DISM servicing."
                        : $"{running} iexplore.exe process(es) are running and 'Close running processes' is unchecked."
            });

            // 5. Shared Windows & WebView2 component protection
            checks.Add(new SafetyCheck
            {
                Name = "Shared Windows & WebView2 Protection",
                Passed = true,
                Blocking = false,
                Detail = "mshtml.dll, ieframe.dll, wininet.dll, urlmon.dll, and Evergreen WebView2 Runtime are protected and will not be deleted."
            });

            // 6. Backup storage
            bool backupOk = false;
            try
            {
                var probe = Path.Combine(KnownPaths.OperationsDir, ".ie_write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                backupOk = true;
            }
            catch { }

            checks.Add(new SafetyCheck
            {
                Name = "Operation Log & Recovery Storage",
                Passed = backupOk,
                Blocking = !backupOk,
                Detail = backupOk
                    ? $"Operation history and quarantined shortcuts will be stored in {KnownPaths.OperationsDir}."
                    : $"Cannot write to {KnownPaths.OperationsDir}."
            });

            return checks;
        }

        public static async Task<(OperationRecord Operation, VerificationResult Verification, ScanResult PostScan)> UninstallAsync(
            ScanResult initialScan,
            IeRemovalMethod method,
            bool stopProcesses,
            bool createRestorePoint,
            bool removeShortcuts,
            IProgress<ProgressInfo> progress = null,
            CancellationToken ct = default)
        {
            var sys = initialScan?.System ?? EdgeDetectionEngine.GetSystemInfo();
            var op = BackupManager.CreateOperation("Internet Explorer Removal", sys);
            var beforeComponents = initialScan?.ProtectedComponents ?? WindowsProtectionEngine.Snapshot(sys);
            var beforeWebView2 = initialScan?.WebView2 ?? WebView2ProtectionEngine.Detect();

            void Report(double pct, string msg)
            {
                progress?.Report(new ProgressInfo(pct, msg));
                LoggingService.Info(msg);
            }

            try
            {
                if (createRestorePoint && sys.IsAdministrator && !ct.IsCancellationRequested)
                {
                    Report(8, "Creating Windows System Restore point…");
                    await Task.Run(() => BackupManager.CreateRestorePoint("Before BEdge Internet Explorer Removal", op)).ConfigureAwait(false);
                }

                if (stopProcesses && !ct.IsCancellationRequested)
                {
                    Report(16, "Closing any running Internet Explorer processes…");
                    await StopIeProcessesAsync(op).ConfigureAwait(false);
                }

                if (!ct.IsCancellationRequested)
                {
                    bool isFeature = method == IeRemovalMethod.DisableOptionalFeature;
                    var action = new OperationAction
                    {
                        Type = isFeature ? ActionType.DisableWindowsFeature : ActionType.RemoveWindowsCapability,
                        Target = isFeature ? FeatureName : CapabilityName,
                        Category = "Windows Servicing"
                    };

                    string args = isFeature
                        ? $"/Online /Disable-Feature /FeatureName:{FeatureName} /NoRestart"
                        : $"/Online /Remove-Capability /CapabilityName:{CapabilityName} /NoRestart";

                    Report(30, isFeature
                        ? "Disabling Internet Explorer Optional Feature via DISM…"
                        : "Removing Internet Explorer Optional Capability via DISM…");
                    LoggingService.Info($"Executing: dism.exe {args}");

                    var res = await ProcessRunner.RunAsync(ProcessRunner.System32("dism.exe"), args, TimeSpan.FromMinutes(5), ct, capture: true).ConfigureAwait(false);
                    if (res.ExitCode == 0 || res.ExitCode == 3010)
                    {
                        action.Status = ActionStatus.Succeeded;
                        action.Restorable = true;
                        if (res.ExitCode == 3010)
                        {
                            op.RestartRequired = true;
                            action.Message = "DISM completed (exit code 3010). A Windows restart is required to finish removing Internet Explorer.";
                            LoggingService.Warn(action.Message);
                        }
                        else
                        {
                            action.Message = "DISM completed successfully (exit code 0).";
                            LoggingService.Success(action.Message);
                        }
                    }
                    else
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = $"DISM failed (exit code {res.ExitCode}): {FirstMeaningfulLine(res.Output) ?? res.Error}";
                        LoggingService.Error(action.Message);
                    }

                    op.Actions.Add(action);
                    BackupManager.SaveOperation(op);

                    if (removeShortcuts && action.Status == ActionStatus.Succeeded && !ct.IsCancellationRequested)
                    {
                        Report(75, "Quarantining obsolete Internet Explorer shortcuts…");
                        await QuarantineIeShortcutsAsync(op).ConfigureAwait(false);
                    }
                }

                Report(86, "Verifying shared Windows DLLs, WebView2, and Internet Explorer state…");
                var postScan = await EdgeDetectionEngine.ScanAsync(null, CancellationToken.None).ConfigureAwait(false);
                var verification = BuildVerification(method, beforeComponents, beforeWebView2, postScan);

                foreach (var check in verification.Checks)
                {
                    op.Actions.Add(new OperationAction
                    {
                        Type = ActionType.Verify,
                        Target = check.Name,
                        Status = check.Passed ? ActionStatus.Succeeded : ActionStatus.Failed,
                        Message = check.Detail,
                        Category = "Verification"
                    });
                }

                string status = ct.IsCancellationRequested
                    ? "Cancelled"
                    : op.Failed > 0 ? "Completed with errors" : op.RestartRequired ? "Restart Required" : "Completed";
                BackupManager.CompleteOperation(op, status);
                Report(100, op.RestartRequired
                    ? "Internet Explorer removal staged — restart Windows to complete."
                    : "Internet Explorer removal complete.");
                return (op, verification, postScan);
            }
            catch (Exception ex)
            {
                LoggingService.Error("Internet Explorer removal error", ex);
                op.Notes.Add("Error: " + ex.Message);
                var postScan = await EdgeDetectionEngine.ScanAsync(null, CancellationToken.None).ConfigureAwait(false);
                var verification = BuildVerification(method, beforeComponents, beforeWebView2, postScan);
                BackupManager.CompleteOperation(op, "Failed");
                return (op, verification, postScan);
            }
        }

        public static (bool Success, string Message, bool RestartRequired) Restore(ActionType type, string target)
        {
            string args = type switch
            {
                ActionType.DisableWindowsFeature => $"/Online /Enable-Feature /FeatureName:{target} /NoRestart",
                ActionType.RemoveWindowsCapability => $"/Online /Add-Capability /CapabilityName:{target} /NoRestart",
                _ => null
            };
            if (args == null) return (false, "Unsupported Internet Explorer restore action.", false);

            var res = ProcessRunner.Run(ProcessRunner.System32("dism.exe"), args, 300000);
            if (res.ExitCode == 0)
                return (true, $"Restored {target} via DISM (exit code 0).", false);
            if (res.ExitCode == 3010)
                return (true, $"Restored {target} via DISM (exit code 3010 — restart Windows to complete).", true);

            return (false, $"DISM restore failed (exit code {res.ExitCode}): {FirstMeaningfulLine(res.Output) ?? res.Error}", false);
        }

        private static async Task StopIeProcessesAsync(OperationRecord op)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName("iexplore"); } catch { return; }

            foreach (var p in procs)
            {
                using (p)
                {
                    var action = new OperationAction
                    {
                        Type = ActionType.StopProcess,
                        Target = $"iexplore.exe (PID {p.Id})",
                        Category = "Process"
                    };
                    try
                    {
                        if (!p.HasExited)
                        {
                            if (p.MainWindowHandle != IntPtr.Zero)
                            {
                                p.CloseMainWindow();
                                await Task.Run(() => p.WaitForExit(2500)).ConfigureAwait(false);
                            }
                            if (!p.HasExited)
                            {
                                p.Kill();
                                await Task.Run(() => p.WaitForExit(3000)).ConfigureAwait(false);
                            }
                        }
                        action.Status = ActionStatus.Succeeded;
                        action.Message = "Closed iexplore.exe process.";
                        LoggingService.Success(action.Target + " closed.");
                    }
                    catch (Exception ex)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = ex.Message;
                        LoggingService.Warn(action.Target + ": " + ex.Message);
                    }
                    op.Actions.Add(action);
                }
            }
            BackupManager.SaveOperation(op);
        }

        private static async Task QuarantineIeShortcutsAsync(OperationRecord op)
        {
            await Task.Run(() =>
            {
                dynamic shell;
                try { shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); }
                catch { return; }

                var ie64 = KnownPaths.Normalize(Path.Combine(KnownPaths.ProgramFiles, "Internet Explorer", "iexplore.exe"));
                var ie32 = KnownPaths.Normalize(Path.Combine(KnownPaths.ProgramFilesX86, "Internet Explorer", "iexplore.exe"));

                foreach (var root in WindowsProtectionEngine.ShortcutRoots())
                {
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                    IEnumerable<string> links;
                    try { links = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).Take(5000).ToList(); }
                    catch { continue; }

                    foreach (var lnk in links)
                    {
                        string target = null;
                        try { target = KnownPaths.Normalize((string)shell.CreateShortcut(lnk).TargetPath); } catch { }
                        if (!string.Equals(target, ie64, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(target, ie32, StringComparison.OrdinalIgnoreCase)) continue;

                        var reason = WindowsProtectionEngine.CheckPathDeletion(lnk);
                        if (reason != null) continue;

                        var q = BackupManager.QuarantineOrDelete(lnk, isDir: false, op);
                        op.Actions.Add(new OperationAction
                        {
                            Type = ActionType.DeleteFile,
                            Target = lnk,
                            BackupPath = q.QuarantinePath,
                            Restorable = q.QuarantinePath != null,
                            Bytes = q.Bytes,
                            Status = q.Failures.Count == 0 ? ActionStatus.Succeeded : ActionStatus.Failed,
                            Message = q.Failures.Count == 0 ? "Quarantined Internet Explorer shortcut" : q.Failures[0],
                            Category = "Shortcuts"
                        });
                    }
                }
                BackupManager.SaveOperation(op);
            }).ConfigureAwait(false);
        }

        private static VerificationResult BuildVerification(
            IeRemovalMethod method,
            List<ProtectedComponent> beforeComponents,
            WebView2Info beforeWebView2,
            ScanResult postScan)
        {
            var vr = new VerificationResult();
            var ie = postScan.InternetExplorer ?? new InternetExplorerInfo();

            bool ieRemovedOrPending = method == IeRemovalMethod.DisableOptionalFeature
                ? !ie.FeatureEnabled
                : !ie.CapabilityInstalled;

            vr.Checks.Add(new SafetyCheck
            {
                Name = "Internet Explorer Servicing Status",
                Passed = ieRemovedOrPending,
                Blocking = false,
                Detail = $"Status: {ie.StatusText} (Feature: {ie.FeatureState}, Capability: {ie.CapabilityState})"
            });

            foreach (var dll in new[] { "mshtml.dll", "ieframe.dll", "wininet.dll", "urlmon.dll" })
            {
                bool exists = File.Exists(Path.Combine(Environment.SystemDirectory, dll));
                vr.Checks.Add(new SafetyCheck
                {
                    Name = $"Shared System Library ({dll})",
                    Passed = exists,
                    Blocking = false,
                    Detail = exists ? $"Preserved and intact in {Environment.SystemDirectory}." : $"Missing from {Environment.SystemDirectory}!"
                });
            }

            vr.Checks.Add(WebView2ProtectionEngine.Verify(beforeWebView2));
            vr.Checks.AddRange(WindowsProtectionEngine.CompareSnapshots(beforeComponents, postScan.ProtectedComponents));
            return vr;
        }

        private static string FirstMeaningfulLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            return text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .LastOrDefault(l => !string.IsNullOrEmpty(l));
        }
    }
}
