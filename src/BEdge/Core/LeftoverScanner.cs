using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    /// <summary>
    /// Finds browser-specific leftovers (files, folders, shortcuts, startup entries, tasks, services) and removes the
    /// ones the user selected. Every candidate records the evidence that it belongs to the Edge browser, and every
    /// deletion is re-validated by <see cref="WindowsProtectionEngine"/> immediately before it happens.
    /// </summary>
    public static class LeftoverScanner
    {
        private static readonly string[] ProfileCacheDirs = { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache" };
        private static readonly string[] UserDataCacheDirs = { "ShaderCache", "GrShaderCache", "GraphiteDawnCache", "Crowd Deny", "BrowserMetrics" };

        public static List<LeftoverItem> Scan(ScanResult scan, CancellationToken ct = default)
        {
            var items = new List<LeftoverItem>();
            foreach (EdgeChannel channel in Enum.GetValues(typeof(EdgeChannel)))
            {
                ct.ThrowIfCancellationRequested();
                var installed = scan.Installations.Where(i => i.Channel == channel && i.FilesPresent).ToList();
                bool anyInstalled = installed.Count > 0;
                var name = channel == EdgeChannel.Stable ? "Microsoft Edge" : "Microsoft Edge " + channel;

                // ---- Installation remnants (system-level: whole channel folder; per-user: Application folder only)
                foreach (var root in new[] { KnownPaths.SystemInstallRoot(channel), Path.Combine(KnownPaths.MicrosoftX64, KnownPaths.ChannelFolder(channel)) })
                {
                    if (!Directory.Exists(root) || File.Exists(Path.Combine(root, "Application", "msedge.exe"))) continue;
                    Add(items, new LeftoverItem
                    {
                        Category = CleanupCategory.InstallRemnants, Kind = LeftoverKind.Directory, Risk = RiskLevel.Safe, Channel = channel,
                        Path = root, SizeBytes = FsUtil.DirectorySize(root, ct),
                        Description = $"{name} installation folder without a browser executable",
                        Evidence = "Channel folder exists but Application\\msedge.exe is gone (browser already uninstalled)"
                    });
                }
                var userApp = Path.Combine(KnownPaths.UserInstallRoot(channel), "Application");
                if (Directory.Exists(userApp) && !File.Exists(Path.Combine(userApp, "msedge.exe")))
                {
                    Add(items, new LeftoverItem
                    {
                        Category = CleanupCategory.InstallRemnants, Kind = LeftoverKind.Directory, Risk = RiskLevel.Safe, Channel = channel,
                        Path = userApp, SizeBytes = FsUtil.DirectorySize(userApp, ct),
                        Description = $"{name} per-user application folder without a browser executable",
                        Evidence = "Per-user Application folder exists but msedge.exe is gone"
                    });
                }

                // ---- Obsolete version folders inside an installed browser
                foreach (var inst in installed)
                {
                    var current = inst.Version;
                    try
                    {
                        if (inst.ApplicationDir == null || File.Exists(Path.Combine(inst.ApplicationDir, "new_msedge.exe"))) continue;
                        bool running = scan.Processes.Any(p => p.Category == ComponentCategory.BrowserSpecific && p.Channel == channel);
                        foreach (var dir in Directory.GetDirectories(inst.ApplicationDir))
                        {
                            var ver = Path.GetFileName(dir);
                            if (!Regex.IsMatch(ver, @"^\d+\.\d+\.\d+\.\d+$") || ver == current) continue;
                            if (WebView2ProtectionEngine.ParseVersion(ver) >= WebView2ProtectionEngine.ParseVersion(current)) continue;
                            if (running) continue;
                            Add(items, new LeftoverItem
                            {
                                Category = CleanupCategory.UpdateFiles, Kind = LeftoverKind.Directory, Risk = RiskLevel.Advanced, Channel = channel,
                                Path = dir, SizeBytes = FsUtil.DirectorySize(dir, ct),
                                Description = $"Superseded {name} version {ver}",
                                Evidence = $"Older than the active version {current}; browser not running; no pending update"
                            });
                        }
                    }
                    catch { }
                }

                // ---- User data, caches, crash reports
                var userData = KnownPaths.UserDataDir(channel);
                if (Directory.Exists(userData))
                {
                    foreach (var profile in ProfileDirs(userData))
                    {
                        foreach (var c in ProfileCacheDirs)
                        {
                            var d = Path.Combine(profile, c);
                            if (!Directory.Exists(d)) continue;
                            var size = FsUtil.DirectorySize(d, ct);
                            if (size == 0) continue;
                            Add(items, new LeftoverItem
                            {
                                Category = CleanupCategory.Cache, Kind = LeftoverKind.Directory, Risk = RiskLevel.Safe, Channel = channel,
                                Path = d, SizeBytes = size,
                                Description = $"{name} cache — {Path.GetFileName(profile)} / {c}",
                                Evidence = "Regenerable browser cache inside the Edge browser profile"
                            });
                        }
                    }
                    foreach (var c in UserDataCacheDirs)
                    {
                        var d = Path.Combine(userData, c);
                        if (!Directory.Exists(d)) continue;
                        var size = FsUtil.DirectorySize(d, ct);
                        if (size == 0) continue;
                        Add(items, new LeftoverItem
                        {
                            Category = CleanupCategory.Cache, Kind = LeftoverKind.Directory, Risk = RiskLevel.Safe, Channel = channel,
                            Path = d, SizeBytes = size, Description = $"{name} {c}", Evidence = "Regenerable browser data in the Edge user-data folder"
                        });
                    }
                    var crash = Path.Combine(userData, "Crashpad");
                    if (Directory.Exists(crash) && FsUtil.DirectorySize(crash, ct) is long cs && cs > 0)
                    {
                        Add(items, new LeftoverItem
                        {
                            Category = CleanupCategory.CrashReports, Kind = LeftoverKind.Directory, Risk = RiskLevel.Safe, Channel = channel,
                            Path = crash, SizeBytes = cs, Description = $"{name} crash reports (Crashpad)", Evidence = "Browser crash dumps and metadata"
                        });
                    }

                    if (!anyInstalled)
                    {
                        var root = Path.GetDirectoryName(userData); // …\Microsoft\Edge
                        Add(items, new LeftoverItem
                        {
                            Category = CleanupCategory.UserData, Kind = LeftoverKind.Directory, Risk = RiskLevel.Advanced, Channel = channel,
                            Path = userData, SizeBytes = FsUtil.DirectorySize(userData, ct),
                            Description = $"{name} user data — profiles, bookmarks, history, saved passwords",
                            Evidence = $"{name} is not installed. WARNING: deleting this permanently removes browsing data that has not been synced or exported."
                        });
                    }
                }

                // ---- Browser log files in the per-channel user folder
                var userRoot = KnownPaths.UserInstallRoot(channel);
                if (Directory.Exists(userRoot))
                {
                    try
                    {
                        foreach (var f in Directory.GetFiles(userRoot, "*.log"))
                            Add(items, FileItem(f, CleanupCategory.Logs, RiskLevel.Safe, channel, $"{name} log file", "Log file in the Edge browser folder"));
                    }
                    catch { }
                }
            }

            // ---- Installer logs in %TEMP%
            try
            {
                foreach (var pattern in new[] { "msedge_installer*.log", "MicrosoftEdge*.log" })
                    foreach (var f in Directory.GetFiles(KnownPaths.Temp, pattern))
                        Add(items, FileItem(f, CleanupCategory.Logs, RiskLevel.Safe, null, "Edge setup log", "Edge installer/uninstaller log in the temporary folder"));
            }
            catch { }

            // ---- Broken browser shortcuts
            items.AddRange(ScanShortcuts(ct).Where(i => WindowsProtectionEngine.IsPathDeletionAllowed(i.Path)));

            // ---- Startup entries
            foreach (var s in scan.StartupEntries)
            {
                var item = new LeftoverItem
                {
                    Category = CleanupCategory.StartupEntries, Kind = LeftoverKind.RegistryValue,
                    Risk = s.TargetExists ? RiskLevel.Advanced : RiskLevel.Safe,
                    Path = s.KeyPath, ValueName = s.ValueName,
                    Channel = WindowsProtectionEngine.ChannelFromPath(KnownPaths.ExtractExe(s.Command)),
                    Description = s.TargetExists ? "Edge browser auto-launch at sign-in" : "Startup entry pointing to a removed Edge browser",
                    Evidence = "Command: " + s.Command
                };
                if (WindowsProtectionEngine.IsRegistryDeletionAllowed(item.Path, item.ValueName)) items.Add(item);
            }

            // ---- Scheduled tasks (browser-specific only; shared Edge Update tasks are protected)
            foreach (var t in scan.Tasks)
            {
                var exe = KnownPaths.ExtractExe(t.Command);
                bool missing = exe == null || !File.Exists(exe);
                if (t.Category == ComponentCategory.SharedUpdater) continue;
                if (t.Category == ComponentCategory.BrowserSpecific && missing)
                    items.Add(new LeftoverItem
                    {
                        Category = CleanupCategory.ScheduledTasks, Kind = LeftoverKind.ScheduledTask, Risk = RiskLevel.Safe, Path = t.Path,
                        Description = $"Orphaned browser task '{t.Name}'", Evidence = "Runs a browser executable that no longer exists: " + t.Command
                    });
                else if (t.Category == ComponentCategory.Other && missing && t.Name.StartsWith("MicrosoftEdge", StringComparison.OrdinalIgnoreCase)
                         && !t.Name.StartsWith("MicrosoftEdgeUpdate", StringComparison.OrdinalIgnoreCase))
                    items.Add(new LeftoverItem
                    {
                        Category = CleanupCategory.ScheduledTasks, Kind = LeftoverKind.ScheduledTask, Risk = RiskLevel.Advanced, Path = t.Path,
                        Description = $"Broken Edge task '{t.Name}'", Evidence = "Task target is missing: " + (string.IsNullOrEmpty(t.Command) ? "(no action)" : t.Command)
                    });
            }

            // ---- Services (browser-specific with a missing image only)
            foreach (var s in scan.Services.Where(s => s.Category == ComponentCategory.BrowserSpecific && !s.ImageExists))
            {
                var key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + s.Name;
                if (!WindowsProtectionEngine.IsRegistryDeletionAllowed(key)) continue;
                items.Add(new LeftoverItem
                {
                    Category = CleanupCategory.Services, Kind = LeftoverKind.Service, Risk = RiskLevel.Advanced, Path = s.Name,
                    Description = $"Orphaned browser service '{s.DisplayName}'", Evidence = "Service executable no longer exists: " + s.ImagePath
                });
            }

            return items;
        }

        private static IEnumerable<string> ProfileDirs(string userData)
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(userData); } catch { yield break; }
            foreach (var d in dirs)
            {
                var n = Path.GetFileName(d);
                if (n == "Default" || n.StartsWith("Profile ") || n == "Guest Profile" || n == "System Profile") yield return d;
            }
        }

        private static LeftoverItem FileItem(string f, CleanupCategory cat, RiskLevel risk, EdgeChannel? ch, string desc, string evidence)
            => new LeftoverItem { Category = cat, Kind = LeftoverKind.File, Risk = risk, Channel = ch, Path = f, SizeBytes = FsUtil.PathSize(f), Description = desc, Evidence = evidence };

        private static void Add(List<LeftoverItem> items, LeftoverItem item)
        {
            var reason = WindowsProtectionEngine.CheckPathDeletion(item.Path);
            if (reason != null) { LoggingService.Debug($"Excluded {item.Path}: {reason}"); return; }
            if (items.Any(i => i.Path.Equals(item.Path, StringComparison.OrdinalIgnoreCase) && i.ValueName == item.ValueName)) return;
            items.Add(item);
        }

        public static List<LeftoverItem> ScanShortcuts(CancellationToken ct = default)
        {
            var list = new List<LeftoverItem>();
            object shellObj = null;
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return list;
                shellObj = Activator.CreateInstance(shellType);
                dynamic shell = shellObj;

                foreach (var root in WindowsProtectionEngine.ShortcutRoots())
                {
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                    IEnumerable<string> files;
                    try { files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories).Take(5000).ToList(); }
                    catch { files = SafeEnumerate(root); }
                    foreach (var lnk in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        string target = null;
                        object scObj = null;
                        try
                        {
                            scObj = shell.CreateShortcut(lnk);
                            target = (string)((dynamic)scObj).TargetPath;
                        }
                        catch { }
                        finally
                        {
                            if (scObj != null && Marshal.IsComObject(scObj))
                            {
                                try { Marshal.ReleaseComObject(scObj); } catch { }
                            }
                        }
                        if (string.IsNullOrEmpty(target) || !WindowsProtectionEngine.IsBrowserExecutable(target)) continue;
                        if (File.Exists(target)) continue; // still valid shortcut to an installed browser
                        list.Add(new LeftoverItem
                        {
                            Category = CleanupCategory.Shortcuts, Kind = LeftoverKind.File, Risk = RiskLevel.Safe,
                            Channel = WindowsProtectionEngine.ChannelFromPath(target),
                            Path = lnk, SizeBytes = FsUtil.PathSize(lnk),
                            Description = "Broken shortcut: " + Path.GetFileNameWithoutExtension(lnk),
                            Evidence = "Points to a browser executable that no longer exists: " + target
                        });
                    }
                }
            }
            catch { }
            finally
            {
                if (shellObj != null && Marshal.IsComObject(shellObj))
                {
                    try { Marshal.ReleaseComObject(shellObj); } catch { }
                }
            }
            return list;
        }

        private static IEnumerable<string> SafeEnumerate(string root)
        {
            var result = new List<string>();
            var stack = new Stack<(string, int)>();
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (d, depth) = stack.Pop();
                try { result.AddRange(Directory.GetFiles(d, "*.lnk")); } catch { }
                if (depth >= 4) continue;
                try { foreach (var s in Directory.GetDirectories(d)) stack.Push((s, depth + 1)); } catch { }
            }
            return result;
        }

        // ================================================================== cleanup execution

        public static async Task CleanAsync(IList<LeftoverItem> items, OperationRecord op, IProgress<ProgressInfo> progress, CancellationToken ct,
                                            double startPercent = 0, double endPercent = 100)
        {
            await Task.Run(() =>
            {
                var ordered = items.OrderBy(i => i.Kind == LeftoverKind.Service ? 0 : i.Kind == LeftoverKind.ScheduledTask ? 1 : 2)
                                   .ThenByDescending(i => i.Path.Length).ToList();
                for (int n = 0; n < ordered.Count; n++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        foreach (var rest in ordered.Skip(n))
                            op.Actions.Add(new OperationAction { Type = TypeFor(rest), Target = rest.Path, ValueName = rest.ValueName, Status = ActionStatus.Skipped, Message = "Cancelled by user before this step", Category = rest.CategoryText });
                        LoggingService.Warn("Cleanup cancelled by user. Remaining items were not touched.");
                        break;
                    }
                    var item = ordered[n];
                    progress?.Report(new ProgressInfo(startPercent + (endPercent - startPercent) * n / Math.Max(1, ordered.Count), "Cleaning: " + item.Description));
                    OperationAction action;
                    switch (item.Kind)
                    {
                        case LeftoverKind.RegistryKey:
                        case LeftoverKind.RegistryValue:
                            action = RegistryCleaner.Delete(item, op);
                            break;
                        case LeftoverKind.ScheduledTask:
                            action = DeleteTask(item, op);
                            break;
                        case LeftoverKind.Service:
                            action = DeleteService(item, op);
                            break;
                        default:
                            action = DeletePath(item, op);
                            break;
                    }
                    action.Category = item.CategoryText;
                    op.Actions.Add(action);
                    BackupManager.SaveOperation(op);
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }

        private static ActionType TypeFor(LeftoverItem i) => i.Kind switch
        {
            LeftoverKind.RegistryKey => ActionType.DeleteRegistryKey,
            LeftoverKind.RegistryValue => ActionType.DeleteRegistryValue,
            LeftoverKind.ScheduledTask => ActionType.DeleteScheduledTask,
            LeftoverKind.Service => ActionType.DeleteService,
            LeftoverKind.Directory => ActionType.DeleteDirectory,
            _ => ActionType.DeleteFile
        };

        private static OperationAction DeletePath(LeftoverItem item, OperationRecord op)
        {
            var action = new OperationAction { Type = TypeFor(item), Target = item.Path };
            var reason = WindowsProtectionEngine.CheckPathDeletion(item.Path);
            if (reason != null)
            {
                action.Status = ActionStatus.Blocked; action.Message = "Blocked by Windows Component Protection: " + reason;
                LoggingService.Warn($"BLOCKED {item.Path}: {reason}");
                return action;
            }
            bool isDir = Directory.Exists(item.Path), isFile = File.Exists(item.Path);
            if (!isDir && !isFile)
            {
                action.Status = ActionStatus.Skipped; action.Message = "Already removed";
                return action;
            }
            try
            {
                var result = BackupManager.QuarantineOrDelete(item.Path, isDir, op);
                action.Bytes = result.Bytes;
                action.BackupPath = result.QuarantinePath;
                action.Restorable = result.QuarantinePath != null;
                if (result.Failures.Count == 0)
                {
                    action.Status = ActionStatus.Succeeded;
                    action.Message = result.QuarantinePath != null ? "Moved to recovery quarantine" : $"Deleted ({Format.Bytes(result.Bytes)})";
                    LoggingService.Success($"Removed {item.Path} ({Format.Bytes(result.Bytes)})");
                }
                else
                {
                    action.Status = ActionStatus.Failed;
                    action.Message = result.Bytes > 0
                        ? $"Partially removed ({Format.Bytes(result.Bytes)}); {result.Failures.Count} item(s) could not be deleted (in use or access denied). First error: {result.Failures[0]}"
                        : $"{result.Failures.Count} item(s) could not be deleted (in use or access denied). First error: {result.Failures[0]}";
                    LoggingService.Error($"Could not fully remove {item.Path}: {result.Failures[0]}");
                }
            }
            catch (Exception ex)
            {
                action.Status = ActionStatus.Failed; action.Message = ex.Message;
                LoggingService.Error("Failed to remove " + item.Path, ex);
            }
            return action;
        }

        private static OperationAction DeleteTask(LeftoverItem item, OperationRecord op)
        {
            var action = new OperationAction { Type = ActionType.DeleteScheduledTask, Target = item.Path };
            try
            {
                var xmlPath = BackupManager.ExportTask(item.Path, op);
                action.BackupPath = xmlPath;
                var r = ProcessRunner.Run(ProcessRunner.System32("schtasks.exe"), $"/Delete /TN \"{item.Path}\" /F");
                if (r.ExitCode == 0)
                {
                    action.Status = ActionStatus.Succeeded; action.Restorable = xmlPath != null;
                    action.Message = xmlPath != null ? "Deleted (task definition backed up)" : "Deleted (backup unavailable)";
                    LoggingService.Success("Deleted scheduled task " + item.Path);
                }
                else
                {
                    action.Status = ActionStatus.Failed; action.Message = "schtasks failed: " + r.Output.Trim();
                    LoggingService.Error($"Failed to delete task {item.Path}: {r.Output.Trim()}");
                }
            }
            catch (Exception ex) { action.Status = ActionStatus.Failed; action.Message = ex.Message; }
            return action;
        }

        private static OperationAction DeleteService(LeftoverItem item, OperationRecord op)
        {
            var key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + item.Path;
            var action = new OperationAction { Type = ActionType.DeleteService, Target = item.Path };
            var reason = WindowsProtectionEngine.CheckRegistryDeletion(key);
            if (reason != null) { action.Status = ActionStatus.Blocked; action.Message = reason; return action; }
            var backup = BackupManager.ExportRegistryKey(key, op);
            if (backup == null)
            {
                action.Status = ActionStatus.Skipped; action.Message = "Service configuration could not be backed up; service left untouched.";
                return action;
            }
            action.BackupPath = backup;
            var r = ProcessRunner.Run(ProcessRunner.System32("sc.exe"), $"delete \"{item.Path}\"");
            if (r.ExitCode == 0)
            {
                action.Status = ActionStatus.Succeeded; action.Restorable = true;
                action.Message = "Service deleted (configuration backed up; restoring requires a restart to take effect)";
                LoggingService.Success("Deleted orphaned service " + item.Path);
            }
            else
            {
                action.Status = ActionStatus.Failed; action.Message = "sc.exe: " + r.Output.Trim();
                LoggingService.Error("Failed to delete service " + item.Path + ": " + r.Output.Trim());
            }
            return action;
        }
    }
}
