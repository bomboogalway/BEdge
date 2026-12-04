using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.Serialization;
using System.Text;
using Microsoft.Win32;

namespace BEdge.Core
{
    [DataContract]
    public sealed class AppSettings
    {
        [DataMember] public string Theme { get; set; } = "Dark";
        [DataMember] public bool QuarantineFiles { get; set; } = false;
        [DataMember] public bool CreateRestorePoint { get; set; } = true;
        [DataMember] public bool EnableAnimations { get; set; } = true;
        [DataMember] public bool AutoScanOnStartup { get; set; } = true;
        [DataMember] public bool AutoScanOnWizardEnter { get; set; } = true;
        [DataMember] public string DefaultCleanupMode { get; set; } = "Safe";
        [DataMember] public bool CheckForUpdates { get; set; } = true;
        [DataMember] public bool EnableUpdateNotifications { get; set; } = true;
        [DataMember] public int UpdateCheckIntervalHours { get; set; } = 6;
        [DataMember] public bool RequireAuthenticodeSignature { get; set; } = false;
        [DataMember] public DateTime? LastUpdateCheck { get; set; }
        [DataMember] public string SkippedUpdateVersion { get; set; }
        [DataMember] public string UpdateManifestUrl { get; set; } = UpdateManager.DefaultManifestUrl;
        [DataMember] public string BroadcastFeedUrl { get; set; } = BroadcastNotificationManager.DefaultFeedUrl;
        [DataMember] public List<string> SeenNotificationIds { get; set; } = new List<string>();
        [DataMember] public DateTime? LastScan { get; set; }
        [DataMember] public string LastScanSummary { get; set; }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext ctx)
        {
            Theme = "Dark";
            CreateRestorePoint = true;
            EnableAnimations = true;
            AutoScanOnStartup = true;
            AutoScanOnWizardEnter = true;
            DefaultCleanupMode = "Safe";
            CheckForUpdates = true;
            EnableUpdateNotifications = true;
            UpdateCheckIntervalHours = 6;
            RequireAuthenticodeSignature = false;
            UpdateManifestUrl = UpdateManager.DefaultManifestUrl;
            BroadcastFeedUrl = BroadcastNotificationManager.DefaultFeedUrl;
            SeenNotificationIds = new List<string>();
        }

        private static AppSettings _current;
        public static AppSettings Current => _current ??= Load();

        public static AppSettings Load()
        {
            var legacyUrls = new[]
            {
                "https://github.com/bedge-project/bedge/releases/latest/download/bedge-update.json",
                "https://bomboogalway.com/bedge/bedge-update.json"
            };
            try
            {
                if (File.Exists(KnownPaths.SettingsFile))
                {
                    var loaded = JsonUtil.Load<AppSettings>(KnownPaths.SettingsFile) ?? new AppSettings();
                    loaded.Theme = "Dark";
                    loaded.RequireAuthenticodeSignature = false;
                    if (string.IsNullOrWhiteSpace(loaded.UpdateManifestUrl)
                        || legacyUrls.Any(u => string.Equals(loaded.UpdateManifestUrl.Trim(), u, StringComparison.OrdinalIgnoreCase)))
                    {
                        loaded.UpdateManifestUrl = UpdateManager.DefaultManifestUrl;
                    }
                    if (loaded.UpdateCheckIntervalHours <= 0)
                        loaded.UpdateCheckIntervalHours = 6;
                    if (string.IsNullOrWhiteSpace(loaded.BroadcastFeedUrl))
                        loaded.BroadcastFeedUrl = BroadcastNotificationManager.DefaultFeedUrl;
                    if (loaded.SeenNotificationIds == null)
                        loaded.SeenNotificationIds = new List<string>();
                    return loaded;
                }
            }
            catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try { JsonUtil.Save(this, KnownPaths.SettingsFile); } catch (Exception ex) { LoggingService.Warn("Could not save settings: " + ex.Message); }
        }

