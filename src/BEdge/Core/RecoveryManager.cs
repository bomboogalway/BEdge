using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace BEdge.Core
{
    /// <summary>
    /// Reads BEdge operation history and restores backed-up registry entries, quarantined files,
    /// scheduled tasks, and modified policies. Clearly states when manual repair or reinstall is required.
    /// </summary>
    public static class RecoveryManager
    {
        public static List<OperationRecord> LoadOperations()
        {
            var list = new List<OperationRecord>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in new[]
            {
                Path.Combine(KnownPaths.DataRoot, "Operations"),
                Path.Combine(KnownPaths.BEdgeData, "Operations"),
                Path.Combine(KnownPaths.BEdgeUserData, "Operations")
            })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var norm = KnownPaths.Normalize(dir);
                    if (!seenDirs.Add(norm)) continue;
                    var json = Path.Combine(dir, "operation.json");
                    if (!File.Exists(json)) continue;
                    var op = JsonUtil.Load<OperationRecord>(json);
                    if (op != null)
                    {
                        if (string.IsNullOrEmpty(op.Directory)) op.Directory = dir;
                        list.Add(op);
                    }
                }
            }
            return list.OrderByDescending(o => o.StartTime).ToList();
        }

        public static (bool Success, string Message) RestoreAction(OperationRecord op, OperationAction action)
        {
            if (action == null) return (false, "No action selected.");
            if (action.Restored) return (true, "Already restored.");
            if (!action.Restorable)
            {
                if (action.RequiresManualRepair || action.Type == ActionType.RunUninstaller)
                    return (false, "Browser uninstallation cannot be reversed from backup. Download Microsoft Edge from https://www.microsoft.com/edge to reinstall.");
                return (false, "This item does not have an automatic backup available.");
            }

            try
            {
                switch (action.Type)
                {
                    case ActionType.DeleteRegistryKey:
                    case ActionType.DeleteService:
                    {
                        if (string.IsNullOrEmpty(action.BackupPath) || !File.Exists(action.BackupPath))
                            return (false, "Registry backup file is missing: " + action.BackupPath);
                        var regFlag = Environment.Is64BitOperatingSystem ? " /reg:64" : "";
                        var res = ProcessRunner.Run(ProcessRunner.System32("reg.exe"), $"import \"{action.BackupPath}\"{regFlag}", 60000);
                        if (res.ExitCode != 0)
                            return (false, "reg import failed: " + (res.Output + " " + res.Error).Trim());
                        action.Restored = true;
                        BackupManager.SaveOperation(op);
                        var note = action.Type == ActionType.DeleteService
                            ? "Service registry entry restored (restart Windows for the service to register)."
                            : "Registry key restored from " + Path.GetFileName(action.BackupPath);
                        LoggingService.Success($"Restored {action.DisplayTarget}: {note}");
                        return (true, note);
                    }

                    case ActionType.DeleteRegistryValue:
                    {
                        if (action.PreviousValueExisted && !string.IsNullOrEmpty(action.PreviousValueKind))
                        {
                            var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), action.PreviousValueKind);
                            var val = BackupManager.DecodeValue(kind, action.PreviousValueData ?? "");
                            using var root = Reg.Root(action.Target, out var sub);
                            using var k = root.CreateSubKey(sub, true);
                            k.SetValue(action.ValueName, val, kind);
                            action.Restored = true;
                            BackupManager.SaveOperation(op);
                            LoggingService.Success($"Restored registry value {action.DisplayTarget}");
                            return (true, "Registry value restored.");
                        }
                        if (!string.IsNullOrEmpty(action.BackupPath) && File.Exists(action.BackupPath))
                        {
                            var regFlag = Environment.Is64BitOperatingSystem ? " /reg:64" : "";
                        var res = ProcessRunner.Run(ProcessRunner.System32("reg.exe"), $"import \"{action.BackupPath}\"{regFlag}", 60000);
                            if (res.ExitCode != 0) return (false, "reg import failed: " + res.Output.Trim());
                            action.Restored = true;
                            BackupManager.SaveOperation(op);
                            return (true, "Registry value restored from .reg backup.");
                        }
                        return (false, "No value backup data found.");
                    }

                    case ActionType.SetRegistryValue:
                    {
                        using var root = Reg.Root(action.Target, out var sub);
                        using var k = root.OpenSubKey(sub, true);
                        if (k == null) return (false, "Target registry key no longer exists.");
                        if (action.PreviousValueExisted && !string.IsNullOrEmpty(action.PreviousValueKind))
                        {
                            var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), action.PreviousValueKind);
                            var val = BackupManager.DecodeValue(kind, action.PreviousValueData ?? "");
                            k.SetValue(action.ValueName, val, kind);
                        }
                        else
                        {
                            k.DeleteValue(action.ValueName, false);
                        }
                        action.Restored = true;
                        BackupManager.SaveOperation(op);
                        LoggingService.Success($"Reverted registry policy {action.DisplayTarget}");
                        return (true, action.PreviousValueExisted ? "Reverted to previous registry value." : "Removed added registry value.");
                    }

                    case ActionType.DeleteFile:
                    {
                        if (string.IsNullOrEmpty(action.BackupPath) || !File.Exists(action.BackupPath))
                            return (false, "Quarantined file backup is missing.");
                        Directory.CreateDirectory(Path.GetDirectoryName(action.Target));
                        File.Copy(action.BackupPath, action.Target, true);
                        action.Restored = true;
                        BackupManager.SaveOperation(op);
                        LoggingService.Success($"Restored file {action.Target}");
                        return (true, "File restored to original path.");
                    }

                    case ActionType.DeleteDirectory:
                    {
                        if (string.IsNullOrEmpty(action.BackupPath) || !Directory.Exists(action.BackupPath))
                            return (false, "Quarantined directory backup is missing.");
                        FsUtil.CopyTree(action.BackupPath, action.Target);
                        action.Restored = true;
                        BackupManager.SaveOperation(op);
                        LoggingService.Success($"Restored directory {action.Target}");
                        return (true, "Directory restored to original path.");
                    }

                    case ActionType.DeleteScheduledTask:
                    {
                        if (string.IsNullOrEmpty(action.BackupPath) || !File.Exists(action.BackupPath))
                            return (false, "Task XML backup is missing.");
                        var res = ProcessRunner.Run(ProcessRunner.System32("schtasks.exe"), $"/Create /TN \"{action.Target}\" /XML \"{action.BackupPath}\" /F", 60000);
                        if (res.ExitCode != 0)
                            return (false, "schtasks failed: " + (res.Output + " " + res.Error).Trim());
                        action.Restored = true;
                        BackupManager.SaveOperation(op);
                        LoggingService.Success($"Restored scheduled task {action.Target}");
                        return (true, "Scheduled task restored.");
                    }

                    case ActionType.DisableWindowsFeature:
                    case ActionType.RemoveWindowsCapability:
                    {
                        var (ok, msg, _) = InternetExplorerEngine.Restore(action.Type, action.Target);
                        if (ok)
                        {
                            action.Restored = true;
                            BackupManager.SaveOperation(op);
                            LoggingService.Success($"Restored {action.Target}: {msg}");
                        }
                        return (ok, msg);
                    }

                    default:
                        return (false, $"Restore is not supported for action type {action.Type}.");
                }
            }
            catch (Exception ex)
            {
                LoggingService.Error($"Failed to restore {action.DisplayTarget}", ex);
                return (false, ex.Message);
            }
        }

        public static OperationRecord RestoreOperation(OperationRecord sourceOp, bool registryOnly = false)
        {
            var rec = BackupManager.CreateOperation(registryOnly ? "Registry Restore" : "Operation Restore");
            if (sourceOp == null)
            {
                BackupManager.CompleteOperation(rec, "Failed");
                return rec;
            }

            var candidates = sourceOp.Actions
                .Where(a => a.Restorable && !a.Restored && (!registryOnly ||
                    a.Type == ActionType.DeleteRegistryKey ||
                    a.Type == ActionType.DeleteRegistryValue ||
                    a.Type == ActionType.SetRegistryValue ||
                    a.Type == ActionType.DeleteService))
                .Reverse()
                .ToList();

            foreach (var item in candidates)
            {
                var (ok, msg) = RestoreAction(sourceOp, item);
                rec.Actions.Add(new OperationAction
                {
                    Type = ActionType.Restore,
                    Target = item.DisplayTarget,
                    Status = ok ? ActionStatus.Succeeded : ActionStatus.Failed,
                    Message = msg,
                    Category = item.Category ?? "Recovery"
                });
            }

            if (candidates.Count == 0)
            {
                rec.Notes.Add("No matching restorable items remained in the selected operation.");
                LoggingService.Info("No restorable items matched in operation " + sourceOp.Id);
            }

            BackupManager.CompleteOperation(rec);
            return rec;
        }

        public static string GetRecoveryInstructions(OperationRecord op)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BEdge Recovery Guidance");
            sb.AppendLine("=======================");
            sb.AppendLine();
            sb.AppendLine("1. Automatic Recovery (handled by BEdge):");
            sb.AppendLine("   • Registry keys & values: BEdge exports .reg backups before deletion and can re-import them.");
            sb.AppendLine("   • Scheduled tasks: Exported XML definitions can be re-registered automatically.");
            sb.AppendLine("   • Quarantined files/folders: Small items and quarantined deletions can be restored to their original paths.");
            sb.AppendLine("   • EdgeUpdate DoNotUpdateToEdgeWithChromium policy: Automatically reverted if set by BEdge.");
            sb.AppendLine("   • Internet Explorer 11: Can be re-enabled via Recovery Center (runs DISM /Enable-Feature or /Add-Capability, or Settings → Optional Features).");
            sb.AppendLine();
            sb.AppendLine("2. Items Requiring Manual Reinstall or Windows Repair:");
            sb.AppendLine("   • Microsoft Edge Browser: Once uninstalled, BEdge cannot rebuild the full browser binary from backups.");
            sb.AppendLine("     Download the official installer from: https://www.microsoft.com/edge");
            sb.AppendLine("   • WebView2 Runtime: BEdge never deletes WebView2. If damaged externally, repair or reinstall from:");
            sb.AppendLine("     https://developer.microsoft.com/microsoft-edge/webview2/");
            sb.AppendLine("   • Windows System Files: If Windows components ever report issues, run in an elevated terminal:");
            sb.AppendLine("     DISM /Online /Cleanup-Image /RestoreHealth");
            sb.AppendLine("     sfc /scannow");
            sb.AppendLine("   • Windows System Restore: If BEdge created a restore point, open 'rstrui.exe' to roll back system state.");

            if (op != null)
            {
                var manual = op.Actions.Where(a => a.RequiresManualRepair || (a.Status == ActionStatus.Succeeded && !a.Restorable && a.Type != ActionType.BackupRegistry && a.Type != ActionType.StopProcess && a.Type != ActionType.Verify && a.Type != ActionType.CreateRestorePoint)).ToList();
                if (manual.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine($"3. Non-automatically-restorable items in operation {op.Id}:");
                    foreach (var m in manual.Take(15))
                        sb.AppendLine($"   • [{m.TypeText}] {m.DisplayTarget}");
                    if (manual.Count > 15) sb.AppendLine($"   • … and {manual.Count - 15} more (see operation log).");
                }
            }
            return sb.ToString();
        }
    }
}
