# Windows Installation Guide

## Requirements
- Windows 10 (64-bit, Build 19041+) or Windows 11 (64-bit).
- Private/Home Wi-Fi network (for Mode A & Mode B).
- Optional for Mode B (Extended Display): MIT-licensed, SignPath-signed virtual display driver (`VirtualDrivers.Virtual-Display-Driver`).

## Install
1. Run `releases/windows/PC-Touch-Setup-x64.exe` (self-contained — no separate .NET runtime required).
2. Keep the **Windows Firewall** option checked so Private network traffic on **TCP `41952`** (WSS signaling) and **UDP `41953`** (LAN discovery) is permitted.
3. For **Mode B (Extended Display)**, install the signed virtual display driver once:
   ```powershell
   winget install --id=VirtualDrivers.Virtual-Display-Driver -e
   ```
4. Launch **PC-Touch** from the Start Menu or Desktop shortcut.
5. Click **Generate New QR** and scan it from the PC-Touch mobile app, then confirm the matching **6-digit SAS code** on Windows.

## Important Security Defaults
- **Remote Access (Mode C) is OFF by default.** Do not enable it unless you deploy your signaling + `coturn` server (`docs/networking/remote-access-setup.md`).
- Use **Terminate Selected Session** or **Revoke Selected Device** anytime inside the PC-Touch window.
- Uninstall cleanly removes the app and both Windows Firewall rules.

## Native C++ Media DLL Status
*(If building from source)*: Run `D:\setup\vs_BuildTools.exe` in an Administrator PowerShell to install MSVC C++ + Windows SDK, then run `D:\vcpkg\vcpkg.exe install libdatachannel[srtp]:x64-windows`, `scripts/build/build-windows.ps1`, and `scripts/release/package-all.ps1` so `CaptureCore.dll`, `EncoderCore.dll`, and `WebRtcCore.dll` are bundled directly inside the `.exe` installer.
