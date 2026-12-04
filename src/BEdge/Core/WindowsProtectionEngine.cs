using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;

namespace BEdge.Core
{
    /// <summary>
    /// Protects Windows and shared components. Every destructive action in BEdge goes through
    /// <see cref="IsPathDeletionAllowed"/> or <see cref="IsRegistryDeletionAllowed"/> first.
    /// The guard is allow-list based: something must match a known browser-specific pattern AND
    /// not touch any protected area. Names merely containing "Edge" are never enough.
    /// </summary>
    public static class WindowsProtectionEngine
    {
        private static readonly string[] BrowserFolders = { "Edge", "Edge Beta", "Edge Dev", "Edge SxS" };

        // ---------------------------------------------------------------- paths

        public static IEnumerable<string> ProtectedRoots()
        {
            yield return KnownPaths.Windows;
            yield return KnownPaths.EdgeWebViewDir;
            yield return KnownPaths.EdgeCoreDir;
            yield return KnownPaths.EdgeUpdateDir;
            yield return Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeUpdate");
            yield return Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeWebView");
            yield return Path.Combine(KnownPaths.LocalAppData, "Microsoft", "EdgeCore");
            yield return Path.Combine(KnownPaths.ProgramFiles, "WindowsApps");
            yield return Path.Combine(KnownPaths.ProgramData, "Microsoft", "EdgeUpdate");
            yield return Path.Combine(KnownPaths.LocalAppData, "Packages");
            yield return Path.Combine(KnownPaths.ProgramFiles, "Internet Explorer");
            yield return Path.Combine(KnownPaths.ProgramFilesX86, "Internet Explorer");
        }

        /// <summary>Returns null if deleting <paramref name="path"/> is permitted, otherwise the reason it is blocked.</summary>
        public static string CheckPathDeletion(string path)
        {
            var p = KnownPaths.Normalize(path);
            if (string.IsNullOrEmpty(p)) return "Empty path";
            if (p.Length <= 3) return "Drive roots are protected";

            foreach (var root in ProtectedRoots())
                if (KnownPaths.IsUnder(p, root)) return $"Inside protected location ({root})";

            var lower = p.ToLowerInvariant();
            if (lower.Contains("webview2") || lower.Contains("ebwebview") || lower.Contains("edgewebview"))
                return "Path belongs to WebView2 or a WebView2 application";

            // Never delete well-known parent folders themselves.
            var parents = new[]
            {
                KnownPaths.ProgramFiles, KnownPaths.ProgramFilesX86, KnownPaths.MicrosoftX86, KnownPaths.MicrosoftX64,
                KnownPaths.LocalAppData, KnownPaths.RoamingAppData, KnownPaths.ProgramData,
                Path.Combine(KnownPaths.LocalAppData, "Microsoft"), Path.Combine(KnownPaths.RoamingAppData, "Microsoft"),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), KnownPaths.Temp,
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            };
            foreach (var parent in parents)
                if (KnownPaths.Normalize(parent).Equals(p, StringComparison.OrdinalIgnoreCase)) return "Well-known system folder";

