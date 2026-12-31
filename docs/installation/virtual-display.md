# Extended Display Mode (Mode B) — Virtual Display Driver Guide

PC-Touch implements **Mode B (Extended Display)** via Windows **Indirect Display Driver Class Extension (`IddCx`)** behind the pluggable `IVirtualDisplayProvider` interface (`windows/VirtualDisplay/`).

## Recommended Production Driver (No Test Signing Required)

Because Windows 10/11 blocks unsigned root-enumerated WDDM display drivers unless **Test Signing Mode** is enabled (which conflicts with Secure Boot), PC-Touch integrates the open-source, **MIT-licensed**, **SignPath production-signed** driver:

- **Project:** `VirtualDrivers/Virtual-Display-Driver` (`MttVDD`)
- **Install via WinGet (run in PowerShell):**
  ```powershell
  winget install --id=VirtualDrivers.Virtual-Display-Driver -e
  ```
- **Config File:** `C:\VirtualDisplayDriver\vdd_settings.xml` (PC-Touch writes matching portrait/landscape resolutions automatically when writable, and always applies live resolution/orientation changes via Windows `ChangeDisplaySettingsExW` / `SetDisplayConfig`!).

## How Mode B Works

1. Open **PC-Touch** on Windows and verify the **Virtual Display** status badge shows **Driver Ready** (or click Mode B on the mobile app).
2. Switch from **Mode A (Mirror)** to **Mode B (Extend)**.
3. Windows extends the desktop onto the virtual `MttVDD` monitor.
4. Drag any window from your physical monitor onto the virtual monitor — it appears on your phone/tablet!
5. Direct Touch coordinates automatically map strictly to the **selected virtual monitor's bounds** (including negative `X`/`Y` positions when positioned left/above the primary display).
6. When the session disconnects, `VirtualDisplayManager.CleanupOnDisconnect()` restores primary-only topology so no windows remain stranded off-screen.

## Optional: Custom Owned IddCx Driver Track

If you later acquire a commercial **EV Code Signing Certificate** + Microsoft Partner Center Attestation Signing (or join SignPath Foundation for an open-source fork), you can implement a custom `IVirtualDisplayProvider` inside `windows/VirtualDisplay/CustomIddCx/` without changing `PC-Touch.Core`, `ScreenCapture`, `InputController`, Android, or iOS.
