# Privacy Policy — BEdge

**Product:** BEdge – Microsoft Edge Removal Tool  
**Maintainer:** Bomboo Galway Design Company (`hello@bomboo.work` / `https://bomboogalway.com`)

## Summary
BEdge is an **offline-first Windows desktop utility**. It does **not** collect telemetry, analytics, crash reports, advertising IDs, hardware fingerprints, or usage tracking.

## Local Data Stored on Your Computer
All operational data stays strictly on your local machine under `C:\ProgramData\BEdge\` (or `%LocalAppData%\BEdge\` when standard-user, or `.\Data\` in Portable Mode):
- Daily diagnostic logs (`Logs\BEdge_YYYYMMDD.log`)
- Pre-removal backups (`.reg` exports, scheduled task `.xml` exports, quarantined files, and `operation.json` records)
- Local TXT / JSON / HTML verification reports
- User preferences (`settings.json`)

You can inspect or delete any of these folders directly from **Settings -> Open Folder**.

## Optional Network Access
Core scanning, Edge/IE/WebView2 removal, leftover cleanup, and recovery **never** connect to the internet. Network access only occurs if you keep optional **Check for Updates** enabled or manually check for updates:
- BEdge sends a read-only HTTPS GET request to the configured manifest URL (default: `https://github.com/bomboogalway/BEdge/releases/latest/download/bedge-update.json`) with the `BEdge/<version>` User-Agent header.
- No personal data, machine identifiers, or system scan contents are transmitted.
- Downloaded updates are verified using SHA-256 and Windows Authenticode trust checks (`WinVerifyTrust`) before launch.

## Source & Transparency
All source code for BEdge is publicly auditable under the [MIT License](LICENSE), and signed Windows builds are produced on GitHub-hosted runners in accordance with our [Code Signing Policy](CODE_SIGNING_POLICY.md).
