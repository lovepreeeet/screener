# PC-Touch — Technical Architecture

**Version:** 1.0 (Initial Plan)  
**Last Updated:** 2026-12-31

---

## 1. High-Level System Architecture

```mermaid
flowchart TB
    subgraph WindowsPC["Windows 10/11 PC"]
        SVC["PC-Touch.Service (Session 0 Watchdog)"]
        UI["PC-Touch.UI (Tray & Settings)"]
        AGENT["PC-Touch.Agent (Interactive Desktop Host, .NET 10)"]
        AUTH["Authentication & Trust Store (DPAPI)"]
        CAP["CaptureCore.dll (DXGI Duplication / opt. WGC)"]
        ENC["EncoderCore.dll (D3D11 NV12 + MF HW H.264 / NVENC)"]
        INP["InputController (SendInput + VirtualDesk)"]
        VDD["VirtualDisplayManager (IVirtualDisplayProvider / IddCx)"]
        RTC["WebRtcCore.dll (libdatachannel SRTP + SCTP)"]
        LAN["Embedded LAN WSS + mDNS (_pctouch._tcp)"]

        SVC -->|CreateProcessAsUser| AGENT
        UI <-->|Named Pipe IPC| AGENT
        AGENT --> AUTH
        AGENT --> VDD
        VDD -.->|Creates Virtual IDXGIOutput| CAP
        CAP -->|ID3D11Texture2D GPU Zero-Copy| ENC
        ENC -->|H.264 Annex-B NAL Units| RTC
        RTC -->|Authorized Input Events| INP
        AGENT <--> LAN
    end

    subgraph Mobile["Android (Kotlin/Compose) & iOS (Swift/SwiftUI)"]
        MUI["App UI & QR Pairing"]
        MSEC["Keystore / Keychain Auth"]
        MCONN["Connection Manager (LAN WSS / Remote WSS / mDNS)"]
        MRTC["Native WebRTC (stream-webrtc / stasel WebRTC)"]
        MDEC["HW Decoder (MediaCodec / VideoToolbox)"]
        MREN["GPU Renderer (SurfaceView / RTCMTLVideoView)"]
        MTOUCH["Touch & Gesture Controller + Viewport Mapper"]
        MKBD["Virtual & Hardware Keyboard"]

        MUI --> MSEC
        MUI --> MCONN
        MCONN <--> MRTC
        MRTC -->|RTP H.264| MDEC
        MDEC -->|Zero-Copy Surface / CVPixelBuffer| MREN
        MTOUCH --> MRTC
        MKBD --> MRTC
    end

    subgraph Backend["Optional Backend (Mode C Remote Access)"]
        SIG["Signaling Server (Node.js 22 + WS)"]
        SM["Session Manager & TURN REST Signer"]
        TURN["coturn (STUN / TURN UDP/TCP/TLS 443)"]
        SIG <--> SM
    end

    LAN <-->|"Mode A & B: Local Wi-Fi (Offline OK)"| MCONN
    RTC <-->|"DTLS-SRTP Video + DTLS-SCTP Input (Direct LAN / STUN P2P)"| MRTC
    AGENT <-->|"Mode C Opt-In: Outbound WSS"| SIG
    MCONN <-->|"Mode C Opt-In: Outbound WSS"| SIG
    RTC <-->|"Mode C Fallback Relay"| TURN
    TURN <--> MRTC
```

---

## 2. Core Architectural Decisions

