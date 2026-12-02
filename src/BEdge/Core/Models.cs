using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace BEdge.Core
{
    public enum EdgeChannel { Stable, Beta, Dev, Canary }

    public enum InstallScope { System, User }

    public enum StatusLevel { Good, Warning, Critical, Neutral }

    public enum WebView2Status { Protected, Installed, NotDetected, RequiresAttention }

    public enum ComponentCategory { BrowserSpecific, WebView2, SharedUpdater, WindowsComponent, Other }

    public enum CleanupCategory
    {
        InstallRemnants,
        UserData,
        Cache,
        CrashReports,
        Logs,
        UpdateFiles,
        Shortcuts,
        StartupEntries,
        ScheduledTasks,
        Services,
        Registry
    }

    public enum CleanupMode { Safe, Advanced, Custom }

    public enum RiskLevel { Safe, Advanced }

    public enum LeftoverKind { File, Directory, RegistryKey, RegistryValue, ScheduledTask, Service }

    public enum IeRemovalMethod { DisableOptionalFeature, RemoveCapability }

    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class SystemInfo
    {
        public string ProductName { get; set; }
        public string DisplayVersion { get; set; }
        public string EditionId { get; set; }
        public int Build { get; set; }
        public int Ubr { get; set; }
        public string Architecture { get; set; }
        public bool Is64BitOS { get; set; }
        public bool IsWindows11 => Build >= 22000;
        public bool IsAdministrator { get; set; }
        public string ProcessArchitecture => Environment.Is64BitProcess ? "x64" : "x86";
        public bool IsSupportedArchitecture => Is64BitOS ? Architecture == "x64" : Architecture == "x86";
        public bool IsSupportedOS => Build >= 10240;
        public string MachineName { get; set; }
        public string UserName { get; set; }

        public string FriendlyName
        {
            get
            {
                var name = ProductName ?? "Windows";
                // ProductName in the registry still says "Windows 10" on Windows 11.
                if (IsWindows11 && name.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                    name = "Windows 11" + name.Substring("Windows 10".Length);
                return name;
            }
        }

        public string Summary => $"{FriendlyName} {DisplayVersion} (build {Build}.{Ubr}, {Architecture})";
    }

    public sealed class EdgeInstallation
    {
        public EdgeChannel Channel { get; set; }
        public InstallScope Scope { get; set; }
        public string Version { get; set; }
        public string ApplicationDir { get; set; }
        public string ExePath { get; set; }
        public string UninstallKeyPath { get; set; }
        public string UninstallString { get; set; }
        public bool NoRemove { get; set; }
        public bool FilesPresent { get; set; }
        public bool Registered { get; set; }
        public long SizeBytes { get; set; }
        public string UserDataDir { get; set; }
        public string ClientsKeyPath { get; set; }

        public bool IsInstalled => FilesPresent;
        public bool IsPartial => FilesPresent != Registered;
        public string DisplayName => Channel == EdgeChannel.Stable ? "Microsoft Edge" : "Microsoft Edge " + Channel;
        public string ScopeText => Scope == InstallScope.System ? "System-level (all users)" : "Per-user";
        public string StateText => FilesPresent && Registered ? "Installed"
                                 : FilesPresent ? "Installed (not registered)"
                                 : Registered ? "Partially removed (registration only)"
                                 : "Not installed";
        public string SizeText => Format.Bytes(SizeBytes);
    }

    public sealed class WebView2Dependent
    {
        public string Name { get; set; }
        public string Evidence { get; set; }
        public string Path { get; set; }
    }

    public sealed class WebView2Info
    {
        public bool Installed { get; set; }
        public string Version { get; set; }
        public InstallScope Scope { get; set; }
        public string ApplicationDir { get; set; }
        public bool RuntimeFilesPresent { get; set; }
        public bool Registered { get; set; }
        public bool UpdaterPresent { get; set; }
        public WebView2Status Status { get; set; }
        public string StatusText { get; set; }
        public string UninstallKeyPath { get; set; }
        public string UninstallString { get; set; }
        public bool NoRemove { get; set; }
        public long SizeBytes { get; set; }
        public string SizeText => Format.Bytes(SizeBytes);
        public List<string> Notes { get; set; } = new List<string>();
        public List<WebView2Dependent> Dependents { get; set; } = new List<WebView2Dependent>();
    }

    public sealed class EdgeUpdateInfo
    {
        public bool Installed { get; set; }
        public string Version { get; set; }
        public string InstallDir { get; set; }
        public bool RequiredByWebView2 { get; set; }
    }

    public sealed class EdgeProcessInfo
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string Path { get; set; }
        public ComponentCategory Category { get; set; }
        public EdgeChannel? Channel { get; set; }
    }

    public sealed class EdgeTaskInfo
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Command { get; set; }
        public string State { get; set; }
        public ComponentCategory Category { get; set; }
    }

    public sealed class EdgeServiceInfo
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string ImagePath { get; set; }
        public string StartType { get; set; }
        public string Status { get; set; }
        public bool ImageExists { get; set; }
        public ComponentCategory Category { get; set; }
    }

    public sealed class StartupEntry
    {
        public string KeyPath { get; set; }
        public string ValueName { get; set; }
        public string Command { get; set; }
        public bool TargetExists { get; set; }
    }

    public sealed class PolicyEntry
    {
        public string KeyPath { get; set; }
        public string ValueName { get; set; }
        public string Value { get; set; }
    }

    public sealed class ProtectedComponent
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string State { get; set; }
        public bool Healthy { get; set; }
        public bool Present { get; set; }
        public string Key { get; set; }
    }

    public sealed class InternetExplorerInfo
    {
        public bool Detected { get; set; }
        public string Version { get; set; }
        public bool ExePresent64 { get; set; }
        public bool ExePresent32 { get; set; }
        public string FeatureState { get; set; } = "Unknown";
        public string CapabilityState { get; set; } = "Unknown";
        public bool FeatureEnabled { get; set; }
        public bool CapabilityInstalled { get; set; }
        public bool RestartPending { get; set; }
        public long SizeBytes { get; set; }
        public int RunningProcessCount { get; set; }
        public string StatusText { get; set; } = "Not Detected";
        public List<string> Notes { get; set; } = new List<string>();

        public bool CanSafelyUninstall => FeatureEnabled || CapabilityInstalled;
        public string SizeText => Format.Bytes(SizeBytes);
    }

    /// <summary>A single cleanup candidate. Every candidate carries the evidence that made BEdge consider it browser-specific.</summary>
    public sealed class LeftoverItem : ObservableObject
    {
        private bool _isSelected;
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public CleanupCategory Category { get; set; }
        public LeftoverKind Kind { get; set; }
        public RiskLevel Risk { get; set; }
        public string Path { get; set; }
        public string ValueName { get; set; }
        public string Description { get; set; }
        public string Evidence { get; set; }
        public long SizeBytes { get; set; }
        public EdgeChannel? Channel { get; set; }

        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
        public string SizeText => SizeBytes > 0 ? Format.Bytes(SizeBytes) : "";
        public string CategoryText => Format.Category(Category);
        public string RiskText => Risk == RiskLevel.Safe ? "Safe" : "Advanced";
        public string KindText => Kind switch
        {
            LeftoverKind.RegistryKey => "Registry key",
            LeftoverKind.RegistryValue => "Registry value",
            LeftoverKind.ScheduledTask => "Scheduled task",
            _ => Kind.ToString()
        };
        public string DisplayTarget => ValueName == null ? Path : Path + "  →  " + ValueName;
    }

    public sealed class ScanResult
    {
        public DateTime Time { get; set; } = DateTime.Now;
        public TimeSpan Duration { get; set; }
        public SystemInfo System { get; set; }
        public List<EdgeInstallation> Installations { get; set; } = new List<EdgeInstallation>();
        public WebView2Info WebView2 { get; set; } = new WebView2Info();
        public EdgeUpdateInfo EdgeUpdate { get; set; } = new EdgeUpdateInfo();
        public List<EdgeProcessInfo> Processes { get; set; } = new List<EdgeProcessInfo>();
        public List<EdgeTaskInfo> Tasks { get; set; } = new List<EdgeTaskInfo>();
        public List<EdgeServiceInfo> Services { get; set; } = new List<EdgeServiceInfo>();
        public List<StartupEntry> StartupEntries { get; set; } = new List<StartupEntry>();
        public List<PolicyEntry> Policies { get; set; } = new List<PolicyEntry>();
        public List<ProtectedComponent> ProtectedComponents { get; set; } = new List<ProtectedComponent>();
        public InternetExplorerInfo InternetExplorer { get; set; } = new InternetExplorerInfo();
        public List<LeftoverItem> Leftovers { get; set; } = new List<LeftoverItem>();
        public List<string> Warnings { get; set; } = new List<string>();

        public IEnumerable<EdgeInstallation> InstalledBrowsers => Installations.Where(i => i.FilesPresent);
        public bool AnyBrowserInstalled => Installations.Any(i => i.FilesPresent);
        public EdgeInstallation Stable => Installations.FirstOrDefault(i => i.Channel == EdgeChannel.Stable && i.FilesPresent)
                                          ?? Installations.FirstOrDefault(i => i.Channel == EdgeChannel.Stable);
        public long BrowserBytes => InstalledBrowsers.Sum(i => i.SizeBytes);
        public long LeftoverBytes => Leftovers.Sum(l => l.SizeBytes);
        public long EstimatedRemovableBytes => BrowserBytes + LeftoverBytes;
        public IEnumerable<LeftoverItem> RegistryItems => Leftovers.Where(l => l.Kind == LeftoverKind.RegistryKey || l.Kind == LeftoverKind.RegistryValue);
        public IEnumerable<LeftoverItem> FileItems => Leftovers.Where(l => l.Kind != LeftoverKind.RegistryKey && l.Kind != LeftoverKind.RegistryValue);
    }

    // ------------------------------------------------------------------ Operations / recovery

    public enum ActionType
    {
        CreateRestorePoint,
        BackupRegistry,
        StopProcess,
        RunUninstaller,
        DeleteFile,
        DeleteDirectory,
        DeleteRegistryKey,
        DeleteRegistryValue,
        SetRegistryValue,
        DeleteScheduledTask,
        DeleteService,
        DisableWindowsFeature,
        RemoveWindowsCapability,
        Verify,
        Restore
    }

    public enum ActionStatus { Pending, Succeeded, Failed, Skipped, Blocked }

    [DataContract]
    public sealed class OperationAction
    {
        [DataMember(Order = 1)] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember(Order = 2)] public ActionType Type { get; set; }
        [DataMember(Order = 3)] public string Target { get; set; }
        [DataMember(Order = 4)] public string ValueName { get; set; }
        [DataMember(Order = 5)] public ActionStatus Status { get; set; }
        [DataMember(Order = 6)] public string Message { get; set; }
        [DataMember(Order = 7)] public string BackupPath { get; set; }
        [DataMember(Order = 8)] public bool Restorable { get; set; }
        [DataMember(Order = 9)] public bool RequiresManualRepair { get; set; }
        [DataMember(Order = 10)] public long Bytes { get; set; }
        [DataMember(Order = 11)] public DateTime Time { get; set; } = DateTime.Now;
        [DataMember(Order = 12)] public bool Restored { get; set; }
        [DataMember(Order = 13)] public string PreviousValueKind { get; set; }
        [DataMember(Order = 14)] public string PreviousValueData { get; set; }
        [DataMember(Order = 15)] public bool PreviousValueExisted { get; set; }
        [DataMember(Order = 16)] public string Category { get; set; }

        public string TypeText => Type.ToString();
        public string DisplayTarget => ValueName == null ? Target : Target + " → " + ValueName;
    }

    [DataContract]
    public sealed class OperationRecord
    {
        [DataMember(Order = 1)] public string Id { get; set; }
        [DataMember(Order = 2)] public string Kind { get; set; }
        [DataMember(Order = 3)] public DateTime StartTime { get; set; }
        [DataMember(Order = 4)] public DateTime? EndTime { get; set; }
        [DataMember(Order = 5)] public string Machine { get; set; }
        [DataMember(Order = 6)] public string User { get; set; }
        [DataMember(Order = 7)] public string AppVersion { get; set; }
        [DataMember(Order = 8)] public string Status { get; set; }
        [DataMember(Order = 9)] public List<OperationAction> Actions { get; set; } = new List<OperationAction>();
        [DataMember(Order = 10)] public string Directory { get; set; }
        [DataMember(Order = 11)] public string LogFile { get; set; }
        [DataMember(Order = 12)] public string WindowsVersion { get; set; }
        [DataMember(Order = 13)] public List<string> Notes { get; set; } = new List<string>();
        [DataMember(Order = 14)] public bool RestartRequired { get; set; }

        public int Succeeded => Actions.Count(a => a.Status == ActionStatus.Succeeded);
        public int Failed => Actions.Count(a => a.Status == ActionStatus.Failed);
        public int Skipped => Actions.Count(a => a.Status == ActionStatus.Skipped || a.Status == ActionStatus.Blocked);
        public bool HasRestorable => Actions.Any(a => a.Restorable && !a.Restored);
        public string Title => $"{StartTime:yyyy-MM-dd HH:mm:ss} — {Kind}";
        public string Summary => $"{Status} · {Succeeded} succeeded · {Failed} failed · {Skipped} skipped";
        public long BytesFreed => Actions.Where(a => a.Status == ActionStatus.Succeeded).Sum(a => a.Bytes);
    }

    public sealed class RemovalOptions
    {
        public List<EdgeChannel> Channels { get; set; } = new List<EdgeChannel>();
        public bool StopProcesses { get; set; } = true;
        public bool CleanLeftoversAfter { get; set; } = true;
        public CleanupMode CleanupMode { get; set; } = CleanupMode.Safe;
        public HashSet<CleanupCategory> CleanupCategories { get; set; } = new HashSet<CleanupCategory>();
        public bool BlockReinstall { get; set; }
        public bool CreateRestorePoint { get; set; } = true;
        public bool Silent { get; set; }
    }

    public sealed class ProgressInfo
    {
        public double Percent { get; set; }
        public string Message { get; set; }
        public ProgressInfo(double percent, string message) { Percent = percent; Message = message; }
    }

    public sealed class SafetyCheck
    {
        public string Name { get; set; }
        public bool Passed { get; set; }
        public bool Blocking { get; set; }
        public string Detail { get; set; }
        public string Icon => Passed ? "\uE73E" : Blocking ? "\uE711" : "\uE7BA";
    }

    public sealed class VerificationResult
    {
        public List<SafetyCheck> Checks { get; set; } = new List<SafetyCheck>();
        public bool AllPassed => Checks.All(c => c.Passed);
    }

    public static class Format
    {
        public static string Bytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return i == 0 ? $"{bytes} B" : $"{v:0.0} {u[i]}";
        }

        public static string Category(CleanupCategory c) => c switch
        {
            CleanupCategory.InstallRemnants => "Installation remnants",
            CleanupCategory.UserData => "Browser user data (profiles)",
            CleanupCategory.Cache => "Browser caches",
            CleanupCategory.CrashReports => "Crash reports",
            CleanupCategory.Logs => "Browser logs",
            CleanupCategory.UpdateFiles => "Obsolete update files",
            CleanupCategory.Shortcuts => "Broken shortcuts",
            CleanupCategory.StartupEntries => "Startup entries",
            CleanupCategory.ScheduledTasks => "Scheduled tasks",
            CleanupCategory.Services => "Orphaned services",
            CleanupCategory.Registry => "Registry entries",
            _ => c.ToString()
        };
    }
}
