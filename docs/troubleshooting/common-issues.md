# Troubleshooting Guide

## Windows
- **`Native media DLL missing` / no video yet:** `CaptureCore.dll`, `EncoderCore.dll`, and `WebRtcCore.dll` must be compiled with MSVC C++ + Windows 10/11 SDK (`scripts/build/build-windows.ps1`).
- **UDP port `SocketException (10013)`:** Hyper-V/WSL2 reserves ranges inside `49152–65535`. PC-Touch uses `TCP 41952` and `UDP 41953` by default; even if UDP discovery is blocked, QR pairing still works.
- **Black screen over Netflix / DRM content:** Expected OS behavior — DXGI Desktop Duplication blocks HDCP/DRM-protected surfaces.
- **Cannot click elevated/Administrator window or UAC prompt:** Windows UIPI blocks standard-privilege input injection into higher-integrity windows, and `Winlogon` Secure Desktop blocks remote apps completely by OS design.
- **Mode B shows `VDD Not Installed`:** Install the signed driver via `winget install --id=VirtualDrivers.Virtual-Display-Driver -e`.

## Android
- **Cannot connect over Wi-Fi:** Ensure both devices share the same subnet, Windows Firewall rule allows `TCP 41952` on **Private** network profile, and the PC's Wi-Fi profile is set to **Private** (not Public).
- **QR says expired / invalid:** Tokens expire after 120 seconds and are single-use. Click **Generate New QR** on Windows.
- **Certificate pin mismatch:** If Windows regenerated `trust.dat`, tap **Unpair** on Android and scan the new QR code.
- **Black screen after backgrounding:** Switch out and back or reconnect; `stream_pause` sends a fresh IDR request on resume.

## iOS (Third-Party Sideloading)
- **`Unable to Verify App` after 7 days:** Expected Apple free-ID expiry. Refresh in Sideloadly, AltStore, or SideStore before day 7.
- **`Developer Mode Required`:** On iOS 16+, go to **Settings → Privacy & Security → Developer Mode → ON** and reboot.
- **`Local Network` permission denied:** Go to **Settings → PC-Touch → Local Network → ON**.
- **3-app limit reached:** Apple allows at most 3 active sideloaded apps per free Apple ID.

## Remote Access (Mode C)
- **`PC_OFFLINE` error:** Confirm **Enable Remote Access** is ON in Windows PC-Touch UI and `RemoteSignalingUrl` uses `wss://`.
- **Connects on Wi-Fi but fails on mobile data:** Symmetric carrier NAT requires `coturn` running with open `3478/udp`, `3478/tcp`, and `49160–49200/udp`, plus matching `TURN_SECRET` and `PUBLIC_IP`.
