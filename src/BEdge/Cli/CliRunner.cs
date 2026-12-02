using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BEdge.Core;

namespace BEdge.Cli
{
    /// <summary>
    /// Command-line interface for administrators and automation.
    /// Respects the exact same safety rules, WebView2 protection, and backup guarantees as the GUI.
    /// </summary>
    public static class CliRunner
    {
        public static bool IsCliInvocation(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            foreach (var a in args)
            {
                var k = NormalizeFlag(a);
                if (k is "scan" or "remove" or "remove-ie" or "remove-webview2" or "cleanup" or "report" or "restore" or "check-update" or "update" or "version" or "help" or "?")
                    return true;
            }
            return false;
        }

        public static int Run(string[] args)
        {
            EnsureConsole();
            LoggingService.ConsoleEcho = true;

            bool doScan = false, doRemove = false, doRemoveIe = false, doRemoveWv = false, doCleanup = false, silent = false;
            bool doCheckUpdate = false, doUpdate = false;
            bool doVersion = false, doHelp = false, noRestorePoint = false, blockReinstall = false, removeIeShortcuts = false;
            string reportPath = null, reportFormat = "txt", restoreArg = null;
            var ieMethod = IeRemovalMethod.DisableOptionalFeature;
            var mode = CleanupMode.Safe;
            var channels = new List<EdgeChannel>();

            foreach (var raw in args)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (!trimmed.StartsWith("/") && !trimmed.StartsWith("-")) continue;

                var body = trimmed.TrimStart('/', '-');
                var sep = body.IndexOfAny(new[] { ':', '=' });
                var key = (sep >= 0 ? body.Substring(0, sep) : body).ToLowerInvariant();
                var val = sep >= 0 ? body.Substring(sep + 1).Trim('"') : null;

                switch (key)
                {
                    case "scan": doScan = true; break;
                    case "remove": doRemove = true; break;
                    case "remove-ie": doRemoveIe = true; break;
                    case "remove-webview2": doRemoveWv = true; break;
                    case "remove-ie-shortcuts": removeIeShortcuts = true; break;
                    case "ie-method":
                        if (string.Equals(val, "capability", StringComparison.OrdinalIgnoreCase)) ieMethod = IeRemovalMethod.RemoveCapability;
                        else if (string.Equals(val, "feature", StringComparison.OrdinalIgnoreCase)) ieMethod = IeRemovalMethod.DisableOptionalFeature;
                        else { Console.Error.WriteLine($"Unknown IE removal method: {val}. Use feature or capability."); return 3; }
                        break;
                    case "cleanup": doCleanup = true; break;
                    case "check-update": doCheckUpdate = true; break;
                    case "update": doUpdate = true; break;
                    case "silent": silent = true; break;
                    case "no-restore-point": noRestorePoint = true; break;
                    case "block-reinstall": blockReinstall = true; break;
                    case "version": case "v": doVersion = true; break;
                    case "help": case "h": case "?": doHelp = true; break;
                    case "report":
                        reportPath = string.IsNullOrWhiteSpace(val) ? "__AUTO__" : val;
                        if (val != null && Path.HasExtension(val))
                            reportFormat = Path.GetExtension(val).TrimStart('.').ToLowerInvariant();
                        break;
                    case "format":
                        if (!string.IsNullOrWhiteSpace(val)) reportFormat = val.ToLowerInvariant();
                        break;
                    case "restore":
                        restoreArg = string.IsNullOrWhiteSpace(val) ? "latest" : val;
                        break;
                    case "mode":
                        if (string.Equals(val, "advanced", StringComparison.OrdinalIgnoreCase)) mode = CleanupMode.Advanced;
                        else if (string.Equals(val, "safe", StringComparison.OrdinalIgnoreCase)) mode = CleanupMode.Safe;
                        else { Console.Error.WriteLine($"Unknown cleanup mode: {val}"); return 3; }
                        break;
                    case "channel":
                        if (!ParseChannels(val, channels))
                        {
                            Console.Error.WriteLine($"Unknown channel value: {val}. Use stable, beta, dev, canary, or all.");
                            return 3;
                        }
                        break;
                    default:
                        Console.Error.WriteLine($"Unknown argument: {raw}");
                        PrintHelp();
                        return 3;
                }
            }

