# DataChannel Protocol v1 (Input & Control)

**Transport:** WebRTC SCTP DataChannels (encrypted via DTLS)  
**Protocol Version:** `1`  
**Schema:** `shared/schemas/control-v1.schema.json`

Two separate DataChannels are opened by the PC Agent inside the WebRTC session:

| Channel Label | Reliability / Ordering | Payload Format | Purpose |
|---|---|---|---|
| `input` | Ordered (`ordered: true`); `maxRetransmits: 0` optional for pure move stream (we use ordered reliable v1 for click/key safety and coalesce high-rate moves client-side to 120 Hz) | **Compact Binary (little-endian)** | Touch, mouse, wheel, keyboard, release-all failsafe. |
| `control` | Ordered, Reliable | **UTF-8 JSON** | Mode switch, monitor list, display geometry, stream quality, pause/resume, ping/pong, stats. |

---

## 1. Binary Input Channel (`input`)

Designed for ultra-low overhead at up to 120 Hz with zero JSON allocation per touch move. All multi-byte integers and IEEE-754 floats are **little-endian**.

### Common Header (4 bytes)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0` | 1 | `uint8` | `version` | Must be `1`. |
| `1` | 1 | `uint8` | `msgType` | Packet type opcode (below). |
| `2` | 2 | `uint16` | `flags` | Bit flags (packet-specific; `0` if unused). |

### Packet Types

#### `0x01` — `POINTER_ABS` (Direct Touch Mode — 16 bytes total)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x01`, `flags`: bit0=`move`, bit1=`down`, bit2=`up`, bit3=`cancel` |
| `4` | 1 | `uint8` | `button` | `0`=none, `1`=left, `2`=right, `3`=middle |
| `5..7` | 3 | `uint8[3]` | `reserved` | Zero. |
| `8..11` | 4 | `float32` | `nx` | Normalized X in target monitor `[0.0 .. 1.0]`. |
| `12..15` | 4 | `float32` | `ny` | Normalized Y in target monitor `[0.0 .. 1.0]`. |

#### `0x02` — `POINTER_REL` (Mouse / Trackpad Mode — 12 bytes total)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x02`, `flags`: `0` |
| `4..7` | 4 | `float32` | `dx` | Relative horizontal delta (logical pixels). |
| `8..11` | 4 | `float32` | `dy` | Relative vertical delta (logical pixels). |

#### `0x03` — `MOUSE_BUTTON` (8 bytes total)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x03`, `flags`: `0` |
| `4` | 1 | `uint8` | `button` | `1`=left, `2`=right, `3`=middle, `4`=x1, `5`=x2 |
| `5` | 1 | `uint8` | `action` | `0`=up, `1`=down, `2`=click, `3`=double_click |
| `6..7` | 2 | `uint16` | `reserved` | Zero. |

#### `0x04` — `WHEEL_SCROLL` (12 bytes total)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x04`, `flags`: `0` |
| `4..7` | 4 | `float32` | `deltaX` | Horizontal scroll units (positive = right). |
| `8..11` | 4 | `float32` | `deltaY` | Vertical scroll units (positive = up, matching Windows `WHEEL_DELTA` sign). |

#### `0x05` — `KEY_SCANCODE` (8 bytes total)
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x05`, `flags`: bit0=`isExtended` (`0xE0` prefix) |
| `4..5` | 2 | `uint16` | `scanCode` | Windows Set-1 hardware scan code (e.g., `0x1E` = A, `0x1C` = Enter). |
| `6` | 1 | `uint8` | `action` | `0`=up, `1`=down |
| `7` | 1 | `uint8` | `modifiers` | Bitmask: `1`=Ctrl, `2`=Shift, `4`=Alt, `8`=Win/Super |

#### `0x06` — `KEY_UNICODE` ( Variable: `6 + byteLen` bytes, max `6 + 256`)
Used for soft-keyboard composed text, emojis, and non-ASCII characters.
| Offset | Size | Type | Field | Description |
|---|---|---|---|---|
| `0..3` | 4 | Header | — | `v=1`, `type=0x06`, `flags`: `0` |
| `4..5` | 2 | `uint16` | `byteLen` | UTF-8 byte length (`1..256`). |
| `6..` | `byteLen` | `utf8` | `text` | UTF-8 string injected via `KEYEVENTF_UNICODE`. |

#### `0x07` — `RELEASE_ALL` (4 bytes total)
Immediately releases all held mouse buttons and keyboard keys/modifiers. Sent on backgrounding, app interruption, or touch cancel.

### Validation Rules (PC `InputController`)
- Drop packets if `session.isAuthorized != true`.
- Reject packets with `version != 1`, unknown `msgType`, invalid byte length, `NaN`/`Infinity` floats, or `nx`/`ny` outside `[0.0, 1.0]` (after rejecting out-of-range rather than wrapping).
- Enforce `KEY_UNICODE` `byteLen <= 256` and valid UTF-8.
- Clamp `POINTER_REL` deltas to `[-2000, 2000]` per packet to avoid runaway injection.

---

## 2. JSON Control Channel (`control`)

Same envelope shape as signaling (`{ v: 1, type, id, ts, payload }`), max size **16 KiB**.

| `type` | Direction | Payload Summary |
|---|---|---|
| `display_list` | PC → Mobile | List of physical/virtual monitors (`id`, `name`, `isPrimary`, `isVirtual`, `x`, `y`, `width`, `height`, `dpiScale`, `refreshRate`), active monitor ID, mode (`mirror`/`extend`), virtual desktop bounds (`vx`, `vy`, `vw`, `vh`). |
| `select_mode` | Mobile → PC | `{ mode: "mirror" \| "extend", monitorId?: string, virtualWidth?: int, virtualHeight?: int, orientation?: "portrait" \| "landscape" }` |
| `stream_config` | Mobile → PC | `{ width: 1280\|1920\|2560, height: 720\|1080\|1440, fps: 15\|30\|60, maxBitrateKbps?: int }` |
| `stream_state` | PC → Mobile | `{ activeMonitorId, mode, width, height, fps, bitrateKbps, encoder: "nvenc"\|"qsv"\|"amf"\|"openh264", paused: bool }` |
| `stream_pause` | Mobile → PC | `{ paused: bool }` (sent on mobile background/foreground to save CPU/battery). |
| `request_keyframe` | Mobile → PC | `{}` (backup to RTCP PLI when decoder resets). |
| `ping` | Either → Peer | `{ seq: int }` |
| `pong` | Either → Peer | `{ seq: int, recvTs: int }` (used for RTT measurement). |
| `stats_report` | Either → Peer | `{ fps, bitrateKbps, packetLossPct, rttMs, jitterMs, decodeTimeMs?, encoder? }` |
| `control_error` | PC → Mobile | `{ code, message }` (e.g., `VIRTUAL_DISPLAY_UNAVAILABLE`, `UNSUPPORTED_RESOLUTION`). |
