using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;

namespace BEdge.Core
{
    /// <summary>
    /// Detects the Evergreen WebView2 Runtime, finds applications that depend on it and verifies it
    /// remains usable. BEdge never uninstalls WebView2; this engine has no removal code at all.
    /// </summary>
    public static class WebView2ProtectionEngine
    {
        private static readonly (string prefix, string name)[] KnownPackageConsumers =
        {
            ("MicrosoftWindows.Client.WebExperience", "Windows Widgets (Web Experience Pack)"),
            ("MSTeams", "Microsoft Teams"),
            ("Microsoft.OutlookForWindows", "Outlook for Windows"),
            ("Microsoft.Windows.DevHome", "Dev Home"),
            ("Clipchamp.Clipchamp", "Microsoft Clipchamp"),
            ("Microsoft.PowerAutomateDesktop", "Power Automate"),
            ("Microsoft.Copilot", "Microsoft Copilot"),
            ("MicrosoftCorporationII.QuickAssist", "Quick Assist"),
            ("Microsoft.Todos", "Microsoft To Do"),
            ("Microsoft.Windows.Photos", "Photos (web features)"),
        };

        private static readonly string[] WebView2Markers =
            { "WebView2Loader.dll", "Microsoft.Web.WebView2.Core.dll", "EmbeddedBrowserWebView.dll", "msedgewebview2.exe" };

