import crypto from "node:crypto";

export interface IceServerConfig {
  urls: string[];
  username?: string;
  credential?: string;
}

export interface TurnCredentialOptions {
  stunUrls: string[];
  turnUrls: string[];
  sharedSecret?: string;
  ttlSeconds?: number;
}

/**
 * Generates RFC draft-uberti-behave-turn-rest ephemeral credentials compatible with
 * coturn (`use-auth-secret` + `static-auth-secret`). Never embeds static TURN passwords in apps.
 */
export function buildIceServers(
  deviceId: string,
  opts: TurnCredentialOptions,
  nowEpochSeconds: number = Math.floor(Date.now() / 1000)
): IceServerConfig[] {
  const servers: IceServerConfig[] = [];
  if (opts.stunUrls.length > 0) {
    servers.push({ urls: opts.stunUrls });
  }
  if (opts.turnUrls.length > 0 && opts.sharedSecret && opts.sharedSecret.length >= 16) {
    const ttl = Math.min(Math.max(opts.ttlSeconds ?? 3600, 60), 3600); // Hard cap: 1 hour
    const expiry = nowEpochSeconds + ttl;
    const safeDevice = deviceId.replace(/[^a-zA-Z0-9_-]/g, "").slice(0, 48) || "client";
    const username = `${expiry}:${safeDevice}`;
    const credential = crypto
      .createHmac("sha1", opts.sharedSecret)
      .update(username)
      .digest("base64");

    servers.push({
      urls: opts.turnUrls,
      username,
      credential,
    });
  }
  return servers;
}

export function verifyTurnCredential(
  username: string,
  credential: string,
  sharedSecret: string,
  nowEpochSeconds: number = Math.floor(Date.now() / 1000)
): boolean {
  const sep = username.indexOf(":");
  if (sep <= 0) return false;
  const expiry = Number(username.slice(0, sep));
  if (!Number.isInteger(expiry) || expiry < nowEpochSeconds) return false;
  const expected = crypto.createHmac("sha1", sharedSecret).update(username).digest("base64");
  const a = Buffer.from(credential);
  const b = Buffer.from(expected);
  return a.length === b.length && crypto.timingSafeEqual(a, b);
}
