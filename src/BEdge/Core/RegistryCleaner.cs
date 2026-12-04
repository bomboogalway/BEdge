using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;

namespace BEdge.Core
{
    /// <summary>
    /// Finds obsolete, browser-specific Edge registry entries. A key is proposed only when (1) it matches the curated
    /// browser-specific allow-list, (2) the browser channel it belongs to is no longer installed or the executable it
    /// references no longer exists, and (3) it does not belong to WebView2, Edge Update or Windows.
    /// Every key is exported to a .reg backup before it is deleted.
    /// </summary>
    public static class RegistryCleaner
    {
        private static readonly string[] BaseSoftwareRoots =
        {
            @"HKEY_LOCAL_MACHINE\SOFTWARE",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node",
            @"HKEY_CURRENT_USER\Software",
        };

        private static IEnumerable<string> GetSoftwareRoots()
        {
            foreach (var r in BaseSoftwareRoots) yield return r;

            string currentSid = null;
            try { currentSid = WindowsIdentity.GetCurrent().User?.Value; } catch { }

            foreach (var sid in Reg.SubKeys("HKEY_USERS"))
            {
                if (string.IsNullOrEmpty(sid)) continue;
                if (sid.Equals(".DEFAULT", StringComparison.OrdinalIgnoreCase) ||
                    sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(currentSid) && sid.Equals(currentSid, StringComparison.OrdinalIgnoreCase)) continue;
                var sw = $"HKEY_USERS\\{sid}\\Software";
                if (Reg.KeyExists(sw)) yield return sw;
            }
        }