            var arch = Environment.Is64BitProcess ? "x64" : "x86";
            var modeTag = KnownPaths.IsPortable ? $"{arch}, Portable" : arch;

            if (doVersion)
            {
                Console.WriteLine($"BEdge – Microsoft Edge Removal Tool v{BackupManager.AppVersion} ({modeTag})");
                return 0;
            }
            if (doHelp)
            {
                PrintHelp();
                return 0;
            }

            if (doCheckUpdate || doUpdate)
                return RunUpdateCli(applyUpdate: doUpdate, silent: silent);

            if (restoreArg != null)
                return RunRestore(restoreArg, silent);

            if (channels.Count == 0)
                channels.AddRange(Enum.GetValues(typeof(EdgeChannel)).Cast<EdgeChannel>());

            if (!doScan && !doRemove && !doRemoveIe && !doRemoveWv && !doCleanup && reportPath == null)
            {
                PrintHelp();
                return 3;
            }

            Console.WriteLine($"BEdge – Microsoft Edge Removal Tool v{BackupManager.AppVersion}");
            var scan = EdgeDetectionEngine.Scan();
            OperationRecord op = null;
            VerificationResult verification = null;

            if (doRemove)
            {
                var options = new RemovalOptions
                {
                    Channels = channels,
                    StopProcesses = true,
                    CleanLeftoversAfter = doCleanup,
                    CleanupMode = mode,
                    CreateRestorePoint = !noRestorePoint,
                    BlockReinstall = blockReinstall,
                    Silent = silent
                };

                var checks = EdgeRemovalEngine.EvaluateSafety(scan, options);
                foreach (var c in checks)
                    Console.WriteLine($"  [{(c.Passed ? "PASS" : c.Blocking ? "BLOCK" : "WARN")}] {c.Name}: {c.Detail}");

                if (checks.Any(c => c.Blocking))
                {
                    Console.Error.WriteLine("Cannot proceed: one or more blocking safety checks failed.");
                    return 2;
                }

                if (!silent)
                {
                    Console.Write("Proceed with Microsoft Edge removal? [y/N]: ");
                    var ans = Console.ReadLine()?.Trim();
                    if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("Aborted by user.");
                        return 1;
                    }
                }

                var result = EdgeRemovalEngine.RemoveAsync(scan, options, null, CancellationToken.None).GetAwaiter().GetResult();
                op = result.Operation;
                verification = result.Verification;
                scan = result.PostScan;
            }
            else if (doRemoveIe)
            {
                var checks = InternetExplorerEngine.EvaluateSafety(scan, ieMethod, stopProcesses: true, createRestorePoint: !noRestorePoint);
                foreach (var c in checks)
                    Console.WriteLine($"  [{(c.Passed ? "PASS" : c.Blocking ? "BLOCK" : "WARN")}] {c.Name}: {c.Detail}");

                if (checks.Any(c => c.Blocking))
                {
                    Console.Error.WriteLine("Cannot proceed: one or more blocking safety checks failed.");
                    return 2;
                }

                if (!silent)
                {
                    Console.Write($"Proceed with Internet Explorer servicing ({ieMethod})? [y/N]: ");
                    var ans = Console.ReadLine()?.Trim();
                    if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("Aborted by user.");
                        return 1;
                    }
                }