            // Allow-list: browser channel folders, Edge logs in temp, and .lnk shortcuts.
            foreach (var folder in BrowserFolders)
            {
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX86, folder))) return null;
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX64, folder))) return null;
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.LocalAppData, "Microsoft", folder))) return null;
            }
            var name = Path.GetFileName(p);
            if (KnownPaths.IsUnder(p, KnownPaths.Temp) && Regex.IsMatch(name, @"^(msedge_installer.*\.log|MicrosoftEdge.*\.log|msedge_.*\.(log|tmp))$", RegexOptions.IgnoreCase))
                return null;
            if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && ShortcutRoots().Any(r => KnownPaths.IsUnder(p, r)))
                return null; // shortcuts are only proposed after their target is verified as a browser executable
            return "Not in an allow-listed Edge browser location";
        }

        public static IEnumerable<string> ShortcutRoots()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            yield return Path.Combine(KnownPaths.RoamingAppData, @"Microsoft\Internet Explorer\Quick Launch");
        }

        public static bool IsPathDeletionAllowed(string path) => CheckPathDeletion(path) == null;

        // ---------------------------------------------------------------- registry

        private static readonly Regex[] ProtectedKeyPatterns =
        {
            new Regex(@"\\EdgeUpdate($|\\)", RegexOptions.IgnoreCase),
            new Regex(@"WebView", RegexOptions.IgnoreCase),
            new Regex(Regex.Escape(KnownPaths.WebView2Guid), RegexOptions.IgnoreCase),
            new Regex(Regex.Escape(KnownPaths.EdgeUpdateGuid), RegexOptions.IgnoreCase),
            new Regex(@"\\Classes\\microsoft-edge", RegexOptions.IgnoreCase),
            new Regex(@"_8wekyb3d8bbwe", RegexOptions.IgnoreCase),
            new Regex(@"\\Classes\\AppX", RegexOptions.IgnoreCase),
            new Regex(@"\\Local Settings\\", RegexOptions.IgnoreCase),
            new Regex(@"\\CurrentVersion\\Appx", RegexOptions.IgnoreCase),
            new Regex(@"\\Policies\\", RegexOptions.IgnoreCase),
            new Regex(@"^HKEY_LOCAL_MACHINE\\SYSTEM\\(?!CurrentControlSet\\Services\\MicrosoftEdgeElevationService$)", RegexOptions.IgnoreCase),
        };

        private static readonly string ChannelNames = @"(| Beta| Dev| Canary)";
        private static readonly string Soft = @"^HKEY_(LOCAL_MACHINE|CURRENT_USER|USERS\\[^\\]+)\\SOFTWARE\\(WOW6432Node\\)?";

        private static readonly Regex[] AllowedKeyPatterns =
        {
            new Regex(Soft + @"Microsoft\\Windows\\CurrentVersion\\Uninstall\\Microsoft Edge" + ChannelNames + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(Soft + @"Microsoft\\Edge( Beta| Dev| SxS)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(Soft + @"Clients\\StartMenuInternet\\Microsoft Edge" + ChannelNames + @"(\.[A-Z0-9]+)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(Soft + @"Classes\\MSEdge[A-Z]*(HTM|HTML|PDF|MHT)(\.[A-Z0-9]+)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(Soft + @"Microsoft\\Windows\\CurrentVersion\\App Paths\\msedge\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(Soft + @"Microsoft\\Active Setup\\Installed Components\\\{9459C573-B17A-45AE-9F64-1857B5D58CEE\}$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"^HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\MicrosoftEdgeElevationService$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        };

        /// <summary>Browser-specific Edge Update client registrations are allowed only for the exact browser channel GUIDs.</summary>
        private static bool IsBrowserClientKey(string key)
        {
            foreach (EdgeChannel c in Enum.GetValues(typeof(EdgeChannel)))
            {
                var g = Regex.Escape(KnownPaths.AppGuid(c));
                if (Regex.IsMatch(key, Soft + @"Microsoft\\EdgeUpdate\\(Clients|ClientState|ClientStateMedium)\\" + g + "$", RegexOptions.IgnoreCase))
                    return true;
            }
            return false;
        }

        public static string CheckRegistryDeletion(string key, string valueName = null)
        {
            key = Reg.Full(key).TrimEnd('\\');
            if (key.Count(ch => ch == '\\') < 3) return "Top-level registry keys are protected";

            if (valueName != null)
            {
                // Value deletions are restricted to the Run keys and RegisteredApplications.
                if (Regex.IsMatch(key, Soft + @"Microsoft\\Windows\\CurrentVersion\\(Run|RunOnce)$", RegexOptions.IgnoreCase)) return null;
                if (Regex.IsMatch(key, Soft + @"RegisteredApplications$", RegexOptions.IgnoreCase) && valueName.StartsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase)) return null;
                return "Value is not in an allow-listed location";
            }

            if (IsBrowserClientKey(key)) return null;

            foreach (var p in ProtectedKeyPatterns)
                if (p.IsMatch(key)) return "Protected key (" + p + ")";

            foreach (var p in AllowedKeyPatterns)
                if (p.IsMatch(key)) return null;

            return "Key is not on the browser-specific allow-list";
        }

        public static bool IsRegistryDeletionAllowed(string key, string valueName = null) => CheckRegistryDeletion(key, valueName) == null;

        public static bool IsBrowserExecutable(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var p = KnownPaths.Normalize(path);
            if (!Path.GetFileName(p).Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)) return false;
            if (p.ToLowerInvariant().Contains("webview")) return false;
            foreach (var folder in BrowserFolders)
            {
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX86, folder))) return true;
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX64, folder))) return true;
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.LocalAppData, "Microsoft", folder))) return true;
            }
            return false;
        }

        public static EdgeChannel? ChannelFromPath(string path)
        {
            var p = KnownPaths.Normalize(path);
            foreach (EdgeChannel c in Enum.GetValues(typeof(EdgeChannel)))
            {
                var f = KnownPaths.ChannelFolder(c);
                if (KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX86, f)) ||
                    KnownPaths.IsUnder(p, Path.Combine(KnownPaths.MicrosoftX64, f)) ||
                    KnownPaths.IsUnder(p, Path.Combine(KnownPaths.LocalAppData, "Microsoft", f)))
                    return c;
            }
            return null;
        }

        // ---------------------------------------------------------------- component health snapshot

        public static List<ProtectedComponent> Snapshot(SystemInfo sys)
        {
            var list = new List<ProtectedComponent>();
            var sysApps = Path.Combine(KnownPaths.Windows, "SystemApps");

            list.Add(FileComponent("shell", "Windows shell (Explorer)", "Desktop, taskbar and File Explorer",
                Path.Combine(KnownPaths.Windows, "explorer.exe")));

            var startHost = Directory.Exists(sysApps)
                ? Directory.GetDirectories(sysApps, "Microsoft.Windows.StartMenuExperienceHost_*").FirstOrDefault()
                : null;
            list.Add(new ProtectedComponent
            {
                Key = "start",
                Name = "Start Menu",
                Description = "Start Menu experience host",
                Present = startHost != null,
                Healthy = startHost != null && File.Exists(Path.Combine(startHost, "StartMenuExperienceHost.exe")),
                State = startHost != null ? "Present" : "Not found (older Windows build)"
            });

            list.Add(ServiceComponent("search", "Windows Search", "Indexing and search experience", "WSearch"));
            list.Add(ServiceComponent("update", "Windows Update", "Windows servicing", "wuauserv"));
            list.Add(ServiceComponent("security", "Windows Security", "Security Center health service", "SecurityHealthService"));
            list.Add(ServiceComponent("defender", "Microsoft Defender Antivirus", "Real-time protection service", "WinDefend"));

            if (sys?.IsWindows11 == true)
            {
                var widgets = AppxPackagePresent("MicrosoftWindows.Client.WebExperience");
                list.Add(new ProtectedComponent
                {
                    Key = "widgets",
                    Name = "Windows Widgets",
                    Description = "Windows Web Experience Pack (uses WebView2)",
                    Present = widgets,
                    Healthy = true,
                    State = widgets ? "Installed" : "Not installed (optional)"
                });
            }

            list.Add(FileComponent("mshtml", "System web rendering (MSHTML)", "Legacy web rendering used by Windows and apps",
                Path.Combine(Environment.SystemDirectory, "mshtml.dll")));
            list.Add(FileComponent("wininet", "Windows Internet API (WinINet)", "Core HTTP/FTP networking library used by Windows and desktop apps",
                Path.Combine(Environment.SystemDirectory, "wininet.dll")));
            list.Add(FileComponent("ieframe", "Internet Explorer Frame (ieframe.dll)", "Shared browser hosting & shell integration library",
                Path.Combine(Environment.SystemDirectory, "ieframe.dll")));

            var edgeHtml = Path.Combine(Environment.SystemDirectory, "edgehtml.dll");
            if (File.Exists(edgeHtml))
                list.Add(FileComponent("edgehtml", "EdgeHTML platform", "System web platform component", edgeHtml));

            var legacy = Path.Combine(sysApps, "Microsoft.MicrosoftEdge_8wekyb3d8bbwe");
            if (Directory.Exists(legacy))
                list.Add(new ProtectedComponent
                {
                    Key = "legacyedge",
                    Name = "Edge system app (Windows component)",
                    Description = "Inbox Windows component in SystemApps. BEdge never modifies it.",
                    Present = true,
                    Healthy = true,
                    State = "Protected (Windows component)"
                });

            var protocol = Reg.KeyExists(@"HKEY_CLASSES_ROOT\microsoft-edge");
            list.Add(new ProtectedComponent
            {
                Key = "protocol",
                Name = "microsoft-edge: protocol",
                Description = "Used by Windows Search, Widgets and system links",
                Present = protocol,
                Healthy = true,
                State = protocol ? "Registered (preserved)" : "Not registered"
            });

            return list;
        }

        public static List<SafetyCheck> CompareSnapshots(List<ProtectedComponent> before, List<ProtectedComponent> after)
        {
            var checks = new List<SafetyCheck>();
            foreach (var b in before)
            {
                var a = after.FirstOrDefault(x => x.Key == b.Key);
                bool ok = a != null && (!b.Healthy || a.Healthy) && (!b.Present || a.Present);
                checks.Add(new SafetyCheck
                {
                    Name = b.Name,
                    Passed = ok,
                    Blocking = false,
                    Detail = ok ? $"Unchanged ({a?.State})" : $"Changed: before '{b.State}', after '{a?.State ?? "missing"}'"
                });
            }
            return checks;
        }

        private static ProtectedComponent FileComponent(string key, string name, string desc, string file)
        {
            bool exists = File.Exists(file);
            return new ProtectedComponent { Key = key, Name = name, Description = desc, Present = exists, Healthy = exists, State = exists ? "Present" : "Missing" };
        }

        private static ProtectedComponent ServiceComponent(string key, string name, string desc, string service)
        {
            try
            {
                using var sc = new ServiceController(service);
                var status = sc.Status;
                var start = sc.StartType;
                return new ProtectedComponent
                {
                    Key = key,
                    Name = name,
                    Description = desc,
                    Present = true,
                    Healthy = start != ServiceStartMode.Disabled,
                    State = $"{status}, {start}"
                };
            }
            catch
            {
                return new ProtectedComponent { Key = key, Name = name, Description = desc, Present = false, Healthy = false, State = "Not installed" };
            }
        }

        public static bool AppxPackagePresent(string familyPrefix)
        {
            foreach (var root in new[]
            {
                @"HKEY_CURRENT_USER\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications"
            })
            {
                if (Reg.SubKeys(root).Any(k => k.StartsWith(familyPrefix, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
    }
}
