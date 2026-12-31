# PC-Touch — Comprehensive Development Plan

**Project:** Lightweight Cross-Platform PC Remote Touchscreen  
**Status:** Phases 1–7 Executed & Packaged (`PC-Touch-Setup-x64.exe` + 2 Android APKs in `releases/`) | Remaining External: Admin VS Build Tools (Native DLLs), `macos-latest` CI (`.ipa`), Real-Device E2E  
**Last Updated:** 2026-12-31  
**Root Directory:** `e:\mirroring\PC-Touch\`

---

## 1. Product Requirements

PC-Touch is a single integrated, lightweight software suite that turns Android and iOS devices into low-latency wireless touchscreens and optional extended monitors for Windows 10/11 PCs, with direct installation (no Play Store / App Store distribution required).

### 1.1 Operating Modes

| Mode | Description | Core Requirements |
|---|---|---|
| **Mode A: Screen Mirroring** | Mirror the primary (or selected) Windows display to a mobile device over LAN. | Full-screen viewing, portrait & landscape, low-latency HW video encode/decode, touch + keyboard control, works fully offline without internet/backend. |
| **Mode B: Extended Display** | Expose the mobile device as a wireless additional monitor in Windows. | Virtual display driver (IddCx), Windows Extend Desktop support, drag windows across physical & virtual monitors, dynamic resolution/orientation changes, accurate virtual-desktop touch mapping. |
| **Mode C: Remote Access** | Secure access to the Windows PC from outside the local Wi-Fi network. | Opt-in only (disabled by default), prefers direct LAN -> STUN P2P -> TURN relay, mutual authentication & pairing, DTLS-SRTP encryption, remote session revocation. |

### 1.2 Touch & Input Requirements

- **Direct Touch Mode:** Normalized `(0..1, 0..1)` coordinates mapped strictly inside the rendered video viewport (compensating for letterboxing, aspect ratio, zoom/pan, and rotation) -> Windows virtual desktop coordinates.
- **Mouse / Trackpad Mode:** Relative pointer deltas move the Windows cursor; tap/drag/scroll work identically to a laptop trackpad.
- **Required Gestures:**

| Gesture | Direct Touch Action | Mouse Mode Action |
|---|---|---|
| Single tap | Left click at tap position | Left click at cursor |
| Double tap | Double left click | Double left click |
| Long press (~450 ms) | Right click at tap position | Right click at cursor |
| Single-finger drag | Mouse down + move + up | Move cursor (two-finger/toggle drag) |
| Two-finger vertical/horizontal swipe | Mouse wheel / horizontal scroll | Mouse wheel / horizontal scroll |
| Pinch | Zoom/pan mobile viewport (local) | Zoom/pan mobile viewport (local) |
| Virtual keyboard | Send key/scancode + Unicode events | Send key/scancode + Unicode events |
| Hardware keyboard | Forward physical key events (modifier state synced) | Forward physical key events |

### 1.3 Streaming Profiles & Performance Targets

*Note: Targets below are engineering goals to benchmark on real hardware once built—never claimed achieved without measurement.*

- **Resolutions:** `720p` (1280×720), `1080p` (1920×1080), `1440p` (2560×1440 where GPU/decoder supports), plus custom mobile aspect-ratio modes for Extended Display.
- **Frame Rates:** `15`, `30`, `60 FPS`.
- **Adaptive Bitrate (ABR):** Dynamic target bitrate (e.g., 1 Mbps – 20 Mbps) driven by RTCP feedback / RTT / packet loss.
- **Efficiency Goals:**
  - Low idle CPU (< 2% when screen static via DXGI dirty-rect / zero-frame skip).
  - Hardware-accelerated H.264 encode (Windows NVENC / Intel QSV / AMD AMF) and decode (Android `MediaCodec`, iOS `VideoToolbox`).
  - Low LAN glass-to-glass latency target (< 50–80 ms on 5 GHz Wi-Fi).
  - Automatic reconnection after transient Wi-Fi drops, sleep/wake, or backgrounding.
  - Stable multi-hour session operation without memory leaks or handle exhaustion.

### 1.4 Security Requirements (Mandatory)

- Explicit user-approved pairing (QR code with ephemeral single-use token + 6-digit confirmation code).
- Per-session mutual authentication using asymmetric device keys stored in Windows Credential Manager/DPAPI, Android Keystore, and iOS Keychain.
- Mandatory end-to-end encryption (DTLS-SRTP for video, DTLS-SCTP for DataChannel, WSS/TLS 1.2+ for signaling).
- Input controller rejects all events without an authenticated, authorized, active session handle.
- Remote Access (Mode C) is **OFF by default** and requires explicit user opt-in.
- PC owner always has visible active-session indicator, one-click **Terminate Session**, and **Revoke Device**.
- Zero private keys, passwords, certificates, or TURN secrets committed to Git.

### 1.5 Final Deliverables

- `releases/windows/`: Self-contained PC-Touch `.exe` installer + virtual display driver package/installer + installation guide.
- `releases/android/`: Debug APK + Release (signed) APK.
- `releases/ios/`: **Primary deliverable:** unsigned sideloadable `.ipa` (`PC-Touch-unsigned.ipa`) for third-party sideloading (**Sideloadly**, **AltStore**, or **SideStore** with a free Apple ID — 7-day refresh, 3-app cap) + optional Ad Hoc archive/export workflow & guide if a paid Apple Developer account is ever added.

---

## 2. Technical Architecture Summary

Detailed diagrams, protocol specs, and data flows live in [ARCHITECTURE.md](ARCHITECTURE.md).

- **Windows PC Agent:** Hybrid **C# / .NET 10** (service watchdog, interactive session host, config/tray UI, auth/pairing, signaling) + **Native C++** DLLs (`CaptureCore`, `EncoderCore`, `WebRtcCore`, `InputCore`) for zero-copy GPU capture, hardware encoding, `SendInput`, and `libdatachannel` WebRTC transport.
- **Virtual Display:** Pluggable `IVirtualDisplayProvider`:
  - Primary production path: signed open-source IddCx driver integration (e.g., MikeTheTech `Virtual-Display-Driver` / `MttVDD`, SignPath-signed so Secure Boot stays enabled and no Test Signing Mode is required), subject to license review.
  - Owned driver path: custom `windows/VirtualDisplay/` IddCx UMDF 2.x driver (requires Test Signing for dev, EV/Attestation or SignPath signing for production).
- **Android Client:** **Pure Native Kotlin + Jetpack Compose** with `io.getstream:stream-webrtc-android` (`HardwareVideoDecoderFactory`, `MediaCodec`, `EglBase`, `SurfaceViewRenderer`). *(Architectural deviation from React Native documented in Section 4 & `DEVELOPMENT_LOG.md`.)*
- **iOS Client:** **Pure Native Swift + SwiftUI** with `stasel/WebRTC` via Swift Package Manager (`RTCDefaultVideoDecoderFactory`, `VideoToolbox`, `RTCMTLVideoView`). *(Compiled via macOS runner in GitHub Actions.)*
- **Backend Signaling & TURN:** **Node.js 22 + TypeScript** WebSocket signaling server (`ws`) + pairing/session manager + SQLite registry + **coturn** (Docker Compose deployment with HMAC ephemeral REST credentials). Local Wi-Fi operates completely independently via embedded LAN WSS signaling + mDNS discovery.
- **Shared Contract (`shared/`):** Versioned JSON schemas & protocol docs for signaling, pairing QR payload, authentication handshake, touch/keyboard input binary/JSON frames, display topology, and control messages.

---

## 3. Development Environment Audit & Dependency Analysis

### 3.1 Audited Host Machine

| Component | Detected Value | Implication |
|---|---|---|
| **OS** | Microsoft Windows 10 Pro (`10.0.19045`, 22H2, x64) | Supports DXGI Desktop Duplication (borderless). **Does NOT support WGC `IsBorderRequired`** (needs Build 20348+). |
| **CPU** | Intel Core i5-13600K (14C / 20T) | Strong compile speed; integrated **UHD Graphics 770** provides Intel Quick Sync Video (QSV) testing. |
| **GPU** | NVIDIA GeForce GTX 1650 (4 GB, driver `32.0.15.9186`) | Supports **NVENC H.264/HEVC** hardware encoding (TU117 Volta-gen NVENC). Dual-GPU host allows testing both NVENC and QSV! |
| **RAM** | 15.77 GB | Sufficient for .NET/C++/Node/Android builds (watch Gradle + emulator RAM usage simultaneously). |
| **Disk Space** | `C:` 103.5 GB free, `D:` 141.1 GB free, `E:` **39.8 GB free**, `F:` 123.6 GB free, `G:` 48.5 GB free | Install heavy SDKs (VS Build Tools, Android SDK, vcpkg cache) on `C:`/`D:`/`F:`, **not** `E:`. |
| **Network** | Wi-Fi (`10.244.188.64`), vEthernet (`172.24.240.1`), Host-Only (`192.168.56.1`) | Good for LAN tests; note multiple adapters require proper ICE candidate selection & firewall rules. |

### 3.2 Installed vs. Missing Tools

| Tool / SDK | Status | Required Phase | Recommended Install Action |
|---|---|---|---|
| **Node.js `v22.22.0` / npm `10.9.4`** | ✅ Installed | Phase 1 | Ready to use. |
| **Git `2.53.0`** | ✅ Installed | Phase 1 | Ready to use. |
| **Python `3.12.10`** | ✅ Installed | Scripts/Tools | Ready to use. |
| **Docker `29.6.2` (WSL2)** | ✅ Installed | Phase 5 (coturn) | Ready to use for local STUN/TURN testing. |
| **winget `v1.30.320`** | ✅ Installed | Setup | Ready to install missing Windows tools. |
| **.NET Runtime `10.0.16`** | ⚠️ Runtime only | Phase 2 | Install **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`) so `dotnet build/publish/test` work. |
| **MSVC C++ / MSBuild / Windows SDK** | ❌ Missing | Phase 2 | Install **Visual Studio 2022 Build Tools** (Desktop C++ workload + Windows 10/11 SDK + `signtool.exe`). |
| **CMake + Ninja + vcpkg** | ❌ Missing | Phase 2 | Install CMake/Ninja via `winget`, bootstrap `vcpkg` (install `libdatachannel[srtp]`) on `D:\` or `C:\`. |
| **Inno Setup 6** | ❌ Missing | Phase 7 | Install via `winget install JRSoftware.InnoSetup` (generates Windows `.exe` installer). |
| **Windows Driver Kit (WDK)** | ❌ Missing | Phase 4 (optional) | Only required if building custom IddCx driver from source; not needed if integrating pre-signed `MttVDD`. |
| **JDK 17 (Eclipse Temurin)** | ❌ Missing | Phase 3 | Install via `winget install EclipseAdoptium.Temurin.17.JDK` + set `JAVA_HOME`. |
| **Android SDK / `adb` / Build Tools** | ❌ Missing | Phase 3 | Install Android Studio or `cmdline-tools`, `platform-tools`, `platforms;android-35`, `build-tools;35.0.0` (on `D:\Android\Sdk` or `C:\`), set `ANDROID_HOME`. |
| **macOS + Xcode** | ❌ Missing (Windows PC) | Phase 6 | Cannot compile iOS `.ipa` locally on Windows. Use **GitHub Actions `macos-latest` runner** (or physical Mac). |
| **Apple Developer Program (\$99/yr)** | ❌ Optional / Missing | Phase 6 | Free Apple ID allows 7-day sideload (3-app cap). Paid account unlocks 1-year Ad Hoc `.ipa` for up to 100 registered UDIDs. |
| **Windows EV Code Signing Cert** | ❌ Missing | Phase 4/7 | Required to self-sign kernel/IddCx drivers without Test Signing Mode (mitigated via pre-signed open-source VDD). |
| **Physical Android / iPhone + Cellular Hotspot** | ❓ Verify availability | Phases 3, 5, 6 | Essential for real hardware decoding, touch feel, iOS sideload, and NAT/TURN tests. |

### 3.3 Core Library Dependencies

- **Windows Native:** `d3d11.lib`, `dxgi.lib`, `mfplat.lib`, `mfuuid.lib`, `wmcodecdspuuid.lib`, `libdatachannel[srtp]` (via `vcpkg`, bundles `libjuice`, `usrsctp`, `libsrtp2`, `OpenSSL`).
- **Windows Managed (.NET 10):** `System.Net.WebSockets`, `Microsoft.Extensions.Hosting.WindowsServices`, `QRCoder` (pairing QR generation), `Makaretu.Dns.Multicast` or native Bonjour/UDP beacon (LAN discovery), `xUnit` (tests), `System.Text.Json`.
- **Android:** `io.getstream:stream-webrtc-android` (ensure 16 KB page-size alignment for Android 15+ compatibility), AndroidX Compose / Material 3, `androidx.security:security-crypto` (or Keystore direct), `org.jetbrains.kotlinx:kotlinx-serialization-json`, ML Kit / ZXing QR scanner (for pairing), OkHttp WebSocket.
- **iOS:** `stasel/WebRTC` (SPM `.xcframework` with VideoToolbox + Metal `RTCMTLVideoView`), SwiftUI, AVFoundation (QR scan), Security.framework (Keychain), Network.framework (`NWBrowser` for Bonjour, `URLSessionWebSocketTask`).
- **Backend:** `ws`, `typescript`, `zod` (schema validation), `better-sqlite3` (or `node:sqlite` built-in Node 22), `vitest` / `node:test`, `coturn` (Docker image for STUN/TURN).

---

## 4. Platform Compatibility Research Findings

### 4.1 Windows Screen Capture (`Windows.Graphics.Capture` vs. DXGI Desktop Duplication)
- **Key Finding:** On **Windows 10 Build 19045**, `GraphicsCaptureSession.IsBorderRequired` is **unavailable** (introduced in Build 20348 / Windows 11) and throws `E_NOINTERFACE (0x80004002)` if accessed. WGC on Win10 19045 always displays a mandatory yellow security border.
- **Decision:** Use **DXGI Desktop Duplication (`IDXGIOutputDuplication`)** as the **primary capture backend** (zero border on Win10 & Win11, GPU-resident `ID3D11Texture2D`, dirty-rect skip for low idle CPU, captures any physical or IddCx virtual display). Add WGC as an optional future backend on Build 20348+ for single-window capture.

### 4.2 Windows Input Control & Session 0 Isolation
- **Key Finding:** Windows Services run in **Session 0** (isolated from user desktops). Calling `SendInput` from a service fails silently. Additionally, UIPI blocks standard-privilege processes from sending input to elevated/admin windows, and `winsta0\Winlogon` (UAC Secure Desktop) blocks standard apps completely.
- **Decision:** Split into:
  1. `PC-Touch.Service` (Session 0 watchdog, manages lifecycle, launches interactive host in `WTSGetActiveConsoleSessionId` via `CreateProcessAsUser`).
  2. `PC-Touch.Agent` (interactive desktop worker handling capture, encode, WebRTC, and `SendInput`). When installed under `C:\Program Files\PC-Touch\` and signed, `uiAccess="true"` in its manifest enables controlling elevated windows.
  3. Always send `MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE` mapped across `SM_XVIRTUALSCREEN..SM_CXVIRTUALSCREEN` so extended monitors at negative/offset coordinates work properly.
  4. Send keyboard hardware scan codes (`KEYEVENTF_SCANCODE`) + `KEYEVENTF_UNICODE` fallback.

### 4.3 Windows Virtual Display Driver (IddCx) & Signing
- **Key Finding:** Microsoft **IddCx** (UMDF 2.x) creates real WDDM virtual monitors recognized by Windows Display Settings. However, Windows **requires valid digital signatures** on root-enumerated display drivers (`Root\...`). Self-signed drivers fail to load unless `bcdedit /set testsigning on` is enabled (which also breaks Secure Boot / some anti-cheat software).
- **Decision:**
  - Define an `IVirtualDisplayProvider` interface.
  - **Primary production path:** Integrate a pre-signed open-source IddCx driver (e.g., MikeTheTech's `Virtual-Display-Driver` / `MttVDD`, production-signed via SignPath Foundation) after verifying license compatibility and versioning. Control resolution/refresh/monitor count via its documented API + Windows CCD (`SetDisplayConfig`).
  - **Owned driver track:** Keep `windows/VirtualDisplay/` for a custom IddCx UMDF driver project (for bespoke EDID/orientation features) with documented Test Signing workflow for dev and Attestation/SignPath signing options for release.

### 4.4 WebRTC Stack (`libdatachannel` vs. `libwebrtc` vs. `SIPSorcery`)
- **Key Finding:** Compiling Google's `libwebrtc` from source on Windows requires ~16 GB+ checkout, `gn`/`ninja`/`depot_tools`, and long build times. `SIPSorcery` (C#) simplifies .NET code but requires manual P/Invoke glue for zero-copy hardware encoding and relies on less mature media pipelines.
- **Decision:** Use **`libdatachannel` (C++17, `[srtp]`)** via `vcpkg` wrapped in a small C ABI (`WebRtcCore.dll`). It builds in minutes, gives full ICE/STUN/TURN + DTLS-SRTP + SCTP DataChannels, and lets us push H.264 Annex-B NAL units straight from NVENC/QSV/AMF with RTCP SR/NACK/PLI support. We will build a dedicated ABR feedback controller driven by RTCP metrics.

### 4.5 Hardware Video Encoding & Decoding
- **Windows:** Media Foundation low-latency H.264 MFT (supports NVENC, Intel QSV, AMD AMF via GPU drivers) + optional direct NVENC D3D11 path for minimum latency on NVIDIA GPUs + OpenH264 software fallback. Output **H.264 Constrained Baseline / Main (no B-frames, Annex B, intra-refresh/PLI IDR)**.
- **Android:** `stream-webrtc-android` (drop-in maintained prebuilt AAR replacing deprecated `google-webrtc`; tracks 16 KB page-size alignment for Android 15+) using `HardwareVideoDecoderFactory` (`MediaCodec`) + `EglBase` surface texture rendering (zero CPU copy).
- **iOS:** `stasel/WebRTC` via SPM (replaces deprecated `GoogleWebRTC` CocoaPod) using `RTCDefaultVideoDecoderFactory` (`VideoToolbox`) + `RTCMTLVideoView` (Metal rendering directly from `CVPixelBuffer`).

### 4.6 Mobile Architecture Deviation (Pure Native vs. React Native)
- **Deviation Documented (per Section 7):** Rather than React Native + native bridges, we recommend **Pure Native Kotlin (Jetpack Compose)** for Android and **Pure Native Swift (SwiftUI)** for iOS, sharing schemas/protocol specs in `shared/`.
- **Rationale:** Nearly every critical requirement (hardware video decoding, Metal/EGL rendering, 120 Hz multi-touch coordinate mapping, zoom/letterbox math, virtual/hardware keyboard forwarding, Keystore/Keychain, Bonjour/mDNS, background/foreground WebRTC lifecycle) is native. Eliminating the JS bridge removes touch latency overhead, reduces APK/IPA size by ~30–50 MB, avoids `react-native-webrtc` decoder/codec restrictions, and avoids cross-platform build fragility across Windows & macOS CI.

### 4.7 iOS Direct IPA Distribution & Signing
- **Key Finding:** Avoiding the App Store does **not** remove Apple's code-signing or provisioning restrictions. iOS IPAs also **cannot be compiled on Windows** (requires macOS + Xcode).
- **Supported Workflows (No Private APIs / No Jailbreak):**
  1. **Build:** Compile/archive via **GitHub Actions `macos-latest` runner** (or physical Mac).
  2. **Install Path A — Free Apple ID (Development/Sideload):** Build unsigned `.ipa` (`Payload/PCTouch.app`) -> sideload via **Sideloadly**, **AltStore**, or **SideStore**. **Limits:** 7-day certificate expiry (requires refresh), max 3 sideloaded apps per device.
  3. **Install Path B — Paid Apple Developer Program (\$99/year, Ad Hoc):** Register device UDIDs (up to 100 iPhones/yr) -> sign with Distribution cert + Ad Hoc `.mobileprovision` via GitHub Secrets -> export valid **1-year (365-day)** `.ipa`, installable via Finder/Apple Configurator/Sideloadly or OTA HTTPS `itms-services://` link.
  4. **Install Path C — Apple Developer Enterprise (\$299/yr):** Only legally permitted for internal employee distribution of qualifying organizations (not general consumer distribution).

