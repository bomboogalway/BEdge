# BEdge – Microsoft Edge Removal Tool

**BEdge** is a native Windows desktop utility and CLI tool for safely uninstalling the Microsoft Edge browser, removing browser-specific leftovers, cleaning obsolete Edge browser registry entries with automatic backups, and reclaiming storage space—while strictly protecting **Microsoft Edge WebView2 Runtime** and **Windows system components**.

---

## Key Capabilities

- **Automatic Detection (`EdgeDetectionEngine`)**
  - Detects Windows version, build number, architecture (x64), and administrator elevation.
  - Detects Microsoft Edge **Stable**, **Beta**, **Dev**, and **Canary** installations (both system-level and per-user), installation sizes, partial removals, and Windows protection flags (`NoRemove=1`).
  - Enumerates Edge processes, scheduled tasks, services, startup entries, and Edge policies.
- **Safe Uninstallation (`EdgeRemovalEngine`)**
  - Stops only browser-specific processes (leaving WebView2 and EdgeUpdate untouched).
  - Runs the official, supported Edge `setup.exe` uninstaller dynamically resolved from registry/installation paths.
  - Never uses destructive permission takeovers or unsupported bypasses when Windows marks a build as `NoRemove=1`.
- **Safe Internet Explorer 11 Uninstallation (`InternetExplorerEngine`)**
  - Detects Internet Explorer 11 Windows Optional Feature (`Internet-Explorer-Optional-amd64`) and Feature-on-Demand Capability (`Browser.InternetExplorer~~~~0.0.11.0`).
  - Uses official Windows DISM servicing (`/Disable-Feature` reversible offline, or `/Remove-Capability` full removal) instead of destructive file deletion.
  - Protects shared Windows libraries (`mshtml.dll`, `ieframe.dll`, `wininet.dll`, `urlmon.dll`) and `WebView2 Runtime`, handles exit code `3010` restart notices, and supports re-enabling from the **Recovery Center**.
- **WebView2 Protection System (`WebView2ProtectionEngine`)**
  - Detects Evergreen WebView2 Runtime (`Protected`, `Installed`, `Not Detected`, or `Requires Attention`).
  - Scans running WebView2 host processes, installed Store/inbox apps, and desktop applications that depend on WebView2.
  - Preserves WebView2 Runtime and shared `EdgeUpdate` infrastructure automatically and verifies WebView2 availability after removal.
- **Windows Component Protection (`WindowsProtectionEngine`)**
  - Allow-list architecture protects Windows shell (`explorer.exe`), Start Menu (`StartMenuExperienceHost`), Windows Search (`WSearch`), Windows Update (`wuauserv`), Windows Security (`SecurityHealthService`), Microsoft Defender (`WinDefend`), Windows Widgets, MSHTML/EdgeHTML, and the `microsoft-edge:` protocol.
- **Intelligent Leftover & Registry Cleanup (`LeftoverScanner`, `RegistryCleaner`)**
  - Scans browser caches, logs, crash reports, broken `.lnk` shortcuts, obsolete version folders, orphaned scheduled tasks, orphaned services, and allow-listed browser-only registry entries.
  - Supports **Safe**, **Advanced**, and **Custom** cleanup modes with full item-level preview.
- **Backup & Recovery Center (`BackupManager`, `RecoveryManager`)**
  - Automatically exports `.reg` backups before any registry key/value deletion, XML backups before scheduled task deletion, quarantines deleted files/folders (always for items ≤ 4 MB, or all items when enabled), and optionally creates a Windows System Restore point.
  - Provides one-click restoration of backed-up registry entries, tasks, and quarantined files, plus honest instructions for items requiring manual reinstall (such as the Edge browser itself).
- **Reporting & Diagnostics (`ReportGenerator`, `LoggingService`)**
  - Exports detailed reports in **TXT**, **JSON**, and **HTML** formats.
- **Signed Update Checker (`UpdateManager`)**
  - Works 100% offline for all core operations. Optional update checks verify both SHA-256 checksums and Windows Authenticode trust (`WinVerifyTrust`) before accepting an installer.

---

## Command-Line Interface (CLI)

BEdge supports automated/administrative execution via `BEdge.exe`:

| Flag | Description |
| :--- | :--- |
| `/scan` | Scan Windows, Edge channels, Internet Explorer, WebView2, and leftovers |
| `/remove` | Uninstall Microsoft Edge using the supported uninstaller |
| `/remove-ie` | Safely disable/uninstall Internet Explorer 11 via Windows DISM servicing |
| `/ie-method:<feature\|capability>` | `feature` (default, reversible offline) or `capability` (full removal) |
| `/remove-ie-shortcuts` | Quarantine & remove obsolete Internet Explorer shortcuts |
| `/cleanup` | Clean detected browser-specific leftovers |
| `/channel:<list>` | `stable`, `beta`, `dev`, `canary`, or `all` (default: `all`) |
| `/mode:<safe\|advanced>` | Cleanup mode (default: `safe`) |
| `/no-restore-point` | Skip creating a Windows System Restore point |
| `/block-reinstall` | Set `EdgeUpdate\DoNotUpdateToEdgeWithChromium=1` (restorable) |
| `/silent` | Run without interactive `[y/N]` prompts |
| `/report[:path]` | Export report (defaults to `%ProgramData%\BEdge\Reports` if path omitted) |
| `/format:<txt\|json\|html>` | Report format (`txt`, `json`, or `html`) |
| `/restore[:id\|list]` | List recorded operations or restore backups (`latest` or operation ID) |
| `/version` | Display application version |
| `/help` | Show CLI usage |

