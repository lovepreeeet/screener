# PC-Touch — Security Threat Model

**Version:** 1.0  
**Last Updated:** 2026-12-31

---

## 1. Security Objectives

1. Only devices explicitly approved by the Windows PC owner may view the screen or send input.
2. All signaling, video streams, and control/input messages are encrypted in transit.
3. Remote Access (Mode C) is disabled by default and never auto-enabled.
4. No private keys, passwords, TURN secrets, or signing certificates exist in source control.
5. The PC owner can immediately observe, terminate, and revoke any active or paired device.

---

## 2. Trust Boundaries

| Boundary | Components | Protection |
|---|---|---|
| **TB-1: Unpaired LAN Client -> PC Agent** | mDNS + embedded WSS (`wss://<lan-ip>:<port>/ws`) | TLS certificate fingerprint pinned via QR (`certFp`); pairing token single-use, 120 s TTL, 256-bit entropy, 6-digit SAS owner approval required. |
| **TB-2: Paired Client -> Session** | `auth_hello` / `auth_challenge` / `auth_response` | Mutual Ed25519/ECDSA signature over fresh random nonces (`>= 16`–32 B); zero video/input before verification passes. |
| **TB-3: Media & Input Transport** | WebRTC (`libdatachannel` <-> `stream-webrtc` / `stasel/WebRTC`) | DTLS-SRTP (video) + DTLS-SCTP (DataChannels). |
| **TB-4: Local IPC (UI <-> Agent <-> Service)** | Named Pipe (`PC-Touch.UI` <-> `PC-Touch.Agent`) | Restricted Windows DACL (current interactive user + `SYSTEM` only). |
| **TB-5: Optional Remote Signaling / TURN** | Node.js WSS + `coturn` | Opt-in only (OFF by default). Signaling server relays ciphertext/SDP only — never sees screen frames or device private keys. TURN credentials are HMAC-SHA1 ephemeral (<= 1 h TTL). |
| **TB-6: OS Input Injection (`SendInput`)** | `InputController` | Drops all packets unless `SessionContext.IsAuthorized == true`; bounds-checks floats, lengths, and UTF-8; auto-releases held keys/buttons on disconnect or 3 s heartbeat timeout. |

---

## 3. STRIDE Threat Analysis

| Category | Threat | Mitigation |
|---|---|---|
| **Spoofing** | Rogue PC on Wi-Fi impersonates paired PC | Mobile pins PC `certFp` (LAN) and verifies `sigPC` against stored `pcPubKey`. |
| **Spoofing** | Rogue device reuses old pairing QR | Single-use 120 s token invalidated on first use, reject, or 5 failed attempts. |
| **Tampering** | Modified input/control packet over Wi-Fi/Internet | DTLS-SRTP / DTLS-SCTP integrity protection + strict schema/binary bounds validation. |
| **Repudiation / Stealth** | Hidden remote viewing without owner awareness | Always-visible tray indicator, active-session toast/banner, session audit log, one-click Terminate & Revoke. |
| **Information Disclosure** | Passive sniffing of screen stream or keystrokes | Mandatory WSS + DTLS-SRTP encryption; plaintext `ws://` rejected by schema and clients. |
| **Information Disclosure** | Stolen credential file in repo or device storage | `.gitignore` blocks keys/certs/profiles; tokens stored via Windows DPAPI, Android Keystore, and iOS Keychain. |
| **Denial of Service** | Flood of signaling / pairing attempts | Per-IP rate limiting on LAN WSS & Backend, 64 KiB max signaling message size, 16 KiB max control message size, token lockout after 5 failures. |
| **Elevation of Privilege** | Session 0 service misused or compromised | Minimal Session 0 watchdog spawns interactive agent with strict IPC ACLs; UAC Secure Desktop (`Winlogon`) intentionally remains OS-isolated. |

---

## 4. Direct Distribution / Third-Party Sideloading Risks

Because PC-Touch will not be published on Google Play or the Apple App Store:

- **Android APK:** Users must download the APK from a trusted release channel and verify SHA-256 checksums (`releases/SHA256SUMS.txt`). Release APK keystore stays outside Git.
- **iOS Unsigned `.ipa` (No Registered Apple Developer Account):**
  - The user will install using third-party sideloaders (**Sideloadly**, **AltStore**, or **SideStore**) with a personal Apple ID.
  - **Apple OS limits still apply:** 7-day certificate expiration (must refresh), max 3 sideloaded apps per free Apple ID, and Developer Mode enabled on iOS 16+.
  - **Security guidance:** Never enter your Apple ID password into untrusted third-party web-signing services or download pre-resigned IPAs from unknown websites. Only use reputable local open-source/official tools (AltStore, SideStore, Sideloadly) and verify the `.ipa` SHA-256 checksum before sideloading.
  - **Keychain Note:** When re-signing with a personal Apple ID, free provisioning alters the bundle identifier suffix; AltStore/Sideloadly handle this consistently across refreshes so Keychain pairing persists as long as the same tool/Apple ID is used.
- **Windows Virtual Display Driver:** Only install production-signed drivers (e.g., SignPath-signed `MttVDD`) or properly Attestation/EV-signed builds — never recommend disabling Secure Boot or enabling Test Signing Mode globally for end users.
