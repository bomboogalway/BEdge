# Code Signing Policy

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## Current Status
- **Repository:** `https://github.com/bomboogalway/BEdge`
- **Status:** Pipeline configured; awaiting SignPath Foundation approval.
- *Note:* Locally compiled builds before SignPath Foundation onboarding ship unsigned. Official tagged releases built through GitHub Actions once approved are Authenticode-signed by **SignPath Foundation**.

## Scope — What Is Signed
Official Windows releases are built exclusively from this public source repository (`bomboogalway/BEdge`) on **GitHub-hosted runners** (`windows-latest`) via [`.github/workflows/release.yml`](.github/workflows/release.yml):
- `BEdge_x64.exe` (64-bit standalone GUI & CLI executable)
- `BEdge_x86.exe` (32-bit standalone GUI & CLI executable)
- `BEdge_Setup_x64.exe` (64-bit Inno Setup installer, embedding signed `BEdge_x64.exe`)
- `BEdge_Setup_x86.exe` (32-bit Inno Setup installer, embedding signed `BEdge_x86.exe`)

**Exclusions:**
- Third-party operating system binaries or upstream software (Microsoft Edge, WebView2 Runtime, Windows DLLs) are never modified or bundled in BEdge releases.
- Portable zip archives (`BEdge_Portable_x64.zip`, `BEdge_Portable_x86.zip`) distribute the signed `BEdge.exe` binaries alongside plain-text documentation (`README.md`, `RELEASE_NOTES.md`, `LICENSE`, `portable.mode`).

## Build Provenance & Security
- All code is licensed under the OSI-approved [MIT License](LICENSE) with zero proprietary closed-source components.
- Signing keys are managed exclusively inside SignPath Foundation Hardware Security Modules (HSMs); no private key ever leaves SignPath or exists on developer machines.
- Production `release-signing` requests require explicit maintainer approval in SignPath.

## Team Roles & Accountability
- **Authors & Committers:** `@bomboogalway` (Bomboo Galway Design Company)
- **Reviewers:** `@bomboogalway` (Reviews pull requests and workflow updates)
- **Signing Approvers:** `@bomboogalway` (Authorizes release signing requests in SignPath.io)

All accounts with repository write access or SignPath approval privileges enforce Multi-Factor Authentication (MFA) on both GitHub and SignPath.io.

## Privacy Policy
BEdge is an offline-first utility with zero telemetry or user tracking. See [`PRIVACY.md`](PRIVACY.md) for complete details.
