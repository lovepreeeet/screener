# Signaling Protocol v1

**Transport:** WebSocket Secure (`wss://`) carrying UTF-8 JSON objects  
**Protocol Version:** `1`  
**Schema:** `shared/schemas/signaling-v1.schema.json`

Both **LAN Direct Mode** (embedded WSS server on Windows PC Agent, pinned TLS SHA-256 certificate fingerprint) and **Remote Access Mode** (Node.js WSS relay, standard CA TLS certificate) use the **exact same message envelope**.

---

## 1. Common Message Envelope

Every signaling message is a JSON object containing:

```json
{
  "v": 1,
  "type": "<message_type>",
  "id": "<uuid-v4-or-monotonic-id>",
  "ts": 1735657200000,
  "payload": {}
}
```

- `v` (integer, required): Protocol version, must equal `1`.
- `type` (string, required): One of the defined message types below.
- `id` (string, required): Sender-generated correlation ID (`1..64` chars).
- `ts` (integer, required): Unix timestamp in milliseconds (UTC).
- `payload` (object, required): Message-specific body.

Maximum serialized message size: **64 KiB** (enforced by both PC Agent and Backend).

---

## 2. Message Types

### 2.1 `hello` (Either -> Peer / Server)
Sent immediately after WSS connection opens to negotiate protocol version and role.

```json
{
  "role": "pc" | "mobile",
  "clientName": "Pixel 9" | "DESKTOP-MAIN",
  "platform": "windows" | "android" | "ios",
  "appVersion": "0.1.0",
  "deviceId": "<stable-device-uuid-or-empty-if-unpaired>",
  "capabilities": ["mode_a", "mode_b", "mode_c", "h264"]
}
```

### 2.2 `pair_request` (Mobile -> PC)
Initiates pairing using the single-use ephemeral token scanned from the PC QR code.

```json
{
  "pcId": "<pc-uuid>",
  "token": "<base64url-32-byte-ephemeral-token>",
  "deviceName": "My iPhone",
  "platform": "ios" | "android",
  "mobilePubKey": "<base64-spki-ed25519-or-p256-public-key>",
  "keyAlg": "Ed25519" | "ECDSA_P256",
  "nonceC": "<base64url-16-to-32-byte-nonce>"
}
```

- PC validates `token` exists, has not expired (120 s TTL), and has not been used.
- PC derives a 6-digit Short Authentication String (SAS) from `SHA-256("pctouch-pair-v1" || token || pcPubKey || mobilePubKey || nonceC)` and displays an approval dialog.

### 2.3 `pair_confirm` (PC -> Mobile)
Sent after the PC owner approves (or rejects) the pairing request.

```json
{
  "accepted": true,
  "pairedDeviceId": "<uuid-assigned-by-pc>",
  "pcId": "<pc-uuid>",
  "pcName": "DESKTOP-MAIN",
  "pcPubKey": "<base64-spki-public-key>",
  "keyAlg": "Ed25519" | "ECDSA_P256",
  "sas": "482913",
  "reason": null
}
```

When `accepted` is `false`, `pairedDeviceId` and `pcPubKey` may be omitted/null and `reason` states why (e.g., `"user_rejected"`, `"token_expired"`, `"token_invalid"`).

### 2.4 `auth_hello` (Mobile -> PC)
Starts mutual challenge-response authentication for a **previously paired** device.

```json
{
  "pairedDeviceId": "<uuid>",
  "pcId": "<pc-uuid>",
  "nonceC": "<base64url-32-byte-random-nonce>",
  "requestedMode": "mirror" | "extend"
}
```

### 2.5 `auth_challenge` (PC -> Mobile)
PC replies with its fresh nonce and signature proving possession of the paired PC private key.

```json
{
  "sessionId": "<uuid>",
  "nonceS": "<base64url-32-byte-random-nonce>",
  "sigPC": "<base64-signature-over-canonical-bytes>",
  "iceServers": [
    { "urls": ["stun:stun.example.com:3478"] },
    {
      "urls": ["turn:turn.example.com:3478?transport=udp"],
      "username": "<timestamp:deviceId>",
      "credential": "<hmac-sha1-ephemeral-token>"
    }
  ]
}
```

Canonical signed bytes for `sigPC`:
`UTF8("pctouch-auth-pc-v1|" + sessionId + "|" + pcId + "|" + pairedDeviceId + "|" + nonceC + "|" + nonceS)`

### 2.6 `auth_response` (Mobile -> PC)
Mobile proves possession of its paired private key.

```json
{
  "sessionId": "<uuid>",
  "sigMobile": "<base64-signature-over-canonical-bytes>"
}
```

Canonical signed bytes for `sigMobile`:
`UTF8("pctouch-auth-mobile-v1|" + sessionId + "|" + pcId + "|" + pairedDeviceId + "|" + nonceS + "|" + nonceC)`

**Authorization Rule:** Until `auth_response` passes cryptographic verification on the PC, the PC MUST NOT send video frames, accept WebRTC SDP answers with media/data, or enable `InputController`.

### 2.7 `offer` (PC -> Mobile)
WebRTC SDP offer from the PC Agent (Video SendOnly + DataChannels).

```json
{
  "sessionId": "<uuid>",
  "sdp": "v=0\r\n..."
}
```

### 2.8 `answer` (Mobile -> PC)
WebRTC SDP answer from the mobile client.

```json
{
  "sessionId": "<uuid>",
  "sdp": "v=0\r\n..."
}
```

### 2.9 `ice_candidate` (Either -> Peer)
Trickle ICE candidate exchange.

```json
{
  "sessionId": "<uuid>",
  "candidate": "candidate:...",
  "sdpMid": "0",
  "sdpMLineIndex": 0
}
```

### 2.10 `session_terminate` (Either -> Peer)
Cleanly ends an active session.

```json
{
  "sessionId": "<uuid>",
  "reason": "user_disconnect" | "owner_terminated" | "device_revoked" | "auth_failed" | "timeout" | "shutdown"
}
```

### 2.11 `error` (Either / Server -> Peer)
Standard non-fatal or fatal error report.

```json
{
  "code": "UNSUPPORTED_VERSION" | "INVALID_MESSAGE" | "PAIR_TOKEN_INVALID" | "PAIR_TOKEN_EXPIRED" | "DEVICE_REVOKED" | "AUTH_FAILED" | "RATE_LIMITED" | "PC_OFFLINE" | "REMOTE_DISABLED" | "INTERNAL_ERROR",
  "message": "Human-readable description",
  "fatal": true
}
```

---

## 3. Connection & Security Invariants

1. **No Anonymous Control:** `pair_request` and `auth_hello` are the only unauthenticated messages accepted by the PC Agent.
2. **Replay Protection:** Nonces `nonceC` and `nonceS` MUST be cryptographically random (`>= 16` bytes, recommended `32` bytes) and single-use per connection.
3. **Pairing Token Limits:** Single-use, 120-second TTL, rate-limited (max 5 failed attempts per minute triggers lockout/token invalidation).
4. **Mode C Remote Credentials:** TURN credentials MUST be ephemeral (max 1-hour TTL) issued dynamically by `session-manager`.
5. **Local Mode Independence:** LAN signaling (`wss://<lan-ip>:<port>/ws`) uses zero internet endpoints; if Remote Access is disabled, the PC Agent makes zero outbound connections.
