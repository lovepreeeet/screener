# Coordinate Mapping Specification v1

All three clients (**Windows C#**, **Android Kotlin**, **iOS Swift**) MUST implement this exact mapping so Direct Touch stays pixel-accurate across letterboxing, portrait/landscape rotation, pinch-zoom, panning, and multi-monitor Extended Display setups (including negative monitor offsets).

Reference test vectors live in `shared/schemas/coordinate-vectors.json` and are validated by `shared/schemas/test/validate.test.js`.

---

## Step 1 — Mobile View to Normalized Monitor Coordinates `(nx, ny)`

Inputs:
- View size: `viewW > 0`, `viewH > 0` (logical pixels/dp/pt)
- Decoded video stream size: `streamW > 0`, `streamH > 0`
- Pinch zoom scale: `zoom >= 1.0`
- Pan offset in view space: `panX`, `panY` (translation applied *after* scaling around view center `(viewW/2, viewH/2)`)
- Touch location in view space: `touchX`, `touchY`

Formula:
```text
fitScale = min(viewW / streamW, viewH / streamH)
imgW = streamW * fitScale
imgH = streamH * fitScale
originX = (viewW - imgW) / 2
originY = (viewH - imgH) / 2

centerX = viewW / 2
centerY = viewH / 2

// Invert zoom + pan around view center
unzoomedX = ((touchX - centerX - panX) / zoom) + centerX
unzoomedY = ((touchY - centerY - panY) / zoom) + centerY

nx = (unzoomedX - originX) / imgW
ny = (unzoomedY - originY) / imgH
```

Result:
- If `0 <= nx <= 1` and `0 <= ny <= 1`: valid hit inside video image (`inside = true`).
- Otherwise: touch landed inside a letterbox/pillarbox bar (`inside = false`) — ignore click injection!

*Note on screen rotation:* When the device rotates, Android/iOS update `viewW`/`viewH` automatically. If the stream itself is rotated relative to the display, rotate `(streamW, streamH)` to the rendered orientation before computing `fitScale`.

---

## Step 2 — Windows Normalized `(nx, ny)` to `SendInput` Virtual Desktop

Inputs:
- Normalized touch: `nx`, `ny` in `[0.0, 1.0]`
- Active captured monitor bounds: `monX`, `monY`, `monW > 0`, `monH > 0` (from `MONITORINFO.rcMonitor`; note `monX` or `monY` may be negative!)
- Total Windows virtual screen bounds: `deskX`, `deskY`, `deskW > 0`, `deskH > 0` (from `GetSystemMetrics(SM_XVIRTUALSCREEN..SM_CYVIRTUALSCREEN)`)

Formula:
```text
pixelX = monX + nx * (monW - 1)
pixelY = monY + ny * (monH - 1)

absX = round(((pixelX - deskX) * 65535) / max(1, deskW - 1))
absY = round(((pixelY - deskY) * 65535) / max(1, deskH - 1))

absX = clamp(absX, 0, 65535)
absY = clamp(absY, 0, 65535)
```

Send with Win32 `SendInput`:
`dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`

### Edge Case Note
Using `(monW - 1)` guarantees that `nx = 0.0` lands on the exact first pixel (`monX`) and `nx = 1.0` lands on the exact last pixel (`monX + monW - 1`) without spilling 1 pixel onto an adjacent monitor!
