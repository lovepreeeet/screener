import test from "node:test";
import assert from "node:assert/strict";
import { WebSocket } from "ws";
import { PcTouchSignalingServer } from "../signaling-server/src/server.js";
import { buildIceServers, verifyTurnCredential } from "../session-manager/src/turn-credentials.js";

function env(type: string, payload: Record<string, unknown>) {
  return JSON.stringify({ v: 1, type, id: "t1", ts: Date.now(), payload });
}

function nextJson(ws: WebSocket): Promise<any> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error("Timed out waiting for WS message")), 3000);
    ws.once("message", (data) => {
      clearTimeout(timer);
      resolve(JSON.parse(data.toString("utf8")));
    });
  });
}

function openWs(url: string): Promise<WebSocket> {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url);
    ws.once("open", () => resolve(ws));
    ws.once("error", reject);
  });
}

test("TURN REST credentials generate and verify within TTL, reject after expiry", () => {
  const secret = "super-secret-turn-key-for-tests-1234";
  const now = 1_700_000_000;
  const servers = buildIceServers("dev-42", {
    stunUrls: ["stun:stun.example.com:3478"],
    turnUrls: ["turn:turn.example.com:3478?transport=udp"],
    sharedSecret: secret,
    ttlSeconds: 600,
  }, now);

  assert.equal(servers.length, 2);
  const turn = servers[1];
  assert.ok(turn.username && turn.credential);
  assert.equal(verifyTurnCredential(turn.username!, turn.credential!, secret, now + 100), true);
  assert.equal(verifyTurnCredential(turn.username!, turn.credential!, secret, now + 700), false);
  assert.equal(verifyTurnCredential(turn.username!, "wrong-cred", secret, now + 100), false);
});

test("Signaling server relays auth, injects TURN credentials, handles offline PC & revocation", async () => {
  const turnSecret = "integration-test-turn-secret-99999";
  const server = new PcTouchSignalingServer({
    port: 0,
    host: "127.0.0.1",
    maxMessagesPerMinute: 100,
    turnOptions: {
      stunUrls: ["stun:stun.test:3478"],
      turnUrls: ["turn:turn.test:3478?transport=udp"],
      sharedSecret: turnSecret,
      ttlSeconds: 300,
    },
  });
  const { port } = await server.start();
  const url = `ws://127.0.0.1:${port}/ws`;

  try {
    // 1. Offline PC returns PC_OFFLINE
    const mobileEarly = await openWs(url);
    mobileEarly.send(env("auth_hello", { pcId: "pc-missing", pairedDeviceId: "dev-1", nonceC: "n".repeat(32), requestedMode: "mirror" }));
    const errMsg = await nextJson(mobileEarly);
    assert.equal(errMsg.type, "error");
    assert.equal(errMsg.payload.code, "PC_OFFLINE");
    mobileEarly.close();

    // 2. Register PC
    const pc = await openWs(url);
    pc.send(env("hello", { role: "pc", deviceId: "pc-1", clientName: "WIN-PC", platform: "windows", appVersion: "0.5.0", capabilities: ["mode_c"] }));
    const pcHello = await nextJson(pc);
    assert.equal(pcHello.payload.role, "server");

    // 3. Mobile authenticates -> PC relays challenge -> Server injects ephemeral TURN credentials
    const mobile = await openWs(url);
    const pcGotHello = nextJson(pc);
    mobile.send(env("auth_hello", { pcId: "pc-1", pairedDeviceId: "dev-1", nonceC: "c".repeat(32), requestedMode: "mirror" }));
    const authHelloAtPc = await pcGotHello;
    assert.equal(authHelloAtPc.type, "auth_hello");

    const relayId = authHelloAtPc.payload._relaySessionId;
    const mobGotChallenge = nextJson(mobile);
    pc.send(env("auth_challenge", {
      _relaySessionId: relayId,
      sessionId: "sess-abc",
      nonceS: "s".repeat(32),
      sigPC: "G".repeat(64),
    }));
    const challengeAtMob = await mobGotChallenge;
    assert.equal(challengeAtMob.type, "auth_challenge");
    assert.equal(challengeAtMob.payload.iceServers.length, 2);
    const turn = challengeAtMob.payload.iceServers[1];
    assert.equal(verifyTurnCredential(turn.username, turn.credential, turnSecret), true);

    // 4. SDP offer/answer & ICE relay
    const mobGotOffer = nextJson(mobile);
    pc.send(env("offer", { sessionId: "sess-abc", sdp: "v=0\r\n" }));
    assert.equal((await mobGotOffer).type, "offer");

    const pcGotAnswer = nextJson(pc);
    mobile.send(env("answer", { sessionId: "sess-abc", sdp: "v=0\r\n" }));
    assert.equal((await pcGotAnswer).type, "answer");

    // 5. Device revocation terminates active session immediately
    const mobGotTerm = nextJson(mobile);
    pc.send(env("revoke_device", { pairedDeviceId: "dev-1" }));
    const term = await mobGotTerm;
    assert.equal(term.type, "session_terminate");
    assert.equal(term.payload.reason, "device_revoked");

    // Subsequent auth attempt from revoked device is rejected
    const mob2 = await openWs(url);
    mob2.send(env("auth_hello", { pcId: "pc-1", pairedDeviceId: "dev-1", nonceC: "x".repeat(32), requestedMode: "mirror" }));
    const revokedErr = await nextJson(mob2);
    assert.equal(revokedErr.type, "error");
    assert.equal(revokedErr.payload.code, "DEVICE_REVOKED");

    mob2.close();
    mobile.close();
    pc.close();

    // 6. Health check
    const healthRes = await fetch(`http://127.0.0.1:${port}/health`);
    assert.equal(healthRes.status, 200);
    const health = (await healthRes.json()) as { status: string };
    assert.equal(health.status, "ok");
  } finally {
    await server.stop();
  }
});
