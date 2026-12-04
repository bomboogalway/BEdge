# Release Notes — BEdge v1.6.3

**Release Date:** December 4, 2026
**Product:** BEdge – Microsoft Edge Removal Tool  
**Target Platform:** Windows 10 and Windows 11 (64-bit x64 & 32-bit x86)

---

## Revision History (7 Updates Since v1.0.0)

### v1.6.3 — Restored rounded glass corners, always-Administrator startup, live online push notifications, simplified one-button Update with install prompt, and 4x faster scans.
- Restored rounded glass corners, always-Administrator startup, live online push notifications, simplified one-button Update with install prompt, and 4x faster scans.

### v1.6.2 — Minimal dark graphite frosted-glass UI, sharp square corners, single-line About footer, locked minimum window size, and smooth window minimize/restore/maximize animations.
- Minimal dark graphite frosted-glass UI, sharp square corners, single-line About footer, locked minimum window size, and smooth window minimize/restore/maximize animations.

### v1.6.1 — Frosted FL Studio-inspired studio glass UI.
- Frosted FL Studio-inspired studio glass UI.

### v1.6.0 — Push Notifications for Updates, One-Click Self-Update, Inter Typography & Safe WebView2 Removal
- **Push Notifications & Background Update Monitor**: Added native Windows Notification Center alerts via `PushNotificationService`, top-bar Update Bell badge with pulsing indicator, and an animated floating in-app toast overlay with **Update Now**, **Details**, and **Skip** actions.
- **One-Click Self-Update**: Expanded `UpdateManager` with architecture- and mode-aware package selection (`x64`/`x86` Installer & Portable `.zip`/`.exe`), live download progress, mandatory SHA-256 + optional Authenticode signature enforcement, Zip-Slip-safe archive extraction, atomic portable swap/relaunch with `.bak` rollback, and CLI `/check-update` & `/update` support.
- **Settings Controls**: Added background auto-check toggle, push notifications toggle, `1 hr / 6 hrs / Daily / Weekly` check interval options, Authenticode signature verification toggle, and a **Test Push Notification** preview button.
- **Bundled Inter Font Family & WebView2 Removal Option**: Embedded static Inter Regular/Light/SemiBold/Bold fonts across the UI and added the guarded WebView2 Runtime removal workflow.

### v1.5.0 — Rounded Chromeless Shell & Atmospheric Finish
- Frameless rounded outer container (`14px` corner radius) with a dedicated sibling shadow layer and pixel-exact `RectangleGeometry` clipping.
- Taskbar-aware maximizing (`WM_GETMINMAXINFO`), top-lit shell border highlight, ambient top-right radial glow mesh, glowing sidebar brand badge, rounded window caption buttons, and staggered Dashboard bento entrance animations.

### v1.4.0 — Animated Edge Removal Wizard & Internet Explorer Dashboard
- Added `UiAnimations` helper with GPU-friendly `CubicEase`, `QuarticEase`, and `BackEase` transitions.
- Redesigned **Edge Removal Wizard** with an animated 7-step progress rail, active step halo rings, clickable step navigation, radar scan orb, live channel selection cards, and mission-control Step 5–7 progress and report views.
- Redesigned **Internet Explorer 11 Dashboard** with a breathing status orb, DISM servicing comparison cards, live DISM command preview bar, and smooth progress/log panels.

### v1.3.0 — Art-Directed Dark & Light UI Redesign
- Unified Obsidian Dark (`#0D0E12`) and Daylight Light (`#F6F7F9`) themes with crisp semantic pills, custom vector `CheckBox` / `RadioButton` / `DataGrid` styles, integrated `WindowChrome` header, and Windows 10/11 DWM dark/light sync.

### v1.2.0 — 64-bit (`x64`) & 32-bit (`x86`) Builds + Installable / Portable Choice
- Dedicated `BEdge_x64.exe` / `BEdge_Setup_x64.exe` and `BEdge_x86.exe` / `BEdge_Setup_x86.exe` packages, plus `BEdge_Portable_x64.zip` and `BEdge_Portable_x86.zip`.
- Custom Inno Setup Deployment Mode page letting users choose **Standard Installation** or **Portable Deployment** (`portable.mode`, storing logs, backups, and settings in `Data\` without registry entries).

### v1.1.0 — Safe Internet Explorer 11 Uninstaller
- Official Windows DISM servicing (`/Disable-Feature` reversible offline or `/Remove-Capability` full removal) while protecting shared Windows DLLs (`mshtml.dll`, `ieframe.dll`, `wininet.dll`, `urlmon.dll`) and `WebView2 Runtime`.
- Added CLI support (`/remove-ie`, `/ie-method:feature|capability`, `/remove-ie-shortcuts`), exit code `3010` restart tracking, and Recovery Center restore support.

### v1.0.1 — Custom Vector Brand Icon
- Replaced the application icon and UI emblem with multi-resolution `BEdge.ico` and 512×512 `BEdge.png` rendered from `Bedge_Icon.ai`.

### v1.0.0 — Initial Production Release
- Native Windows WPF desktop application (.NET Framework 4.8) with Dark/Light mode toggle.
- Full 7-Step Removal Wizard, automatic Edge channel detection (Stable, Beta, Dev, Canary), WebView2 & Windows Component Protection engines, Safe/Advanced/Custom Leftover & Registry Cleaners, Recovery Center, TXT/JSON/HTML report export, CLI mode, and Authenticode + SHA-256 verified update checks.

---

## Compatibility & Verification Notes

- Built for **Windows 10** and **Windows 11** (`x64` and `x86`).
- On Windows builds where Microsoft marks Edge as `NoRemove=1`, BEdge reports the restriction transparently and avoids destructive system-file tampering.