        public static WebView2Info Detect(CancellationToken ct = default)
        {
            var info = new WebView2Info();
            string version = null; InstallScope scope = InstallScope.System;

            foreach (var (key, sc) in new[]
            {
                (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + KnownPaths.WebView2Guid, InstallScope.System),
                (@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate\Clients\" + KnownPaths.WebView2Guid, InstallScope.System),
                (@"HKEY_CURRENT_USER\Software\Microsoft\EdgeUpdate\Clients\" + KnownPaths.WebView2Guid, InstallScope.User),
            })
            {
                var pv = Reg.GetString(key, "pv");
                if (!string.IsNullOrWhiteSpace(pv) && pv != "0.0.0.0") { version = pv; scope = sc; break; }
            }
            info.Registered = version != null;

            // Locate runtime files
            var roots = new[]
            {
                Path.Combine(KnownPaths.EdgeWebViewDir, "Application"),
                Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeWebView", "Application"),
            };
            string exe = null;
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                if (version != null && File.Exists(Path.Combine(root, version, "msedgewebview2.exe")))
                {
                    exe = Path.Combine(root, version, "msedgewebview2.exe");
                    info.ApplicationDir = Path.Combine(root, version);
                    break;
                }
                var latest = Directory.GetDirectories(root)
                    .Where(d => File.Exists(Path.Combine(d, "msedgewebview2.exe")))
                    .OrderByDescending(d => ParseVersion(Path.GetFileName(d)))
                    .FirstOrDefault();
                if (latest != null)
                {
                    exe = Path.Combine(latest, "msedgewebview2.exe");
                    info.ApplicationDir = latest;
                    version ??= Path.GetFileName(latest);
                    if (!info.Registered) scope = root.StartsWith(KnownPaths.LocalAppData, StringComparison.OrdinalIgnoreCase) ? InstallScope.User : InstallScope.System;
                    break;
                }
            }

            info.RuntimeFilesPresent = exe != null;
            info.Installed = info.Registered || info.RuntimeFilesPresent;
            info.Version = version;
            info.Scope = scope;
            info.UpdaterPresent = File.Exists(Path.Combine(KnownPaths.EdgeUpdateDir, "MicrosoftEdgeUpdate.exe"))
                               || File.Exists(Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeUpdate", "MicrosoftEdgeUpdate.exe"));

            foreach (var uk in new[]
            {
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft EdgeWebView",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft EdgeWebView",
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft EdgeWebView",
            })
            {
                var us = Reg.GetString(uk, "UninstallString");
                if (!string.IsNullOrWhiteSpace(us))
                {
                    info.UninstallKeyPath = uk;
                    info.UninstallString = us;
                    info.NoRemove = Reg.GetInt(uk, "NoRemove") == 1;
                    break;
                }
            }

            if (info.ApplicationDir != null && Directory.Exists(info.ApplicationDir))
                info.SizeBytes = FsUtil.DirectorySize(info.ApplicationDir, ct);

            if (!info.Installed)
            {
                info.Status = WebView2Status.NotDetected;
                info.StatusText = "Not Detected";
                info.Notes.Add("The Evergreen WebView2 Runtime is not installed. Apps that need it will usually install it themselves, or it can be installed from Microsoft's official WebView2 page.");
            }
            else if (!info.RuntimeFilesPresent || !info.Registered)
            {
                info.Status = WebView2Status.RequiresAttention;
                info.StatusText = "Requires Attention";
                info.Notes.Add(!info.RuntimeFilesPresent
                    ? "WebView2 is registered but its runtime files are missing. Reinstall the WebView2 Runtime from Microsoft to repair it."
                    : "WebView2 runtime files exist but the runtime is not registered with Edge Update. It works, but will not receive updates.");
            }
            else if (!info.UpdaterPresent)
            {
                info.Status = WebView2Status.Installed;
                info.StatusText = "Installed";
                info.Notes.Add("WebView2 works, but Microsoft Edge Update was not found, so it will not be updated automatically.");
            }
            else
            {
                info.Status = WebView2Status.Protected;
                info.StatusText = "Protected";
                info.Notes.Add("WebView2 Runtime and its shared update infrastructure are protected and will be preserved.");
            }

            try { info.Dependents = FindDependents(ct); } catch (OperationCanceledException) { throw; } catch (Exception ex) { LoggingService.Warn("WebView2 dependency scan incomplete: " + ex.Message); }
            return info;
        }

        public static Version ParseVersion(string s) => System.Version.TryParse(s, out var v) ? v : new Version(0, 0);

        public static List<WebView2Dependent> FindDependents(CancellationToken ct)
        {
            var result = new List<WebView2Dependent>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Running WebView2 hosts (strongest evidence): parents of msedgewebview2.exe processes.
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process WHERE Name = 'msedgewebview2.exe'");
                var parentIds = new HashSet<int>();
                foreach (ManagementObject mo in searcher.Get())
                    using (mo) parentIds.Add(Convert.ToInt32(mo["ParentProcessId"]));
                foreach (var pid in parentIds)
                {
                    ct.ThrowIfCancellationRequested();
                    var path = NativeMethods.GetProcessPath(pid);
                    if (path == null || path.EndsWith("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string name;
                    try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { name = null; }
                    if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                    if (seen.Add(path))
                        result.Add(new WebView2Dependent { Name = name, Path = path, Evidence = "Currently running and hosting WebView2" });
                }
            }
            catch (Exception ex) { LoggingService.Debug("WMI WebView2 host query failed: " + ex.Message); }

            // 2. Known Store/inbox apps that use WebView2.
            foreach (var (prefix, name) in KnownPackageConsumers)
            {
                if (WindowsProtectionEngine.AppxPackagePresent(prefix) && seen.Add("pkg:" + prefix))
                    result.Add(new WebView2Dependent { Name = name, Path = prefix, Evidence = "Installed app package known to use WebView2" });
            }

            // 3. Desktop applications that ship the WebView2 loader / SDK assemblies.
            foreach (var (displayName, location) in InstalledApplications())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(location) || !Directory.Exists(location)) continue;
                if (displayName.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 && displayName.StartsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase)) continue;
                var marker = FindMarker(location, 3, ct);
                if (marker != null && seen.Add(location))
                    result.Add(new WebView2Dependent
                    {
                        Name = displayName,
                        Path = location,
                        Evidence = marker.EndsWith("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)
                            ? "Ships its own Fixed Version WebView2 runtime"
                            : "Ships " + Path.GetFileName(marker)
                    });
            }
            return result.OrderBy(d => d.Name).ToList();
        }

        private static string FindMarker(string dir, int depth, CancellationToken ct)
        {
            try
            {
                foreach (var m in WebView2Markers)
                {
                    var f = Path.Combine(dir, m);
                    if (File.Exists(f)) return f;
                }
                if (depth <= 0) return null;
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    ct.ThrowIfCancellationRequested();
                    if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var r = FindMarker(sub, depth - 1, ct);
                    if (r != null) return r;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            return null;
        }

        private static IEnumerable<(string name, string location)> InstalledApplications()
        {
            var roots = new[]
            {
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall",
            };
            foreach (var root in roots)
            {
                foreach (var sub in Reg.SubKeys(root))
                {
                    var key = root + "\\" + sub;
                    var name = Reg.GetString(key, "DisplayName");
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var loc = Reg.GetString(key, "InstallLocation");
                    if (string.IsNullOrWhiteSpace(loc))
                    {
                        var icon = Reg.GetString(key, "DisplayIcon");
                        var exe = KnownPaths.ExtractExe(icon?.Split(',')[0]);
                        if (!string.IsNullOrEmpty(exe)) { try { loc = Path.GetDirectoryName(exe); } catch { } }
                    }
                    if (string.IsNullOrWhiteSpace(loc)) continue;
                    loc = KnownPaths.Normalize(loc);
                    // Skip broad roots that would make the scan slow and meaningless.
                    if (loc.Length <= 3 || loc.Equals(KnownPaths.Normalize(KnownPaths.ProgramFiles), StringComparison.OrdinalIgnoreCase)
                        || loc.Equals(KnownPaths.Normalize(KnownPaths.ProgramFilesX86), StringComparison.OrdinalIgnoreCase)
                        || KnownPaths.IsUnder(loc, KnownPaths.Windows)) continue;
                    yield return (name, loc);
                }
            }
        }

        /// <summary>Verifies the runtime is still present and launchable after an operation.</summary>
        public static SafetyCheck Verify(WebView2Info before)
        {
            var after = Detect();
            if (before == null || !before.Installed)
                return new SafetyCheck { Name = "WebView2 Runtime", Passed = true, Detail = after.Installed ? $"Installed ({after.Version})" : "Was not installed before; unchanged" };
            bool ok = after.RuntimeFilesPresent && after.Registered == before.Registered;
            return new SafetyCheck
            {
                Name = "WebView2 Runtime",
                Passed = ok,
                Blocking = false,
                Detail = ok ? $"Available — version {after.Version} ({after.StatusText})"
                            : $"WebView2 changed: files present={after.RuntimeFilesPresent}, registered={after.Registered}. Reinstall the WebView2 Runtime from Microsoft if apps report errors."
            };
        }
    }
}
