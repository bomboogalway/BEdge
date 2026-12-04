using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    /// <summary>Detects Windows, every Edge channel/scope, WebView2, processes, tasks, services, startup entries and policies.</summary>
    public static class EdgeDetectionEngine
    {
        public static SystemInfo GetSystemInfo()
        {
            const string cv = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            var info = new SystemInfo
            {
                ProductName = Reg.GetString(cv, "ProductName"),
                DisplayVersion = Reg.GetString(cv, "DisplayVersion") ?? Reg.GetString(cv, "ReleaseId") ?? "",
                EditionId = Reg.GetString(cv, "EditionID"),
                Build = int.TryParse(Reg.GetString(cv, "CurrentBuildNumber") ?? Reg.GetString(cv, "CurrentBuild"), out var b) ? b : Environment.OSVersion.Version.Build,
                Ubr = Reg.GetInt(cv, "UBR") ?? 0,
                Is64BitOS = Environment.Is64BitOperatingSystem,
                IsAdministrator = Elevation.IsAdministrator(),
                MachineName = Environment.MachineName,
                UserName = Environment.UserDomainName + "\\" + Environment.UserName,
            };
            var arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            info.Architecture = arch.ToUpperInvariant() switch { "AMD64" => "x64", "ARM64" => "ARM64", "X86" => "x86", _ => arch };
            return info;
        }

        public static async Task<ScanResult> ScanAsync(IProgress<ProgressInfo> progress = null, CancellationToken ct = default)
        {
            return await Task.Run(() => Scan(progress, ct), ct).ConfigureAwait(false);
        }

        public static ScanResult Scan(IProgress<ProgressInfo> progress = null, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            var r = new ScanResult();
            void Step(double p, string m) { progress?.Report(new ProgressInfo(p, m)); LoggingService.Info(m); }

            Step(2, "Detecting Windows version…");
            r.System = GetSystemInfo();
            LoggingService.Info("System: " + r.System.Summary + (r.System.IsAdministrator ? " (administrator)" : " (standard user)"));
            if (!r.System.IsSupportedArchitecture) r.Warnings.Add($"BEdge supports 64-bit (x64) and 32-bit (x86) Windows. Detected architecture: {r.System.Architecture}.");
            if (!r.System.IsSupportedOS) r.Warnings.Add("This Windows version is older than Windows 10 and is not supported.");

            // Launch read-only DISM IE servicing detection in parallel with non-DISM Edge/WebView2 scans.
            var ieTask = Task.Run(() => InternetExplorerEngine.Detect(r.System.IsAdministrator, ct), ct);

            ct.ThrowIfCancellationRequested();
            Step(8, "Detecting Microsoft Edge installations…");
            r.Installations = DetectInstallations(ct);
            foreach (var i in r.Installations)
                LoggingService.Info($"  {i.DisplayName} [{i.ScopeText}] {i.Version} — {i.StateText} — {i.ApplicationDir}");
            if (r.Installations.Count == 0) LoggingService.Info("  No Microsoft Edge browser installation found.");

            ct.ThrowIfCancellationRequested();
            Step(25, "Detecting Microsoft Edge Update…");
            r.EdgeUpdate = DetectEdgeUpdate();

            ct.ThrowIfCancellationRequested();
            Step(30, "Checking WebView2 Runtime and dependent applications…");
            r.WebView2 = WebView2ProtectionEngine.Detect(ct);
            r.EdgeUpdate.RequiredByWebView2 = r.WebView2.Installed;
            LoggingService.Info($"  WebView2: {r.WebView2.StatusText} {r.WebView2.Version} — {r.WebView2.Dependents.Count} dependent app(s) found");

            ct.ThrowIfCancellationRequested();
            Step(50, "Enumerating Edge processes…");
            r.Processes = DetectProcesses();

            Step(55, "Enumerating scheduled tasks…");
            r.Tasks = DetectScheduledTasks();

            Step(60, "Enumerating services…");
            r.Services = DetectServices();

            Step(64, "Enumerating startup entries and policies…");
            r.StartupEntries = DetectStartupEntries();
            r.Policies = DetectPolicies();

            ct.ThrowIfCancellationRequested();
            Step(68, "Checking protected Windows components…");
            r.ProtectedComponents = WindowsProtectionEngine.Snapshot(r.System);

            ct.ThrowIfCancellationRequested();
            Step(71, "Finalizing Internet Explorer 11 servicing state…");
            r.InternetExplorer = ieTask.GetAwaiter().GetResult();
            LoggingService.Info($"  Internet Explorer: {r.InternetExplorer.StatusText} (Feature={r.InternetExplorer.FeatureState}, Capability={r.InternetExplorer.CapabilityState})");

            ct.ThrowIfCancellationRequested();
            Step(74, "Scanning for leftover files…");
            r.Leftovers.AddRange(LeftoverScanner.Scan(r, ct));

            ct.ThrowIfCancellationRequested();
            Step(90, "Scanning registry for obsolete browser entries…");
            r.Leftovers.AddRange(RegistryCleaner.Scan(r));

            r.Duration = sw.Elapsed;
            Step(100, $"Scan complete in {sw.Elapsed.TotalSeconds:0.0}s — {r.InstalledBrowsers.Count()} browser installation(s), {r.Leftovers.Count} cleanup candidate(s).");
            return r;
        }

        // ------------------------------------------------------------------ installations

        public static List<EdgeInstallation> DetectInstallations(CancellationToken ct = default)
        {
            var list = new List<EdgeInstallation>();
            foreach (EdgeChannel channel in Enum.GetValues(typeof(EdgeChannel)))
            {
                foreach (InstallScope scope in Enum.GetValues(typeof(InstallScope)))
                {
                    ct.ThrowIfCancellationRequested();
                    var inst = DetectOne(channel, scope);
                    if (inst != null) list.Add(inst);
                }
            }
            return list;
        }

        private static EdgeInstallation DetectOne(EdgeChannel channel, InstallScope scope)
        {
            var uninstallName = KnownPaths.UninstallKeyName(channel);
            string[] uninstallRoots = scope == InstallScope.System
                ? new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" }
                : new[] { @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall" };
            string[] clientRoots = scope == InstallScope.System
                ? new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate\Clients" }
                : new[] { @"HKEY_CURRENT_USER\Software\Microsoft\EdgeUpdate\Clients" };
            string[] dirRoots = scope == InstallScope.System
                ? new[] { KnownPaths.SystemInstallRoot(channel), Path.Combine(KnownPaths.MicrosoftX64, KnownPaths.ChannelFolder(channel)) }
                : new[] { KnownPaths.UserInstallRoot(channel) };

            var inst = new EdgeInstallation { Channel = channel, Scope = scope, UserDataDir = KnownPaths.UserDataDir(channel) };

            foreach (var root in uninstallRoots)
            {
                var key = root + "\\" + uninstallName;
                if (!Reg.KeyExists(key)) continue;
                inst.UninstallKeyPath = key;
                inst.UninstallString = Reg.GetString(key, "UninstallString");
                inst.NoRemove = Reg.GetInt(key, "NoRemove") == 1;
                inst.Version = Reg.GetString(key, "DisplayVersion");
                var loc = Reg.GetString(key, "InstallLocation");
                if (!string.IsNullOrWhiteSpace(loc))
                {
                    var normLoc = KnownPaths.Normalize(loc);
                    var candidateRoot = Path.GetFileName(normLoc).Equals("Application", StringComparison.OrdinalIgnoreCase)
                        ? Path.GetDirectoryName(normLoc)
                        : normLoc;
                    if (!string.IsNullOrWhiteSpace(candidateRoot))
                        dirRoots = new[] { candidateRoot }.Concat(dirRoots).ToArray();
                }
                break;
            }

            foreach (var root in clientRoots)
            {
                var key = root + "\\" + KnownPaths.AppGuid(channel);
                var pv = Reg.GetString(key, "pv");
                if (pv == null) continue;
                inst.ClientsKeyPath = key;
                if (string.IsNullOrEmpty(inst.Version) && pv != "0.0.0.0" && pv.Length > 0) inst.Version = pv;
                break;
            }

            // Also derive the directory from the registered uninstaller (…\Application\<ver>\Installer\setup.exe).
            var setup = KnownPaths.ExtractExe(inst.UninstallString);
            if (!string.IsNullOrEmpty(setup))
            {
                try
                {
                    var appDir = Directory.GetParent(setup)?.Parent?.Parent?.FullName;
                    if (appDir != null && Path.GetFileName(appDir).Equals("Application", StringComparison.OrdinalIgnoreCase))
                        dirRoots = new[] { Path.GetDirectoryName(appDir) }.Concat(dirRoots).ToArray();
                }
                catch { }
            }

            foreach (var root in dirRoots.Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var app = Path.Combine(root, "Application");
                var exe = Path.Combine(app, "msedge.exe");
                if (File.Exists(exe) && WindowsProtectionEngine.IsBrowserExecutable(exe))
                {
                    inst.ApplicationDir = app;
                    inst.ExePath = exe;
                    inst.FilesPresent = true;
                    if (string.IsNullOrEmpty(inst.Version))
                    {
                        try { inst.Version = FileVersionInfo.GetVersionInfo(exe).ProductVersion; } catch { }
                    }
                    inst.SizeBytes = FsUtil.DirectorySize(root);
                    break;
                }
                if (inst.ApplicationDir == null && Directory.Exists(app)) inst.ApplicationDir = app;
            }

            inst.Registered = inst.UninstallKeyPath != null || (inst.ClientsKeyPath != null && Reg.GetString(inst.ClientsKeyPath, "pv") is string v && v.Length > 0 && v != "0.0.0.0");
            if (!inst.Registered && !inst.FilesPresent) return null;
            return inst;
        }

        public static EdgeUpdateInfo DetectEdgeUpdate()
        {
            var info = new EdgeUpdateInfo();
            foreach (var key in new[]
            {
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + KnownPaths.EdgeUpdateGuid,
                @"HKEY_CURRENT_USER\Software\Microsoft\EdgeUpdate\Clients\" + KnownPaths.EdgeUpdateGuid
            })
            {
                var pv = Reg.GetString(key, "pv");
                if (!string.IsNullOrEmpty(pv)) { info.Version = pv; break; }
            }
            foreach (var dir in new[] { KnownPaths.EdgeUpdateDir, Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeUpdate") })
            {
                if (File.Exists(Path.Combine(dir, "MicrosoftEdgeUpdate.exe"))) { info.InstallDir = dir; break; }
            }
            info.Installed = info.InstallDir != null || info.Version != null;
            return info;
        }

        // ------------------------------------------------------------------ processes

        public static List<EdgeProcessInfo> DetectProcesses()
        {
            var list = new List<EdgeProcessInfo>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    string name;
                    try { name = p.ProcessName + ".exe"; } catch { continue; }
                    var lname = name.ToLowerInvariant();
                    if (!(lname.StartsWith("msedge") || lname.StartsWith("microsoftedge") || lname is "identity_helper.exe" or "pwahelper.exe" or "elevation_service.exe" or "notification_helper.exe" or "cookie_exporter.exe"))
                        continue;
                    var path = NativeMethods.GetProcessPath(p.Id);
                    var cat = Categorize(path, lname);
                    if (cat == ComponentCategory.Other && path == null && lname != "msedge.exe") continue;
                    list.Add(new EdgeProcessInfo
                    {
                        Pid = p.Id,
                        Name = name,
                        Path = path ?? "(access denied)",
                        Category = cat,
                        Channel = path != null ? WindowsProtectionEngine.ChannelFromPath(path) : null
                    });
                }
            }
            return list.OrderBy(x => x.Category).ThenBy(x => x.Name).ToList();
        }

        private static ComponentCategory Categorize(string path, string lname)
        {
            if (path == null) return ComponentCategory.Other;
            if (KnownPaths.IsUnder(path, KnownPaths.EdgeWebViewDir) || lname.Contains("webview")) return ComponentCategory.WebView2;
            if (KnownPaths.IsUnder(path, KnownPaths.EdgeUpdateDir) || KnownPaths.IsUnder(path, Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeUpdate"))) return ComponentCategory.SharedUpdater;
            if (KnownPaths.IsUnder(path, KnownPaths.Windows)) return ComponentCategory.WindowsComponent;
            if (WindowsProtectionEngine.ChannelFromPath(path) != null) return ComponentCategory.BrowserSpecific;
            return ComponentCategory.Other;
        }

        // ------------------------------------------------------------------ scheduled tasks

        public static List<EdgeTaskInfo> DetectScheduledTasks()
        {
            var list = new List<EdgeTaskInfo>();
            object svcObj = null;
            object rootObj = null;
            try
            {
                var type = Type.GetTypeFromProgID("Schedule.Service");
                if (type == null) return list;
                svcObj = Activator.CreateInstance(type);
                dynamic svc = svcObj;
                svc.Connect();
                rootObj = svc.GetFolder("\\");
                CollectTasks(rootObj, list, 0);
            }
            catch (Exception ex)
            {
                LoggingService.Warn("Could not enumerate scheduled tasks: " + ex.Message);
            }
            finally
            {
                ReleaseCom(rootObj);
                ReleaseCom(svcObj);
            }
            return list;
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        private static void CollectTasks(dynamic folder, List<EdgeTaskInfo> list, int depth)
        {
            try
            {
                dynamic tasks = folder.GetTasks(1); // include hidden
                foreach (dynamic t in tasks)
                {
                    string name = t.Name; string path = t.Path; string command = "";
                    try
                    {
                        foreach (dynamic a in t.Definition.Actions)
                        {
                            if ((int)a.Type == 0) { command = ((string)a.Path ?? "") + " " + ((string)a.Arguments ?? ""); break; }
                        }
                    }
                    catch { }
                    var exe = KnownPaths.ExtractExe(command);
                    bool related = name.IndexOf("MicrosoftEdge", StringComparison.OrdinalIgnoreCase) >= 0
                                   || (exe != null && (WindowsProtectionEngine.ChannelFromPath(exe) != null || KnownPaths.IsUnder(exe, KnownPaths.EdgeUpdateDir)));
                    if (!related) continue;

                    ComponentCategory cat;
                    if (exe != null && (KnownPaths.IsUnder(exe, KnownPaths.EdgeUpdateDir) || KnownPaths.IsUnder(exe, Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeUpdate"))
                        || exe.EndsWith("MicrosoftEdgeUpdate.exe", StringComparison.OrdinalIgnoreCase)))
                        cat = ComponentCategory.SharedUpdater;
                    else if (exe != null && WindowsProtectionEngine.ChannelFromPath(exe) != null)
                        cat = ComponentCategory.BrowserSpecific;
                    else
                        cat = ComponentCategory.Other;

                    string state;
                    try { state = ((int)t.State) switch { 1 => "Disabled", 2 => "Queued", 3 => "Ready", 4 => "Running", _ => "Unknown" }; } catch { state = "Unknown"; }
                    list.Add(new EdgeTaskInfo { Name = name, Path = path, Command = command.Trim(), State = state, Category = cat });
                }
                if (depth < 1)
                {
                    foreach (dynamic sub in folder.GetFolders(0))
                    {
                        string n = sub.Name;
                        if (n.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0) CollectTasks(sub, list, depth + 1);
                    }
                }
            }
            catch (Exception ex) { LoggingService.Debug("Task folder enumeration error: " + ex.Message); }
        }

        // ------------------------------------------------------------------ services

        public static List<EdgeServiceInfo> DetectServices()
        {
            var list = new List<EdgeServiceInfo>();
            ServiceController[] services;
            try { services = ServiceController.GetServices(); } catch { return list; }
            foreach (var s in services)
            {
                using (s)
                {
                    string name = s.ServiceName;
                    var key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + name;
                    var image = Reg.GetString(key, "ImagePath");
                    var exe = KnownPaths.ExtractExe(image);
                    bool related = name.StartsWith("edgeupdate", StringComparison.OrdinalIgnoreCase)
                                   || name.StartsWith("MicrosoftEdge", StringComparison.OrdinalIgnoreCase)
                                   || (exe != null && (WindowsProtectionEngine.ChannelFromPath(exe) != null || KnownPaths.IsUnder(exe, KnownPaths.EdgeUpdateDir)));
                    if (!related) continue;
                    var cat = exe != null && (KnownPaths.IsUnder(exe, KnownPaths.EdgeUpdateDir) || name.StartsWith("edgeupdate", StringComparison.OrdinalIgnoreCase))
                        ? ComponentCategory.SharedUpdater
                        : exe != null && WindowsProtectionEngine.ChannelFromPath(exe) != null ? ComponentCategory.BrowserSpecific : ComponentCategory.Other;
                    string status, start;
                    try { status = s.Status.ToString(); } catch { status = "Unknown"; }
                    try { start = s.StartType.ToString(); } catch { start = "Unknown"; }
                    list.Add(new EdgeServiceInfo
                    {
                        Name = name,
                        DisplayName = s.DisplayName,
                        ImagePath = image,
                        ImageExists = exe != null && File.Exists(exe),
                        Status = status,
                        StartType = start,
                        Category = cat
                    });
                }
            }
            return list;
        }

        // ------------------------------------------------------------------ startup & policies

        public static readonly string[] RunKeys =
        {
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run",
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        };

        public static List<StartupEntry> DetectStartupEntries()
        {
            var list = new List<StartupEntry>();
            foreach (var key in RunKeys)
            {
                foreach (var v in Reg.ValueNames(key))
                {
                    var data = Reg.GetString(key, v);
                    var exe = KnownPaths.ExtractExe(data);
                    if (exe == null) continue;
                    if (!Path.GetFileName(exe).Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) || WindowsProtectionEngine.ChannelFromPath(exe) == null) continue;
                    list.Add(new StartupEntry { KeyPath = key, ValueName = v, Command = data, TargetExists = File.Exists(exe) });
                }
            }
            return list;
        }

        public static List<PolicyEntry> DetectPolicies()
        {
            var list = new List<PolicyEntry>();
            foreach (var root in new[]
            {
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Edge",
                @"HKEY_CURRENT_USER\Software\Policies\Microsoft\Edge",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\EdgeUpdate",
                @"HKEY_CURRENT_USER\Software\Policies\Microsoft\EdgeUpdate",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate"
            })
            {
                bool isUpdaterCfg = root.EndsWith(@"SOFTWARE\Microsoft\EdgeUpdate", StringComparison.OrdinalIgnoreCase);
                foreach (var v in Reg.ValueNames(root))
                {
                    if (isUpdaterCfg && !v.Equals("DoNotUpdateToEdgeWithChromium", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new PolicyEntry { KeyPath = root, ValueName = v, Value = Reg.FormatValue(Reg.GetValue(root, v)) });
                }
                if (isUpdaterCfg) continue;
                foreach (var sub in Reg.SubKeys(root))
                {
                    var sk = root + "\\" + sub;
                    foreach (var v in Reg.ValueNames(sk))
                        list.Add(new PolicyEntry { KeyPath = sk, ValueName = v, Value = Reg.FormatValue(Reg.GetValue(sk, v)) });
                }
            }
            return list;
        }
    }
}