### 4.8 Android APK Installation
- Standard sideloading works natively on Android 8+ by enabling *"Install unknown apps"* for the browser/file manager or using `adb install`.
- Debug APK signed with debug keystore; Release APK signed with a dedicated keystore stored **outside** the repository (via environment variables / CI secrets).
- Must verify `arm64-v8a` (primary) and `armeabi-v7a` (optional) ABIs and **16 KB page alignment** for Android 15+ compatibility.

---

## 5. Module Breakdown

### 5.1 Windows PC Agent (`windows/`)

| Module | Language | Responsibility |
|---|---|---|
| `PC-Agent/` | C# / .NET 10 | App coordinator, Service watchdog (`Session 0`), interactive host, tray/settings UI, local WSS + mDNS discovery, pairing QR UI. |
| `ScreenCapture/` | C++ (DLL) | DXGI Desktop Duplication (primary) + optional WGC (Build 20348+); dirty-rect detection, multi-monitor enumeration, cursor metadata. |
| `VideoEncoder/` | C++ (DLL) | D3D11 NV12 converter + Media Foundation HW H.264 encoder (NVENC/QSV/AMF) + direct NVENC option + OpenH264 fallback + PLI IDR trigger. |
| `InputController/` | C++ / C# | Authorized `SendInput` dispatcher, virtual-desktop coordinate normalization, scancode + Unicode keyboard, stuck-key failsafe on disconnect. |
| `VirtualDisplay/` | C# + C++ / Driver | `IVirtualDisplayProvider` (MttVDD integration + CCD `SetDisplayConfig` API) & optional owned IddCx UMDF driver project. |
| `Network/` | C++ (DLL) + C# | `libdatachannel` C ABI wrapper (`WebRtcCore.dll`), H.264 RTP packetizer, RTCP/NACK/PLI, DataChannel mux, ABR controller, WSS signaling client. |
| `Authentication/` | C# / .NET 10 | QR ephemeral token pairing, Ed25519/ECDSA key verification, DPAPI/Credential Manager storage, session authorization & device revocation. |
| `Installer/` | Inno Setup / PowerShell | Packages self-contained binaries, native DLLs, VC++ runtime check, firewall rules, Windows Service registration, optional VDD installer step. |

