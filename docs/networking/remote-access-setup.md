# Remote Access (Mode C) — Signaling & STUN/TURN Setup

Remote Access allows controlling your Windows PC from outside your local Wi-Fi network (e.g., over cellular data or another Wi-Fi network).

## Security & Offline Guarantee
- **OFF by default** on every PC-Touch installation. Enabling requires explicit consent in `PC-Touch.UI`.
- **LAN independence:** Mode A (Mirror) and Mode B (Extended Display) work over local Wi-Fi even if this backend is stopped or unreachable.
- **Zero-trust signaling:** The Node.js server only relays encrypted SDP/ICE messages and never sees video frames, keystrokes, or device private keys.
- **No static TURN passwords:** `session-manager` mints ephemeral **HMAC-SHA1 TURN REST credentials** (`<= 1 hour` TTL) using `TURN_SECRET`.

## Connection Priority (Automatic)
1. **Host (Direct LAN)** — fastest when on the same Wi-Fi.
2. **Server Reflexive (STUN P2P)** — direct encrypted peer-to-peer over the internet.
3. **Relay (`coturn` TURN)** — encrypted fallback when symmetric NAT / carrier firewalls block P2P.

## Self-Hosting with Docker Compose

1. Copy `backend/.env.example` to `backend/.env` and generate a strong secret:
   ```bash
   openssl rand -hex 32
   ```
2. Render `backend/infra/coturn/turnserver.conf` from `turnserver.conf.template` substituting `TURN_SECRET`, `TURN_DOMAIN`, and `PUBLIC_IP`.
3. Open firewall ports on your VPS:
   - `443/tcp` (WSS via Caddy/Nginx reverse proxy -> `127.0.0.1:8443`)
   - `3478/udp` & `3478/tcp` (STUN/TURN)
   - `5349/tcp` (TURNS, optional TLS)
   - `49160-49200/udp` (TURN relay port range)
4. Start the stack:
   ```bash
   docker compose -f backend/infra/coturn/docker-compose.yml --env-file backend/.env up -d --build
   ```
5. Verify health:
   ```bash
   curl http://127.0.0.1:8443/health
   ```
