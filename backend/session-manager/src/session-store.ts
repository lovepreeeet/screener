import type { WebSocket } from "ws";

export interface PcPresence {
  pcId: string;
  pcName: string;
  ws: WebSocket;
  connectedAt: number;
  revokedDeviceIds: Set<string>;
}

export interface MobileRoute {
  sessionId: string;
  pcId: string;
  deviceId: string;
  ws: WebSocket;
  createdAt: number;
}

export class SessionStore {
  private readonly pcs = new Map<string, PcPresence>();
  private readonly sessions = new Map<string, MobileRoute>();
  private readonly socketToPc = new Map<WebSocket, string>();
  private readonly socketToSessions = new Map<WebSocket, Set<string>>();

  registerPc(pcId: string, pcName: string, ws: WebSocket): void {
    const existing = this.pcs.get(pcId);
    const revoked = existing?.revokedDeviceIds ?? new Set<string>();
    this.pcs.set(pcId, { pcId, pcName, ws, connectedAt: Date.now(), revokedDeviceIds: revoked });
    this.socketToPc.set(ws, pcId);
  }

  getPc(pcId: string): PcPresence | undefined {
    return this.pcs.get(pcId);
  }

  getPcIdForSocket(ws: WebSocket): string | undefined {
    return this.socketToPc.get(ws);
  }

  isDeviceRevoked(pcId: string, deviceId: string): boolean {
    return this.pcs.get(pcId)?.revokedDeviceIds.has(deviceId) ?? false;
  }

  revokeDevice(pcId: string, deviceId: string): MobileRoute[] {
    const pc = this.pcs.get(pcId);
    if (pc) {
      pc.revokedDeviceIds.add(deviceId);
    }
    const terminated: MobileRoute[] = [];
    for (const [sid, route] of this.sessions.entries()) {
      if (route.pcId === pcId && route.deviceId === deviceId) {
        terminated.push(route);
        this.sessions.delete(sid);
      }
    }
    return terminated;
  }

  bindSession(sessionId: string, pcId: string, deviceId: string, mobileWs: WebSocket): void {
    this.sessions.set(sessionId, { sessionId, pcId, deviceId, ws: mobileWs, createdAt: Date.now() });
    let set = this.socketToSessions.get(mobileWs);
    if (!set) {
      set = new Set<string>();
      this.socketToSessions.set(mobileWs, set);
    }
    set.add(sessionId);
  }

  getSession(sessionId: string): MobileRoute | undefined {
    return this.sessions.get(sessionId);
  }

  removeSession(sessionId: string): void {
    const route = this.sessions.get(sessionId);
    if (!route) return;
    this.sessions.delete(sessionId);
    this.socketToSessions.get(route.ws)?.delete(sessionId);
  }

  cleanupSocket(ws: WebSocket): { closedPcId?: string; closedSessions: MobileRoute[] } {
    const closedSessions: MobileRoute[] = [];
    const pcId = this.socketToPc.get(ws);
    if (pcId) {
      this.socketToPc.delete(ws);
      const pc = this.pcs.get(pcId);
      if (pc?.ws === ws) {
        this.pcs.delete(pcId);
        for (const [sid, route] of this.sessions.entries()) {
          if (route.pcId === pcId) {
            closedSessions.push(route);
            this.sessions.delete(sid);
          }
        }
      }
    }

    const sids = this.socketToSessions.get(ws);
    if (sids) {
      for (const sid of sids) {
        const route = this.sessions.get(sid);
        if (route) {
          closedSessions.push(route);
          this.sessions.delete(sid);
        }
      }
      this.socketToSessions.delete(ws);
    }
    return { closedPcId: pcId, closedSessions };
  }

  get stats(): { onlinePcs: number; activeSessions: number } {
    return { onlinePcs: this.pcs.size, activeSessions: this.sessions.size };
  }
}
