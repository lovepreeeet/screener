# Android APK Installation Guide

## Artifacts
Located in `releases/android/`:
- `PC-Touch-debug.apk` (**26.7 MB**) — signed with debug key, ready to install immediately for testing.
- `PC-Touch-release-unsigned.apk` (**24.3 MB**) — unsigned release build (sign with your own external keystore before wide distribution).

## Option 1: Direct Install on Phone
1. Verify SHA-256 against `releases/SHA256SUMS.txt`.
2. Transfer `PC-Touch-debug.apk` to your Android device (Android 8.0 / API 26+).
3. Tap the file → allow **Install unknown apps** for your file manager/browser once → install.

## Option 2: Install via `adb` (USB Debugging)
```powershell
D:\Android\Sdk\platform-tools\adb.exe install -r e:\mirroring\PC-Touch\releases\android\PC-Touch-debug.apk
```

## Pairing & Control
1. Connect phone and PC to the same Wi-Fi network.
2. Open **PC-Touch** on Android → tap **Scan PC QR** (or **Paste QR JSON**).
3. Approve the matching 6-digit SAS code on Windows.
4. Use **Touch** (Direct Touch) or **Mouse** (Trackpad) from the collapsible top toolbar.
   - Single tap: Left click · Double tap: Double click · Long press: Right click
   - Drag: Click & drag · Two-finger swipe: Scroll · Pinch: Local zoom/pan
   - **Keys**: Virtual text/keyboard input; physical Bluetooth keyboards forward scancodes automatically.
