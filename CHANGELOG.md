# Changelog

All notable changes to PC-Touch will be documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- **Planning Phase (2026-12-31):** Environment audit, technical compatibility research, `PROJECT_PLAN.md`, `ARCHITECTURE.md`, and `DEVELOPMENT_LOG.md`.
- **Phase 1 — Foundation & Shared Protocol (2026-12-31):**
  - Complete `PC-Touch/` directory hierarchy and strict secret-excluding `.gitignore`.
  - Protocol v1 specifications: Signaling (`signaling-v1.md`), Control & Binary Input DataChannel (`datachannel-v1.md`), QR Pairing (`qr-pairing-v1.md`), and Touch/Virtual-Desktop Coordinate Mapping (`coordinate-mapping.md`).
  - JSON Schemas (`signaling-v1.schema.json`, `control-v1.schema.json`, `qr-pairing-v1.schema.json`) and shared golden coordinate mapping test vectors (`coordinate-vectors.json`).
  - Zero-dependency Node.js 22 test suite verifying schemas, binary input framing, and coordinate-mapping math (`shared/schemas/test/`).
  - Security threat model (`docs/security/threat-model.md`) including iOS third-party sideloading constraints.
  - Phase 0 developer environment guide (`docs/installation/dev-environment.md`), `scripts/build/verify-env.ps1`, and safe dry-run-by-default `scripts/build/install-deps.ps1`.
- **Phase 2 (Managed .NET 10 Core, 2026-12-31):**
  - Built & tested `windows/PC-Agent/PC-Touch.sln` (0 warnings, 0 errors, 5/5 xUnit tests, live HTTPS `/health` + UDP discovery smoke test); native C++ DLL sources authored and awaiting elevated VS Build Tools install.
- **Phase 3 — Android Native Client (2026-12-31):**
  - Scaffolded native Kotlin + Jetpack Compose app (`stream-webrtc-android:1.3.10`, `MediaCodec`, pinned TLS OkHttp WebSocket, Keystore ECDSA P-256, ZXing QR scanner, LAN UDP discovery).
  - Implemented `ViewportCoordinateMapper`, `BinaryInputCodec`, `TouchGestureController`, `HomeScreen`, `MirrorScreen`, and JUnit tests (3/3 passed).
  - Built real installable APKs in `releases/android/`: `PC-Touch-debug.apk` (26.7 MB) and `PC-Touch-release-unsigned.apk` (24.3 MB).
- **Phase 4 — Extended Display Mode B (2026-12-31):**
  - Added `windows/VirtualDisplay/` (`IVirtualDisplayProvider`, Win32 CCD `DisplayTopologyManager`, MIT/SignPath-signed `MttVddProvider`, `VirtualDisplayManager`), `docs/installation/virtual-display.md`, Mode B `select_mode`/`display_list` wiring, UI VDD badge, and 4 unit tests (`9/9` total `.NET` tests passing).
- **Phase 5 — Mode C Remote Access Backend & `coturn` (2026-12-31):**
  - Added Node.js 22 TypeScript signaling server (`ws`, rate limiter, revocation, `/health`), ephemeral HMAC-SHA1 TURN REST credential generator, Docker Compose + `coturn` template (RFC1918 peer SSRF protection), opt-in `RemoteSignalingClient.cs`, and end-to-end WebSocket integration tests (2/2 passed, 0 vulnerabilities).
- **Phase 6 — iOS Native Client & Unsigned `.ipa` CI (2026-12-31):**
  - Added Swift/SwiftUI project via XcodeGen (`ios/project.yml`, `stasel/WebRTC` VideoToolbox/Metal, Keychain `CryptoKit` P-256, pinned-TLS WebSocket, gestures, XCTest suite), `.github/workflows/build-ios.yml` (`macos-latest` unsigned `.ipa` workflow), `scripts/build/build-ios.sh`, and `docs/installation/ios-sideloading.md`.
- **Phase 7 — Windows Installer, Release Packaging & Docs (2026-12-31):**
  - Added `windows/Installer/PC-Touch.iss` (Inno Setup 6) and `scripts/release/package-all.ps1`.
  - Built self-contained `releases/windows/PC-Touch-Setup-x64.exe` (109.33 MB) alongside Android APKs and `releases/SHA256SUMS.txt`.
  - Completed `windows-install.md`, `android-install.md`, `common-issues.md`, and honest 15-item audit in `acceptance-and-benchmarks.md`.