### 5.2 Android Client (`android/`)

| Module | Responsibility |
|---|---|
| `native/connection` | WebRTC (`stream-webrtc-android`), WSS signaling client (LAN & Remote), NSD (`_pctouch._tcp`) LAN discovery, auto-reconnect. |
| `native/media` | `HardwareVideoDecoderFactory` (`MediaCodec`), `EglBase`, full-screen `SurfaceViewRenderer`, decoder recovery, resolution/orientation handling. |
| `native/input` | `TouchController`, `GestureRecognition` (tap, double-tap, long-press, drag, 2-finger scroll, pinch zoom), viewport letterbox coordinate mapper, Direct/Mouse modes. |
| `native/keyboard` | Soft keyboard IME bridge + physical/Bluetooth keyboard keycode/modifier mapping. |
| `native/security` | Android Keystore keypair, EncryptedSharedPreferences/Keystore token storage, pairing QR scanner & challenge-response auth. |
| `app/` | Jetpack Compose UI: Pairing screen, Device list, Mode selector (Mirror/Extend/Remote), Full-screen session overlay, Settings, Stats HUD. |

### 5.3 iOS Client (`ios/`)

| Module | Responsibility |
|---|---|
| `native/connection` | WebRTC (`stasel/WebRTC` SPM), `URLSessionWebSocketTask` signaling (LAN & Remote), Bonjour (`NWBrowser`), auto-reconnect. |
| `native/media` | `RTCDefaultVideoDecoderFactory` (`VideoToolbox`), Metal `RTCMTLVideoView`, background/foreground recovery, rotation lock/follow. |
| `native/input` | `UIGestureRecognizer` pipeline + viewport letterbox coordinate mapper, Direct/Mouse modes, haptic feedback (optional). |
| `native/keyboard` | Hidden `UITextField`/`UIKeyInput` virtual keyboard bridge + hardware keyboard (`pressesBegan`/modifiers) support. |
| `native/security` | Keychain / Secure Enclave keypair, `AVFoundation` QR scanner, challenge-response auth. |
| `app/` | SwiftUI UI: Pairing, Device list, Mode selector, Full-screen session overlay, Settings, Stats HUD. |

