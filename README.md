# PC-Touch

Lightweight cross-platform PC remote touchscreen for **Windows 10/11**, **Android**, and **iOS**.

## Operating Modes

- **Mode A — Screen Mirroring:** Low-latency local Wi-Fi display mirroring with direct touch & mouse control (works offline with no backend required).
- **Mode B — Extended Display:** Adds a wireless virtual monitor on Windows so Android/iOS acts as an additional extended screen.
- **Mode C — Remote Access (Opt-In):** Encrypted access from outside your local Wi-Fi network using WebRTC (LAN → STUN P2P → TURN relay).

## Distribution Model

Direct installation without app stores:

- **Windows:** `.exe` installer (+ virtual display driver integration).
- **Android:** Sideloadable `.apk` (`adb install` or direct install).
- **iOS:** Unsigned `.ipa` built via macOS CI for third-party sideloading (**Sideloadly**, **AltStore**, or **SideStore** with a free Apple ID — 7-day refresh, 3-app cap). Optional Ad Hoc workflow documented for paid Apple Developer accounts.

## Documentation

- [PROJECT_PLAN.md](PROJECT_PLAN.md) — Full product plan, environment audit, phases, risks, and acceptance criteria.
- [ARCHITECTURE.md](ARCHITECTURE.md) — System architecture, video pipeline, coordinate math, signaling, and security boundaries.
- [DEVELOPMENT_LOG.md](DEVELOPMENT_LOG.md) — Chronological decision log and phase updates.
- [CHANGELOG.md](CHANGELOG.md) — Release and milestone history.
- [docs/security/threat-model.md](docs/security/threat-model.md) — Security threat model and mitigations.
- [docs/installation/dev-environment.md](docs/installation/dev-environment.md) — Local toolchain setup instructions.
- [shared/protocol/](shared/protocol/) — Shared wire protocol specifications (v1).
- [shared/schemas/](shared/schemas/) — JSON Schemas and automated validation/math test vectors.

## Current Status

All 7 development phases are implemented and packaged (see [docs/testing/acceptance-and-benchmarks.md](docs/testing/acceptance-and-benchmarks.md) for the exact test & acceptance audit):

- **Windows Installer:** `releases/windows/PC-Touch-Setup-x64.exe` (138.92 MB, all-inclusive for any Windows 10/11 x64 PC: self-contained `.NET 10` UI/Agent/Service + all 9 native C++/WebRTC DLLs + `vc_redist.x64.exe` + SignPath-signed `MttVDD` driver).
- **Android APKs:** `releases/android/PC-Touch-debug.apk` (26.7 MB) & `releases/android/PC-Touch-release-unsigned.apk` (24.3 MB, `arm64-v8a` + `armeabi-v7a`).
- **iOS Unsigned `.ipa`:** Source + XcodeGen + `.github/workflows/build-ios.yml` ready; push to GitHub to run `macos-latest` CI and sideload via Sideloadly/AltStore/SideStore (`docs/installation/ios-sideloading.md`).
- **Backend + `coturn`:** Compiled in `backend/builds/` with Docker Compose bundle (`docs/networking/remote-access-setup.md`).
- **Checksums:** `releases/SHA256SUMS.txt`.