                var result = InternetExplorerEngine.UninstallAsync(scan, ieMethod, stopProcesses: true, createRestorePoint: !noRestorePoint, removeShortcuts: removeIeShortcuts, progress: null, CancellationToken.None).GetAwaiter().GetResult();
                op = result.Operation;
                verification = result.Verification;
                scan = result.PostScan;
                if (op.RestartRequired)
                    Console.WriteLine("IMPORTANT: A Windows restart is required to complete Internet Explorer removal (DISM exit code 3010).");
            }
            else if (doRemoveWv)
            {
                var checks = WebView2RemovalEngine.EvaluateSafety(scan, stopProcesses: true, createRestorePoint: !noRestorePoint);
                foreach (var c in checks)
                    Console.WriteLine($"  [{(c.Passed ? "PASS" : c.Blocking ? "BLOCK" : "WARN")}] {c.Name}: {c.Detail}");

                if (checks.Any(c => c.Blocking))
                {
                    Console.Error.WriteLine("Cannot proceed: one or more blocking safety checks failed.");
                    return 2;
                }

                if (!silent)
                {
                    Console.Write("Proceed with Microsoft Edge WebView2 Runtime removal? [y/N]: ");
                    var ans = Console.ReadLine()?.Trim();
                    if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("Aborted by user.");
                        return 1;
                    }
                }

                var result = WebView2RemovalEngine.UninstallAsync(scan, stopProcesses: true, createRestorePoint: !noRestorePoint, silent: true, progress: null, CancellationToken.None).GetAwaiter().GetResult();
                op = result.Operation;
                verification = result.Verification;
                scan = result.PostScan;
            }
            else if (doCleanup)
            {
                var candidates = mode == CleanupMode.Safe
                    ? scan.Leftovers.Where(l => l.Risk == RiskLevel.Safe).ToList()
                    : scan.Leftovers.Where(l => l.Category != CleanupCategory.UserData).ToList();

                if (candidates.Any(l => l.Path.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
                                     || l.Kind == LeftoverKind.Service
                                     || l.Kind == LeftoverKind.ScheduledTask
                                     || KnownPaths.IsUnder(l.Path, KnownPaths.ProgramFilesX86))
                    && !scan.System.IsAdministrator)
                {
                    Console.Error.WriteLine("Administrator privileges are required to clean machine-wide leftovers.");
                    return 2;
                }

                Console.WriteLine($"Found {candidates.Count} leftover item(s) ({Format.Bytes(candidates.Sum(c => c.SizeBytes))}).");
                if (candidates.Count > 0)
                {
                    if (!silent)
                    {
                        Console.Write("Proceed with leftover cleanup? [y/N]: ");
                        var ans = Console.ReadLine()?.Trim();
                        if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("Aborted by user.");
                            return 1;
                        }
                    }

                    op = BackupManager.CreateOperation("Leftover Cleanup", scan.System);
                    LeftoverScanner.CleanAsync(candidates, op, null, CancellationToken.None).GetAwaiter().GetResult();
                    BackupManager.CompleteOperation(op);
                    scan = EdgeDetectionEngine.Scan();
                }
            }
            else if (doScan)
            {
                PrintScanSummary(scan);
            }

            if (reportPath != null)
            {
                var saved = reportPath == "__AUTO__"
                    ? ReportGenerator.AutoSave(reportFormat, scan, op, verification)
                    : ReportGenerator.Export(reportPath, reportFormat, scan, op, verification);
                Console.WriteLine("Report saved: " + saved);
            }

            if (op != null)
            {
                Console.WriteLine($"Operation {op.Id}: {op.Summary} (Reclaimed: {Format.Bytes(op.BytesFreed)})");
                return op.Failed > 0 ? 1 : 0;
            }
            return 0;
        }

        private static int RunRestore(string arg, bool silent)
        {
            var ops = RecoveryManager.LoadOperations();
            if (arg.Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                if (ops.Count == 0) { Console.WriteLine("No recorded BEdge operations found."); return 0; }
                foreach (var o in ops)
                    Console.WriteLine($"  {o.Id} | {o.Kind} | {o.Summary} | Restorable: {o.Actions.Count(a => a.Restorable && !a.Restored)}");
                return 0;
            }

            var target = arg.Equals("latest", StringComparison.OrdinalIgnoreCase)
                ? ops.FirstOrDefault(o => o.HasRestorable)
                : ops.FirstOrDefault(o => o.Id.Equals(arg, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                Console.Error.WriteLine($"No restorable operation found matching '{arg}'.");
                return 1;
            }

            if (!Elevation.IsAdministrator())
            {
                Console.Error.WriteLine("Administrator privileges are required to restore machine-wide registry/service/task backups.");
                return 2;
            }

            if (!silent)
            {
                Console.Write($"Restore all restorable items from operation {target.Id}? [y/N]: ");
                var ans = Console.ReadLine()?.Trim();
                if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                    return 1;
            }

            var rec = RecoveryManager.RestoreOperation(target);
            Console.WriteLine($"Recovery complete: {rec.Summary}");
            return rec.Failed > 0 ? 1 : 0;
        }

        private static int RunUpdateCli(bool applyUpdate, bool silent)
        {
            Console.WriteLine($"BEdge – Microsoft Edge Removal Tool v{BackupManager.AppVersion} ({(Environment.Is64BitProcess ? "x64" : "x86")})");
            Console.WriteLine($"Checking manifest: {AppSettings.Current.UpdateManifestUrl}");
            var check = UpdateManager.CheckForUpdatesAsync(AppSettings.Current.UpdateManifestUrl, CancellationToken.None).GetAwaiter().GetResult();
            if (!string.IsNullOrEmpty(check.Error))
            {
                Console.Error.WriteLine("Update check failed: " + check.Error);
                return 1;
            }

            if (!check.UpdateAvailable)
            {
                Console.WriteLine($"Up to date: v{check.CurrentVersion} (latest manifest: v{check.LatestVersion}).");
                return 0;
            }

            Console.WriteLine($"Update available: v{check.LatestVersion} (current: v{check.CurrentVersion})");
            if (!string.IsNullOrWhiteSpace(check.ReleaseNotes))
                Console.WriteLine($"Release notes: {check.ReleaseNotes}");
            if (!applyUpdate)
                return 10;

            if (!silent)
            {
                Console.Write($"Download, verify, and install BEdge v{check.LatestVersion}? [y/N]: ");
                var ans = Console.ReadLine()?.Trim();
                if (!string.Equals(ans, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(ans, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Update aborted by user.");
                    return 1;
                }
            }

            var progress = new Progress<ProgressInfo>(p => Console.WriteLine($"  [{p.Percent,3:0}%] {p.Message}"));
            var dl = UpdateManager.DownloadAndVerifyAsync(check, progress, CancellationToken.None, AppSettings.Current.RequireAuthenticodeSignature).GetAwaiter().GetResult();
            if (!dl.Ready)
            {
                Console.Error.WriteLine(dl.Error ?? "Update package verification failed.");
                return 1;
            }

            Console.WriteLine($"Verified package: {dl.Verification?.Summary}");
            var apply = UpdateManager.ApplyVerifiedUpdate(dl.LocalPath, check, silentInstaller: silent);
            if (!apply.Launched)
            {
                Console.Error.WriteLine(apply.Error ?? "Failed to launch update.");
                return 1;
            }

            Console.WriteLine(apply.Message);
            return 0;
        }

        private static void PrintScanSummary(ScanResult s)
        {
            Console.WriteLine();
            Console.WriteLine($"System       : {s.System.Summary}");
            Console.WriteLine($"Administrator: {(s.System.IsAdministrator ? "Yes" : "No")}");
            Console.WriteLine($"WebView2     : {s.WebView2.StatusText} {s.WebView2.Version} ({s.WebView2.Dependents.Count} dependent app(s))");
            Console.WriteLine($"Internet Exp.: {s.InternetExplorer?.StatusText ?? "Unknown"} (Feature={s.InternetExplorer?.FeatureState}, Capability={s.InternetExplorer?.CapabilityState})");
            Console.WriteLine($"Installations: {s.Installations.Count}");
            foreach (var i in s.Installations)
                Console.WriteLine($"  - {i.DisplayName} [{i.ScopeText}] v{i.Version} ({i.StateText}, {i.SizeText})");
            Console.WriteLine($"Leftovers    : {s.Leftovers.Count} item(s), {Format.Bytes(s.LeftoverBytes)}");
        }

        private static bool ParseChannels(string val, List<EdgeChannel> channels)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            foreach (var part in val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (part.Trim().ToLowerInvariant())
                {
                    case "all":
                        foreach (EdgeChannel c in Enum.GetValues(typeof(EdgeChannel)))
                            if (!channels.Contains(c)) channels.Add(c);
                        break;
                    case "stable": if (!channels.Contains(EdgeChannel.Stable)) channels.Add(EdgeChannel.Stable); break;
                    case "beta": if (!channels.Contains(EdgeChannel.Beta)) channels.Add(EdgeChannel.Beta); break;
                    case "dev": if (!channels.Contains(EdgeChannel.Dev)) channels.Add(EdgeChannel.Dev); break;
                    case "canary": if (!channels.Contains(EdgeChannel.Canary)) channels.Add(EdgeChannel.Canary); break;
                    default: return false;
                }
            }
            return channels.Count > 0;
        }

        private static string NormalizeFlag(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) return "";
            var t = arg.Trim();
            if (!t.StartsWith("/") && !t.StartsWith("-")) return "";
            var b = t.TrimStart('/', '-');
            var idx = b.IndexOfAny(new[] { ':', '=' });
            return (idx >= 0 ? b.Substring(0, idx) : b).ToLowerInvariant();
        }

        private static void EnsureConsole()
        {
            if (!Console.IsOutputRedirected && !NativeMethods.AttachConsole(-1))
                NativeMethods.AllocConsole();
        }

        private static void PrintHelp()
        {
            Console.WriteLine($"BEdge – Microsoft Edge Removal Tool v{BackupManager.AppVersion}");
            Console.WriteLine("Usage: BEdge.exe [options]");
            Console.WriteLine("  /scan                     Scan system for Edge, Internet Explorer, WebView2, and leftovers");
            Console.WriteLine("  /remove                   Uninstall Microsoft Edge using supported uninstaller");
            Console.WriteLine("  /remove-ie                Safely disable/remove Internet Explorer 11 via DISM servicing");
            Console.WriteLine("  /remove-webview2          Safely remove Evergreen WebView2 Runtime (respects NoRemove)");
            Console.WriteLine("  /ie-method:<mode>         feature (default, reversible) or capability (full removal)");
            Console.WriteLine("  /remove-ie-shortcuts      Quarantine & remove obsolete Internet Explorer shortcuts");
            Console.WriteLine("  /cleanup                  Clean detected browser-specific leftovers");
            Console.WriteLine("  /channel:<list>         stable, beta, dev, canary, or all (default: all)");
            Console.WriteLine("  /mode:<safe|advanced>   Cleanup mode (default: safe)");
            Console.WriteLine("  /no-restore-point       Skip creating a Windows System Restore point");
            Console.WriteLine("  /block-reinstall        Set EdgeUpdate policy to block automatic reinstall");
            Console.WriteLine("  /silent                 Do not prompt for interactive confirmation");
            Console.WriteLine("  /report[:path]          Export report (auto path in Reports dir if omitted)");
            Console.WriteLine("  /format:<txt|json|html> Report format (default: txt, or from path extension)");
            Console.WriteLine("  /restore[:id|list]      List operations or restore backups from operation id/latest");
            Console.WriteLine("  /check-update             Check HTTPS manifest for a newer signed BEdge release");
            Console.WriteLine("  /update                   Download, verify, and install the latest BEdge release");
            Console.WriteLine("  /version                Print application version");
            Console.WriteLine("  /help                   Show this help text");
        }
    }
}