Example:
```powershell
BEdge.exe /scan /report:C:\Temp\bedge-report.html /format:html
```

---

## Editions & Deployment Modes

BEdge is distributed in dedicated **64-bit (`x64`)** and **32-bit (`x86`)** builds, with two deployment modes selectable right inside the installer (`BEdge_Setup_x64.exe` / `BEdge_Setup_x86.exe`) or available as standalone ZIP packages:

- **Standard Installation**: Installs BEdge with Start Menu shortcuts, optional Desktop icon, and a clean Windows uninstaller. Logs and backups go to `%ProgramData%\BEdge\` (or `%LocalAppData%\BEdge\`).
- **Portable Deployment**: Places `BEdge.exe` alongside a `portable.mode` marker file in any folder or USB drive with **no shortcuts and no Apps & Features entries**. Logs, backups, reports, and `settings.json` stay self-contained inside `Data\` next to `BEdge.exe`.

---

## Data & Backup Locations

- **Installed mode**: `%ProgramData%\BEdge\` (when writable/elevated), or `%LocalAppData%\BEdge\` (standard user fallback); UI settings in `%LocalAppData%\BEdge\settings.json`.
- **Portable mode** (`portable.mode` present): `<BEdge folder>\Data\` for logs, backups, reports, and `settings.json`.

---

## Building & Code Signing

Requirements: .NET 8 SDK (or MSBuild with .NET Framework 4.8) and Inno Setup 7.

```powershell
# Build Release binaries (64-bit and 32-bit)
.\.tools\dotnet\dotnet build src\BEdge\BEdge.csproj -c Release -p:Platform=x64
.\.tools\dotnet\dotnet build src\BEdge\BEdge.csproj -c Release -p:Platform=x86

# Run automated test suite
.\.tools\dotnet\dotnet run --project tests\BEdge.Tests\BEdge.Tests.csproj -c Release -p:Platform=x64

# Build Windows installers (outputs dist\BEdge_Setup_x64.exe and dist\BEdge_Setup_x86.exe)
.\.tools\inno\ISCC.exe /DArch=x64 installer\BEdge.iss
.\.tools\inno\ISCC.exe /DArch=x86 installer\BEdge.iss
```

To digitally sign executables and installers locally with a commercial hardware/cloud certificate:
```powershell
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /a dist\BEdge_x64.exe dist\BEdge_x86.exe dist\BEdge_Setup_x64.exe dist\BEdge_Setup_x86.exe
```

---

## Code Signing Policy & Free SignPath Foundation Automation

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **Policy & Privacy:** See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md), [PRIVACY.md](PRIVACY.md), and the [MIT License](LICENSE).
- **CI & Automated Release Signing:**
  - [`.github/workflows/ci.yml`](.github/workflows/ci.yml) — Builds `x64`/`x86` Release targets and runs all 12 tests in `BEdge.Tests` on pushes and PRs.
  - [`.github/workflows/release.yml`](.github/workflows/release.yml) — Builds, tests, signs `BEdge_x64.exe` / `BEdge_x86.exe` (`bedge-binaries`), embeds signed executables into Inno Setup installers, signs `BEdge_Setup_x64.exe` / `BEdge_Setup_x86.exe` (`bedge-installers`), packages portable zips, generates `bedge-update.json`, and publishes GitHub Releases on `v*.*.*` tags.
  - [`.signpath/bedge-binaries.xml`](.signpath/bedge-binaries.xml) & [`.signpath/bedge-installers.xml`](.signpath/bedge-installers.xml) — Artifact configuration templates for SignPath.io.

### One-Time Activation Checklist
1. Publish this repository to `https://github.com/bomboogalway/BEdge` as a **public GitHub repository** (`.gitignore` automatically skips `dist/` and `.tools/`).
2. Apply for a free open-source subscription at https://signpath.org/open-source linking `https://github.com/bomboogalway/BEdge`.
3. Once approved, create a `bedge` project in SignPath.io connected to GitHub Actions with artifact configurations `bedge-binaries` and `bedge-installers` plus signing policy `release-signing`.
4. In `bomboogalway/BEdge` **Settings -> Secrets and variables -> Actions**:
   - Add Secret: `SIGNPATH_API_TOKEN`
   - Add Variable: `SIGNPATH_ORGANIZATION_ID` (and optional `SIGNPATH_PROJECT_SLUG`, defaults to `bedge`)
### Direct GitHub Release & Push-Notification Publishing
BEdge's built-in updater & Windows push notifications poll `https://github.com/bomboogalway/BEdge/releases/latest/download/bedge-update.json` directly from GitHub Releases. To ship a new update directly from Git (bumping versions, running tests, building & publishing installers + `bedge-update.json`):
```powershell
.\tools\Publish-Update.ps1 -Version 1.6.1 -Notes "Short summary shown in update notifications"
```