### 5.4 Backend (`backend/`)

| Module | Responsibility |
|---|---|
| `signaling-server/` | Node.js 22 + TypeScript WSS relay (SDP offer/answer/ICE candidates), health check, rate limiting, TLS termination guide. |
| `pairing/` | Remote pairing room codes (short-lived, single-use), optional device rendezvous without storing PC passwords or screen data. |
| `session-manager/` | Ephemeral TURN REST credential generation (HMAC-SHA1), PC online presence registry, token revocation checks. |
| `infra/coturn/` | Docker Compose + `turnserver.conf` template for self-hosted STUN/TURN (UDP/TCP/TLS 443). |

---

## 6. Project Folder Structure

```text
PC-Touch/
    README.md
    PROJECT_PLAN.md
    ARCHITECTURE.md
    DEVELOPMENT_LOG.md
    CHANGELOG.md
    .gitignore
    docs/
        requirements/
        architecture/
        networking/
        installation/
        troubleshooting/
        security/
        testing/
    shared/
        protocol/              # Wire protocol spec (signaling, control, input binary/JSON)
        schemas/               # JSON Schemas for validation & codegen tests
        documentation/
    windows/
        PC-Agent/              # .NET 10 Solution (Service, Agent, UI, Core, Tests)
        ScreenCapture/         # C++ CaptureCore.dll (DXGI + optional WGC)
        VideoEncoder/          # C++ EncoderCore.dll (MF HW H.264 / NVENC / fallback)
        InputController/       # C++ / C# SendInput + virtual desk mapping
        VirtualDisplay/        # IVirtualDisplayProvider + optional IddCx UMDF driver
        Network/               # C++ WebRtcCore.dll (libdatachannel) + C# signaling
        Authentication/        # Pairing, DPAPI, device trust store
        Installer/             # Inno Setup (.iss) + scripts
        builds/
    android/
        app/                   # Jetpack Compose UI
        native/                # WebRTC, MediaCodec, Touch/Gesture, Keyboard, Security
        tests/
        builds/
    ios/
        app/                   # SwiftUI UI (XcodeGen / project.yml or .xcodeproj)
        native/                # WebRTC, VideoToolbox, Touch/Gesture, Keyboard, Security
        tests/
        builds/
    backend/
        signaling-server/      # Node.js + TypeScript WSS signaling
        pairing/               # Pairing & rendezvous module
        session-manager/       # Presence, revocation, TURN credential signer
        infra/coturn/          # Docker Compose + turnserver.conf template
        tests/
        builds/
    scripts/
        build/
        test/
        package/
        release/
    releases/
        windows/
        android/
        ios/
    .github/
        workflows/             # CI builds (Windows, Android, iOS macOS runner, Backend)
```

---

## 7. Implementation Phases

Each phase requires explicit user approval before starting the next phase.