| Area | Chosen Technology | Key Alternative Rejected | Rationale |
|---|---|---|---|
| **Windows Host** | C# / .NET 10 (self-contained) + Native C++ DLLs | Pure C++ UI or Electron | Fast UI/service/auth development in .NET with zero-copy native performance where it matters. Matches installed `.NET 10` runtime. |
| **Screen Capture** | **DXGI Desktop Duplication** primary; optional WGC on Build 20348+ | WGC-only | Win10 Build 19045 lacks `IsBorderRequired` (throws `E_NOINTERFACE`), forcing a yellow border. DXGI is borderless on Win10 & Win11 with dirty-rect skipping. |
| **Video Encoding** | **Media Foundation HW H.264 MFT** (NVENC/QSV/AMF) + optional direct NVENC + OpenH264 fallback | Software x264 only | Keeps CPU load negligible and supports both host GPUs (GTX 1650 NVENC & UHD 770 QSV). |
| **Windows WebRTC** | **`libdatachannel[srtp]` (C++17 via vcpkg)** behind thin C ABI | `libwebrtc` (C++) or `SIPSorcery` (C#) | Small, fast to build, native H.264 Annex-B RTP packetization + SRTP + DataChannels without Chromium's ~16 GB toolchain. |
| **Virtual Display** | Pluggable `IVirtualDisplayProvider`: signed open-source IddCx (`MttVDD`) for prod + optional custom IddCx project | Unsigned custom driver | Unsigned root-enumerated WDDM drivers require disabling Secure Boot / Test Signing Mode on user PCs. |
| **Mobile Apps** | **Pure Native Kotlin (Compose)** + **Pure Native Swift (SwiftUI)** | React Native + bridge | 90% of runtime work is native (HW decode, Metal/EGL, 120 Hz touch math, keyboards, Keystore/Keychain). Avoids JS bridge latency, bloat, and `react-native-webrtc` codec quirks. |
| **Android WebRTC** | `io.getstream:stream-webrtc-android` | Unmaintained `google-webrtc` | Actively maintained, prebuilt AARs, `MediaCodec` HW factory, 16 KB page-size awareness. |
| **iOS WebRTC** | `stasel/WebRTC` (SPM `.xcframework`) | Deprecated `GoogleWebRTC` CocoaPod | Actively maintained, built-in `VideoToolbox` HW decoding + Metal `RTCMTLVideoView`. |
| **Backend & TURN** | Node.js 22 + TypeScript + `ws` + `coturn` (Docker) | Heavy microservices / proprietary cloud | Lightweight, self-hostable, zero vendor lock-in; Mode A/B work completely without it. |
| **Codec Baseline** | **H.264 Constrained Baseline / Main** (Annex B, no B-frames) | VP8/VP9/AV1 default | Universal hardware decode across nearly all Android phones, iPhones, and Windows GPUs. (HEVC can be added as an optional profile later.) |

---

## 3. Windows Process Split (Solving Session 0 Isolation & UIPI)

```mermaid
flowchart LR
    S0["Session 0: PC-Touch.Service (LocalSystem)"]
    S1["Session 1 (Console): PC-Touch.Agent (User/UIAccess)"]
    TRAY["Session 1 (Console): PC-Touch.UI (Standard User)"]
    SEC["Winlogon Secure Desktop (UAC)"]

    S0 -->|"Monitors & spawns via WTSGetActiveConsoleSessionId"| S1
    TRAY <-->|"ACL-restricted Named Pipe"| S1
    S1 -.->|"uiAccess=true controls elevated windows"| S1
    S1 -.-x|"Blocked by OS (documented limit)"| SEC
```

- **Why split?** Services in Session 0 cannot capture the desktop or inject `SendInput`.
- **IPC Security:** The named pipe between `PC-Touch.UI` and `PC-Touch.Agent` applies a strict Windows DACL restricting access to the logged-in interactive user and SYSTEM.
- **Safety Failsafe:** If the WebRTC DataChannel drops or heartbeat times out (> 3 seconds), `InputController` automatically releases every pressed mouse button and keyboard modifier/key so the PC is never left with stuck `Ctrl`/`Shift`/`LeftMouse`.

---

## 4. Zero-Copy Video Pipeline (Windows -> Mobile)

```text
[Physical / Virtual IddCx Monitor]
        │
        ▼ (IDXGIOutputDuplication::AcquireNextFrame — returns dirty rects; skips if unchanged)
[ID3D11Texture2D (BGRA8, GPU VRAM)]
        │
        ▼ (D3D11 Video Processor / Shader — stays on GPU)
[ID3D11Texture2D (NV12, GPU VRAM)]
        │
        ▼ (Media Foundation Low-Latency H.264 MFT or Direct NVENC D3D11; no B-frames; IDR on PLI)
[Compressed H.264 Annex-B NAL Units (SPS/PPS + IDR/P-Frame)]
        │
        ▼ (libdatachannel H264RtpPacketizer + RtcpSrReporter + RtcpNackResponder)
[SRTP-Encrypted UDP/TCP WebRTC Media Stream]
        │
   ┌────┴────────────────────────────────────────┐
   ▼ (Android)                                   ▼ (iOS)
[MediaCodec HW Decoder]                   [VideoToolbox HW Decoder]
   │                                             │
   ▼ (SurfaceTexture / EglBase)                  ▼ (CVPixelBuffer)
[SurfaceViewRenderer]                     [RTCMTLVideoView (Metal)]
```

### Adaptive Bitrate (ABR) Loop
- `WebRtcCore.dll` reads RTCP Receiver Reports (packet loss %, RTT estimate, jitter, NACK count) every 500 ms.
- When packet loss > 3% or RTT spikes sharply: step down target bitrate by 20% (clamped to floor, e.g., 1 Mbps); if sustained, optionally step FPS `60 -> 30 -> 15`.
- When loss < 0.5% and RTT is stable for 3 seconds: probe upward by +10% until user-selected cap.
- PLI (Picture Loss Indication) requests trigger an immediate IDR keyframe (rate-limited to avoid storms).

---

## 5. Touch Coordinate Mapping Mathematics

Every platform implements the exact same pure function, verified by shared test vectors in `shared/schemas/`:

Given:
- Mobile view size: $(W_v, H_v)$
- Decoded video stream resolution: $(W_s, H_s)$
- Local pinch-zoom scale: $Z \ge 1.0$, pan offset: $(P_x, P_y)$
- Active Windows target monitor virtual desktop rectangle: $(M_x, M_y, M_w, M_h)$ (note $M_x, M_y$ may be **negative** for monitors left/above the primary display!)
- Virtual desktop total bounding rectangle: $(D_x, D_y, D_w, D_h)$ from `GetSystemMetrics(SM_XVIRTUALSCREEN..SM_CYVIRTUALSCREEN)`

**Step 1 (Mobile — Letterbox & Zoom Inverse):**
1. Compute fitted base rectangle inside $(W_v, H_v)$ preserving $W_s / H_s$:
   - Aspect-fit scale $s = \min(W_v / W_s,\; H_v / H_s)$
   - Unzoomed image size: $(W_i, H_i) = (s W_s,\; s H_s)$
   - Unzoomed origin: $(O_x, O_y) = ((W_v - W_i)/2,\; (H_v - H_i)/2)$
2. Invert local zoom/pan around view center $(C_x, C_y)$ to map touch point $(t_x, t_y)$ back to unzoomed view space $(u_x, u_y)$.
3. Normalize to monitor coordinates:
   $$n_x = \frac{u_x - O_x}{W_i}, \quad n_y = \frac{u_y - O_y}{H_i}$$
   Clamp or ignore touches outside $[0, 1]^2$ (letterbox bars).

**Step 2 (Windows — Monitor to `SendInput` Absolute Virtual Desk):**
1. Target pixel on virtual desktop:
   $$px = M_x + n_x \cdot M_w, \quad py = M_y + n_y \cdot M_h$$
2. Convert to Win32 `SendInput` normalized range `[0, 65535]`:
   $$dx = \text{round}\left(\frac{(px - D_x) \cdot 65535}{\max(1, D_w - 1)}\right), \quad dy = \text{round}\left(\frac{(py - D_y) \cdot 65535}{\max(1, D_h - 1)}\right)$$
3. Call `SendInput` with `MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`.

---

## 6. Connection Modes & Signaling Flow

### 6.1 Pairing & Authentication Ceremony (Both LAN & Remote)

```mermaid
sequenceDiagram
    participant PC as Windows PC Agent
    participant Mobile as Android / iOS App

    Note over PC: User opens "Pair New Device"
    PC->>PC: Generate ephemeral token (256-bit, 120s TTL, single-use)
    PC-->>Mobile: Display QR Code (pcId, lanUrls, remoteUrl, certFingerprint, token)
    Mobile->>Mobile: Generate device keypair in Keystore / Keychain
    Mobile->>PC: WSS Connect (pin certFingerprint) + pair_request(token, deviceName, pubKey)
    PC->>PC: Verify token valid & unused; show 6-digit SAS code / Approve prompt
    Note over PC: User approves pairing
    PC-->>Mobile: pair_confirm(pairedDeviceId, pcPubKey)
    Note over PC,Mobile: Both store trust entry securely (DPAPI / Keystore / Keychain)

    Note over PC,Mobile: Subsequent Sessions
    Mobile->>PC: auth_hello(pairedDeviceId, nonceC)
    PC-->>Mobile: auth_challenge(nonceS, sigPC)
    Mobile->>PC: auth_response(sigMobile over nonceS + nonceC)
    PC->>PC: Verify signature -> mark session AUTHORIZED
    PC-->>Mobile: Ready for WebRTC Offer/Answer & Authorized Input
```

### 6.2 ICE Selection Priority (Offline-First + Mode C)
1. **Mode A & B (LAN Only):** Mobile connects directly to PC's embedded WSS server (`_pctouch._tcp.local` or saved LAN IP). Zero internet traffic. Host ICE candidates only.
2. **Mode C (Remote Access, Opt-In):**
   - PC and Mobile connect outbound to the configured signaling server over WSS.
   - Backend validates device isn't revoked and issues short-lived **TURN REST credentials** (HMAC-SHA1, e.g., 1-hour TTL).
   - ICE gathers **Host (LAN)** -> **srflx (STUN)** -> **relay (TURN)** candidates automatically preferring direct LAN, then P2P, then TURN relay.

---

## 7. Security Boundaries & Trust Guarantees

| Boundary | Enforcement Mechanism |
|---|---|
| **Transport Encryption** | TLS 1.2+/1.3 for WSS signaling (cert-pinned on LAN, CA-verified on Remote). WebRTC DTLS-SRTP for video and DTLS-SCTP for control/input. |
| **Input Authorization** | `InputController` accepts events only from a verified `SessionContext` with `IsAuthorized == true` and matching `sessionId`. Unauthenticated messages are dropped and logged. |
| **Remote Exposure** | Remote Access toggle defaults to **OFF** on fresh install. Outbound WSS only activates when user explicitly enables it. |
| **Device Revocation** | Deleting a device from PC-Touch UI removes its public key from the trust store, immediately terminates any active session, and notifies the optional backend revocation list. |
| **Secret Hygiene** | Keys/tokens stored in Windows DPAPI, Android Keystore, and iOS Keychain. No static TURN passwords, signing keys, or `.p12`/`.jks`/`.mobileprovision` files in Git. |
| **PC Owner Control** | Always-visible tray icon & active-session notification banner with one-click **Disconnect** and global **Pause/Disable Remote Access** hotkey/button. |

---

## 8. Shared Protocol Channels

| Channel | Transport | Ordering / Reliability | Purpose |
|---|---|---|---|
| **Signaling** | WSS (JSON, schema-validated) | Reliable, Ordered | Discovery confirmation, pairing, auth challenge, SDP offer/answer, ICE candidates, session teardown. |
| **Video Media** | WebRTC RTP (SRTP) | Low-latency, Unordered/NACK | H.264 Annex-B video stream from PC to Mobile. |
| **Input DataChannel (`input`)** | WebRTC SCTP | Low-latency (`ordered: true`, low retransmit for move; reliable for clicks/keys) | Pointer moves, clicks, wheel scroll, keyboard scancodes/Unicode. |
| **Control DataChannel (`control`)** | WebRTC SCTP | Reliable, Ordered | Mode switch (Mirror/Extend), monitor list, resolution/FPS/orientation requests, clipboard (future), ping/RTT heartbeat, stats, graceful disconnect. |

---

## 9. Failure Recovery & Edge Cases

- **Wi-Fi Handoff / Transient Drop:** Client detects ICE `disconnected`/`failed` or heartbeat miss -> enters exponential backoff reconnect (0.5 s, 1 s, 2 s, 4 s, cap 10 s), re-runs challenge-response auth, re-requests IDR frame.
- **Monitor Topology Change (Plug/Unplug/Rotate/Mode B Toggle):** `DXGI_ERROR_ACCESS_LOST` / `WM_DISPLAYCHANGE` pauses capture cleanly, recreates `IDXGIOutputDuplication` and encoder if resolution changed, pushes new `display_info` message over `control` channel.
- **Decoder Crash/Stall (Android `MediaCodec`):** Watchdog detects no rendered frames while packets arrive -> resets decoder surface & sends RTCP PLI for fresh SPS/PPS/IDR.
- **Mobile Backgrounding:** Suspends rendering cleanly, sends `stream_pause` control message so PC drops encoding to 0 FPS (saving battery/CPU/bandwidth), resumes with IDR on foreground.
- **Windows Shutdown / Sleep:** Cleanly tears down virtual monitor (optional restore setting), closes WebRTC session, notifies client `session_terminate(reason)`.
