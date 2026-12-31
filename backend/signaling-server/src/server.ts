import http from "node:http";
import crypto from "node:crypto";
import { WebSocketServer, WebSocket } from "ws";
import { SessionStore } from "../../session-manager/src/session-store.js";
import { buildIceServers, type TurnCredentialOptions } from "../../session-manager/src/turn-credentials.js";
import { SlidingWindowRateLimiter } from "../../pairing/src/rate-limiter.js";

export interface SignalingEnvelope {
  v: number;
  type: string;
  id: string;
  ts: number;
  payload: Record<string, unknown>;
}

export interface SignalingServerOptions {
  port?: number;
  host?: string;
  maxMessageBytes?: number;
  maxMessagesPerMinute?: number;
  turnOptions: TurnCredentialOptions;
}

const MAX_BYTES_DEFAULT = 64 * 1024;

export class PcTouchSignalingServer {
  private readonly store = new SessionStore();
  private readonly limiter: SlidingWindowRateLimiter;
  private readonly maxBytes: number;
  private readonly turnOptions: TurnCredentialOptions;
  private httpServer?: http.Server;
  private wss?: WebSocketServer;

  constructor(private readonly options: SignalingServerOptions) {
    this.maxBytes = options.maxMessageBytes ?? MAX_BYTES_DEFAULT;
    this.limiter = new SlidingWindowRateLimiter(options.maxMessagesPerMinute ?? 120, 60_000);
    this.turnOptions = options.turnOptions;
  }

  async start(): Promise<{ port: number; host: string }> {
    const host = this.options.host ?? "0.0.0.0";
    const port = this.options.port ?? 8443;

    this.httpServer = http.createServer((req, res) => {
      if (req.url === "/health" && req.method === "GET") {
        const body = JSON.stringify({ status: "ok", v: 1, ...this.store.stats });
        res.writeHead(200, { "Content-Type": "application/json" });
        res.end(body);
        return;
      }
      res.writeHead(404, { "Content-Type": "application/json" });
      res.end(JSON.stringify({ error: "not_found" }));
    });

    this.wss = new WebSocketServer({
      server: this.httpServer,
      path: "/ws",
      maxPayload: this.maxBytes,
    });

    this.wss.on("connection", (ws, req) => {
      const ip = req.socket.remoteAddress ?? "unknown";
      ws.on("message", (raw) => {
        if (!this.limiter.allow(ip)) {
          this.sendError(ws, "RATE_LIMITED", "Too many signaling messages", true);
          ws.close(1008, "RATE_LIMITED");
          return;
        }
        const buf = Buffer.isBuffer(raw) ? raw : Buffer.from(raw as ArrayBuffer);
        if (buf.byteLength > this.maxBytes) {
          this.sendError(ws, "INVALID_MESSAGE", "Payload exceeds 64 KiB limit", true);
          ws.close(1009, "PAYLOAD_TOO_LARGE");
          return;
        }
        this.handleRaw(ws, buf.toString("utf8"));
      });

      ws.on("close", () => {
        const { closedSessions } = this.store.cleanupSocket(ws);
        for (const s of closedSessions) {
          if (s.ws !== ws && s.ws.readyState === WebSocket.OPEN) {
            this.send(s.ws, "session_terminate", { sessionId: s.sessionId, reason: "shutdown" });
          }
          const pc = this.store.getPc(s.pcId);
          if (pc && pc.ws !== ws && pc.ws.readyState === WebSocket.OPEN) {
            this.send(pc.ws, "session_terminate", { sessionId: s.sessionId, reason: "user_disconnect" });
          }
        }
      });
    });

    await new Promise<void>((resolve) => this.httpServer!.listen(port, host, () => resolve()));
    const addr = this.httpServer.address();
    const actualPort = typeof addr === "object" && addr ? addr.port : port;
    return { port: actualPort, host };
  }

  async stop(): Promise<void> {
    if (this.wss) {
      for (const client of this.wss.clients) client.close(1001, "shutdown");
      await new Promise<void>((resolve) => this.wss!.close(() => resolve()));
      this.wss = undefined;
    }
    if (this.httpServer) {
      await new Promise<void>((resolve) => this.httpServer!.close(() => resolve()));
      this.httpServer = undefined;
    }
  }

