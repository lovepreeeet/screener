import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const schemasDir = path.resolve(__dirname, "..");

const signalingSchema = JSON.parse(fs.readFileSync(path.join(schemasDir, "signaling-v1.schema.json"), "utf8"));
const controlSchema = JSON.parse(fs.readFileSync(path.join(schemasDir, "control-v1.schema.json"), "utf8"));
const qrSchema = JSON.parse(fs.readFileSync(path.join(schemasDir, "qr-pairing-v1.schema.json"), "utf8"));
const coordVectors = JSON.parse(fs.readFileSync(path.join(schemasDir, "coordinate-vectors.json"), "utf8"));

/**
 * Minimal zero-dependency JSON Schema validator supporting the exact subset used
 * by PC-Touch v1 schemas (Draft 2020-12: type, const, enum, required, properties,
 * additionalProperties, items, minItems, minLength, maxLength, minimum, maximum,
 * pattern, allOf, if/then).
 */
function validate(value, schema, p = "$") {
  const errors = [];
  if (schema.type !== undefined) {
    const types = Array.isArray(schema.type) ? schema.type : [schema.type];
    const actual =
      value === null ? "null" : Array.isArray(value) ? "array" : typeof value;
    const ok = types.some((t) => {
      if (t === "integer") return typeof value === "number" && Number.isInteger(value);
      if (t === "number") return typeof value === "number" && Number.isFinite(value);
      return t === actual;
    });
    if (!ok) {
      errors.push(`${p}: expected type ${types.join("|")}, got ${actual}`);
      return errors;
    }
  }
  if (schema.const !== undefined && value !== schema.const) {
    errors.push(`${p}: expected const ${JSON.stringify(schema.const)}, got ${JSON.stringify(value)}`);
  }
  if (schema.enum !== undefined && !schema.enum.includes(value)) {
    errors.push(`${p}: value ${JSON.stringify(value)} not in enum`);
  }
  if (typeof value === "string") {
    if (schema.minLength !== undefined && value.length < schema.minLength) errors.push(`${p}: length < ${schema.minLength}`);
    if (schema.maxLength !== undefined && value.length > schema.maxLength) errors.push(`${p}: length > ${schema.maxLength}`);
    if (schema.pattern !== undefined && !new RegExp(schema.pattern).test(value)) errors.push(`${p}: fails pattern ${schema.pattern}`);
  }
  if (typeof value === "number") {
    if (schema.minimum !== undefined && value < schema.minimum) errors.push(`${p}: < ${schema.minimum}`);
    if (schema.maximum !== undefined && value > schema.maximum) errors.push(`${p}: > ${schema.maximum}`);
  }
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems) errors.push(`${p}: minItems ${schema.minItems}`);
    if (schema.items) {
      value.forEach((item, i) => errors.push(...validate(item, schema.items, `${p}[${i}]`)));
    }
  }
  if (value !== null && typeof value === "object" && !Array.isArray(value)) {
    if (schema.required) {
      for (const req of schema.required) {
        if (!(req in value)) errors.push(`${p}: missing required "${req}"`);
      }
    }
    const props = schema.properties || {};
    for (const [k, v] of Object.entries(value)) {
      if (k in props) {
        errors.push(...validate(v, props[k], `${p}.${k}`));
      } else if (schema.additionalProperties === false) {
        errors.push(`${p}: unexpected property "${k}"`);
      }
    }
  }
  if (Array.isArray(schema.allOf)) {
    for (const sub of schema.allOf) {
      if (sub.if && sub.then) {
        if (validate(value, sub.if, p).length === 0) {
          errors.push(...validate(value, sub.then, p));
        }
      } else {
        errors.push(...validate(value, sub, p));
      }
    }
  }
  return errors;
}

function mobileToNormalized({ viewW, viewH, streamW, streamH, zoom, panX, panY, touchX, touchY }) {
  const fitScale = Math.min(viewW / streamW, viewH / streamH);
  const imgW = streamW * fitScale;
  const imgH = streamH * fitScale;
  const originX = (viewW - imgW) / 2;
  const originY = (viewH - imgH) / 2;
  const centerX = viewW / 2;
  const centerY = viewH / 2;
  const unzoomedX = (touchX - centerX - panX) / zoom + centerX;
  const unzoomedY = (touchY - centerY - panY) / zoom + centerY;
  const nx = (unzoomedX - originX) / imgW;
  const ny = (unzoomedY - originY) / imgH;
  const inside = nx >= 0 && nx <= 1 && ny >= 0 && ny <= 1;
  return inside ? { inside: true, nx, ny } : { inside: false };
}

