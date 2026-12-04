using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    [DataContract]
    internal sealed class UpdatePackageEntry
    {
        [DataMember(Name = "url")] public string Url { get; set; }
        [DataMember(Name = "sha256")] public string Sha256 { get; set; }
        [DataMember(Name = "sizeBytes")] public long SizeBytes { get; set; }
        [DataMember(Name = "packageType")] public string PackageType { get; set; }
    }

    [DataContract]
    internal sealed class UpdatePackages
    {
        [DataMember(Name = "x64Installer")] public UpdatePackageEntry X64Installer { get; set; }
        [DataMember(Name = "x86Installer")] public UpdatePackageEntry X86Installer { get; set; }
        [DataMember(Name = "x64Portable")] public UpdatePackageEntry X64Portable { get; set; }
        [DataMember(Name = "x86Portable")] public UpdatePackageEntry X86Portable { get; set; }
    }

    [DataContract]
    internal sealed class UpdateManifest
    {
        [DataMember(Name = "version")] public string Version { get; set; }
        [DataMember(Name = "publishedAt")] public string PublishedAt { get; set; }
        [DataMember(Name = "releaseNotes")] public string ReleaseNotes { get; set; }
        [DataMember(Name = "releaseUrl")] public string ReleaseUrl { get; set; }
        [DataMember(Name = "downloadUrl")] public string DownloadUrl { get; set; }
        [DataMember(Name = "sha256")] public string Sha256 { get; set; }
        [DataMember(Name = "packageType")] public string PackageType { get; set; }
        [DataMember(Name = "packages")] public UpdatePackages Packages { get; set; }
    }

    public sealed class UpdateCheckResult
    {
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public string CurrentVersion { get; set; }
        public string DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public string PackageType { get; set; }
        public long PackageSizeBytes { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleaseUrl { get; set; }
        public string PublishedAt { get; set; }
        public string Error { get; set; }
        public DateTime CheckedAt { get; set; } = DateTime.Now;
    }

    public sealed class SignatureCheckResult
    {
        public bool IsValid { get; set; }
        public bool HashMatches { get; set; }
        public bool SignatureTrusted { get; set; }
        public string SignerSubject { get; set; }
        public string Summary { get; set; }
    }

    public sealed class UpdateApplyResult
    {
        public bool Launched { get; set; }
        public bool ShouldExitApp { get; set; }
        public string Message { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Optional update checker and self-updater. Core removal operations never require network access.
    /// Downloaded packages must always pass SHA-256 verification and (when enabled) Windows Authenticode trust checks.
    /// </summary>
    public static class UpdateManager
    {
        public const string DefaultManifestUrl = "https://github.com/bomboogalway/BEdge/releases/latest/download/bedge-update.json";

        public static bool IsNewerVersion(string candidate, string current)
        {
            if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(current))
                return false;
            var cleanCandidate = candidate.Trim().TrimStart('v', 'V');
            var cleanCurrent = current.Trim().TrimStart('v', 'V');
            return Version.TryParse(cleanCandidate, out var latest)
                && Version.TryParse(cleanCurrent, out var cur)
                && latest > cur;
        }

        public static UpdateCheckResult ParseManifestJson(
            string json,
            string currentVersion = null,
            bool? is64Bit = null,
            bool? isPortable = null)
        {
            var res = new UpdateCheckResult
            {
                CurrentVersion = string.IsNullOrWhiteSpace(currentVersion)
                    ? BackupManager.AppVersion
                    : currentVersion.Trim().TrimStart('v', 'V')
            };

            if (string.IsNullOrWhiteSpace(json))
            {
                res.Error = "Update manifest response was empty.";
                return res;
            }

            UpdateManifest manifest;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(UpdateManifest));
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
                manifest = ser.ReadObject(ms) as UpdateManifest;
            }
            catch (Exception ex)
            {
                res.Error = "Update manifest JSON is invalid: " + ex.Message;
                return res;
            }

            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
            {
                res.Error = "Update manifest did not contain a valid version.";
                return res;
            }

            bool want64 = is64Bit ?? Environment.Is64BitProcess;
            bool wantPortable = isPortable ?? KnownPaths.IsPortable;

            UpdatePackageEntry chosen = null;
            if (manifest.Packages != null)
            {
                if (wantPortable)
                {
                    chosen = (want64 ? manifest.Packages.X64Portable : manifest.Packages.X86Portable)
                          ?? (want64 ? manifest.Packages.X64Installer : manifest.Packages.X86Installer);
                }
                else
                {
                    chosen = (want64 ? manifest.Packages.X64Installer : manifest.Packages.X86Installer)
                          ?? (want64 ? manifest.Packages.X64Portable : manifest.Packages.X86Portable);
                }
            }

            res.LatestVersion = manifest.Version.Trim().TrimStart('v', 'V');
            res.PublishedAt = manifest.PublishedAt?.Trim();
            res.ReleaseNotes = manifest.ReleaseNotes;
            res.ReleaseUrl = manifest.ReleaseUrl?.Trim();

            if (chosen != null && !string.IsNullOrWhiteSpace(chosen.Url))
            {
                res.DownloadUrl = chosen.Url.Trim();
                res.Sha256 = chosen.Sha256?.Trim();
                res.PackageSizeBytes = chosen.SizeBytes;
                res.PackageType = InferPackageType(chosen.PackageType, res.DownloadUrl, wantPortable);
            }
            else
            {
                res.DownloadUrl = manifest.DownloadUrl?.Trim();
                res.Sha256 = manifest.Sha256?.Trim();
                res.PackageType = InferPackageType(manifest.PackageType, res.DownloadUrl, wantPortable);
            }

            if (!string.IsNullOrWhiteSpace(res.DownloadUrl))
            {
                if (!Uri.TryCreate(res.DownloadUrl, UriKind.Absolute, out var dlUri) || dlUri.Scheme != Uri.UriSchemeHttps)
                {
                    res.Error = "Update download URL in manifest must use HTTPS.";
                    return res;
                }
            }

            if (!string.IsNullOrWhiteSpace(res.ReleaseUrl))
            {
                if (!Uri.TryCreate(res.ReleaseUrl, UriKind.Absolute, out var relUri) || relUri.Scheme != Uri.UriSchemeHttps)
                    res.ReleaseUrl = null;
            }

            res.UpdateAvailable = IsNewerVersion(res.LatestVersion, res.CurrentVersion);
            return res;
        }

        private static string InferPackageType(string explicitType, string downloadUrl, bool isPortable)
        {
            if (!string.IsNullOrWhiteSpace(explicitType))
                return explicitType.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(downloadUrl))
            {
                var lower = downloadUrl.ToLowerInvariant();
                if (lower.EndsWith(".zip")) return "portable-zip";
                if (lower.Contains("setup")) return "installer";
                if (lower.EndsWith(".exe")) return isPortable ? "portable-exe" : "installer";
            }
            return isPortable ? "portable-exe" : "installer";
        }

        public static async Task<UpdateCheckResult> CheckForUpdatesAsync(string manifestUrl = null, CancellationToken ct = default)
        {
            var current = BackupManager.AppVersion;
            var url = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultManifestUrl : manifestUrl.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = current,
                    Error = "Update manifest URL must use HTTPS."
                };
            }

            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using var handler = new HttpClientHandler { AllowAutoRedirect = true };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd($"BEdge/{current}");
                client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                {
                    NoCache = true,
                    NoStore = true,
                    MustRevalidate = true
                };

                using var resp = await client.GetAsync(uri, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return ParseManifestJson(json, current);
            }
            catch (OperationCanceledException)
            {
                return new UpdateCheckResult { CurrentVersion = current, Error = "Update check cancelled." };
            }
            catch (Exception ex)
            {
                LoggingService.Warn("Update check failed: " + ex.Message);
                return new UpdateCheckResult
                {
                    CurrentVersion = current,
                    Error = "Could not reach update server (BEdge works fully offline): " + ex.Message
                };
            }
        }

        public static async Task<(bool Ready, string LocalPath, SignatureCheckResult Verification, string Error)> DownloadAndVerifyAsync(
            UpdateCheckResult update,
            IProgress<ProgressInfo> progress = null,
            CancellationToken ct = default,
            bool? requireAuthenticode = null)
        {
            if (update == null || string.IsNullOrWhiteSpace(update.DownloadUrl))
                return (false, null, null, "No download URL provided.");
            if (!Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return (false, null, null, "Update download URL must use HTTPS.");

            bool isZip = string.Equals(update.PackageType, "portable-zip", StringComparison.OrdinalIgnoreCase)
                      || update.DownloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            var ext = isZip ? ".zip" : ".exe";
            var verTag = string.IsNullOrWhiteSpace(update.LatestVersion) ? "latest" : update.LatestVersion.Replace('.', '_');
            var target = Path.Combine(KnownPaths.Temp, $"BEdge_Update_{verTag}_{Guid.NewGuid():N}{ext}");

            try
            {
                progress?.Report(new ProgressInfo(5, "Connecting to update server…"));
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using var handler = new HttpClientHandler { AllowAutoRedirect = true };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(4) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd($"BEdge/{BackupManager.AppVersion}");

                using var resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();

                long totalBytes = resp.Content.Headers.ContentLength ?? update.PackageSizeBytes;
                long downloaded = 0;
                var buffer = new byte[65536];

                using (var fs = File.Create(target))
                using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                {
                    int read;
                    int lastReportedPct = 5;
                    while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                        downloaded += read;

                        if (totalBytes > 0)
                        {
                            double pct = 5.0 + Math.Min(80.0, (downloaded * 80.0) / totalBytes);
                            int wholePct = (int)pct;
                            if (wholePct >= lastReportedPct + 2 || downloaded == totalBytes)
                            {
                                lastReportedPct = wholePct;
                                progress?.Report(new ProgressInfo(pct, $"Downloading update… {Format.Bytes(downloaded)} / {Format.Bytes(totalBytes)}"));
                            }
                        }
                        else
                        {
                            progress?.Report(new ProgressInfo(45, $"Downloading update… {Format.Bytes(downloaded)}"));
                        }
                    }
                }

                progress?.Report(new ProgressInfo(88, "Verifying SHA-256 hash and Authenticode signature…"));
                bool enforceAuth = requireAuthenticode ?? AppSettings.Current.RequireAuthenticodeSignature;
                var sig = VerifyPackage(target, update.Sha256, enforceAuth);
                if (!sig.IsValid)
                {
                    try { File.Delete(target); } catch { }
                    return (false, null, sig, "Update rejected: " + sig.Summary);
                }

                progress?.Report(new ProgressInfo(100, "Update package verified."));
                return (true, target, sig, null);
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(target)) File.Delete(target); } catch { }
                return (false, null, null, "Update download cancelled.");
            }
            catch (Exception ex)
            {
                try { if (File.Exists(target)) File.Delete(target); } catch { }
                return (false, null, null, ex.Message);
            }
        }

        public static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(filePath);
            return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        public static SignatureCheckResult VerifyInstaller(string filePath, string expectedSha256)
            => VerifyPackage(filePath, expectedSha256, requireAuthenticode: true);

        public static SignatureCheckResult VerifyPackage(string filePath, string expectedSha256, bool requireAuthenticode)
        {
            var result = new SignatureCheckResult();
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                result.Summary = "File does not exist.";
                return result;
            }

            // 1. Mandatory SHA-256 verification
            try
            {
                var actual = ComputeSha256(filePath);
                result.HashMatches = !string.IsNullOrWhiteSpace(expectedSha256)
                    && actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                result.Summary = "Hash check failed: " + ex.Message;
                return result;
            }

            // 2. Windows Authenticode trust verification (for executable payloads)
            bool isExe = filePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            if (isExe)
            {
                try
                {
                    uint status = VerifyAuthenticode(filePath);
                    result.SignatureTrusted = status == 0;
                    if (result.SignatureTrusted)
                    {
                        try
                        {
                            var cert = X509Certificate.CreateFromSignedFile(filePath);
                            result.SignerSubject = cert.Subject;
                        }
                        catch { }
                    }
                }
                catch
                {
                    result.SignatureTrusted = false;
                }
            }

            if (requireAuthenticode && isExe)
            {
                result.IsValid = result.HashMatches && result.SignatureTrusted;
                result.Summary = result.IsValid
                    ? $"Verified (SHA-256 match, signed by {result.SignerSubject ?? "trusted publisher"})."
                    : (result.HashMatches && !result.SignatureTrusted
                        ? "SHA-256 matched, but the file is not Authenticode-signed. Install from GitHub Releases or disable 'Require trusted Windows Authenticode signature' in Settings."
                        : $"Hash match: {result.HashMatches}, Trusted Authenticode signature: {result.SignatureTrusted}.");
            }
            else
            {
                result.IsValid = result.HashMatches;
                result.Summary = result.IsValid
                    ? (isExe
                        ? "Verified (SHA-256 match; Authenticode enforcement disabled in settings)."
                        : "Verified (SHA-256 match for archive payload).")
                    : $"Hash match: {result.HashMatches}.";
            }

            return result;
        }

        /// <summary>Extracts a zip archive cleanly after rejecting any directory traversal (Zip-Slip) entries.</summary>
        public static string ExtractZipSafely(string zipPath, string destinationDir)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("Update zip package not found.", zipPath);
            if (string.IsNullOrWhiteSpace(destinationDir))
                throw new ArgumentNullException(nameof(destinationDir));

            var destRoot = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;

            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                var combined = Path.GetFullPath(Path.Combine(destRoot, rel));
                if (!combined.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Archive entry '{entry.FullName}' escapes destination folder.");
            }

            Directory.CreateDirectory(destRoot);
            foreach (var entry in archive.Entries)
            {
                var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                var targetPath = Path.GetFullPath(Path.Combine(destRoot, rel));
                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(targetPath);
                    continue;
                }

                var parent = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
                entry.ExtractToFile(targetPath, overwrite: true);
            }

            return destRoot.TrimEnd(Path.DirectorySeparatorChar);
        }

        /// <summary>
        /// Generates a self-contained Windows batch script that waits for the running BEdge PID to exit,
        /// creates a .bak rollback copy, swaps in the verified new portable payload, restores .bak on error,
        /// relaunches BEdge, and cleans up temporary staging files.
        /// </summary>
        public static string BuildPortableSwapScript(
            int waitPid,
            string stagedSourcePath,
            string targetDir,
            string targetExePath,
            bool isDirectoryCopy)
        {
            var src = (stagedSourcePath ?? "").TrimEnd('\\');
            var dstDir = (targetDir ?? "").TrimEnd('\\');
            var exe = targetExePath ?? "";
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("setlocal enableextensions");
            sb.AppendLine($"set \"TARGET_PID={waitPid}\"");
            sb.AppendLine($"set \"STAGE_PATH={src}\"");
            sb.AppendLine($"set \"TARGET_DIR={dstDir}\"");
            sb.AppendLine($"set \"TARGET_EXE={exe}\"");
            sb.AppendLine($"set \"BACKUP_EXE={exe}.bak\"");
            sb.AppendLine();
            sb.AppendLine("for /L %%I in (1,1,30) do (");
            sb.AppendLine("    tasklist /FI \"PID eq %TARGET_PID%\" 2>nul | find \"%TARGET_PID%\" >nul");
            sb.AppendLine("    if errorlevel 1 goto :apply");
            sb.AppendLine("    ping -n 2 127.0.0.1 >nul");
            sb.AppendLine(")");
            sb.AppendLine();
            sb.AppendLine(":apply");
            sb.AppendLine("if exist \"%TARGET_EXE%\" copy /Y \"%TARGET_EXE%\" \"%BACKUP_EXE%\" >nul");
            if (isDirectoryCopy)
            {
                sb.AppendLine("xcopy \"%STAGE_PATH%\\*\" \"%TARGET_DIR%\\\" /E /I /Y /Q >nul");
            }
            else
            {
                sb.AppendLine("copy /Y \"%STAGE_PATH%\" \"%TARGET_EXE%\" >nul");
            }
            sb.AppendLine("if errorlevel 1 goto :rollback");
            sb.AppendLine();
            sb.AppendLine("if exist \"%BACKUP_EXE%\" del /F /Q \"%BACKUP_EXE%\" >nul 2>&1");
            if (isDirectoryCopy)
                sb.AppendLine("rmdir /S /Q \"%STAGE_PATH%\" >nul 2>&1");
            else
                sb.AppendLine("del /F /Q \"%STAGE_PATH%\" >nul 2>&1");
            sb.AppendLine("start \"\" \"%TARGET_EXE%\"");
            sb.AppendLine("del /F /Q \"%~f0\" >nul 2>&1");
            sb.AppendLine("exit /b 0");
            sb.AppendLine();
            sb.AppendLine(":rollback");
            sb.AppendLine("if exist \"%BACKUP_EXE%\" copy /Y \"%BACKUP_EXE%\" \"%TARGET_EXE%\" >nul");
            sb.AppendLine("if exist \"%BACKUP_EXE%\" del /F /Q \"%BACKUP_EXE%\" >nul 2>&1");
            sb.AppendLine("start \"\" \"%TARGET_EXE%\"");
            sb.AppendLine("del /F /Q \"%~f0\" >nul 2>&1");
            sb.AppendLine("exit /b 1");
            return sb.ToString();
        }

        public static UpdateApplyResult ApplyVerifiedUpdate(string verifiedPackagePath, UpdateCheckResult update, bool silentInstaller = true, bool requireAuthenticode = false)
        {
            if (string.IsNullOrWhiteSpace(verifiedPackagePath) || !File.Exists(verifiedPackagePath))
                return new UpdateApplyResult { Error = "Verified update package file could not be found." };

            string currentExe;
            int currentPid;
            try
            {
                using var proc = Process.GetCurrentProcess();
                currentPid = proc.Id;
                currentExe = proc.MainModule.FileName;
            }
            catch (Exception ex)
            {
                return new UpdateApplyResult { Error = "Unable to inspect current BEdge process: " + ex.Message };
            }

            var pkgType = InferPackageType(update?.PackageType, verifiedPackagePath, KnownPaths.IsPortable);

            // 1. Inno Setup Installer mode
            if (pkgType == "installer" || (!KnownPaths.IsPortable && verifiedPackagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    try { RegisterApplicationRestart("", 0); } catch { }
                    var args = silentInstaller
                        ? "/SILENT /SP- /SUPPRESSMSGBOXES /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS /NORESTART"
                        : "/CLOSEAPPLICATIONS /RESTARTAPPLICATIONS /SP-";
                    Process.Start(new ProcessStartInfo(verifiedPackagePath, args) { UseShellExecute = true });
                    LoggingService.Success($"Launched verified BEdge installer ({Path.GetFileName(verifiedPackagePath)}). Exiting for upgrade.");
                    return new UpdateApplyResult
                    {
                        Launched = true,
                        ShouldExitApp = true,
                        Message = "Installer started. BEdge will close briefly and reopen on the new version."
                    };
                }
                catch (Exception ex)
                {
                    return new UpdateApplyResult { Error = "Could not launch update installer: " + ex.Message };
                }
            }

            // 2. Portable directory / binary atomic swap
            var targetDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            if (!CanWriteToDirectory(targetDir))
            {
                return new UpdateApplyResult
                {
                    Error = $"Cannot write update into '{targetDir}'. Run BEdge as Administrator or install to a user-writable folder."
                };
            }

            string stagedSource;
            bool isDirCopy = false;

            if (pkgType == "portable-zip" || verifiedPackagePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var stageRoot = Path.Combine(KnownPaths.Temp, "BEdge_Stage_" + Guid.NewGuid().ToString("N"));
                try
                {
                    ExtractZipSafely(verifiedPackagePath, stageRoot);
                    try { File.Delete(verifiedPackagePath); } catch { }

                    var candidateDir = stageRoot;
                    var directExe = Path.Combine(candidateDir, "BEdge.exe");
                    if (!File.Exists(directExe))
                    {
                        var subDirs = Directory.GetDirectories(stageRoot);
                        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "BEdge.exe")))
                        {
                            candidateDir = subDirs[0];
                            directExe = Path.Combine(candidateDir, "BEdge.exe");
                        }
                    }

                    if (!File.Exists(directExe))
                    {
                        try { Directory.Delete(stageRoot, true); } catch { }
                        return new UpdateApplyResult { Error = "Portable update archive did not contain BEdge.exe." };
                    }

                    if (requireAuthenticode && VerifyAuthenticode(directExe) != 0)
                    {
                        try { Directory.Delete(stageRoot, true); } catch { }
                        return new UpdateApplyResult { Error = "Extracted BEdge.exe inside update archive failed Windows Authenticode trust verification." };
                    }

                    stagedSource = candidateDir;
                    isDirCopy = true;
                }
                catch (Exception ex)
                {
                    try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, true); } catch { }
                    return new UpdateApplyResult { Error = "Failed to unpack portable update archive: " + ex.Message };
                }
            }
            else
            {
                stagedSource = verifiedPackagePath;
                isDirCopy = false;
            }

            try
            {
                var scriptPath = Path.Combine(KnownPaths.Temp, "BEdge_Swap_" + Guid.NewGuid().ToString("N") + ".cmd");
                var scriptContent = BuildPortableSwapScript(currentPid, stagedSource, targetDir, currentExe, isDirCopy);
                File.WriteAllText(scriptPath, scriptContent, Encoding.Default);

                var cmdExe = ProcessRunner.System32("cmd.exe");
                Process.Start(new ProcessStartInfo(cmdExe, $"/c \"{scriptPath}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });

                LoggingService.Success("Portable self-update swap script launched. Restarting into new version.");
                return new UpdateApplyResult
                {
                    Launched = true,
                    ShouldExitApp = true,
                    Message = "Applying portable update… BEdge will restart automatically."
                };
            }
            catch (Exception ex)
            {
                return new UpdateApplyResult { Error = "Failed to start portable update swap: " + ex.Message };
            }
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".bedge_write_probe_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static uint VerifyAuthenticode(string filePath)
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                pcwszFilePath = filePath
            };
            IntPtr pFile = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            try
            {
                Marshal.StructureToPtr(fileInfo, pFile, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = 2,             // WTD_UI_NONE
                    fdwRevocationChecks = 1,    // WTD_REVOKE_WHOLECHAIN
                    dwUnionChoice = 1,          // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwStateAction = 0,          // WTD_STATEACTION_IGNORE
                    dwProvFlags = 0x00000010    // WTD_SAFER_FLAG
                };
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                return WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pFile);
            }
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterApplicationRestart(string pwzCommandline, int dwFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public string pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }
    }
}