        public void ResetToDefaults()
        {
            Theme = "Dark";
            QuarantineFiles = false;
            CreateRestorePoint = true;
            EnableAnimations = true;
            AutoScanOnStartup = true;
            AutoScanOnWizardEnter = true;
            DefaultCleanupMode = "Safe";
            CheckForUpdates = true;
            EnableUpdateNotifications = true;
            UpdateCheckIntervalHours = 6;
            RequireAuthenticodeSignature = false;
            LastUpdateCheck = null;
            SkippedUpdateVersion = null;
            UpdateManifestUrl = UpdateManager.DefaultManifestUrl;
            BroadcastFeedUrl = BroadcastNotificationManager.DefaultFeedUrl;
            SeenNotificationIds = new List<string>();
            Save();
        }
    }

    public sealed class QuarantineResult
    {
        public long Bytes { get; set; }
        public string QuarantinePath { get; set; }
        public List<string> Failures { get; set; } = new List<string>();
    }

    /// <summary>Creates operation records, registry/task backups, file quarantine and System Restore points.</summary>
    public static class BackupManager
    {
        private static readonly object Sync = new object();
        private const long AlwaysQuarantineBelow = 4 * 1024 * 1024; // small items (shortcuts, logs) are always restorable

        public static string AppVersion => typeof(BackupManager).Assembly.GetName().Version.ToString(3);

        public static OperationRecord CreateOperation(string kind, SystemInfo sys = null)
        {
            var id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + kind.Replace(" ", "");
            var dir = Path.Combine(KnownPaths.OperationsDir, id);
            Directory.CreateDirectory(dir);
            var op = new OperationRecord
            {
                Id = id,
                Kind = kind,
                StartTime = DateTime.Now,
                Machine = Environment.MachineName,
                User = Environment.UserDomainName + "\\" + Environment.UserName,
                AppVersion = AppVersion,
                Status = "Running",
                Directory = dir,
                LogFile = Path.Combine(dir, "operation.log"),
                WindowsVersion = (sys ?? EdgeDetectionEngine.GetSystemInfo()).Summary
            };
            LoggingService.BeginOperationLog(op.LogFile);
            LoggingService.Info($"=== BEdge {AppVersion} — {kind} operation {id} started ===");
            LoggingService.Info("Operation folder: " + dir);
            SaveOperation(op);
            return op;
        }

        public static void SaveOperation(OperationRecord op)
        {
            lock (Sync)
            {
                try { JsonUtil.Save(op, Path.Combine(op.Directory, "operation.json")); }
                catch (Exception ex) { LoggingService.Warn("Could not save operation record: " + ex.Message); }
            }
        }

        public static void CompleteOperation(OperationRecord op, string status = null)
        {
            op.EndTime = DateTime.Now;
            op.Status = status ?? (op.Failed > 0 ? "Completed with errors" : "Completed");
            LoggingService.Info($"=== Operation {op.Id} finished: {op.Summary} ===");
            SaveOperation(op);
            LoggingService.EndOperationLog();
        }

        // ------------------------------------------------------------------ registry

        public static string ExportRegistryKey(string key, OperationRecord op)
        {
            try
            {
                var dir = KnownPaths.Ensure(Path.Combine(op.Directory, "registry"));
                var existing = op.Actions.FirstOrDefault(a => a.Type == ActionType.BackupRegistry && a.Target.Equals(key, StringComparison.OrdinalIgnoreCase) && a.Status == ActionStatus.Succeeded);
                if (existing != null && File.Exists(existing.BackupPath)) return existing.BackupPath;

                var n = Directory.GetFiles(dir, "*.reg").Length + 1;
                var safe = new string(key.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c).ToArray());
                if (safe.Length > 120) safe = safe.Substring(safe.Length - 120);
                var file = Path.Combine(dir, $"{n:000}_{safe}.reg");
                var regFlag = Environment.Is64BitOperatingSystem ? " /reg:64" : "";
                var r = ProcessRunner.Run(ProcessRunner.System32("reg.exe"), $"export \"{key}\" \"{file}\" /y{regFlag}", 60000);
                var ok = r.ExitCode == 0 && File.Exists(file) && new FileInfo(file).Length > 0;
                op.Actions.Add(new OperationAction
                {
                    Type = ActionType.BackupRegistry, Target = key, BackupPath = ok ? file : null,
                    Status = ok ? ActionStatus.Succeeded : ActionStatus.Failed,
                    Message = ok ? "Exported to " + Path.GetFileName(file) : "reg export failed: " + r.Output.Trim() + r.Error
                });
                if (ok) LoggingService.Info($"Backed up {key} → {file}");
                else LoggingService.Error($"Registry backup failed for {key}: {r.Output.Trim()}");
                return ok ? file : null;
            }
            catch (Exception ex)
            {
                LoggingService.Error("Registry backup failed for " + key, ex);
                return null;
            }
        }

        public static string EncodeValue(RegistryValueKind kind, object data)
        {
            switch (kind)
            {
                case RegistryValueKind.MultiString: return string.Join("\0", (string[])data);
                case RegistryValueKind.Binary: return Convert.ToBase64String((byte[])data ?? new byte[0]);
                case RegistryValueKind.DWord: return Convert.ToString((int)data);
                case RegistryValueKind.QWord: return Convert.ToString((long)data);
                default: return data?.ToString() ?? "";
            }
        }

        public static object DecodeValue(RegistryValueKind kind, string data)
        {
            switch (kind)
            {
                case RegistryValueKind.MultiString: return data.Split('\0');
                case RegistryValueKind.Binary: return Convert.FromBase64String(data);
                case RegistryValueKind.DWord: return int.Parse(data);
                case RegistryValueKind.QWord: return long.Parse(data);
                default: return data;
            }
        }

        /// <summary>Sets a registry value and records its previous state so it can be restored exactly.</summary>
        public static OperationAction SetValue(string key, string name, RegistryValueKind kind, object value, OperationRecord op, string description)
        {
            var action = new OperationAction { Type = ActionType.SetRegistryValue, Target = key, ValueName = name, Category = "Policy" };
            try
            {
                if (Reg.KeyExists(key)) ExportRegistryKey(key, op);
                using var root = Reg.Root(key, out var sub);
                using var k = root.CreateSubKey(sub, true);
                if (k.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    var prevKind = k.GetValueKind(name);
                    action.PreviousValueExisted = true;
                    action.PreviousValueKind = prevKind.ToString();
                    action.PreviousValueData = EncodeValue(prevKind, k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                }
                k.SetValue(name, value, kind);
                action.Status = ActionStatus.Succeeded; action.Restorable = true; action.Message = description;
                LoggingService.Success($"Set {key}\\{name} = {value} ({description})");
            }
            catch (Exception ex)
            {
                action.Status = ActionStatus.Failed; action.Message = ex.Message;
                LoggingService.Error($"Failed to set {key}\\{name}", ex);
            }
            op.Actions.Add(action);
            SaveOperation(op);
            return action;
        }

        // ------------------------------------------------------------------ scheduled tasks

        public static string ExportTask(string taskPath, OperationRecord op)
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                var idx = taskPath.LastIndexOf('\\');
                var folderPath = idx <= 0 ? "\\" : taskPath.Substring(0, idx);
                var name = taskPath.Substring(idx + 1);
                dynamic folder = svc.GetFolder(folderPath);
                dynamic task = folder.GetTask(name);
                string xml = task.Xml;
                var dir = KnownPaths.Ensure(Path.Combine(op.Directory, "tasks"));
                var file = Path.Combine(dir, string.Concat(name.Split(Path.GetInvalidFileNameChars())) + ".xml");
                File.WriteAllText(file, xml, Encoding.Unicode);
                LoggingService.Info($"Backed up scheduled task {taskPath} → {file}");
                return file;
            }
            catch (Exception ex)
            {
                LoggingService.Warn($"Could not export task {taskPath}: {ex.Message}");
                return null;
            }
        }

        // ------------------------------------------------------------------ files

        public static QuarantineResult QuarantineOrDelete(string path, bool isDir, OperationRecord op)
        {
            var result = new QuarantineResult();
            long size = FsUtil.PathSize(path);
            bool quarantine = AppSettings.Current.QuarantineFiles || size <= AlwaysQuarantineBelow;

            if (quarantine)
            {
                var qdir = KnownPaths.Ensure(Path.Combine(op.Directory, "quarantine", Guid.NewGuid().ToString("N").Substring(0, 8)));
                var dest = Path.Combine(qdir, Path.GetFileName(path));
                try
                {
                    if (isDir) Directory.Move(path, dest); else File.Move(path, dest);
                    result.Bytes = size; result.QuarantinePath = dest;
                    return result;
                }
                catch
                {
                    // Different volume or files in use: copy to quarantine, then delete what can be deleted.
                    try
                    {
                        if (isDir) FsUtil.CopyTree(path, dest); else File.Copy(path, dest, true);
                        result.QuarantinePath = dest;
                    }
                    catch (Exception ex) { LoggingService.Warn("Quarantine copy failed, deleting without quarantine: " + ex.Message); }
                }
            }

            if (isDir)
            {
                var (bytes, failures) = FsUtil.DeleteTree(path);
                result.Bytes = bytes; result.Failures = failures;
            }
            else
            {
                try
                {
                    var fi = new FileInfo(path);
                    if (fi.IsReadOnly) fi.IsReadOnly = false;
                    fi.Delete();
                    result.Bytes = size;
                }
                catch (Exception ex) { result.Failures.Add(path + ": " + ex.Message); }
            }
            return result;
        }

        // ------------------------------------------------------------------ System Restore

        public static OperationAction CreateRestorePoint(string description, OperationRecord op)
        {
            var action = new OperationAction { Type = ActionType.CreateRestorePoint, Target = "System Restore", Category = "Backup" };
            try
            {
                int before = CountRestorePoints();
                using var mc = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
                using var inParams = mc.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = description;
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                using var outParams = mc.InvokeMethod("CreateRestorePoint", inParams, null);
                var rv = Convert.ToUInt32(outParams["ReturnValue"]);
                int after = CountRestorePoints();
                if (rv == 0 && after > before)
                {
                    action.Status = ActionStatus.Succeeded; action.Message = "System Restore point created: " + description;
                    LoggingService.Success(action.Message);
                }
                else if (rv == 0)
                {
                    action.Status = ActionStatus.Skipped;
                    action.Message = "Windows did not create a new restore point (one was created in the last 24 hours, or System Protection is turned off for drive C:). BEdge's own backups are still created.";
                    LoggingService.Warn(action.Message);
                }
                else
                {
                    action.Status = ActionStatus.Failed;
                    action.Message = $"System Restore returned error {rv}. System Protection may be disabled. BEdge's own backups are still created.";
                    LoggingService.Warn(action.Message);
                }
            }
            catch (Exception ex)
            {
                action.Status = ActionStatus.Failed;
                action.Message = "System Restore unavailable: " + ex.Message;
                LoggingService.Warn(action.Message);
            }
            op.Actions.Add(action);
            SaveOperation(op);
            return action;
        }

        private static int CountRestorePoints()
        {
            try
            {
                using var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\default"), new ObjectQuery("SELECT SequenceNumber FROM SystemRestore"));
                return s.Get().Count;
            }
            catch { return -1; }
        }
    }
}