function normalizedToVirtualDesk({ nx, ny, monX, monY, monW, monH, deskX, deskY, deskW, deskH }) {
  const pixelX = monX + nx * (monW - 1);
  const pixelY = monY + ny * (monH - 1);
  const absX = Math.max(0, Math.min(65535, Math.round(((pixelX - deskX) * 65535) / Math.max(1, deskW - 1))));
  const absY = Math.max(0, Math.min(65535, Math.round(((pixelY - deskY) * 65535) / Math.max(1, deskH - 1))));
  return { absX, absY };
}

test("QR pairing schema accepts valid LAN-only and remote payloads", () => {
  const validLan = {
    v: 1,
    pcId: "550e8400-e29b-41d4-a716-446655440000",
    pcName: "WORKSTATION-PC",
    lanUrls: ["wss://10.244.188.64:41952/ws"],
    remoteUrl: null,
    certFp: "SHA256:" + "A1".repeat(32),
    token: "t".repeat(43),
    exp: 1735657320000,
  };
  assert.deepEqual(validate(validLan, qrSchema), []);

  const badHttp = { ...validLan, lanUrls: ["ws://10.244.188.64:41952/ws"] };
  assert.ok(validate(badHttp, qrSchema).length > 0, "insecure ws:// must be rejected");

  const shortToken = { ...validLan, token: "short" };
  assert.ok(validate(shortToken, qrSchema).length > 0, "short token must be rejected");
});

test("Signaling v1 schema accepts valid lifecycle messages", () => {
  const base = { v: 1, id: "msg-1", ts: 1735657200000 };
  const samples = [
    {
      ...base,
      type: "hello",
      payload: {
        role: "pc",
        clientName: "DESKTOP-MAIN",
        platform: "windows",
        appVersion: "0.1.0",
        capabilities: ["mode_a", "mode_b", "h264"],
      },
    },
    {
      ...base,
      type: "pair_request",
      payload: {
        pcId: "pc-1",
        token: "A".repeat(43),
        deviceName: "My iPhone",
        platform: "ios",
        mobilePubKey: "K".repeat(44),
        keyAlg: "Ed25519",
        nonceC: "N".repeat(32),
      },
    },
    {
      ...base,
      type: "pair_confirm",
      payload: {
        accepted: true,
        pairedDeviceId: "dev-1",
        pcId: "pc-1",
        pcName: "DESKTOP-MAIN",
        pcPubKey: "P".repeat(44),
        keyAlg: "Ed25519",
        sas: "482913",
        reason: null,
      },
    },
    {
      ...base,
      type: "auth_hello",
      payload: { pairedDeviceId: "dev-1", pcId: "pc-1", nonceC: "N".repeat(32), requestedMode: "mirror" },
    },
    {
      ...base,
      type: "auth_challenge",
      payload: {
        sessionId: "sess-1",
        nonceS: "S".repeat(32),
        sigPC: "G".repeat(64),
        iceServers: [{ urls: ["stun:stun.example.com:3478"] }],
      },
    },
    {
      ...base,
      type: "auth_response",
      payload: { sessionId: "sess-1", sigMobile: "M".repeat(64) },
    },
    { ...base, type: "offer", payload: { sessionId: "sess-1", sdp: "v=0\r\n" } },
    { ...base, type: "answer", payload: { sessionId: "sess-1", sdp: "v=0\r\n" } },
    { ...base, type: "ice_candidate", payload: { sessionId: "sess-1", candidate: "candidate:1", sdpMid: "0", sdpMLineIndex: 0 } },
    { ...base, type: "session_terminate", payload: { sessionId: "sess-1", reason: "owner_terminated" } },
    { ...base, type: "error", payload: { code: "AUTH_FAILED", message: "bad sig", fatal: true } },
  ];

  for (const s of samples) {
    assert.deepEqual(validate(s, signalingSchema), [], `Failed for ${s.type}`);
  }
});

