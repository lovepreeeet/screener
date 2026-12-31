# Developer Environment Setup (Phase 0)

This guide documents how to prepare this Windows 10 Pro machine to build **PC-Touch** (Windows Agent, Backend, and Android APK). iOS `.ipa` builds run on a **GitHub Actions `macos-latest` runner** because Xcode requires macOS.

> **Disk Space Warning:** Drive `E:` has only ~39.8 GB free. Install heavy toolchains (Visual Studio Build Tools, vcpkg cache, Android SDK) on **`D:`** (~141 GB free) or **`C:`** (~103 GB free).

---

## 1. Check Current Environment

Run anytime (read-only, makes no changes):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build/verify-env.ps1
```

## 2. Already Installed on This PC

- `Node.js v22.22.0` & `npm 10.9.4`
- `Git 2.53.0`
- `Python 3.12.10`
- `Docker 29.6.2` (WSL2 backend — for local `coturn` testing)
- `winget v1.30.320`
- `.NET Runtime 10.0.16` *(runtime only — SDK still required)*

## 3. Required Installs (Preview / Apply)

Preview exact commands (dry-run, installs nothing):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build/install-deps.ps1
```

Install via `winget` (will trigger Windows UAC prompts; run in an elevated PowerShell):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build/install-deps.ps1 -Apply -SdkDrive D
```

What gets installed:
1. **.NET 10 SDK** (`Microsoft.DotNet.SDK.10`) — builds `PC-Touch.Service`, `PC-Touch.Agent`, `PC-Touch.UI`.
2. **Visual Studio 2022 Build Tools** (`Microsoft.VisualStudio.2022.BuildTools`) with C++ Desktop workload + Windows 10/11 SDK (`cl.exe`, MSBuild, `signtool.exe`).
3. **CMake** (`Kitware.CMake`) & **Ninja** (`Ninja-build.Ninja`) — builds native C++ DLLs.
4. **Inno Setup 6** (`JRSoftware.InnoSetup`) — builds `PC-Touch-Setup-x64.exe` installer.
5. **Eclipse Temurin JDK 17** (`EclipseAdoptium.Temurin.17.JDK`) — Gradle & Android build.
6. **Android SDK (`D:\Android\Sdk`)**: `cmdline-tools`, `platform-tools` (`adb`), `platforms;android-35`, `build-tools;35.0.0`.
7. **`vcpkg` (`D:\vcpkg`)**: installs `libdatachannel[srtp]:x64-windows` (for `WebRtcCore.dll`).

## 4. iOS Build & Sideloading (No Paid Apple Developer Account)

Since you do not have a macOS machine or registered Apple Developer account:

1. Push the repository to **GitHub** (public repo = unlimited free macOS minutes; private repo = free tier allowance).
2. In Phase 6, `.github/workflows/build-ios.yml` compiles an **unsigned sideload-ready `PC-Touch-unsigned.ipa`** on `macos-latest`.
3. Download the `.ipa` artifact on Windows and install onto your iPhone using **Sideloadly**, **AltStore**, or **SideStore** with your free Apple ID (requires iOS 16+ Developer Mode; Apple enforces a **7-day expiry** and **3-app cap** for free IDs).