  private handleRaw(ws: WebSocket, text: string): void {
    let env: SignalingEnvelope;
    try {
      env = JSON.parse(text) as SignalingEnvelope;
    } catch {
      this.sendError(ws, "INVALID_MESSAGE", "Malformed JSON", false);
      return;
    }
    if (!env || env.v !== 1 || typeof env.type !== "string" || typeof env.payload !== "object" || !env.payload) {
      this.sendError(ws, "UNSUPPORTED_VERSION", "Envelope must specify v=1, type, and payload", true);
      return;
    }

    const p = env.payload;
    switch (env.type) {
      case "hello": {
        const role = String(p.role ?? "");
        const deviceId = String(p.deviceId ?? "");
        const clientName = String(p.clientName ?? "PC");
        if (role === "pc" && deviceId) {
          this.store.registerPc(deviceId, clientName, ws);
        }
        this.send(ws, "hello", {
          role: "server",
          clientName: "PC-Touch Signaling",
          platform: "linux",
          appVersion: "0.5.0",
          capabilities: ["mode_c", "turn_rest"],
        });
        return;
      }

      case "pair_request": {
        const pcId = String(p.pcId ?? "");
        const pc = this.store.getPc(pcId);
        if (!pc || pc.ws.readyState !== WebSocket.OPEN) {
          this.sendError(ws, "PC_OFFLINE", "Target PC is not online on signaling server", false);
          return;
        }
        const tempSessionId = `pair-${crypto.randomUUID()}`;
        this.store.bindSession(tempSessionId, pcId, "unpaired", ws);
        this.send(pc.ws, "pair_request", { ...p, _relaySessionId: tempSessionId });
        return;
      }

      case "pair_confirm": {
        const relayId = String(p._relaySessionId ?? "");
        const route = this.store.getSession(relayId);
        if (route && route.ws.readyState === WebSocket.OPEN) {
          const { _relaySessionId: _, ...clean } = p;
          this.send(route.ws, "pair_confirm", clean);
          this.store.removeSession(relayId);
        }
        return;
      }

      case "auth_hello": {
        const pcId = String(p.pcId ?? "");
        const pairedDeviceId = String(p.pairedDeviceId ?? "");
        const pc = this.store.getPc(pcId);
        if (!pc || pc.ws.readyState !== WebSocket.OPEN) {
          this.sendError(ws, "PC_OFFLINE", "Target PC is offline", false);
          return;
        }
        if (this.store.isDeviceRevoked(pcId, pairedDeviceId)) {
          this.sendError(ws, "DEVICE_REVOKED", "Device has been revoked by PC owner", true);
          return;
        }
        const relayId = crypto.randomUUID();
        this.store.bindSession(relayId, pcId, pairedDeviceId, ws);
        this.send(pc.ws, "auth_hello", { ...p, _relaySessionId: relayId });
        return;
      }

      case "auth_challenge": {
        const relayId = String(p._relaySessionId ?? "");
        const pcSessionId = String(p.sessionId ?? "");
        const route = this.store.getSession(relayId);
        if (!route || route.ws.readyState !== WebSocket.OPEN) return;

        // Bind under PC's official sessionId as well so subsequent SDP/ICE route directly
        this.store.removeSession(relayId);
        this.store.bindSession(pcSessionId, route.pcId, route.deviceId, route.ws);

        const iceServers = buildIceServers(route.deviceId, this.turnOptions);
        const { _relaySessionId: _, ...clean } = p;
        this.send(route.ws, "auth_challenge", { ...clean, iceServers });
        return;
      }

      case "auth_response":
      case "answer": {
        const sid = String(p.sessionId ?? "");
        const route = this.store.getSession(sid);
        if (!route) return;
        const pc = this.store.getPc(route.pcId);
        if (pc && pc.ws.readyState === WebSocket.OPEN) {
          this.send(pc.ws, env.type, p);
        }
        return;
      }

      case "offer": {
        const sid = String(p.sessionId ?? "");
        const route = this.store.getSession(sid);
        if (route && route.ws.readyState === WebSocket.OPEN) {
          this.send(route.ws, "offer", p);
        }
        return;
      }

      case "ice_candidate": {
        const sid = String(p.sessionId ?? "");
        const route = this.store.getSession(sid);
        if (!route) return;
        const pc = this.store.getPc(route.pcId);
        if (ws === route.ws && pc && pc.ws.readyState === WebSocket.OPEN) {
          this.send(pc.ws, "ice_candidate", p);
        } else if (ws === pc?.ws && route.ws.readyState === WebSocket.OPEN) {
          this.send(route.ws, "ice_candidate", p);
        }
        return;
      }

      case "revoke_device": {
        const pcId = this.store.getPcIdForSocket(ws);
        const deviceId = String(p.pairedDeviceId ?? "");
        if (!pcId || !deviceId) return;
        const killed = this.store.revokeDevice(pcId, deviceId);
        for (const k of killed) {
          if (k.ws.readyState === WebSocket.OPEN) {
            this.send(k.ws, "session_terminate", { sessionId: k.sessionId, reason: "device_revoked" });
            k.ws.close(4003, "device_revoked");
          }
        }
        return;
      }

      case "session_terminate": {
        const sid = String(p.sessionId ?? "");
        const route = this.store.getSession(sid);
        if (!route) return;
        const pc = this.store.getPc(route.pcId);
        if (ws === route.ws && pc && pc.ws.readyState === WebSocket.OPEN) {
          this.send(pc.ws, "session_terminate", p);
        } else if (ws === pc?.ws && route.ws.readyState === WebSocket.OPEN) {
          this.send(route.ws, "session_terminate", p);
        }
        this.store.removeSession(sid);
        return;
      }

      default:
        this.sendError(ws, "INVALID_MESSAGE", `Unsupported type '${env.type}'`, false);
    }
  }

  private send(ws: WebSocket, type: string, payload: Record<string, unknown>): void {
    if (ws.readyState !== WebSocket.OPEN) return;
    const msg: SignalingEnvelope = {
      v: 1,
      type,
      id: crypto.randomUUID().slice(0, 12),
      ts: Date.now(),
      payload,
    };
    ws.send(JSON.stringify(msg));
  }

  private sendError(ws: WebSocket, code: string, message: string, fatal: boolean): void {
    this.send(ws, "error", { code, message, fatal });
  }
}
