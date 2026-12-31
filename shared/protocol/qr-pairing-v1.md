# QR Pairing Payload v1

**Encoding:** UTF-8 JSON inside a QR code (Error Correction Level M recommended)  
**Protocol Version:** `1`  
**Schema:** `shared/schemas/qr-pairing-v1.schema.json`

When the PC owner clicks **"Pair New Device"** in `PC-Touch.UI`, the PC Agent generates a short-lived QR code containing **no permanent secrets or passwords**.

---

## Payload Format

```json
{
  "v": 1,
  "pcId": "550e8400-e29b-41d4-a716-446655440000",
  "pcName": "WORKSTATION-PC",
  "lanUrls": [
    "wss://10.244.188.64:41952/ws"
  ],
  "remoteUrl": null,
  "certFp": "SHA256:4A:7F:9C:...",
  "token": "b64url-32-random-bytes",
  "exp": 1735657320000
}
```

| Field | Type | Required | Description |
|---|---|---|---|
| `v` | `integer` | Yes | Always `1`. |
| `pcId` | `string` | Yes | Stable UUID identifying the PC installation. |
| `pcName` | `string` | Yes | Human-friendly PC display name (`1..64` chars). |
| `lanUrls` | `string[]` | Yes | One or more `wss://` LAN endpoints (filtered to exclude loopback/virtual-only adapters when possible; may be empty only if `remoteUrl` is set). |
| `remoteUrl` | `string \| null` | Yes | `wss://` Remote Access signaling server URL when Mode C is **enabled**, otherwise `null`. |
| `certFp` | `string` | Yes | Pin for the PC's self-signed LAN TLS certificate (`SHA256:` followed by 64 hex chars or colon-separated uppercase hex). |
| `token` | `string` | Yes | Single-use ephemeral base64url token (`>= 32` chars, 256-bit entropy). |
| `exp` | `integer` | Yes | Expiration Unix timestamp in milliseconds (typically `now + 120_000`). |

## Security Rules
1. Scanning the QR code alone does **not** grant access — the mobile app sends `pair_request`, and the PC owner must confirm the matching 6-digit SAS code on the Windows PC.
2. Tokens are invalidated immediately upon use, rejection, expiration, or after 5 failed attempts.
3. On Android/iOS, LAN TLS validation pins `certFp` strictly (never disable TLS verification globally!).
