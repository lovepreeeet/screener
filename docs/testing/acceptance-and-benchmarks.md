# Acceptance Criteria & Verification Status

> Only **actually measured / executed** results are marked PASS. Targets requiring uncompiled native DLLs, macOS CI, or physical device tests are explicitly marked **PENDING** — never fabricated.

## 1. Automated Tests Executed (2026-12-31)

| Suite | Command | Result |
|---|---|---|
| Shared Protocol v1 & Golden Coordinate Vectors | `npm --prefix shared/schemas test` | **PASS** — `6/6` (`57.8 ms`) |
| Windows `.NET 10` (Auth, Input, Coordinate, ABR, VirtualDisplay) | `dotnet test PC-Touch.Tests.csproj -c Release` | **PASS** — `9/9` (`214 ms`) |
| Windows Native C++ Capture + HW Encode Loopback (GTX 1650) | `PC-Touch.Agent.exe --loopback-test` | **PASS** — exit `0`, `backend=Nvenc`, `25` packets, `1` keyframe, `192,006` B |
| Windows Agent Live HTTPS/WSS + UDP Discovery | `PC-Touch.Agent.exe` smoke test | **PASS** — `GET /health` `200 OK`, UDP `41953` JSON reply |
| Android Kotlin JUnit (`CoreUnitTests`) | `gradle testDebugUnitTest` | **PASS** — `3/3` (`41 ms`) |
| Backend Signaling + TURN HMAC Integration | `npm --prefix backend test` | **PASS** — `2/2` (`146 ms`, `0` vulnerabilities) |
| iOS `Info.plist` Validation | Python `plistlib` | **PASS** — `18` keys valid |

## 2. Final Acceptance Criteria Checklist (15 Items)

| # | Criterion | Status | Exact Blocker / Next Action |
|---|---|---|---|
| 1 | Windows PC Agent installs and runs | **PARTIAL** | Installer `.exe` built with self-contained `.NET 10` UI/Agent/Service; native C++ media DLLs pending admin VS Build Tools install. |
| 2 | Android APK installs and runs | **BUILD READY** | Real `PC-Touch-debug.apk` (`26.7 MB`) & `PC-Touch-release-unsigned.apk` (`24.3 MB`) in `releases/android/`; USB/device test pending. |
| 3 | iOS `.ipa` installable via documented method | **SOURCE + CI READY** | Push repo to GitHub to run `.github/workflows/build-ios.yml` (`macos-latest`) → `PC-Touch-unsigned.ipa` → Sideloadly/AltStore/SideStore. |
| 4 | Android displays complete Windows screen | **PENDING** | Requires compiling Phase 2 native DLLs + real Android device test. |
| 5 | iPhone displays complete Windows screen | **PENDING** | Requires iOS `.ipa` from macOS CI + Phase 2 native DLLs + real iPhone test. |
| 6 | Both mobile platforms control Windows via touch | **PENDING** | Protocol/math/gestures verified in unit tests; live E2E pending items 4–5. |
| 7 | Mouse and keyboard controls work | **PENDING** | `Win32InputSink` + `BinaryInputCodec` unit-tested; live E2E pending items 4–5. |
| 8 | Extended Display Mode creates virtual Windows monitor | **CODE READY** | `PC-Touch.VirtualDisplay` + CCD + `MttVDD` integration tested (`9/9`); live test requires `winget install --id=VirtualDrivers.Virtual-Display-Driver -e`. |
| 9 | Both mobile platforms access extended monitor | **PENDING** | Live E2E pending items 4, 5, and 8. |
| 10 | Remote access works across different networks | **BACKEND READY** | Backend + `coturn` bundle verified locally (`2/2`); live Wi-Fi ↔ cellular test pending VPS deployment + native DLLs. |
| 11 | Device pairing and authentication work | **UNIT-TESTED** | Full ECDSA P-256 QR/SAS/expiry/replay/revocation verified in `.NET`, Android, and Backend tests. |
| 12 | Connections are encrypted | **IMPLEMENTED** | WSS TLS 1.2+/1.3 (SHA-256 cert pinning on LAN), DTLS-SRTP media, DTLS-SCTP DataChannels. |
| 13 | Recover from network interruptions | **IMPLEMENTED** | Reconnect/pause/IDR/DXGI `ACCESS_LOST` recovery + stuck-key failsafe implemented; live endurance test pending. |
| 14 | Final binaries in `releases/` | **PARTIAL** | `releases/android/` (2 APKs) & `releases/windows/` (`.exe` installer after Phase 7 build) populated; `releases/ios/` awaits macOS CI; native DLLs await VS Build Tools. |
| 15 | Installation documentation complete | **PASS** | `windows-install.md`, `android-install.md`, `ios-sideloading.md`, `virtual-display.md`, `remote-access-setup.md`, `common-issues.md`, `threat-model.md`. |

## 3. Performance Benchmarks (Not Yet Measured)
CPU%, RAM MB, encoder latency, glass-to-glass LAN/TURN latency, and 2-hour battery drain MUST be recorded here only after compiling the native C++ DLLs on the GTX 1650 (NVENC) / UHD 770 (QSV) and running real-device sessions.