        public static List<LeftoverItem> Scan(ScanResult scan)
        {
            var items = new List<LeftoverItem>();
            var softwareRoots = GetSoftwareRoots().ToList();
            bool Installed(EdgeChannel c) => scan.Installations.Any(i => i.Channel == c && i.FilesPresent);

            foreach (EdgeChannel channel in Enum.GetValues(typeof(EdgeChannel)))
            {
                if (Installed(channel)) continue;
                var name = channel == EdgeChannel.Stable ? "Microsoft Edge" : "Microsoft Edge " + channel;
                var guid = KnownPaths.AppGuid(channel);

                foreach (var root in softwareRoots)
                {
                    // Orphaned uninstall entry (shows up as a broken item in Settings > Apps)
                    var un = root + @"\Microsoft\Windows\CurrentVersion\Uninstall\" + KnownPaths.UninstallKeyName(channel);
                    if (Reg.KeyExists(un))
                    {
                        var exe = KnownPaths.ExtractExe(Reg.GetString(un, "UninstallString"));
                        if (exe == null || !File.Exists(exe))
                            Add(items, un, null, RiskLevel.Safe, channel, $"Orphaned uninstall entry for {name}",
                                "Uninstaller no longer exists: " + (exe ?? "(none)"));
                    }

                    // Edge Update registrations for this browser channel only (never WebView2 / updater GUIDs)
                    foreach (var sub in new[] { "Clients", "ClientState", "ClientStateMedium" })
                    {
                        var k = root + @"\Microsoft\EdgeUpdate\" + sub + "\\" + guid;
                        if (Reg.KeyExists(k))
                            Add(items, k, null, RiskLevel.Advanced, channel, $"Edge Update {sub} registration for {name}",
                                $"{name} files are not present. A stale registration can make Edge Update reinstall or repair the browser.");
                    }

                    // Browser settings key (Software\Microsoft\Edge | Edge Beta | Edge Dev | Edge SxS)
                    var settings = root + @"\Microsoft\" + KnownPaths.ChannelFolder(channel);
                    if (Reg.KeyExists(settings))
                        Add(items, settings, null, RiskLevel.Advanced, channel, $"{name} browser settings",
                            $"{name} is not installed; this key only stores browser-specific state.");

                    // Start menu internet client registration
                    var smi = root + @"\Clients\StartMenuInternet";
                    foreach (var sub in Reg.SubKeys(smi))
                    {
                        if (!sub.Equals(KnownPaths.UninstallKeyName(channel), StringComparison.OrdinalIgnoreCase)
                            && !sub.StartsWith(KnownPaths.UninstallKeyName(channel) + ".", StringComparison.OrdinalIgnoreCase)) continue;
                        var k = smi + "\\" + sub;
                        var cmd = Reg.GetString(k + @"\shell\open\command", "");
                        var exe = KnownPaths.ExtractExe(cmd);
                        if (exe != null && File.Exists(exe)) continue;
                        if (exe != null && !WindowsProtectionEngine.IsBrowserExecutable(exe)) continue;
                        Add(items, k, null, RiskLevel.Safe, channel, $"Default-browser registration for {name}",
                            "Registered browser command points to a missing file: " + (cmd ?? "(none)"));
                    }
                }
            }

            foreach (var root in softwareRoots)
            {
                // ProgIDs (MSEdgeHTM, MSEdgePDF, MSEdgeMHT, channel variants)
                var classes = root + @"\Classes";
                foreach (var sub in Reg.SubKeys(classes).Where(s => s.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase)))
                {
                    var k = classes + "\\" + sub;
                    var cmd = Reg.GetString(k + @"\shell\open\command", "");
                    var exe = KnownPaths.ExtractExe(cmd);
                    if (exe == null || File.Exists(exe) || !WindowsProtectionEngine.IsBrowserExecutable(exe)) continue;
                    Add(items, k, null, RiskLevel.Safe, WindowsProtectionEngine.ChannelFromPath(exe), $"File association '{sub}'",
                        "Opens files with a browser executable that no longer exists: " + exe);
                }

                // App Paths\msedge.exe
                var ap = root + @"\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe";
                if (Reg.KeyExists(ap))
                {
                    var exe = KnownPaths.ExtractExe(Reg.GetString(ap, ""));
                    if (exe != null && !File.Exists(exe) && WindowsProtectionEngine.IsBrowserExecutable(exe))
                        Add(items, ap, null, RiskLevel.Safe, WindowsProtectionEngine.ChannelFromPath(exe), "App Paths entry for msedge.exe",
                            "Points to a missing browser executable: " + exe);
                }

                // Active Setup entry used by the Edge browser to configure new user profiles
                var asu = root + @"\Microsoft\Active Setup\Installed Components\{9459C573-B17A-45AE-9F64-1857B5D58CEE}";
                if (Reg.KeyExists(asu))
                {
                    var exe = KnownPaths.ExtractExe(Reg.GetString(asu, "StubPath"));
                    if (exe != null && !File.Exists(exe) && WindowsProtectionEngine.ChannelFromPath(exe) != null)
                        Add(items, asu, null, RiskLevel.Safe, WindowsProtectionEngine.ChannelFromPath(exe), "Edge browser Active Setup entry",
                            "Runs a missing browser setup program for each new user: " + exe);
                }

                // RegisteredApplications values whose capabilities key is gone
                var ra = root + @"\RegisteredApplications";
                foreach (var v in Reg.ValueNames(ra).Where(v => v.StartsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase)))
                {
                    var target = Reg.GetString(ra, v);
                    if (string.IsNullOrEmpty(target)) continue;
                    var hive = GetUserOrMachineRoot(root);
                    var capKey = hive + target.TrimStart('\\');
                    var clientKey = capKey.EndsWith(@"\Capabilities", StringComparison.OrdinalIgnoreCase) ? capKey.Substring(0, capKey.Length - 13) : capKey;
                    bool orphan = !Reg.KeyExists(capKey) || items.Any(i => i.Kind == LeftoverKind.RegistryKey && i.Path.Equals(clientKey, StringComparison.OrdinalIgnoreCase));
                    if (orphan)
                        Add(items, ra, v, RiskLevel.Safe, null, $"Registered application '{v}'",
                            "Refers to a browser registration that is missing or being removed: " + target);
                }
            }
            return items;
        }

        private static string GetUserOrMachineRoot(string softwareRoot)
        {
            if (softwareRoot.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
                return "HKEY_CURRENT_USER\\";
            if (softwareRoot.StartsWith("HKEY_USERS\\", StringComparison.OrdinalIgnoreCase))
            {
                var idx = softwareRoot.IndexOf('\\', "HKEY_USERS\\".Length);
                return (idx > 0 ? softwareRoot.Substring(0, idx) : softwareRoot) + "\\";
            }
            return "HKEY_LOCAL_MACHINE\\";
        }

        private static void Add(List<LeftoverItem> items, string key, string value, RiskLevel risk, EdgeChannel? channel, string desc, string evidence)
        {
            var reason = WindowsProtectionEngine.CheckRegistryDeletion(key, value);
            if (reason != null) { LoggingService.Debug($"Registry candidate excluded {key} {value}: {reason}"); return; }
            if (items.Any(i => i.Path.Equals(key, StringComparison.OrdinalIgnoreCase) && i.ValueName == value)) return;
            items.Add(new LeftoverItem
            {
                Category = CleanupCategory.Registry,
                Kind = value == null ? LeftoverKind.RegistryKey : LeftoverKind.RegistryValue,
                Risk = risk, Channel = channel, Path = key, ValueName = value, Description = desc, Evidence = evidence
            });
        }

        /// <summary>Backs up and deletes a registry key or value. Deletion never happens without a successful backup.</summary>
        public static OperationAction Delete(LeftoverItem item, OperationRecord op)
        {
            bool isValue = item.Kind == LeftoverKind.RegistryValue;
            var action = new OperationAction { Type = isValue ? ActionType.DeleteRegistryValue : ActionType.DeleteRegistryKey, Target = item.Path, ValueName = item.ValueName };

            var reason = WindowsProtectionEngine.CheckRegistryDeletion(item.Path, item.ValueName);
            if (reason != null)
            {
                action.Status = ActionStatus.Blocked; action.Message = "Blocked by Windows Component Protection: " + reason;
                LoggingService.Warn($"BLOCKED registry {item.Path} {item.ValueName}: {reason}");
                return action;
            }
            if (!Reg.KeyExists(item.Path) || (isValue && !Reg.ValueNames(item.Path).Contains(item.ValueName, StringComparer.OrdinalIgnoreCase)))
            {
                action.Status = ActionStatus.Skipped; action.Message = "Already removed";
                return action;
            }

            var backup = BackupManager.ExportRegistryKey(item.Path, op);
            if (backup == null)
            {
                action.Status = ActionStatus.Skipped; action.Message = "Backup failed, so the entry was left untouched.";
                LoggingService.Warn("Skipped registry deletion (no backup): " + item.Path);
                return action;
            }
            action.BackupPath = backup;

            try
            {
                using var root = Reg.Root(item.Path, out var sub);
                if (isValue)
                {
                    using var k = root.OpenSubKey(sub, true);
                    if (k == null)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = "Could not open registry key for writing.";
                        return action;
                    }
                    var kind = k.GetValueKind(item.ValueName);
                    var data = k.GetValue(item.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    action.PreviousValueExisted = true;
                    action.PreviousValueKind = kind.ToString();
                    action.PreviousValueData = BackupManager.EncodeValue(kind, data);
                    k.DeleteValue(item.ValueName, false);
                }
                else
                {
                    int sep = sub.LastIndexOf('\\');
                    if (sep <= 0)
                    {
                        action.Status = ActionStatus.Blocked;
                        action.Message = "Refused to delete a top-level registry key.";
                        return action;
                    }
                    var parentPath = sub.Substring(0, sep);
                    var leaf = sub.Substring(sep + 1);
                    using var parent = root.OpenSubKey(parentPath, true);
                    if (parent == null)
                    {
                        action.Status = ActionStatus.Failed;
                        action.Message = "Could not open parent registry key for writing.";
                        return action;
                    }
                    parent.DeleteSubKeyTree(leaf, false);
                }
                action.Status = ActionStatus.Succeeded; action.Restorable = true;
                action.Message = "Deleted (backed up to " + Path.GetFileName(backup) + ")";
                LoggingService.Success($"Deleted registry {(isValue ? "value" : "key")} {item.DisplayTarget}");
            }
            catch (UnauthorizedAccessException)
            {
                action.Status = ActionStatus.Failed; action.Message = "Access denied. Run BEdge as administrator, or the key is protected by its owner.";
                LoggingService.Error("Registry access denied: " + item.Path);
            }
            catch (System.Security.SecurityException)
            {
                action.Status = ActionStatus.Failed; action.Message = "Access denied by registry permissions.";
                LoggingService.Error("Registry access denied: " + item.Path);
            }
            catch (Exception ex)
            {
                action.Status = ActionStatus.Failed; action.Message = ex.Message;
                LoggingService.Error("Registry deletion failed for " + item.Path, ex);
            }
            return action;
        }
    }
}