test("Signaling v1 schema rejects invalid version, unknown fields, and bad enum", () => {
  assert.ok(validate({ v: 2, type: "offer", id: "1", ts: 1, payload: { sessionId: "s", sdp: "x" } }, signalingSchema).length > 0);
  assert.ok(validate({ v: 1, type: "offer", id: "1", ts: 1, payload: { sessionId: "s", sdp: "x", extra: 1 } }, signalingSchema).length > 0);
  assert.ok(validate({ v: 1, type: "session_terminate", id: "1", ts: 1, payload: { sessionId: "s", reason: "magic" } }, signalingSchema).length > 0);
});

test("Control v1 schema accepts valid messages and rejects unsupported FPS", () => {
  const base = { v: 1, id: "c-1", ts: 1735657200000 };
  const validDisplayList = {
    ...base,
    type: "display_list",
    payload: {
      mode: "extend",
      activeMonitorId: "mon-2",
      virtualDesktop: { x: 0, y: 0, width: 3840, height: 1080 },
      monitors: [
        { id: "mon-1", name: "Primary", isPrimary: true, isVirtual: false, x: 0, y: 0, width: 1920, height: 1080, dpiScale: 1.0, refreshRate: 60 },
        { id: "mon-2", name: "Virtual", isPrimary: false, isVirtual: true, x: 1920, y: 0, width: 1920, height: 1080, dpiScale: 1.0, refreshRate: 60 },
      ],
    },
  };
  assert.deepEqual(validate(validDisplayList, controlSchema), []);

  const validStreamCfg = { ...base, type: "stream_config", payload: { width: 1920, height: 1080, fps: 60, maxBitrateKbps: 8000 } };
  assert.deepEqual(validate(validStreamCfg, controlSchema), []);

  const badFps = { ...base, type: "stream_config", payload: { width: 1920, height: 1080, fps: 45 } };
  assert.ok(validate(badFps, controlSchema).length > 0);
});

test("Coordinate mapping golden vectors (mobile -> normalized -> Win32 virtual desk)", () => {
  for (const vec of coordVectors.mobileToNormalized) {
    const out = mobileToNormalized(vec.input);
    assert.equal(out.inside, vec.expected.inside, vec.name);
    if (vec.expected.inside) {
      assert.ok(Math.abs(out.nx - vec.expected.nx) < 1e-6, `${vec.name} nx: ${out.nx} != ${vec.expected.nx}`);
      assert.ok(Math.abs(out.ny - vec.expected.ny) < 1e-6, `${vec.name} ny: ${out.ny} != ${vec.expected.ny}`);
    }
  }
  for (const vec of coordVectors.normalizedToVirtualDesk) {
    const out = normalizedToVirtualDesk(vec.input);
    assert.deepEqual(out, vec.expected, vec.name);
  }
});

test("Binary input frame layout round-trip (POINTER_ABS & KEY_SCANCODE)", () => {
  // POINTER_ABS (16 bytes, little-endian)
  const buf = new ArrayBuffer(16);
  const view = new DataView(buf);
  view.setUint8(0, 1); // version
  view.setUint8(1, 0x01); // POINTER_ABS
  view.setUint16(2, 0x0002, true); // down flag
  view.setUint8(4, 1); // left button
  view.setFloat32(8, 0.25, true);
  view.setFloat32(12, 0.75, true);

  assert.equal(view.byteLength, 16);
  assert.equal(view.getUint8(0), 1);
  assert.equal(view.getUint8(1), 0x01);
  assert.equal(view.getUint16(2, true), 0x0002);
  assert.equal(view.getUint8(4), 1);
  assert.equal(view.getFloat32(8, true), 0.25);
  assert.equal(view.getFloat32(12, true), 0.75);

  // KEY_SCANCODE (8 bytes, little-endian)
  const kb = new ArrayBuffer(8);
  const kv = new DataView(kb);
  kv.setUint8(0, 1);
  kv.setUint8(1, 0x05);
  kv.setUint16(2, 0, true);
  kv.setUint16(4, 0x1e, true); // 'A'
  kv.setUint8(6, 1); // key down
  kv.setUint8(7, 0x02); // Shift
  assert.equal(kv.getUint16(4, true), 0x1e);
  assert.equal(kv.getUint8(6), 1);
  assert.equal(kv.getUint8(7), 0x02);
});
