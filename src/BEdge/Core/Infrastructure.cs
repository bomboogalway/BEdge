using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace BEdge.Core
{
    /// <summary>Well-known locations used by Edge, WebView2, Edge Update and BEdge itself.</summary>
    public static class KnownPaths
    {
        public static string ProgramFilesX86
        {
            get
            {
                var p = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                return string.IsNullOrEmpty(p) ? ProgramFiles : p;
            }
        }
        public static string ProgramFiles => Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static string RoamingAppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static string Temp => Path.GetTempPath();

        public static string MicrosoftX86 => Path.Combine(ProgramFilesX86, "Microsoft");
        public static string MicrosoftX64 => Path.Combine(ProgramFiles, "Microsoft");
        public static string EdgeWebViewDir => Path.Combine(MicrosoftX86, "EdgeWebView");
        public static string EdgeCoreDir => Path.Combine(MicrosoftX86, "EdgeCore");
        public static string EdgeUpdateDir => Path.Combine(MicrosoftX86, "EdgeUpdate");

        /// <summary>Folder name under "Microsoft" used by each channel (Program Files for system installs, LocalAppData for user installs).</summary>
        public static string ChannelFolder(EdgeChannel c) => c switch
        {
            EdgeChannel.Stable => "Edge",
            EdgeChannel.Beta => "Edge Beta",
            EdgeChannel.Dev => "Edge Dev",
            EdgeChannel.Canary => "Edge SxS",
            _ => "Edge"
        };

        public static string UninstallKeyName(EdgeChannel c) => c == EdgeChannel.Stable ? "Microsoft Edge" : "Microsoft Edge " + c;

        /// <summary>Edge Update application IDs (documented in the Microsoft Edge Update policy reference).</summary>
        public static string AppGuid(EdgeChannel c) => c switch
        {
            EdgeChannel.Stable => "{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}",
            EdgeChannel.Beta => "{2CD8A007-E189-409D-A2C8-9AF4EF3C72AA}",
            EdgeChannel.Dev => "{0D50BFEC-CD6A-4F9A-964C-C7416E3ACB10}",
            EdgeChannel.Canary => "{65C35B14-6C1D-4122-AC46-7148CC9D6497}",
            _ => null
        };

        public const string WebView2Guid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        public const string EdgeUpdateGuid = "{F3C4FE00-EFD5-403B-9569-398A20F1BA4A}";

        public static string SystemInstallRoot(EdgeChannel c) => Path.Combine(MicrosoftX86, ChannelFolder(c));
        public static string UserInstallRoot(EdgeChannel c) => Path.Combine(LocalAppData, "Microsoft", ChannelFolder(c));
        public static string UserDataDir(EdgeChannel c) => Path.Combine(LocalAppData, "Microsoft", ChannelFolder(c), "User Data");

        public static string BEdgeData => Path.Combine(ProgramData, "BEdge");
        public static string BEdgeUserData => Path.Combine(LocalAppData, "BEdge");
        public static string PortableDataDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
        public static bool IsPortable => File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.mode"));

        /// <summary>In portable mode, BEdge stores logs/backups/settings in ./Data when writable; otherwise in ProgramData or LocalAppData.</summary>
        public static string DataRoot
        {
            get
            {
                if (_dataRoot != null) return _dataRoot;
                var candidates = IsPortable
                    ? new[] { PortableDataDir, BEdgeUserData }
                    : new[] { BEdgeData, BEdgeUserData };
                foreach (var candidate in candidates)
                {
                    try
                    {
                        Directory.CreateDirectory(candidate);
                        var probe = Path.Combine(candidate, ".probe");
                        File.WriteAllText(probe, "ok");
                        File.Delete(probe);
                        return _dataRoot = candidate;
                    }
                    catch { }
                }
                return _dataRoot = BEdgeUserData;
            }
        }
        private static string _dataRoot;

        public static string LogsDir => Ensure(Path.Combine(DataRoot, "Logs"));
        public static string OperationsDir => Ensure(Path.Combine(DataRoot, "Operations"));
        public static string ReportsDir => Ensure(Path.Combine(DataRoot, "Reports"));
        public static string SettingsFile => IsPortable
            ? Path.Combine(Ensure(DataRoot), "settings.json")
            : Path.Combine(Ensure(BEdgeUserData), "settings.json");

        public static string Ensure(string dir) { Directory.CreateDirectory(dir); return dir; }

        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try
            {
                var p = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                p = Path.GetFullPath(p);
                return p.TrimEnd('\\');
            }
            catch { return path.Trim().Trim('"').TrimEnd('\\'); }
        }

        public static bool IsUnder(string path, string root)
        {
            var p = Normalize(path); var r = Normalize(root);
            if (p.Length == 0 || r.Length == 0) return false;
            return p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Extracts the executable path from a command line such as <c>"C:\x\y.exe" --arg</c>.</summary>
        public static string ExtractExe(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            command = Environment.ExpandEnvironmentVariables(command.Trim());
            if (command.StartsWith("\""))
            {
                var end = command.IndexOf('"', 1);
                return end > 1 ? command.Substring(1, end - 1) : command.Trim('"');
            }
            var idx = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return idx > 0 ? command.Substring(0, idx + 4) : command.Split(' ')[0];
        }

        public static (string exe, string args) SplitCommand(string command)
        {
            var exe = ExtractExe(command);
            if (exe == null) return (null, null);
            command = Environment.ExpandEnvironmentVariables(command.Trim());
            var rest = command.StartsWith("\"") ? command.Substring(exe.Length + 2) : command.Substring(Math.Min(command.Length, exe.Length));
            return (exe, rest.Trim());
        }
    }

    public static class FsUtil
    {
        public static long DirectorySize(string dir, CancellationToken ct = default)
        {
            long total = 0;
            if (!Directory.Exists(dir)) return 0;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var d = stack.Pop();
                try
                {
                    var info = new DirectoryInfo(d);
                    // Don't follow junctions/symlinks: they can point to shared locations.
                    if (d != dir && (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var f in info.EnumerateFiles())
                    {
                        try { total += f.Length; } catch { }
                    }
                    foreach (var sub in info.EnumerateDirectories()) stack.Push(sub.FullName);
                }
                catch { }
            }
            return total;
        }

        public static long PathSize(string path)
        {
            try
            {
                if (File.Exists(path)) return new FileInfo(path).Length;
                if (Directory.Exists(path)) return DirectorySize(path);
            }
            catch { }
            return 0;
        }

        /// <summary>Deletes a directory tree file-by-file, never following reparse points. Returns (deletedBytes, failures).</summary>
        public static (long bytes, List<string> failures) DeleteTree(string dir)
        {
            var failures = new List<string>();
            long bytes = 0;
            DeleteTreeInner(dir, ref bytes, failures);
            return (bytes, failures);
        }

        private static void DeleteTreeInner(string dir, ref long bytes, List<string> failures)
        {
            DirectoryInfo info;
            try { info = new DirectoryInfo(dir); if (!info.Exists) return; }
            catch (Exception ex) { failures.Add(dir + ": " + ex.Message); return; }

            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Remove only the link itself, never its target.
                try { info.Delete(false); } catch (Exception ex) { failures.Add(dir + ": " + ex.Message); }
                return;
            }

            try
            {
                foreach (var f in info.EnumerateFiles())
                {
                    try
                    {
                        long len = f.Length;
                        if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly;
                        f.Delete();
                        bytes += len;
                    }
                    catch (Exception ex) { failures.Add(f.FullName + ": " + ex.Message); }
                }
                foreach (var sub in info.EnumerateDirectories()) DeleteTreeInner(sub.FullName, ref bytes, failures);
                info.Refresh();
                if (!info.EnumerateFileSystemInfos().Any()) info.Delete(false);
            }
            catch (Exception ex) { failures.Add(dir + ": " + ex.Message); }
        }

        public static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
            {
                if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)));
            }
        }
    }

    public static class Reg
    {
        public static RegistryKey Root(string fullPath, out string subKey)
        {
            var idx = fullPath.IndexOf('\\');
            var hive = idx < 0 ? fullPath : fullPath.Substring(0, idx);
            subKey = idx < 0 ? "" : fullPath.Substring(idx + 1);
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
            switch (hive.ToUpperInvariant())
            {
                case "HKEY_LOCAL_MACHINE": case "HKLM": return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                case "HKEY_CURRENT_USER": case "HKCU": return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                case "HKEY_USERS": case "HKU": return RegistryKey.OpenBaseKey(RegistryHive.Users, view);
                case "HKEY_CLASSES_ROOT": case "HKCR": return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view);
                default: throw new ArgumentException("Unknown registry hive: " + hive);
            }
        }

        public static string Full(string path)
        {
            if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase)) return "HKEY_LOCAL_MACHINE\\" + path.Substring(5);
            if (path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase)) return "HKEY_CURRENT_USER\\" + path.Substring(5);
            if (path.StartsWith("HKU\\", StringComparison.OrdinalIgnoreCase)) return "HKEY_USERS\\" + path.Substring(4);
            return path;
        }

        public static RegistryKey Open(string fullPath, bool writable = false)
        {
            try
            {
                var root = Root(fullPath, out var sub);
                if (sub.Length == 0) return root;
                using (root)
                    return root.OpenSubKey(sub, writable);
            }
            catch { return null; }
        }

        public static bool KeyExists(string fullPath)
        {
            using var k = Open(fullPath);
            return k != null;
        }

        public static string GetString(string fullPath, string valueName)
        {
            using var k = Open(fullPath);
            return k?.GetValue(valueName)?.ToString();
        }

        public static object GetValue(string fullPath, string valueName)
        {
            using var k = Open(fullPath);
            return k?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        public static int? GetInt(string fullPath, string valueName)
        {
            var v = GetValue(fullPath, valueName);
            if (v is int i) return i;
            if (v != null && int.TryParse(v.ToString(), out var p)) return p;
            return null;
        }

        public static string[] SubKeys(string fullPath)
        {
            using var k = Open(fullPath);
            try { return k?.GetSubKeyNames() ?? new string[0]; } catch { return new string[0]; }
        }

        public static string[] ValueNames(string fullPath)
        {
            using var k = Open(fullPath);
            try { return k?.GetValueNames() ?? new string[0]; } catch { return new string[0]; }
        }

        public static string FormatValue(object v)
        {
            if (v == null) return "";
            if (v is string[] arr) return string.Join("; ", arr);
            if (v is byte[] bytes) return BitConverter.ToString(bytes.Take(32).ToArray()) + (bytes.Length > 32 ? "…" : "");
            return v.ToString();
        }
    }

    public static class Elevation
    {
        public static bool IsAdministrator()
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        /// <summary>Relaunches BEdge through the standard UAC consent prompt.</summary>
        public static bool RelaunchElevated(string args = "")
        {
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, args)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch { return false; } // user declined the UAC prompt
        }
    }

    public sealed class ProcessResult
    {
        public int ExitCode { get; set; } = -1;
        public string Output { get; set; } = "";
        public bool TimedOut { get; set; }
        public string Error { get; set; }
    }

    public static class ProcessRunner
    {
        public static async Task<ProcessResult> RunAsync(string exe, string args, TimeSpan timeout, CancellationToken ct = default, bool capture = true)
        {
            var result = new ProcessResult();
            try
            {
                var psi = new ProcessStartInfo(exe, args ?? "")
                {
                    UseShellExecute = false,
                    CreateNoWindow = capture,
                    RedirectStandardOutput = capture,
                    RedirectStandardError = capture,
                };
                if (capture)
                {
                    psi.StandardOutputEncoding = Encoding.Default;
                    psi.StandardErrorEncoding = Encoding.Default;
                }
                using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                var sb = new StringBuilder();
                var tcs = new TaskCompletionSource<bool>();
                p.Exited += (s, e) => tcs.TrySetResult(true);
                if (capture)
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                }
                p.Start();
                if (capture) { p.BeginOutputReadLine(); p.BeginErrorReadLine(); }
                var finished = await Task.WhenAny(tcs.Task, Task.Delay(timeout, ct)).ConfigureAwait(false);
                if (finished != tcs.Task)
                {
                    result.TimedOut = true;
                    result.Error = ct.IsCancellationRequested ? "Cancelled while waiting" : "Timed out";
                    return result; // never kill an uninstaller midway; it is left to finish on its own
                }
                p.WaitForExit();
                result.ExitCode = p.ExitCode;
                lock (sb) result.Output = sb.ToString();
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }
            return result;
        }

        public static ProcessResult Run(string exe, string args, int timeoutMs = 60000)
            => RunAsync(exe, args, TimeSpan.FromMilliseconds(timeoutMs)).GetAwaiter().GetResult();

        public static string System32(string exe)
        {
            if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
            {
                var sysnative = Path.Combine(KnownPaths.Windows, "Sysnative", exe);
                if (File.Exists(sysnative)) return sysnative;
            }
            return Path.Combine(Environment.SystemDirectory, exe);
        }
    }

    internal static class NativeMethods
    {
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int pid);

        [DllImport("kernel32.dll")]
        public static extern bool AllocConsole();

        [DllImport("kernel32.dll")]
        public static extern bool FreeConsole();

        public static string GetProcessPath(int pid)
        {
            var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }
    }
}
