# iOS Direct Installation & Sideloading Guide

Because **PC-Touch** is not distributed on the Apple App Store and Apple does not allow unsigned apps to run natively on non-jailbroken iPhones, you must **locally sign the unsigned `.ipa`** using your own Apple ID.

> **Reality Check:** Avoiding the App Store does **not** bypass Apple's signing rules, and compiling an iOS `.ipa` requires **macOS + Xcode**. We build `PC-Touch-unsigned.ipa` automatically using GitHub Actions' `macos-latest` runner.

---

## Step 1 — Build `PC-Touch-unsigned.ipa` (Free via GitHub Actions)

1. Push the `PC-Touch/` repository to GitHub (public repo = free unlimited macOS minutes; private repo = free monthly allowance).
2. Open **Actions → Build iOS IPA → Run workflow**.
3. When the green run completes, download the **`PC-Touch-unsigned-ipa`** artifact zip and extract **`PC-Touch-unsigned.ipa`** on your Windows PC.
4. *(Alternative if you ever have a Mac)*: Run `./scripts/build/build-ios.sh`.

---

## Step 2 — Prepare Your iPhone (One-Time)

1. On your iPhone running **iOS 16 or newer**, connect via USB to your Windows PC and tap **Trust** when prompted.
2. After sideloading the app once (Step 3), enable:
   - **Settings → Privacy & Security → Developer Mode → ON** (reboot required).
   - **Settings → General → VPN & Device Management → Developer App → Trust `<your Apple ID>`**.

---

## Step 3 — Install Using a Free Apple ID (Third-Party Sideloaders)

### Option A: Sideloadly (Simplest on Windows)
1. Download **Sideloadly** only from its official site (`sideloadly.io`).
2. Connect your iPhone over USB (Wi-Fi refresh supported after initial USB setup).
3. Drag `PC-Touch-unsigned.ipa` into Sideloadly.
4. Enter your free Apple ID (consider using a dedicated/secondary Apple ID if you prefer) and click **Start**.
5. Sideloadly signs the `.ipa` locally on your PC using Apple's official development signing endpoint and installs it.

### Option B: AltStore / SideStore (Automatic Refresh)
- **AltStore:** Install `AltServer` on Windows → install AltStore on iPhone → open AltStore → `+` → select `PC-Touch-unsigned.ipa`. Refreshes automatically over Wi-Fi whenever your PC is on.
- **SideStore:** Lets you refresh on-device over a local WireGuard loopback VPN without needing your Windows PC running.

---

## Apple Free Apple ID Restrictions (No Paid Developer Account)

| Limit | Free Apple ID | Paid Apple Developer (\$99/yr, Optional) |
|---|---|---|
| **Certificate Expiry** | **7 days** (must refresh before expiring) | **365 days** (1 year) |
| **Max Active Sideloaded Apps** | **3 apps** total per device | Effectively unlimited |
| **App ID Limit** | 10 App IDs per 7 days | Unlimited |
| **OTA Web Install (`itms-services://`)** | Not supported | Supported (Ad Hoc, up to 100 UDIDs/yr) |

## Security Warnings
- **Never** upload your Apple ID password to random web-based "free iOS signing" websites or install pre-signed IPAs from untrusted sources.
- Keep your Apple ID credentials local inside Sideloadly / AltServer / SideStore only.
- Verify the SHA-256 checksum of `PC-Touch-unsigned.ipa` printed in the GitHub Actions log before installing.