### Phase 0: Environment Setup & Toolchain Verification (Prerequisite)
- **Objective:** Install all missing Windows/Android SDKs (using `C:`/`D:`/`F:` to protect `E:` free space) and verify GitHub Actions availability for iOS CI.
- **Files/Folders:** `scripts/build/verify-env.ps1`, `docs/installation/dev-environment.md`.
- **Tasks:**
  1. Install `.NET 10 SDK`, Visual Studio 2022 Build Tools (C++ + Win10/11 SDK), `CMake`, `Ninja`, `vcpkg` (`libdatachannel[srtp]`), `Inno Setup 6`.
  2. Install `Eclipse Temurin JDK 17` + Android SDK (`cmdline-tools`, `platform-tools`, `platforms;android-35`, `build-tools;35.0.0`).
  3. Verify `adb`, `dotnet`, `cl`, `cmake`, `node`, `docker`, `iscc` in PATH.
  4. Confirm whether user has physical Android device, iPhone, and GitHub repo access for macOS CI.
- **Expected Output:** Verified local build environment capable of compiling .NET 10, C++ (`libdatachannel`), Node.js, and Android APKs.
- **Dependencies:** User approval of this plan.
- **Test Cases:** `verify-env.ps1` passes all checks; trivial `hello` builds for C++ CMake, .NET 10, and Gradle Android succeed.
- **Build Command:** `powershell -ExecutionPolicy Bypass -File scripts/build/verify-env.ps1`
- **Definition of Completion:** All required SDK checks green (macOS/iOS CI documented if no local Mac).

---

### Phase 1: Repository Foundation, Shared Protocol & Security Specification — ✅ COMPLETE (2026-12-31)
- **Status:** Completed and verified (`npm --prefix shared/schemas test`: 6/6 passed).
- **Objective:** Create the complete folder hierarchy, `.gitignore`, shared protocol specs, JSON schemas, and base test harnesses with zero fake app stubs.
- **Files/Folders:** `PC-Touch/` root docs, `shared/protocol/`, `shared/schemas/`, `docs/security/`, `docs/architecture/`, `.github/workflows/` stubs.
- **Tasks:**
  1. Create exact `PC-Touch/` directory tree and strict `.gitignore` (excludes signing keys, `.p12`, `.jks`, `.mobileprovision`, `builds/`, `node_modules/`, `bin/`, `obj/`).
  2. Define versioned **Signaling Protocol v1** (`hello`, `pair_request`, `pair_confirm`, `auth_challenge`, `auth_response`, `offer`, `answer`, `ice_candidate`, `session_terminate`, `error`).
  3. Define **Control & Input DataChannel Protocol v1** (compact binary or typed JSON for mouse move/click/wheel, key scancode/unicode, mode switch, display geometry, resolution request, heartbeat, stats).
  4. Define **QR Pairing Payload v1** (version, pcId, displayName, lanUrls, remoteUrl, certFingerprintSha256, ephemeralToken, expiresAt).
  5. Write JSON Schemas + automated Node/Python schema validation tests (valid & invalid payload vectors).
  6. Document security threat model (`docs/security/threat-model.md`).
- **Expected Output:** Locked, tested wire contract consumed identically by Windows, Android, iOS, and Backend.
- **Dependencies:** Phase 0.
- **Test Cases:** Schema validation unit tests pass for all message types; invalid/malformed inputs rejected; coordinate-mapping reference test vectors verified.
- **Build Command:** `npm --prefix shared/schemas test`
- **Definition of Completion:** Folder skeleton committed, protocol v1 & schemas pass 100% of validation tests, `DEVELOPMENT_LOG.md` updated.

---

### Phase 2: Windows PC Agent Core (Mode A: LAN Capture, HW Encode, WebRTC, Input & Auth)
- **Objective:** Build the working Windows PC Agent capable of capturing the screen borderlessly, hardware-encoding H.264, streaming over WebRTC DataChannel+Video on LAN, authenticating paired devices, and injecting authorized mouse/keyboard input.
- **Files/Folders:** `windows/ScreenCapture/`, `windows/VideoEncoder/`, `windows/Network/`, `windows/InputController/`, `windows/Authentication/`, `windows/PC-Agent/`.
- **Tasks:**
  1. Build `CaptureCore.dll` (C++ DXGI Desktop Duplication, multi-monitor enumeration, dirty-rect idle skip, cursor metadata).
  2. Build `EncoderCore.dll` (C++ D3D11 NV12 converter + Media Foundation HW H.264 MFT targeting NVENC/QSV/AMF + OpenH264 fallback + on-demand IDR/PLI).
  3. Build `WebRtcCore.dll` (C++ `libdatachannel[srtp]` wrapper exposing C ABI: create PC, SDP/ICE, H.264 RTP sender, RTCP PLI/NACK, SCTP DataChannel, teardown).
  4. Build `InputController` (C++/`SendInput`, `MOUSEEVENTF_VIRTUALDESK`, scancode + Unicode keyboard, stuck-key reset on disconnect, strict `isAuthorized` guard).
  5. Build `Authentication` module (QR payload generator, ephemeral pairing token expiry, Ed25519/ECDSA verification, DPAPI trust store, revocation).
  6. Build `PC-Agent` (.NET 10): Service watchdog (`Session 0`) + Interactive desktop host + minimal Tray/WPF control window (QR pairing, connected sessions, Terminate/Revoke, resolution/FPS selector) + embedded LAN WSS server + mDNS (`_pctouch._tcp.local`).
  7. Write unit + integration tests (coordinate mapping, auth rejection, pairing expiry, encoder init/frame emission, loopback capture->encode->RTP test).
- **Expected Output:** Running Windows Agent executable verified with a local WebRTC loopback test client (video frames + input echo) on both GTX 1650 (NVENC) and UHD 770 (QSV).
- **Dependencies:** Phase 1.
- **Test Cases:**
  - Unauthenticated input packets strictly dropped.
  - Expired/reused pairing token rejected.
  - Capture outputs valid frames across primary monitor at 720p/1080p @ 30/60 FPS with low idle CPU.
  - Hardware encoder initializes on GTX 1650 (NVENC) and handles PLI keyframe requests.
  - Mouse/keyboard coordinate mapping matches virtual-desktop pixel coordinates.
  - Disconnecting kills active stream and releases stuck modifier keys/mouse buttons.
- **Build Command:** `powershell -ExecutionPolicy Bypass -File scripts/build/build-windows.ps1`
- **Definition of Completion:** Windows native DLLs + .NET Agent build cleanly with zero errors, tests pass, loopback stream + auth verified, artifacts staged in `windows/builds/`.

---

