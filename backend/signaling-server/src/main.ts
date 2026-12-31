import { PcTouchSignalingServer } from "./server.js";

const port = Number(process.env.PORT ?? "8443");
const host = process.env.HOST ?? "0.0.0.0";
const stunUrls = (process.env.STUN_URLS ?? "stun:stun.l.google.com:19302")
  .split(",")
  .map((s) => s.trim())
  .filter(Boolean);
const turnUrls = (process.env.TURN_URLS ?? "")
  .split(",")
  .map((s) => s.trim())
  .filter(Boolean);
const sharedSecret = process.env.TURN_SECRET;

const server = new PcTouchSignalingServer({
  port,
  host,
  turnOptions: {
    stunUrls,
    turnUrls,
    sharedSecret,
    ttlSeconds: 3600,
  },
});

const started = await server.start();
console.log(
  `PC-Touch Signaling Server v1 listening on ws://${started.host}:${started.port}/ws (terminate TLS via reverse proxy / Caddy in production)`
);

const shutdown = async () => {
  await server.stop();
  process.exit(0);
};
process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);
