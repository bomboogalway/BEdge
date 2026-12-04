using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace BEdge.Core
{
    /// <summary>
    /// Orchestrates safe Microsoft Edge uninstallation: pre-flight safety verification, process shutdown,
    /// execution of the supported Edge uninstaller, optional leftover cleanup, and post-removal verification.
    /// Never bypasses Windows servicing protections (NoRemove) and never removes WebView2 Runtime.
    /// </summary>
    public static class EdgeRemovalEngine
    {
        public static List<SafetyCheck> EvaluateSafety(ScanResult scan, RemovalOptions options)
        {
            var checks = new List<SafetyCheck>();
            if (scan == null || scan.System == null)
            {
                checks.Add(new SafetyCheck { Name = "System Scan", Passed = false, Blocking = true, Detail = "No system scan has been completed yet." });
                return checks;
            }
            options ??= new RemovalOptions();

            // 1. OS & architecture compatibility
            bool osOk = scan.System.IsSupportedOS && scan.System.IsSupportedArchitecture;
            checks.Add(new SafetyCheck
            {
                Name = "Windows Compatibility",
                Passed = osOk,
                Blocking = !osOk,
                Detail = osOk ? scan.System.Summary : $"Unsupported platform: {scan.System.Summary}. BEdge requires Windows 10 or Windows 11 (x64 or x86)."
            });

            var selectedInstalls = scan.Installations
                .Where(i => options.Channels.Contains(i.Channel) && i.FilesPresent)
                .ToList();

            // 2. Administrator privileges check
            bool needsAdmin = selectedInstalls.Any(i => i.Scope == InstallScope.System)
                              || options.BlockReinstall
                              || options.CreateRestorePoint
                              || (options.CleanLeftoversAfter && scan.Leftovers.Any(l =>
                                  l.Path.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
                                  || l.Kind == LeftoverKind.Service
                                  || l.Kind == LeftoverKind.ScheduledTask
                                  || KnownPaths.IsUnder(l.Path, KnownPaths.ProgramFilesX86)
                                  || KnownPaths.IsUnder(l.Path, KnownPaths.ProgramFiles)));

            if (needsAdmin && !scan.System.IsAdministrator)
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Administrator Privileges",
                    Passed = false,
                    Blocking = true,
                    Detail = "System-level Edge removal or machine-wide cleanup requires administrator privileges. Click 'Run as Administrator' to elevate."
                });
            }
            else
            {
                checks.Add(new SafetyCheck
                {
                    Name = "Administrator Privileges",
                    Passed = true,
                    Blocking = false,
                    Detail = scan.System.IsAdministrator ? "Running with administrator privileges." : "Standard user mode (per-user operations only)."
                });
            }

            // 3. Target installation status & Windows protection (NoRemove)
            if (selectedInstalls.Count == 0)
            {
                var partial = scan.Installations.Where(i => options.Channels.Contains(i.Channel) && i.IsPartial).ToList();
                checks.Add(new SafetyCheck
                {
                    Name = "Microsoft Edge Target",
                    Passed = partial.Count > 0 || options.CleanLeftoversAfter,
                    Blocking = partial.Count == 0 && !options.CleanLeftoversAfter,
                    Detail = partial.Count > 0
                        ? "Edge browser files are already removed; partial registration/leftovers can be cleaned."
                        : "No installed Edge browser was found for the selected channels."
                });
            }
            else
            {
                foreach (var inst in selectedInstalls)
                {
                    if (inst.NoRemove)
                    {
                        checks.Add(new SafetyCheck
                        {
                            Name = $"{inst.DisplayName} ({inst.ScopeText})",
                            Passed = false,
                            Blocking = false,
                            Detail = "Windows has marked this installation as protected (NoRemove=1). BEdge will skip forced removal of the browser binary rather than bypassing Windows servicing protections; leftover cleanup can still run."
                        });
                    }
                    else
                    {
                        var (exe, _) = ResolveUninstaller(inst);
                        checks.Add(new SafetyCheck
                        {
                            Name = $"{inst.DisplayName} ({inst.ScopeText})",
                            Passed = exe != null,
                            Blocking = exe == null,
                            Detail = exe != null
                                ? $"Version {inst.Version} ({inst.SizeText}) — supported uninstaller verified at {exe}."
                                : $"Version {inst.Version} — could not locate supported Edge setup.exe uninstaller in {inst.ApplicationDir}."
                        });
                    }
                }
            }

            // 4. Active browser processes
            var activeBrowserProcs = scan.Processes
                .Where(p => p.Category == ComponentCategory.BrowserSpecific && (!p.Channel.HasValue || options.Channels.Contains(p.Channel.Value)))
                .ToList();
            checks.Add(new SafetyCheck
            {
                Name = "Active Edge Browser Processes",
                Passed = activeBrowserProcs.Count == 0 || options.StopProcesses,
                Blocking = activeBrowserProcs.Count > 0 && !options.StopProcesses,
                Detail = activeBrowserProcs.Count == 0
                    ? "No active Edge browser processes are running."
                    : options.StopProcesses
                        ? $"{activeBrowserProcs.Count} browser process(es) will be closed gracefully before removal (WebView2 & EdgeUpdate left untouched)."
                        : $"{activeBrowserProcs.Count} browser process(es) are running and 'Stop Edge processes' is unchecked."
            });

            // 5. WebView2 protection status
            var wv = scan.WebView2 ?? WebView2ProtectionEngine.Detect();
            checks.Add(new SafetyCheck
            {
                Name = "WebView2 Runtime Protection",
                Passed = true,
                Blocking = false,
                Detail = wv.Installed
                    ? $"Protected: Evergreen WebView2 {wv.Version} and {wv.Dependents.Count} dependent app(s) will NOT be uninstalled or modified."
                    : "WebView2 Runtime is not currently installed; browser removal will not block future WebView2 installations."
            });

            // 6. Windows Component Protection
            checks.Add(new SafetyCheck
            {
                Name = "Windows Component Protection",
                Passed = true,
                Blocking = false,
                Detail = "Shell, Start Menu, Search, Windows Update, Security, Defender, Widgets, MSHTML, and microsoft-edge: protocol are protected."
            });

            // 7. Backup & recovery storage
            bool backupOk = false;
            try
            {
                var probe = Path.Combine(KnownPaths.OperationsDir, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                backupOk = true;
            }
            catch { }

            checks.Add(new SafetyCheck
            {
                Name = "Backup & Recovery Storage",
                Passed = backupOk,
                Blocking = !backupOk,
                Detail = backupOk
                    ? $"Operation logs, registry backups, and quarantine data will be stored in {KnownPaths.OperationsDir}."
                    : $"Cannot write to backup directory {KnownPaths.OperationsDir}."
            });

            return checks;
        }

        public static (string Exe, string Args) ResolveUninstaller(EdgeInstallation inst)
        {
            if (inst == null) return (null, null);

            if (!string.IsNullOrWhiteSpace(inst.UninstallString))
            {
                var (exe, args) = KnownPaths.SplitCommand(inst.UninstallString);
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe)
                    && !exe.ToLowerInvariant().Contains("edgewebview")
                    && (string.IsNullOrEmpty(inst.ApplicationDir) || KnownPaths.IsUnder(exe, inst.ApplicationDir)))
                {
                    if (args.IndexOf("--force-uninstall", StringComparison.OrdinalIgnoreCase) < 0)
                        args = (args + " --force-uninstall").Trim();
                    return (exe, args);
                }
            }

            if (!string.IsNullOrEmpty(inst.ApplicationDir) && Directory.Exists(inst.ApplicationDir))
            {
                string setup = null;
                if (!string.IsNullOrEmpty(inst.Version))
                {
                    var candidate = Path.Combine(inst.ApplicationDir, inst.Version, "Installer", "setup.exe");
                    if (File.Exists(candidate)) setup = candidate;
                }
                if (setup == null)
                {
                    setup = Directory.GetDirectories(inst.ApplicationDir)
                        .OrderByDescending(d => WebView2ProtectionEngine.ParseVersion(Path.GetFileName(d)))
                        .Select(d => Path.Combine(d, "Installer", "setup.exe"))
                        .FirstOrDefault(File.Exists);
                }
                if (setup != null)
                {
                    var channelFlag = inst.Channel switch
                    {
                        EdgeChannel.Beta => "--msedge-beta",
                        EdgeChannel.Dev => "--msedge-dev",
                        EdgeChannel.Canary => "--msedge-sxs",
                        _ => "--msedge"
                    };
                    var scopeFlag = inst.Scope == InstallScope.System ? " --system-level" : "";
                    return (setup, $"--uninstall {channelFlag}{scopeFlag} --verbose-logging --force-uninstall");
                }
            }

            return (null, null);
        }

        public static async Task<(OperationRecord Operation, VerificationResult Verification, ScanResult PostScan)> RemoveAsync(
            ScanResult initialScan,
            RemovalOptions options,
            IProgress<ProgressInfo> progress = null,
            CancellationToken ct = default)
        {
            options ??= new RemovalOptions();
            var sys = initialScan?.System ?? EdgeDetectionEngine.GetSystemInfo();
            var op = BackupManager.CreateOperation("Edge Removal", sys);
            var beforeComponents = initialScan?.ProtectedComponents ?? WindowsProtectionEngine.Snapshot(sys);
            var beforeWebView2 = initialScan?.WebView2 ?? WebView2ProtectionEngine.Detect();

            void Report(double pct, string msg)
            {
                progress?.Report(new ProgressInfo(pct, msg));
                LoggingService.Info(msg);
            }

            try
            {
                // Step 1: System Restore point
                if (options.CreateRestorePoint && sys.IsAdministrator && !ct.IsCancellationRequested)
                {
                    Report(5, "Creating Windows System Restore point…");
                    await Task.Run(() => BackupManager.CreateRestorePoint("Before BEdge Microsoft Edge Removal", op)).ConfigureAwait(false);
                }

                // Step 2: Gracefully stop active browser-specific processes only
                if (options.StopProcesses && !ct.IsCancellationRequested)
                {
                    Report(12, "Closing active Microsoft Edge browser processes…");
                    await StopBrowserProcessesAsync(options.Channels, op, ct).ConfigureAwait(false);
                }

                // Step 3: Execute supported uninstaller for selected installations
                var targets = (initialScan?.Installations ?? EdgeDetectionEngine.DetectInstallations())
                    .Where(i => options.Channels.Contains(i.Channel) && i.FilesPresent)
                    .ToList();

                if (targets.Count == 0)
                {
                    LoggingService.Info("No active Edge browser installations selected or present to uninstall.");
                }

                for (int idx = 0; idx < targets.Count; idx++)
                {
                    var inst = targets[idx];
                    double stepPct = 20 + (30.0 * idx / Math.Max(1, targets.Count));

                    if (ct.IsCancellationRequested)
                    {
                        op.Actions.Add(new OperationAction
                        {
                            Type = ActionType.RunUninstaller,
                            Target = inst.DisplayName + " (" + inst.ScopeText + ")",
                            Status = ActionStatus.Skipped,
                            Message = "Cancelled by user before uninstallation started.",
                            Category = "Browser"
                        });
                        BackupManager.SaveOperation(op);
                        continue;
                    }

                    var action = new OperationAction
                    {
                        Type = ActionType.RunUninstaller,
                        Target = $"{inst.DisplayName} {inst.Version} ({inst.ScopeText})",
                        Category = "Browser",
                        RequiresManualRepair = true
                    };

                    if (inst.NoRemove)
                    {
                        action.Status = ActionStatus.Blocked;
                        action.Message = "Windows marked this installation as NoRemove=1. BEdge respects Windows servicing protections and did not force-delete it.";
                        LoggingService.Warn(action.Target + ": " + action.Message);
                        op.Actions.Add(action);
                        BackupManager.SaveOperation(op);
                        continue;
                    }

                    if (!string.IsNullOrEmpty(inst.UninstallKeyPath) && Reg.KeyExists(inst.UninstallKeyPath))
                        action.BackupPath = BackupManager.ExportRegistryKey(inst.UninstallKeyPath, op);

                    var (exe, args) = ResolveUninstaller(inst);
                    if (exe == null)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = "Supported Edge setup.exe uninstaller could not be located.";
                        LoggingService.Error(action.Target + ": " + action.Message);
                        op.Actions.Add(action);
                        BackupManager.SaveOperation(op);
                        continue;
                    }

                    Report(stepPct, $"Running supported uninstaller for {inst.DisplayName} ({inst.Version})…");
                    LoggingService.Info($"Executing: \"{exe}\" {args}");
                    var procRes = await ProcessRunner.RunAsync(exe, args, TimeSpan.FromMinutes(3), ct, capture: true).ConfigureAwait(false);

                    // Wait briefly for filesystem/installer cleanup to settle
                    await Task.Delay(800, CancellationToken.None).ConfigureAwait(false);

                    bool stillPresent = !string.IsNullOrEmpty(inst.ExePath) && File.Exists(inst.ExePath);
                    if (!stillPresent)
                    {
                        action.Status = ActionStatus.Succeeded;
                        action.Bytes = inst.SizeBytes;
                        action.Message = $"Uninstalled successfully (exit code {procRes.ExitCode}). Reinstalling Edge later requires Microsoft's installer.";
                        LoggingService.Success($"{inst.DisplayName} uninstalled ({Format.Bytes(inst.SizeBytes)} reclaimed).");
                    }
                    else if (procRes.TimedOut)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = $"Uninstaller did not finish within timeout ({procRes.Error}); {inst.ExePath} is still present.";
                        LoggingService.Error(action.Message);
                    }
                    else
                    {
                        action.Status = ActionStatus.Blocked;
                        action.Message = $"Uninstaller exited with code {procRes.ExitCode}, but {inst.ExePath} still remains (Windows or policy may restrict removal of this build).";
                        LoggingService.Warn(action.Message);
                    }

                    op.Actions.Add(action);
                    BackupManager.SaveOperation(op);
                }

                // Step 4: Optional EdgeUpdate policy to prevent auto-reinstall of Stable Edge
                if (options.BlockReinstall && options.Channels.Contains(EdgeChannel.Stable) && sys.IsAdministrator && !ct.IsCancellationRequested)
                {
                    Report(52, "Configuring EdgeUpdate policy to prevent automatic Edge reinstallation…");
                    BackupManager.SetValue(
                        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate",
                        "DoNotUpdateToEdgeWithChromium",
                        RegistryValueKind.DWord,
                        1,
                        op,
                        "Prevents EdgeUpdate from automatically reinstalling Chromium Edge (restorable).");
                }

                // Step 5: Optional leftover cleanup
                if (options.CleanLeftoversAfter && !ct.IsCancellationRequested)
                {
                    Report(56, "Scanning for browser-specific leftovers after uninstallation…");
                    var midScan = await EdgeDetectionEngine.ScanAsync(null, ct).ConfigureAwait(false);
                    var candidates = FilterLeftovers(midScan.Leftovers, options);
                    if (candidates.Count > 0)
                    {
                        Report(60, $"Cleaning {candidates.Count} leftover item(s)…");
                        await LeftoverScanner.CleanAsync(candidates, op, progress, ct, 60, 88).ConfigureAwait(false);
                    }
                    else
                    {
                        LoggingService.Info("No matching browser-specific leftovers detected after uninstallation.");
                    }
                }

                // Step 6: Verification (always runs so user gets an honest report)
                Report(90, "Verifying removal and protected Windows/WebView2 components…");
                var postScan = await EdgeDetectionEngine.ScanAsync(null, CancellationToken.None).ConfigureAwait(false);
                var verification = BuildVerification(options.Channels, beforeComponents, beforeWebView2, postScan);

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

                string finalStatus = ct.IsCancellationRequested
                    ? "Cancelled"
                    : op.Failed > 0 ? "Completed with warnings/errors" : "Completed";
                BackupManager.CompleteOperation(op, finalStatus);
                Report(100, "Edge removal process complete.");
                return (op, verification, postScan);
            }
            catch (OperationCanceledException)
            {
                op.Notes.Add("Operation cancelled by user.");
                var postScan = await EdgeDetectionEngine.ScanAsync(null, CancellationToken.None).ConfigureAwait(false);
                var verification = BuildVerification(options.Channels, beforeComponents, beforeWebView2, postScan);
                BackupManager.CompleteOperation(op, "Cancelled");
                return (op, verification, postScan);
            }
            catch (Exception ex)
            {
                LoggingService.Error("Unhandled error during Edge removal", ex);
                op.Notes.Add("Error: " + ex.Message);
                var postScan = await EdgeDetectionEngine.ScanAsync(null, CancellationToken.None).ConfigureAwait(false);
                var verification = BuildVerification(options.Channels, beforeComponents, beforeWebView2, postScan);
                BackupManager.CompleteOperation(op, "Failed");
                return (op, verification, postScan);
            }
        }

        private static List<LeftoverItem> FilterLeftovers(List<LeftoverItem> all, RemovalOptions options)
        {
            return options.CleanupMode switch
            {
                CleanupMode.Safe => all.Where(i => i.Risk == RiskLevel.Safe).ToList(),
                CleanupMode.Advanced => all.Where(i => i.Category != CleanupCategory.UserData || options.CleanupCategories.Contains(CleanupCategory.UserData)).ToList(),
                CleanupMode.Custom => all.Where(i => options.CleanupCategories.Contains(i.Category)).ToList(),
                _ => all.Where(i => i.Risk == RiskLevel.Safe).ToList()
            };
        }

        private static async Task StopBrowserProcessesAsync(List<EdgeChannel> channels, OperationRecord op, CancellationToken ct)
        {
            var handledPids = new HashSet<int>();

            for (int pass = 0; pass < 2; pass++)
            {
                if (ct.IsCancellationRequested) break;

                var running = EdgeDetectionEngine.DetectProcesses()
                    .Where(p => p.Category == ComponentCategory.BrowserSpecific
                             && (!p.Channel.HasValue || channels.Contains(p.Channel.Value))
                             && !handledPids.Contains(p.Pid))
                    .ToList();

                if (running.Count == 0) break;

                // Phase 1: ask all visible browser windows to close gracefully in parallel.
                var opened = new List<(EdgeProcessInfo Info, Process Proc)>();
                foreach (var info in running)
                {
                    handledPids.Add(info.Pid);
                    try
                    {
                        var p = Process.GetProcessById(info.Pid);
                        if (!p.HasExited)
                        {
                            try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { }
                            opened.Add((info, p));
                        }
                        else
                        {
                            p.Dispose();
                            op.Actions.Add(new OperationAction
                            {
                                Type = ActionType.StopProcess,
                                Target = $"{info.Name} (PID {info.Pid})",
                                Category = "Process",
                                Status = ActionStatus.Skipped,
                                Message = "Process had already exited."
                            });
                        }
                    }
                    catch (ArgumentException)
                    {
                        op.Actions.Add(new OperationAction
                        {
                            Type = ActionType.StopProcess,
                            Target = $"{info.Name} (PID {info.Pid})",
                            Category = "Process",
                            Status = ActionStatus.Skipped,
                            Message = "Process had already exited."
                        });
                    }
                    catch (Exception ex)
                    {
                        op.Actions.Add(new OperationAction
                        {
                            Type = ActionType.StopProcess,
                            Target = $"{info.Name} (PID {info.Pid})",
                            Category = "Process",
                            Status = ActionStatus.Failed,
                            Message = "Could not inspect process: " + ex.Message
                        });
                    }
                }

                // Wait once (up to 1.5s) for graceful shutdown across all windows.
                if (opened.Any(x => !x.Proc.HasExited))
                {
                    var deadline = DateTime.UtcNow.AddMilliseconds(1500);
                    while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested && opened.Any(x => !x.Proc.HasExited))
                        await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);
                }

                // Phase 2: terminate remaining browser-specific processes in parallel.
                foreach (var (info, p) in opened)
                {
                    var action = new OperationAction
                    {
                        Type = ActionType.StopProcess,
                        Target = $"{info.Name} (PID {info.Pid})",
                        Category = "Process"
                    };
                    try
                    {
                        using (p)
                        {
                            if (!p.HasExited)
                            {
                                p.Kill();
                                await Task.Run(() => p.WaitForExit(2000)).ConfigureAwait(false);
                            }
                        }
                        action.Status = ActionStatus.Succeeded;
                        action.Message = $"Stopped browser process {info.Path}";
                        LoggingService.Success(action.Target + " stopped.");
                    }
                    catch (InvalidOperationException)
                    {
                        action.Status = ActionStatus.Succeeded;
                        action.Message = $"Stopped browser process {info.Path}";
                    }
                    catch (Exception ex)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = "Could not stop process: " + ex.Message;
                        LoggingService.Warn(action.Target + ": " + action.Message);
                    }
                    op.Actions.Add(action);
                }

                // Brief pause on pass 0 to catch Startup Boost / child respawns before running setup.exe.
                if (pass == 0 && !ct.IsCancellationRequested)
                    await Task.Delay(350, CancellationToken.None).ConfigureAwait(false);
            }

            BackupManager.SaveOperation(op);
        }

        private static VerificationResult BuildVerification(
            List<EdgeChannel> targetedChannels,
            List<ProtectedComponent> beforeComponents,
            WebView2Info beforeWebView2,
            ScanResult postScan)
        {
            var vr = new VerificationResult();

            foreach (var ch in targetedChannels.Distinct())
            {
                var remaining = postScan.Installations.Where(i => i.Channel == ch && i.FilesPresent).ToList();
                var name = ch == EdgeChannel.Stable ? "Microsoft Edge" : "Microsoft Edge " + ch;
                vr.Checks.Add(new SafetyCheck
                {
                    Name = $"{name} Removal",
                    Passed = remaining.Count == 0,
                    Blocking = false,
                    Detail = remaining.Count == 0
                        ? $"{name} browser executable is no longer present."
                        : $"{name} is still present at {string.Join(", ", remaining.Select(r => r.ExePath))}."
                });
            }

            vr.Checks.Add(WebView2ProtectionEngine.Verify(beforeWebView2));
            vr.Checks.AddRange(WindowsProtectionEngine.CompareSnapshots(beforeComponents, postScan.ProtectedComponents));
            return vr;
        }
    }
}