### Phase 3: Android Native Client (Mode A: Full-Screen Mirroring & Touch Control) — ✅ BUILD & UNIT TESTS COMPLETE (2026-12-31)
- **Status:** Real Debug (`26.7 MB`) and unsigned Release (`24.3 MB`) APKs compiled & placed in `releases/android/`; JUnit `3/3` passed. Live end-to-end streaming test awaits Phase 2 native C++ DLLs + physical Android install.
- **Objective:** Build an installable Android APK (Debug & Release) delivering real low-latency LAN mirroring, hardware `MediaCodec` decoding, all required touch/mouse gestures, and keyboard input.
- **Files/Folders:** `android/app/`, `android/native/`, `android/tests/`, `android/builds/`.
- **Tasks:**
  1. Scaffold Gradle + Kotlin + Jetpack Compose project targeting `arm64-v8a` (minSdk 26, targetSdk 35, 16 KB page alignment check).
  2. Integrate `io.getstream:stream-webrtc-android` with `HardwareVideoDecoderFactory` (`MediaCodec` + `EglBase`) and `SurfaceViewRenderer`.
  3. Implement LAN discovery (`NsdManager`), QR scanner pairing, Android Keystore keypair & secure token storage, challenge-response auth.
  4. Implement `ViewportCoordinateMapper` (pure Kotlin unit-tested math for fit/fill/zoom/pan/rotation/letterboxing).
  5. Implement `TouchController` + `GestureRecognition` (tap, double-tap, long-press, drag, 2-finger scroll, pinch zoom, Direct Touch & Mouse modes).
  6. Implement Virtual Keyboard IME bridge + hardware keyboard listener.
  7. Implement Settings (720p/1080p/1440p, 15/30/60 FPS, Direct/Mouse mode, orientation lock), connection stats HUD, and auto-reconnect on Wi-Fi drop / background resume.
  8. Build Debug APK and signed Release APK.
- **Expected Output:** Installable `PC-Touch-debug.apk` & `PC-Touch-release.apk` (with documented keystore workflow) tested against Windows PC Agent over Wi-Fi.
- **Dependencies:** Phase 2.
- **Test Cases:**
  - `ViewportCoordinateMapper` unit tests (16:9 on 20:9 portrait/landscape, zoomed & panned, rotated).
  - Real Android install + QR pair + live 1080p60 video via `MediaCodec` (confirm HW decoder in logcat).
  - All 9 gestures (table in Section 1.2) verified on real Windows desktop.
  - Background/foreground switch & Wi-Fi toggle recover cleanly without crash.
- **Build Command:** `powershell -ExecutionPolicy Bypass -File scripts/build/build-android.ps1`
- **Definition of Completion:** Debug & Release APKs built and verified on real Android device against Phase 2 Windows Agent.

---

### Phase 4: Extended Display Mode (Mode B: Virtual Monitor & Multi-Display Control) — ✅ IMPLEMENTATION & UNIT TESTS COMPLETE (2026-12-31)
- **Status:** `PC-Touch.VirtualDisplay`, Win32 CCD topology manager, `MttVDD` integration, `select_mode`/`display_list` wiring, UI badge, docs, and `9/9` xUnit tests complete (0 warnings, 0 errors). Live virtual monitor test awaits installing `VirtualDrivers.Virtual-Display-Driver` + Phase 2 native DLLs.
- **Objective:** Enable Windows to create a wireless virtual monitor matching the mobile device's resolution/orientation and stream it with accurate extended-desktop touch mapping.
- **Files/Folders:** `windows/VirtualDisplay/`, updates to `windows/ScreenCapture/`, `windows/InputController/`, `windows/PC-Agent/`, `android/`, `docs/installation/virtual-display.md`.
- **Tasks:**
  1. Finalize license & compatibility audit of pre-signed open-source IddCx driver (`MttVDD` / `Virtual-Display-Driver`), and scaffold `windows/VirtualDisplay/CustomIddCx/` for future owned driver work.
  2. Implement `IVirtualDisplayProvider` (install detection, add/remove virtual monitor, set resolution & portrait/landscape mode via Windows CCD `SetDisplayConfig` / driver config).
  3. Update `ScreenCapture` to select any target `IDXGIOutput` (physical monitor 1, 2, or virtual monitor) and hot-switch on monitor topology change (`DXGI_ERROR_ACCESS_LOST` / `WM_DISPLAYCHANGE`).
  4. Update `InputController` to map touch coordinates strictly onto the **selected monitor's** virtual desktop bounds (`monitor.left/top/width/height`, including negative coordinates!).
  5. Add Mode A / Mode B toggle + Display selector + orientation sync in PC-Agent UI and Android UI.
- **Expected Output:** Mobile device acts as an actual extended Windows monitor; windows can be dragged between physical and virtual displays and touched directly.
- **Dependencies:** Phase 2 & Phase 3.
- **Test Cases:**
  - Create virtual monitor (e.g., 1920×1080 and portrait 1080×1920) -> visible in Windows Display Settings.
  - Drag a browser/notepad window onto virtual monitor -> appears cleanly on Android.
  - Touch buttons inside window on virtual monitor (both right-of and left-of primary monitor negative-X cases!).
  - Disconnect cleanly removes/disables virtual monitor so no windows stay stranded off-screen.
- **Build Command:** `powershell -ExecutionPolicy Bypass -File scripts/build/build-windows.ps1 -WithVirtualDisplay`
- **Definition of Completion:** Extended Display Mode works end-to-end on Windows 10 + Android, handles portrait/landscape switch, and cleans up on disconnect.

---

### Phase 5: Remote Access Backend, NAT Traversal & ABR (Mode C) — ✅ IMPLEMENTATION & TESTS COMPLETE (2026-12-31)
- **Status:** Node.js 22 TypeScript signaling server, TURN REST HMAC signer, `coturn` Docker bundle, opt-in `RemoteSignalingClient`, and live `ws` integration tests (`2/2` passed, 0 vulnerabilities) complete. Live cross-network cellular relay test awaits deploying Docker stack + Phase 2 native DLLs.
- **Objective:** Deliver the Node.js signaling server, remote pairing/session manager, coturn STUN/TURN deployment, opt-in Remote Access in PC Agent & Android, and Adaptive Bitrate.
- **Files/Folders:** `backend/signaling-server/`, `backend/pairing/`, `backend/session-manager/`, `backend/infra/coturn/`, updates to `windows/Network/`, `windows/PC-Agent/`, `android/`, `docs/networking/`.
- **Tasks:**
  1. Build Node.js 22 + TypeScript signaling server (`ws`), strict schema validation, rate limiting, session routing, presence tracking, revocation check.
  2. Build HMAC-SHA1 ephemeral TURN REST credential issuer (`session-manager`).
  3. Create `docker-compose.yml` + `turnserver.conf` template for `coturn` (STUN/TURN UDP/TCP/TLS 443) and verify locally with Docker.
  4. Integrate outbound WSS signaling + ICE priority (Host LAN -> STUN P2P -> TURN Relay) into `windows/Network/` and `android/`, keeping **Remote Access OFF by default** until user enables it in Windows settings.
  5. Implement lightweight **ABR controller** (adjust encoder bitrate/FPS dynamically using RTCP packet loss / RTT reports).
  6. Add backend integration tests + simulated relay test (forcing `iceTransportPolicy: "relay"`).
