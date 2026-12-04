using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using BEdge.Core;
using Microsoft.Win32;

namespace BEdge.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            Console.WriteLine("BEdge Automated Verification Suite");
            Console.WriteLine("==================================");

            Run("WindowsProtectionEngine protects Windows, WebView2, EdgeUpdate, and arbitrary 'Edge' names", TestWindowsProtection);
            Run("EdgeDetectionEngine.Scan detects host OS, WebView2 Protected state, and healthy Windows components", TestRealSystemScan);
            Run("EdgeRemovalEngine.EvaluateSafety handles normal, NoRemove, multi-channel, partial, non-admin, and uninstalled scenarios", TestSafetyEvaluation);
            Run("BackupManager + LeftoverScanner + RecoveryManager file quarantine/delete/restore round-trip", TestFileRecoveryRoundTrip);
            Run("RegistryCleaner + RecoveryManager real HKCU key backup/delete/restore round-trip", TestRegistryRecoveryRoundTrip);
            Run("LeftoverScanner.CleanAsync respects cancellation token without touching remaining items", TestCancellation);
            Run("ReportGenerator exports valid TXT, JSON, and HTML", TestReports);
            Run("UpdateManager.VerifyInstaller rejects unsigned and mismatched files", TestUpdateSignatureValidation);
            Run("InternetExplorerEngine detects live IE 11 servicing state and evaluates safety cleanly", TestInternetExplorerEngine);
            Run("WebView2RemovalEngine detects uninstall metadata and enforces NoRemove, admin, and process safety gates", TestWebView2RemovalEngine);
            Run("UpdateManager resolves architecture/deployment packages, versions, and HTTPS enforcement", TestUpdateManifestAndVersionResolution);
            Run("UpdateManager enforces SHA-256 + Authenticode policy, prevents Zip-Slip, and generates safe swap script", TestUpdateVerificationAndPortableSwap);
            Run("BroadcastNotificationManager validates active broadcasts, HTTPS links, expiry, and version targeting", TestBroadcastNotificationParsing);
            Run("Reg.Open and Reg.SubKeys safely enumerate root hives (HKEY_USERS) without premature disposal", TestRootHiveEnumeration);

            Console.WriteLine();
            Console.WriteLine($"Summary: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void TestWindowsProtection()
        {
            // Protected paths must be blocked
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Windows\System32\mshtml.dll"), "Windows system file should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Windows\System32\wininet.dll"), "WinINet system file should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files\Internet Explorer\iexplore.exe"), "IE x64 binary should be blocked from manual deletion");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Internet Explorer\iexplore.exe"), "IE x86 binary should be blocked from manual deletion");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\158.0.4370.45\msedgewebview2.exe"), "WebView2 runtime should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft\EdgeUpdate\MicrosoftEdgeUpdate.exe"), "EdgeUpdate should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft\EdgeCore"), "EdgeCore should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files\WindowsApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe"), "WindowsApps should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files\SomeOtherAppWithEdgeInName\app.exe"), "Arbitrary app with Edge in name should be blocked");
            Assert(!WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft"), "Parent Microsoft folder should be blocked");

            // Browser-specific paths must be allowed
            Assert(WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"), "Edge browser exe should be allowed");
            Assert(WindowsProtectionEngine.IsPathDeletionAllowed(@"C:\Program Files (x86)\Microsoft\Edge Beta"), "Edge Beta folder should be allowed");
            Assert(WindowsProtectionEngine.IsPathDeletionAllowed(Path.Combine(KnownPaths.Temp, "msedge_installer_1234.log")), "Temp Edge installer log should be allowed");

            // Registry protections
            Assert(!WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + KnownPaths.WebView2Guid), "WebView2 GUID must be protected");
            Assert(!WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + KnownPaths.EdgeUpdateGuid), "EdgeUpdate GUID must be protected");
            Assert(!WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_CLASSES_ROOT\microsoft-edge"), "microsoft-edge protocol must be protected");
            Assert(!WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Edge"), "Policy keys must be protected");
            Assert(!WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_CURRENT_USER\Software\Contoso\EdgeMonitor"), "Unrelated Edge-named key must be protected");
            Assert(WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_CURRENT_USER\Software\Microsoft\Edge SxS"), "Browser-specific Edge SxS key should be allowed");
            Assert(WindowsProtectionEngine.IsRegistryDeletionAllowed(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\MSEdgeHTM"), "Browser ProgID MSEdgeHTM should be allowed");
        }

        private static void TestRealSystemScan()
        {
            var scan = EdgeDetectionEngine.Scan();
            Assert(scan.System != null && scan.System.Build >= 19045, "Expected Windows 10 22H2+ build");
            Assert(scan.System.Is64BitOS && scan.System.Architecture == "x64", "Expected x64 Windows");
            Assert(scan.WebView2.Installed, "Expected WebView2 Runtime installed on host machine");
            Assert(scan.WebView2.Status == WebView2Status.Protected || scan.WebView2.Status == WebView2Status.Installed,
                $"Expected WebView2 Protected or Installed status, got {scan.WebView2.Status}");
            Assert(scan.EdgeUpdate.RequiredByWebView2, "Expected EdgeUpdate marked RequiredByWebView2");
            Assert(scan.ProtectedComponents.Count >= 6, "Expected protected Windows components snapshot");
            Assert(!scan.Leftovers.Any(l => l.Path.IndexOf("EdgeWebView", StringComparison.OrdinalIgnoreCase) >= 0), "Leftovers must never contain EdgeWebView");
            Assert(!scan.Leftovers.Any(l => l.Path.IndexOf(KnownPaths.WebView2Guid, StringComparison.OrdinalIgnoreCase) >= 0), "Leftovers must never contain WebView2 GUID");
        }

        private static void TestSafetyEvaluation()
        {
            var baseSys = new SystemInfo { Build = 22631, Is64BitOS = true, Architecture = "x64", IsAdministrator = true, ProductName = "Windows 11 Pro", DisplayVersion = "23H2" };
            var wv = new WebView2Info { Installed = true, Version = "158.0.4370.45", Status = WebView2Status.Protected };

            // (a) Normal installed Edge without NoRemove
            var normalScan = new ScanResult
            {
                System = baseSys,
                WebView2 = wv,
                Installations = new List<EdgeInstallation>
                {
                    new EdgeInstallation { Channel = EdgeChannel.Stable, Scope = InstallScope.System, Version = "130.0.0.0", FilesPresent = true, Registered = true, NoRemove = false, ApplicationDir = @"C:\Program Files (x86)\Microsoft\Edge\Application", UninstallString = "" }
                }
            };
            var opts = new RemovalOptions { Channels = new List<EdgeChannel> { EdgeChannel.Stable } };
            var normalChecks = EdgeRemovalEngine.EvaluateSafety(normalScan, opts);
            Assert(normalChecks.Any(c => c.Name.Contains("WebView2")), "Should include WebView2 check");
            Assert(normalChecks.Any(c => c.Name.Contains("Windows Component")), "Should include Windows protection check");

            // (b) Protected NoRemove=1 installation
            normalScan.Installations[0].NoRemove = true;
            var protectedChecks = EdgeRemovalEngine.EvaluateSafety(normalScan, opts);
            Assert(protectedChecks.Any(c => c.Detail.Contains("NoRemove=1")), "Should warn clearly about NoRemove=1 protection");

            // (c) Multi-channel + (d) partial installation
            var multiScan = new ScanResult
            {
                System = baseSys,
                WebView2 = wv,
                Installations = new List<EdgeInstallation>
                {
                    new EdgeInstallation { Channel = EdgeChannel.Stable, Scope = InstallScope.System, FilesPresent = false, Registered = true },
                    new EdgeInstallation { Channel = EdgeChannel.Beta, Scope = InstallScope.User, Version = "131.0.0.0", FilesPresent = true, Registered = true }
                }
            };
            var multiChecks = EdgeRemovalEngine.EvaluateSafety(multiScan, new RemovalOptions { Channels = new List<EdgeChannel> { EdgeChannel.Stable, EdgeChannel.Beta } });
            Assert(multiChecks.Any(c => c.Name.Contains("Microsoft Edge Beta")), "Should evaluate Beta channel independently");

            // (e) Non-administrator check for system-level removal
            var nonAdminSys = new SystemInfo { Build = 19045, Is64BitOS = true, Architecture = "x64", IsAdministrator = false };
            var nonAdminScan = new ScanResult
            {
                System = nonAdminSys,
                WebView2 = wv,
                Installations = new List<EdgeInstallation> { new EdgeInstallation { Channel = EdgeChannel.Stable, Scope = InstallScope.System, FilesPresent = true } }
            };
            var nonAdminChecks = EdgeRemovalEngine.EvaluateSafety(nonAdminScan, opts);
            Assert(nonAdminChecks.Any(c => c.Name == "Administrator Privileges" && c.Blocking && !c.Passed), "Non-admin system removal must be blocked cleanly");

            // (f) Already uninstalled
            var emptyScan = new ScanResult { System = baseSys, WebView2 = wv };
            var emptyChecks = EdgeRemovalEngine.EvaluateSafety(emptyScan, new RemovalOptions { Channels = new List<EdgeChannel> { EdgeChannel.Stable }, CleanLeftoversAfter = false });
            Assert(emptyChecks.Any(c => c.Name == "Microsoft Edge Target" && c.Blocking), "No installed browser with cleanup disabled should block removal step");
        }

        private static void TestFileRecoveryRoundTrip()
        {
            var testLog = Path.Combine(KnownPaths.Temp, $"msedge_installer_bedge_test_{Guid.NewGuid():N}.log");
            File.WriteAllText(testLog, "BEdge test installer log");
            try
            {
                Assert(WindowsProtectionEngine.IsPathDeletionAllowed(testLog), "Test temp log must pass allow-list");
                var op = BackupManager.CreateOperation("Test File Cleanup");
                var item = new LeftoverItem
                {
                    Category = CleanupCategory.Logs,
                    Kind = LeftoverKind.File,
                    Risk = RiskLevel.Safe,
                    Path = testLog,
                    SizeBytes = new FileInfo(testLog).Length,
                    Description = "Test Edge log",
                    Evidence = "Test"
                };
                LeftoverScanner.CleanAsync(new[] { item }, op, null, CancellationToken.None).GetAwaiter().GetResult();
                BackupManager.CompleteOperation(op);

                Assert(!File.Exists(testLog), "Test log should have been removed");
                Assert(op.Actions.Any(a => a.Type == ActionType.DeleteFile && a.Status == ActionStatus.Succeeded && a.Restorable), "Action should be succeeded and restorable");

                var rec = RecoveryManager.RestoreOperation(op);
                Assert(rec.Succeeded >= 1 && File.Exists(testLog), "Test log should be restored from quarantine");
            }
            finally
            {
                try { if (File.Exists(testLog)) File.Delete(testLog); } catch { }
            }
        }

        private static void TestRegistryRecoveryRoundTrip()
        {
            const string testKey = @"HKEY_CURRENT_USER\Software\Microsoft\Edge SxS";
            if (Reg.KeyExists(testKey))
            {
                // Do not touch if the user actually has Edge Canary settings present.
                Console.WriteLine("  (Skipping live HKCU Edge SxS mutation because key already exists on system)");
                return;
            }

            try
            {
                using (var root = Reg.Root(testKey, out var sub))
                using (var k = root.CreateSubKey(sub, true))
                {
                    k.SetValue("BEdgeTestMarker", "1", RegistryValueKind.String);
                }
                Assert(Reg.KeyExists(testKey), "Test key should exist");

                var op = BackupManager.CreateOperation("Test Registry Cleanup");
                var item = new LeftoverItem
                {
                    Category = CleanupCategory.Registry,
                    Kind = LeftoverKind.RegistryKey,
                    Risk = RiskLevel.Advanced,
                    Path = testKey,
                    Description = "Test Edge SxS key",
                    Evidence = "Test"
                };
                var act = RegistryCleaner.Delete(item, op);
                op.Actions.Add(act);
                BackupManager.CompleteOperation(op);

                Assert(act.Status == ActionStatus.Succeeded && act.Restorable, "Registry delete should succeed with backup");
                Assert(!Reg.KeyExists(testKey), "Test key should be deleted");

                var rec = RecoveryManager.RestoreOperation(op, registryOnly: true);
                Assert(rec.Succeeded >= 1 && Reg.KeyExists(testKey), "Test key should be restored from .reg backup");
                Assert(Reg.GetString(testKey, "BEdgeTestMarker") == "1", "Restored key value should match");
            }
            finally
            {
                try
                {
                    using var root = Reg.Root(testKey, out var sub);
                    root.DeleteSubKeyTree(sub, false);
                }
                catch { }
            }
        }

        private static void TestCancellation()
        {
            var cts = new CancellationTokenSource();
            cts.Cancel();
            var op = BackupManager.CreateOperation("Test Cancel");
            var dummy = new LeftoverItem
            {
                Category = CleanupCategory.Logs,
                Kind = LeftoverKind.File,
                Risk = RiskLevel.Safe,
                Path = Path.Combine(KnownPaths.Temp, "msedge_installer_never_touched.log"),
                Description = "Cancelled item"
            };
            LeftoverScanner.CleanAsync(new[] { dummy }, op, null, cts.Token).GetAwaiter().GetResult();
            BackupManager.CompleteOperation(op, "Cancelled");
            Assert(op.Actions.Count == 1 && op.Actions[0].Status == ActionStatus.Skipped, "Pre-cancelled item must be marked Skipped");
        }

        private static void TestReports()
        {
            var scan = new ScanResult
            {
                System = EdgeDetectionEngine.GetSystemInfo(),
                WebView2 = new WebView2Info { Installed = true, Version = "158.0.0.0", Status = WebView2Status.Protected, StatusText = "Protected" },
                ProtectedComponents = WindowsProtectionEngine.Snapshot(EdgeDetectionEngine.GetSystemInfo()),
                InternetExplorer = new InternetExplorerInfo { Detected = true, Version = "11.3636.19041.0", FeatureState = "Enabled", CapabilityState = "Installed", StatusText = "Installed (Optional Feature)" }
            };
            var txt = ReportGenerator.GenerateTxt(scan);
            var json = ReportGenerator.GenerateJson(scan);
            var html = ReportGenerator.GenerateHtml(scan);

            Assert(txt.Contains("BEdge \u2013 Microsoft Edge Removal Tool") && txt.Contains("[INTERNET EXPLORER 11]"), "TXT report missing header or IE section");
            Assert(json.Contains("\"product\": \"BEdge \\u2013 Microsoft Edge Removal Tool\"") || json.Contains("\"product\": \"BEdge \u2013 Microsoft Edge Removal Tool\"") && json.Contains("internetExplorer"), "JSON report missing product or IE section");
            Assert(html.Contains("<!DOCTYPE html>") && html.Contains("WebView2 Protection") && html.Contains("Internet Explorer 11"), "HTML report missing expected sections");
        }

        private static void TestUpdateSignatureValidation()
        {
            var tmp = Path.Combine(KnownPaths.Temp, $"bedge_unsigned_{Guid.NewGuid():N}.exe");
            File.WriteAllBytes(tmp, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });
            try
            {
                var res = UpdateManager.VerifyInstaller(tmp, new string('0', 64));
                Assert(!res.IsValid && !res.HashMatches && !res.SignatureTrusted, "Unsigned/mismatched binary must fail verification");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        private static void TestInternetExplorerEngine()
        {
            // Live read-only detection on host OS (Windows 10/11 desktop or Windows Server CI runner)
            var ie = InternetExplorerEngine.Detect(Elevation.IsAdministrator());
            Assert(ie.Detected && ie.CanSafelyUninstall, "Expected Internet Explorer 11 to be detected and safely uninstallable on host OS");
            Assert(ie.FeatureEnabled || ie.CapabilityInstalled, $"Expected FeatureEnabled or CapabilityInstalled, got Feature={ie.FeatureState}, Cap={ie.CapabilityState}");
            Assert(ie.Version.StartsWith("11."), $"Expected IE 11 version, got '{ie.Version}'");

            var enabledIe = new InternetExplorerInfo
            {
                Detected = true,
                Version = "11.3636.19041.0",
                FeatureEnabled = true,
                FeatureState = "Enabled",
                CapabilityInstalled = true,
                CapabilityState = "Installed"
            };
            var adminSys = new SystemInfo { Build = 19045, Is64BitOS = true, Architecture = "x64", IsAdministrator = true };
            var nonAdminSys = new SystemInfo { Build = 19045, Is64BitOS = true, Architecture = "x64", IsAdministrator = false };

            // 1. Admin + enabled feature passes
            var okChecks = InternetExplorerEngine.EvaluateSafety(new ScanResult { System = adminSys, InternetExplorer = enabledIe }, IeRemovalMethod.DisableOptionalFeature, true, true);
            Assert(!okChecks.Any(c => c.Blocking), "Admin + enabled IE feature should pass safety checks");

            // 2. RemoveCapability includes Edge IE Mode advisory
            var capChecks = InternetExplorerEngine.EvaluateSafety(new ScanResult { System = adminSys, InternetExplorer = enabledIe }, IeRemovalMethod.RemoveCapability, true, true);
            Assert(!capChecks.Any(c => c.Blocking) && capChecks.Any(c => c.Name == "Edge IE Mode Advisory"), "Capability removal should include non-blocking Edge IE Mode advisory");

            // 3. Non-admin is blocked
            var nonAdminChecks = InternetExplorerEngine.EvaluateSafety(new ScanResult { System = nonAdminSys, InternetExplorer = enabledIe }, IeRemovalMethod.DisableOptionalFeature, true, true);
            Assert(nonAdminChecks.Any(c => c.Name == "Administrator Privileges" && c.Blocking), "Non-admin must be blocked for DISM servicing");

            // 4. Pending restart is blocked
            var pendingIe = new InternetExplorerInfo { RestartPending = true, FeatureState = "Disable Pending", CapabilityState = "Installed" };
            var pendingChecks = InternetExplorerEngine.EvaluateSafety(new ScanResult { System = adminSys, InternetExplorer = pendingIe }, IeRemovalMethod.DisableOptionalFeature, true, true);
            Assert(pendingChecks.Any(c => c.Name == "Internet Explorer Servicing State" && c.Blocking), "Pending restart must be blocked");

            // 5. Already disabled is blocked for DisableOptionalFeature
            var disabledIe = new InternetExplorerInfo { FeatureEnabled = false, FeatureState = "Disabled", CapabilityInstalled = false, CapabilityState = "Not Present" };
            var disabledChecks = InternetExplorerEngine.EvaluateSafety(new ScanResult { System = adminSys, InternetExplorer = disabledIe }, IeRemovalMethod.DisableOptionalFeature, true, true);
            Assert(disabledChecks.Any(c => c.Name == "Internet Explorer Optional Feature" && c.Blocking), "Already disabled IE feature must block redundant disable");

            // 6. Architecture compatibility checks for both 64-bit (x64) and 32-bit (x86) Windows
            Assert(new SystemInfo { Is64BitOS = true, Architecture = "x64", Build = 19045 }.IsSupportedArchitecture, "64-bit OS with x64 arch must be supported");
            Assert(new SystemInfo { Is64BitOS = false, Architecture = "x86", Build = 19045 }.IsSupportedArchitecture, "32-bit OS with x86 arch must be supported");
            Assert(InternetExplorerEngine.FeatureName == (Environment.Is64BitOperatingSystem ? "Internet-Explorer-Optional-amd64" : "Internet-Explorer-Optional-x86"), "IE FeatureName must match OS bitness");
        }

        private static void TestWebView2RemovalEngine()
        {
            var live = WebView2ProtectionEngine.Detect();
            Assert(live.Installed && !string.IsNullOrEmpty(live.UninstallKeyPath), "Live host WebView2 uninstall registry metadata should be detected");

            var adminSys = new SystemInfo { Build = 19045, Is64BitOS = true, Architecture = "x64", IsAdministrator = true };
            var nonAdminSys = new SystemInfo { Build = 19045, Is64BitOS = true, Architecture = "x64", IsAdministrator = false };

            // 1. OS-protected NoRemove=1 must block removal
            var noRemoveWv = new WebView2Info { Installed = true, Version = "158.0.0.0", Scope = InstallScope.System, NoRemove = true };
            var nrChecks = WebView2RemovalEngine.EvaluateSafety(new ScanResult { System = adminSys, WebView2 = noRemoveWv }, true, true);
            Assert(nrChecks.Any(c => c.Name == "WebView2 Runtime Target" && c.Blocking), "NoRemove=1 WebView2 must be blocked safely");

            // 2. Not installed must block
            var absentWv = new WebView2Info { Installed = false };
            var abChecks = WebView2RemovalEngine.EvaluateSafety(new ScanResult { System = adminSys, WebView2 = absentWv }, true, true);
            Assert(abChecks.Any(c => c.Name == "WebView2 Runtime Target" && c.Blocking), "Absent WebView2 must be blocked");

            // 3. Uninstallable with mock setup.exe + non-admin blocked + admin allowed with non-blocking dependent advisory
            var root = Path.Combine(KnownPaths.Temp, "BEdgeWvTest_" + Guid.NewGuid().ToString("N"));
            var instDir = Path.Combine(root, "Installer");
            Directory.CreateDirectory(instDir);
            var fakeSetup = Path.Combine(instDir, "setup.exe");
            File.WriteAllBytes(fakeSetup, new byte[] { 0x4D, 0x5A });
            try
            {
                var okWv = new WebView2Info
                {
                    Installed = true,
                    Version = "158.0.0.0",
                    Scope = InstallScope.System,
                    NoRemove = false,
                    ApplicationDir = root,
                    UninstallString = $"\"{fakeSetup}\" --uninstall --msedgewebview --system-level",
                    Dependents = new List<WebView2Dependent> { new WebView2Dependent { Name = "Microsoft Teams", Evidence = "Running" } }
                };

                var okChecks = WebView2RemovalEngine.EvaluateSafety(new ScanResult { System = adminSys, WebView2 = okWv }, true, true);
                Assert(!okChecks.Any(c => c.Blocking), "Uninstallable WebView2 with verified setup.exe should pass safety checks");
                Assert(okChecks.Any(c => c.Name == "Dependent Apps Advisory" && !c.Blocking && !c.Passed), "Dependent apps advisory should warn non-blocking");

                var naChecks = WebView2RemovalEngine.EvaluateSafety(new ScanResult { System = nonAdminSys, WebView2 = okWv }, true, true);
                Assert(naChecks.Any(c => c.Name == "Administrator Privileges" && c.Blocking), "System-level WebView2 removal requires Administrator");

                var resolved = WebView2RemovalEngine.ResolveUninstaller(okWv, silent: true);
                Assert(resolved.exe == fakeSetup && resolved.args.Contains("--msedgewebview") && resolved.args.Contains("--system-level"), "Uninstaller args must target official msedgewebview");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static void TestUpdateManifestAndVersionResolution()
        {
            Assert(UpdateManager.DefaultManifestUrl == "https://github.com/bomboogalway/BEdge/releases/latest/download/bedge-update.json",
                $"Expected GitHub Releases DefaultManifestUrl, got '{UpdateManager.DefaultManifestUrl}'");
            Assert(UpdateManager.IsNewerVersion("1.6.0", "1.5.0"), "1.6.0 should be newer than 1.5.0");
            Assert(UpdateManager.IsNewerVersion("v2.0.0", "1.6.0"), "v2.0.0 should parse with leading v");
            Assert(!UpdateManager.IsNewerVersion("1.6.0", "1.6.0"), "Equal versions must not report newer");
            Assert(!UpdateManager.IsNewerVersion("1.5.0", "1.6.0"), "Older version must not report newer");
            Assert(!UpdateManager.IsNewerVersion("invalid", "1.6.0"), "Invalid version string must return false");

            const string multiJson = @"{
              ""version"": ""1.7.0"",
              ""publishedAt"": ""2026-12-03"",
              ""releaseNotes"": ""Push notifications and faster scan."",
              ""releaseUrl"": ""https://bomboogalway.com/bedge/releases/v1.7.0"",
              ""packages"": {
                ""x64Installer"": { ""url"": ""https://bomboogalway.com/bedge/BEdge_Setup_x64.exe"", ""sha256"": ""aaaa"", ""sizeBytes"": 3100000, ""packageType"": ""installer"" },
                ""x86Installer"": { ""url"": ""https://bomboogalway.com/bedge/BEdge_Setup_x86.exe"", ""sha256"": ""bbbb"", ""sizeBytes"": 3000000, ""packageType"": ""installer"" },
                ""x64Portable"":  { ""url"": ""https://bomboogalway.com/bedge/BEdge_Portable_x64.zip"", ""sha256"": ""cccc"", ""sizeBytes"": 1200000, ""packageType"": ""portable-zip"" },
                ""x86Portable"":  { ""url"": ""https://bomboogalway.com/bedge/BEdge_Portable_x86.zip"", ""sha256"": ""dddd"", ""sizeBytes"": 1190000, ""packageType"": ""portable-zip"" }
              }
            }";

            var r64Inst = UpdateManager.ParseManifestJson(multiJson, "1.6.0", is64Bit: true, isPortable: false);
            Assert(r64Inst.UpdateAvailable && r64Inst.DownloadUrl.EndsWith("BEdge_Setup_x64.exe") && r64Inst.PackageType == "installer" && r64Inst.PackageSizeBytes == 3100000, "x64 installer selection failed");

            var r86Inst = UpdateManager.ParseManifestJson(multiJson, "1.6.0", is64Bit: false, isPortable: false);
            Assert(r86Inst.UpdateAvailable && r86Inst.DownloadUrl.EndsWith("BEdge_Setup_x86.exe"), "x86 installer selection failed");

            var r64Port = UpdateManager.ParseManifestJson(multiJson, "1.6.0", is64Bit: true, isPortable: true);
            Assert(r64Port.UpdateAvailable && r64Port.DownloadUrl.EndsWith("BEdge_Portable_x64.zip") && r64Port.PackageType == "portable-zip", "x64 portable selection failed");

            var r86Port = UpdateManager.ParseManifestJson(multiJson, "1.6.0", is64Bit: false, isPortable: true);
            Assert(r86Port.UpdateAvailable && r86Port.DownloadUrl.EndsWith("BEdge_Portable_x86.zip"), "x86 portable selection failed");

            const string flatJson = @"{ ""version"": ""1.7.0"", ""downloadUrl"": ""https://bomboogalway.com/bedge/BEdge_Setup_x64.exe"", ""sha256"": ""ffff"" }";
            var rFlat = UpdateManager.ParseManifestJson(flatJson, "1.6.0", is64Bit: true, isPortable: false);
            Assert(rFlat.UpdateAvailable && rFlat.DownloadUrl.EndsWith("BEdge_Setup_x64.exe") && rFlat.Sha256 == "ffff", "Flat manifest fallback failed");

            var httpCheck = UpdateManager.CheckForUpdatesAsync("http://bomboogalway.com/bedge/bedge-update.json").GetAwaiter().GetResult();
            Assert(!string.IsNullOrEmpty(httpCheck.Error) && httpCheck.Error.Contains("HTTPS"), "Non-HTTPS manifest URL must be rejected");

            var httpDl = UpdateManager.DownloadAndVerifyAsync(new UpdateCheckResult { DownloadUrl = "http://bomboogalway.com/bedge/BEdge_Setup_x64.exe" }).GetAwaiter().GetResult();
            Assert(!httpDl.Ready && httpDl.Error.Contains("HTTPS"), "Non-HTTPS download URL must be rejected");
        }

        private static void TestUpdateVerificationAndPortableSwap()
        {
            var root = Path.Combine(KnownPaths.Temp, "BEdgeUpdTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var sampleExe = Path.Combine(root, "sample.exe");
                File.WriteAllBytes(sampleExe, new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x01, 0x02 });
                var sha = UpdateManager.ComputeSha256(sampleExe);
                Assert(sha.Length == 64, "Expected 64-char SHA-256 hex digest");

                var authEnforced = UpdateManager.VerifyPackage(sampleExe, sha, requireAuthenticode: true);
                Assert(!authEnforced.IsValid && authEnforced.HashMatches && !authEnforced.SignatureTrusted, "Unsigned .exe must fail when Authenticode is required");

                var shaOnly = UpdateManager.VerifyPackage(sampleExe, sha, requireAuthenticode: false);
                Assert(shaOnly.IsValid && shaOnly.HashMatches, "Matching SHA-256 should pass when Authenticode enforcement is off");

                var badSha = UpdateManager.VerifyPackage(sampleExe, new string('f', 64), requireAuthenticode: false);
                Assert(!badSha.IsValid && !badSha.HashMatches, "Mismatched SHA-256 must always fail");

                // Valid zip extraction
                var goodZip = Path.Combine(root, "good.zip");
                using (var archive = ZipFile.Open(goodZip, ZipArchiveMode.Create))
                {
                    var e = archive.CreateEntry("BEdge.exe");
                    using var w = new StreamWriter(e.Open());
                    w.Write("ok");
                }
                var goodOut = Path.Combine(root, "out_good");
                UpdateManager.ExtractZipSafely(goodZip, goodOut);
                Assert(File.Exists(Path.Combine(goodOut, "BEdge.exe")), "Valid zip entry should extract");

                // Zip-Slip rejection
                var slipZip = Path.Combine(root, "slip.zip");
                using (var archive = ZipFile.Open(slipZip, ZipArchiveMode.Create))
                {
                    var e = archive.CreateEntry(@"..\escape.txt");
                    using var w = new StreamWriter(e.Open());
                    w.Write("evil");
                }
                var slipOut = Path.Combine(root, "out_slip");
                bool threwSlip = false;
                try { UpdateManager.ExtractZipSafely(slipZip, slipOut); }
                catch (InvalidDataException) { threwSlip = true; }
                Assert(threwSlip && !File.Exists(Path.Combine(root, "escape.txt")), "Zip-Slip traversal entry must throw InvalidDataException and never write outside destination");

                // Portable swap script verification
                var script = UpdateManager.BuildPortableSwapScript(4242, @"C:\Temp\Stage\BEdge.exe", @"D:\Tools\BEdge", @"D:\Tools\BEdge\BEdge.exe", isDirectoryCopy: false);
                Assert(script.Contains("4242") && script.Contains(".bak") && script.Contains("goto :rollback") && script.Contains("start \"\""), "Swap script missing PID wait, .bak rollback, or relaunch");
                Assert(!script.Contains("portable.mode") && !script.Contains("Data\\"), "Swap script must never modify portable.mode or Data\\");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static void TestBroadcastNotificationParsing()
        {
            var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

            // Inactive notification must return null
            var inactive = BroadcastNotificationManager.ParseNotificationJson(
                "{\"id\":\"n0\",\"title\":\"Hi\",\"message\":\"Body\",\"active\":false}", "1.6.2", now);
            Assert(inactive == null, "Inactive broadcast must be ignored");

            // Active notification with HTTPS link and valid version range
            var activeJson = "{"
                + "\"id\":\"20261204-01\","
                + "\"title\":\"Live Alert\","
                + "\"message\":\"Hello all running BEdge apps.\","
                + "\"severity\":\"WARNING\","
                + "\"actionLabel\":\"View Release\","
                + "\"actionUrl\":\"https://github.com/bomboogalway/BEdge/releases\","
                + "\"minVersion\":\"1.6.0\","
                + "\"maxVersion\":\"2.0.0\","
                + "\"expiresAt\":\"2026-12-05T12:00:00Z\","
                + "\"active\":true"
                + "}";
            var parsed = BroadcastNotificationManager.ParseNotificationJson(activeJson, "1.6.2", now);
            Assert(parsed != null, "Valid active broadcast should parse");
            Assert(parsed.Id == "20261204-01" && parsed.Severity == "warning" && parsed.IsWarningOrCritical, "Broadcast fields should normalize");
            Assert(parsed.ActionUrl == "https://github.com/bomboogalway/BEdge/releases", "HTTPS action URL should be preserved");

            // Non-HTTPS action URL must be stripped
            var badLink = BroadcastNotificationManager.ParseNotificationJson(
                "{\"id\":\"n1\",\"title\":\"T\",\"message\":\"M\",\"actionUrl\":\"http://insecure.example/x\",\"active\":true}", "1.6.2", now);
            Assert(badLink != null && badLink.ActionUrl == null, "Non-HTTPS actionUrl must be stripped");

            // Expired notification must be skipped
            var expired = BroadcastNotificationManager.ParseNotificationJson(
                "{\"id\":\"n2\",\"title\":\"T\",\"message\":\"M\",\"expiresAt\":\"2026-12-04T11:59:00Z\",\"active\":true}", "1.6.2", now);
            Assert(expired == null, "Expired broadcast must be skipped");

            // Version range filtering
            var tooOld = BroadcastNotificationManager.ParseNotificationJson(
                "{\"id\":\"n3\",\"title\":\"T\",\"message\":\"M\",\"minVersion\":\"1.7.0\",\"active\":true}", "1.6.2", now);
            Assert(tooOld == null, "Broadcast requiring minVersion 1.7.0 must skip 1.6.2");

            var tooNew = BroadcastNotificationManager.ParseNotificationJson(
                "{\"id\":\"n4\",\"title\":\"T\",\"message\":\"M\",\"maxVersion\":\"1.6.1\",\"active\":true}", "1.6.2", now);
            Assert(tooNew == null, "Broadcast capped at maxVersion 1.6.1 must skip 1.6.2");
        }

        private static void TestRootHiveEnumeration()
        {
            var users = Reg.SubKeys("HKEY_USERS");
            Assert(users != null && users.Length > 0, "Reg.SubKeys(\"HKEY_USERS\") must enumerate live user hives without disposing the base key");
            Assert(Reg.KeyExists("HKEY_CURRENT_USER"), "Reg.KeyExists on root hive should return true");
        }
    }
}