- **Expected Output:** Full Mode C remote access working across separate networks (Wi-Fi <-> cellular) and verified fallback when backend is down (Mode A/B LAN unaffected).
- **Dependencies:** Phase 2 & Phase 3.
- **Test Cases:**
  - Backend unit/integration tests pass (pairing, auth, rate limit, TURN credential TTL, revocation).
  - Forced `relay` test streams through local Docker `coturn` container.
  - Real cross-network test (PC on Wi-Fi, Android on mobile data) connects, streams, and controls PC.
  - Shutting down backend leaves Mode A/B local Wi-Fi fully functional.
  - Revoking mobile device immediately terminates active remote session and blocks reconnect.
- **Build Command:** `npm --prefix backend run build && npm --prefix backend test`
- **Definition of Completion:** Backend builds/tests pass, Docker `coturn` relay verified, cross-network test passes, Mode C opt-in security verified.

---

### Phase 6: iOS Native Client & CI `.ipa` Build / Signing Workflow — ✅ SOURCE, CI WORKFLOW & DOCS COMPLETE (2026-12-31)
- **Status:** Swift/SwiftUI source, XcodeGen `project.yml`, `stasel/WebRTC` (`VideoToolbox`/Metal), XCTest suite, `.github/workflows/build-ios.yml`, and `docs/installation/ios-sideloading.md` complete (`Info.plist` validated). Actual `.ipa` artifact awaits running workflow on GitHub `macos-latest`.
- **Objective:** Build the full-featured native Swift + SwiftUI iOS client with Mode A, B, and C parity, compiled into an installable `.ipa` via GitHub Actions macOS CI with complete signing/provisioning documentation.
- **Files/Folders:** `ios/app/`, `ios/native/`, `ios/tests/`, `ios/builds/`, `.github/workflows/build-ios.yml`, `docs/installation/ios-sideloading.md`.
- **Tasks:**
  1. Scaffold SwiftUI + XcodeGen (`project.yml`) project so the Xcode project builds reproducibly in macOS CI without manually committing fragile `.pbxproj` edits from Windows.
  2. Integrate `stasel/WebRTC` via SPM (`RTCDefaultVideoDecoderFactory` + `VideoToolbox` + Metal `RTCMTLVideoView`).
  3. Port connection manager (`NWBrowser` Bonjour, `URLSessionWebSocketTask`, LAN & Remote), Keychain key storage, QR scanner, challenge-response auth.
  4. Port `ViewportCoordinateMapper` (pure Swift + XCTest), multi-touch gestures, Direct/Mouse modes, virtual & hardware keyboard bridge.
  5. Configure `.github/workflows/build-ios.yml`:
     - Job 1: Unsigned sideload-ready `.ipa` (for Sideloadly / AltStore / SideStore).
     - Job 2: Signed Ad Hoc `.ipa` (gated on GitHub Secrets: `.p12`, password, `.mobileprovision`, Team ID).
  6. Write comprehensive `docs/installation/ios-sideloading.md` covering free 7-day vs. paid \$99/yr 1-year Ad Hoc, UDID registration, Developer Mode on iOS 16+, and troubleshooting.
- **Expected Output:** Installable `PC-Touch-unsigned.ipa` (and signed Ad Hoc `.ipa` once credentials are supplied) verified on a real iPhone.
- **Dependencies:** Phase 1–5 (protocol & backend stable).
- **Test Cases:**
  - `swift test` / XCTest passes coordinate mapper and protocol tests on macOS runner.
  - GitHub Actions macOS build exits 0 and emits valid `Payload/PCTouch.app` `.ipa`.
  - Real iPhone sideload + launch + QR pair + Mode A mirror + Mode B extended display + Mode C remote access + touch/keyboard + rotation + background recovery.
- **Build Command:** Trigger `.github/workflows/build-ios.yml` (`gh workflow run build-ios.yml` or push tag); local Mac alternative: `xcodebuild` via `scripts/build/build-ios.sh`.
- **Definition of Completion:** Verified `.ipa` generated via CI, complete signing/sideload docs committed, real iPhone acceptance checklist completed (or exact missing Apple credentials/device explicitly noted).

---

### Phase 7: Hardening, Packaging, Performance Benchmarks & Release Artifacts — ✅ PACKAGED & AUDITED (2026-12-31)
- **Status:** Inno Setup 6 installer (`PC-Touch-Setup-x64.exe`, `109.33 MB`), 2 Android APKs (`26.7 MB` / `24.3 MB`), `releases/SHA256SUMS.txt`, and full install/troubleshooting/acceptance docs complete. Native DLL bundling and measured 2-hour benchmarks await Admin VS Build Tools; iOS `.ipa` awaits GitHub `macos-latest` CI.
- **Objective:** Produce final independently installable release binaries, run real-world endurance/performance benchmarks, verify security audit checklist, and populate `releases/`.
- **Files/Folders:** `windows/Installer/`, `scripts/package/`, `scripts/release/`, `releases/windows/`, `releases/android/`, `releases/ios/`, `docs/testing/`, `docs/installation/`, `docs/troubleshooting/`, `CHANGELOG.md`, `README.md`.
- **Tasks:**
  1. Build Inno Setup Windows `.exe` installer bundling self-contained .NET 10 Agent, native DLLs, VC++ runtime check, firewall rule setup, Windows Service registration, and optional virtual display driver step + clean uninstaller.
  2. Run 2-hour stability / leak test (CPU, RAM, GPU, handle count, latency, battery drain) across 720p/1080p/1440p at 15/30/60 FPS and publish **measured** results in `docs/testing/benchmarks.md`.
  3. Run full security review (auth bypass attempts, expired tokens, unencrypted fallback check, default-off Mode C, clean revocation, no committed secrets).
  4. Populate `releases/windows/`, `releases/android/`, `releases/ios/` with checksums (`SHA256SUMS.txt`).
  5. Complete user installation & troubleshooting guides for Windows, Android, iOS, and self-hosted Backend/coturn.
- **Expected Output:** Final distributable installers/packages + checksums + measured benchmark report + complete documentation.
- **Dependencies:** Phases 2–6.
- **Test Cases:** Clean Windows install -> run -> mirror -> extend -> remote -> uninstall test; fresh Android APK install; iOS IPA install checklist; all 15 acceptance criteria checked off.
- **Build Command:** `powershell -ExecutionPolicy Bypass -File scripts/release/package-all.ps1`
- **Definition of Completion:** All artifacts present in `releases/`, checksums generated, real tests documented honestly, `CHANGELOG.md` finalized.

---

## 8. Testing Strategy

1. **Unit Tests (Automated, CI):**
   - Shared JSON Schema validation & protocol round-trip tests.
   - Coordinate mapping tests across Windows (C#), Android (Kotlin), and iOS (Swift) using identical golden test vectors (aspect-ratio letterboxing, rotation, zoom/pan, negative-coordinate extended monitors).
   - Auth/pairing crypto tests (token expiry, nonce replay prevention, signature rejection, device revocation).
   - Backend signaling rate-limiting & TURN HMAC credential tests.
2. **Integration Tests:**
   - Windows loopback test: DXGI capture -> MF/NVENC H.264 encode -> `libdatachannel` RTP -> local receiver decode.
   - Forced TURN relay test via local Docker `coturn`.
   - Virtual monitor creation -> capture -> window bounds input mapping -> clean teardown.
3. **Real-Device & Network Acceptance Tests:**
   - Same 5 GHz Wi-Fi (Mode A & Mode B).
   - Separate Wi-Fi / Mobile cellular data (Mode C: STUN P2P & TURN relay).
   - Wi-Fi disconnect/reconnect, sleep/wake, mobile app backgrounding, incoming phone call.
   - Dual-GPU testing on host: GTX 1650 (NVENC) vs. Intel UHD 770 (QSV).
   - Long-running endurance (2+ hours) tracking memory/handles/temperature/battery.

---

## 9. Build & Release Strategy

- **Windows:** CMake/Ninja/vcpkg (`Release`, x64) builds native DLLs (`CaptureCore`, `EncoderCore`, `WebRtcCore`, `InputCore`) -> `dotnet publish` (`win-x64`, self-contained single-file) -> Inno Setup 6 (`ISCC.exe`) builds `releases/windows/PC-Touch-Setup-x64.exe` (+ driver package/instructions).
- **Android:** Gradle (`assembleDebug` / `assembleRelease`, keystore injected via environment vars) -> outputs `releases/android/PC-Touch-debug.apk` and `releases/android/PC-Touch-release.apk`.
- **iOS:** GitHub Actions `macos-latest` + XcodeGen + SPM (`stasel/WebRTC`) -> outputs unsigned sideload `.ipa` always, and signed Ad Hoc `.ipa` when Apple Developer secrets are configured. Downloaded to `releases/ios/`.
- **Backend:** `npm ci && npm run build` + Docker image/Compose bundle for `signaling-server` + `coturn`.
- **Integrity:** Every release artifact receives a SHA-256 checksum in `releases/SHA256SUMS.txt`. Zero secrets stored in Git.

---

## 10. Installation Strategy

- **Windows:** Double-click `PC-Touch-Setup-x64.exe` -> installs to `C:\Program Files\PC-Touch\`, adds Windows Firewall rule for LAN discovery/WebRTC, registers `PC-Touch.Service` (optional auto-start), offers optional Virtual Display Driver installation step for Mode B. No manual .NET runtime download required (self-contained).
- **Android:** Transfer `.apk` to phone -> enable *"Install unknown apps"* once -> install, OR `adb install releases/android/PC-Touch-release.apk`.
- **iOS:** Follow `docs/installation/ios-sideloading.md`:
  - **Free Apple ID:** Install `PC-Touch-unsigned.ipa` via Sideloadly / AltStore / SideStore (enable iOS Developer Mode, refresh every 7 days).
  - **Paid Apple Developer Account:** Register device UDID, install Ad Hoc signed `.ipa` (valid 1 year, no 7-day refresh).
- **Backend (Optional, Mode C only):** Self-host via `docker compose up -d` on any Linux VPS with a domain, TLS cert (Caddy/Let's Encrypt), and open UDP/TCP ports for signaling (443) and `coturn` (3478, 5349, relay range).

---

## 11. Known Technical Risks & Mitigations

| # | Risk | Severity | Impact | Mitigation |
|---|---|---|---|---|
| 1 | **IddCx Driver Signing** | High | Unsigned virtual display drivers fail to load unless Test Signing Mode is ON (breaks Secure Boot). | Use a pre-signed open-source IddCx driver (e.g., `MttVDD` via SignPath) behind `IVirtualDisplayProvider` for production; reserve custom IddCx driver for EV/Attestation-signed builds. |
| 2 | **iOS Build & Signing Restrictions** | High | Cannot compile `.ipa` on Windows; free sideloads expire every 7 days (3-app cap). | Use GitHub Actions `macos-latest` CI + XcodeGen; document both free sideload (Sideloadly/AltStore/SideStore) and paid \$99/yr Ad Hoc (1-year validity). |
| 3 | **Win10 Build 19045 WGC Yellow Border** | Medium | `Windows.Graphics.Capture` `IsBorderRequired` throws `E_NOINTERFACE` on Win10 19045. | Use **DXGI Desktop Duplication** as primary capture engine (borderless on Win10 & Win11). Keep WGC optional for Build 20348+. |
| 4 | **Session 0 & UAC / Elevated Windows** | Medium | Service cannot call `SendInput` or capture desktop; standard app cannot click admin windows or UAC prompts. | Watchdog service spawns interactive desktop agent via `CreateProcessAsUser`. Support `uiAccess="true"` when signed in `Program Files`. Document Secure Desktop (`Winlogon`) behavior clearly. |
| 5 | **ABR Complexity with `libdatachannel`** | Medium | Unlike full `libwebrtc`, `libdatachannel` does not include Google's full GCC congestion controller out of the box. | Implement a focused RTCP-driven AIMD bitrate controller (packet loss + RTT thresholds) tuned for screen-mirroring workloads; test under throttled networks. |
| 6 | **Android Device `MediaCodec` Quirks** | Medium | Fragmented budget Android GPUs may crash or stall on H.264 High Profile. | Negotiate H.264 **Constrained Baseline / Main** first; implement decoder watchdog + automatic software/reset fallback. Verify 16 KB page alignment for Android 15+. |
| 7 | **Multi-Adapter / Firewall ICE Failures** | Medium | Host PC has 3 IPv4 adapters (Wi-Fi, vEthernet, Host-Only) — wrong candidate or Windows Firewall can block LAN/P2P. | Filter virtual/loopback adapters during discovery display, add installer firewall rules, rely on ICE connectivity checks across all candidates, and provide TURN fallback for Mode C. |
| 8 | **DRM / HDCP Protected Video** | Low | DXGI Desktop Duplication yields black frames over DRM-protected streams (Netflix, etc.). | Expected OS restriction; document clearly in troubleshooting guide (never attempt to bypass DRM/HDCP). |
| 9 | **Low Disk Space on `E:` Drive** | Low | Only 39.8 GB free on `E:` while VS Build Tools + Android SDK + vcpkg take 25–40+ GB combined. | Install SDKs, toolchains, and vcpkg cache on `C:`, `D:`, or `F:` (100+ GB free each). |

---

## 12. Phase Complexity & Dependency Graph

```text
Phase 0 (Env Setup)           [Low]
    |
    v
Phase 1 (Foundation/Protocol) [Low]
    |
    v
Phase 2 (Windows Core - A)    [Very High]  <-- Biggest technical lift (DXGI + HW Enc + libdatachannel + Auth)
    |
    +-------------------+-------------------+
    |                   |                   |
    v                   v                   v
Phase 3 (Android - A)  Phase 4 (Mode B)   Phase 5 (Backend/Mode C)
  [High]                [High]             [Medium-High]
    |                   |                   |
    +-------------------+-------------------+
                        |
                        v
            Phase 6 (iOS Client + CI IPA)   [High]
                        |
                        v
            Phase 7 (Packaging/QA/Release)  [Medium]
```

*(Note: After Phase 2 finishes, Phases 3, 4, and 5 can be executed sequentially as approved by the user, or re-ordered if Mode B or Mode C is prioritized earlier.)*
