import assert from "node:assert/strict";
import dgram from "node:dgram";
import { after, before, test } from "node:test";
import { WebSocket } from "ws";

import { Bridge } from "../src/bridge.ts";
import type { Telemetry } from "../src/envelope.ts";
import { MockPi } from "../src/mock-pi.ts";
import { decodeGur1, encodeGuq1, FLAG_PICO_PASSIVE } from "../src/v1codec.ts";

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

/** Fake guardian_rt: MockPi state machine, but over real UDP to the bridge. */
class UdpPi {
  sock = dgram.createSocket("udp4");
  pi = new MockPi(0x4242);
  timer: NodeJS.Timeout | null = null;
  constructor(private port: number) {
    this.sock.on("message", (m) => {
      const r = decodeGur1(m);
      if (r) this.pi.deliver(r);
    });
  }
  start() {
    this.timer = setInterval(() => {
      const q = this.pi.tick(process.hrtime.bigint());
      this.sock.send(encodeGuq1(q), this.port, "127.0.0.1");
    }, 4);
  }
  stop() {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
  }
  close() {
    this.stop();
    this.sock.close();
  }
}

class Client {
  ws: WebSocket;
  msgs: any[] = [];
  seq = 0;
  constructor(port: number, public session: string) {
    this.ws = new WebSocket(`ws://127.0.0.1:${port}`);
    this.ws.on("message", (d) => this.msgs.push(JSON.parse(d.toString())));
  }
  open() {
    return new Promise<void>((r) => this.ws.once("open", () => r()));
  }
  send(o: object) {
    this.ws.send(JSON.stringify({ version: 2, session: this.session, seq: ++this.seq, ...o }));
  }
  latestTelemetry(): Telemetry {
    return this.msgs.filter((m) => m.type === "telemetry").at(-1);
  }
  async waitFor(pred: (m: any) => boolean, ms = 2000): Promise<any> {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      const m = this.msgs.find(pred);
      if (m) return m;
      await sleep(10);
    }
    throw new Error(`timeout; last=${JSON.stringify(this.msgs.at(-1))}`);
  }
}

let bridge: Bridge;
let pi: UdpPi;
const logs: string[] = [];

before(async () => {
  bridge = new Bridge({ mode: "v1", wsPort: 0, udpPort: 0, udpHost: "127.0.0.1", telemetryHz: 50, log: (l) => logs.push(l) });
  await bridge.start();
  pi = new UdpPi(bridge.udpPort);
});
after(async () => {
  pi.close();
  await bridge.stop();
});

test("v1 mode: DISCONNECTED with null fields until GUQ1 arrives (no mock fallback)", async () => {
  const c = new Client(bridge.wsPort, "probe-1");
  await c.open();
  const t = await c.waitFor((m) => m.type === "telemetry");
  assert.equal(t.source, "DISCONNECTED");
  for (const k of ["session", "seq", "position_norm", "requested_duty", "applied_duty", "authority", "info_age_ms", "arm_state", "fault", "contact_force_n"]) {
    assert.equal(t[k], null, k);
  }
  c.ws.close();
});

test("end-to-end: target -> GUR1 -> GUQ1 -> telemetry, explicit arm, operator loss disarms", async () => {
  pi.start();
  const op = new Client(bridge.wsPort, "op-1");
  await op.open();
  const send = setInterval(() => op.send({ type: "target", target_mode: "position_norm", target: 0.2, enabled: true }), 20);
  await op.waitFor((m) => m.type === "telemetry" && m.source === "V1_COMPAT" && m.position_norm > 0.19);
  let t = op.latestTelemetry();
  assert.equal(t.session, `qnx-${0x4242}`);
  assert.equal(t.arm_state, "DISARMED", "connect must not arm");
  assert.equal(t.contact_force_n, null);
  assert.equal(t.position_source, "LAB_ECHO");

  // second operator rejected while op-1 active
  const intruder = new Client(bridge.wsPort, "op-2");
  await intruder.open();
  intruder.send({ type: "arm" });
  const err = await intruder.waitFor((m) => m.type === "error");
  assert.match(err.reason, /busy/);
  intruder.ws.close();

  // malformed and non-finite payloads
  op.ws.send("{not json");
  await op.waitFor((m) => m.type === "error" && m.reason === "malformed JSON");
  op.ws.send('{"version":2,"type":"target","session":"op-1","seq":999999,"target_mode":"position_norm","target":1e999,"enabled":true}');
  await op.waitFor((m) => m.type === "error" && m.reason === "target must be a finite number");
  op.send({ type: "arm" });
  const ack = await op.waitFor((m) => m.type === "ack" && m.for === "arm");
  assert.equal(ack.ok, true, ack.reason);
  await op.waitFor((m) => m.type === "telemetry" && m.arm_state === "ARMED");

  op.send({ type: "set_fault_preset", preset: "delay_300ms" });
  await op.waitFor((m) => m.type === "ack" && m.for === "set_fault_preset");
  await op.waitFor((m) => m.type === "telemetry" && m.arm_state === "DISARMED" && m.fault === "STALE_INFO");
  op.send({ type: "set_fault_preset", preset: "healthy" });
  await sleep(400);
  t = op.latestTelemetry();
  assert.equal(t.arm_state, "DISARMED", "healthy link alone must not re-arm");

  op.send({ type: "arm" });
  await op.waitFor((m) => m.type === "telemetry" && m.arm_state === "ARMED" && m.seq > t.seq!);
  clearInterval(send);
  const disarmsBefore = bridge.lab.disarmToken;
  op.ws.close();
  await sleep(200);
  assert.equal(bridge.lab.disarmToken, disarmsBefore + 1, "operator loss sends disarm");
  assert.equal(bridge.gate.session, null);

  // Pi goes silent: source flips to DISCONNECTED, never to mock
  pi.stop();
  const watcher = new Client(bridge.wsPort, "watch");
  await watcher.open();
  await watcher.waitFor((m) => m.type === "telemetry" && m.source === "DISCONNECTED" && m.arm_state === null);
  watcher.ws.close();
});

test("garbage datagrams on the v1 port are counted and ignored", async () => {
  const s = dgram.createSocket("udp4");
  const before = bridge.rejectedDatagrams;
  await new Promise<void>((r) => s.send(Buffer.from("hello"), bridge.udpPort, "127.0.0.1", () => r()));
  await sleep(50);
  s.close();
  assert.equal(bridge.rejectedDatagrams, before + 1);
});

test("passive Pico reports map upward travel to shallower probe depth and reject arm", async () => {
  const sock = dgram.createSocket("udp4");
  const c = new Client(bridge.wsPort, "pico-bench");
  const report = (position: number, sequence: number) => {
    const req = pi.pi.tick(process.hrtime.bigint());
    sock.send(encodeGuq1({
      ...req, sessionId: 0x4243, sequence, flags: FLAG_PICO_PASSIVE, paddleAngle: position,
    }), bridge.udpPort, "127.0.0.1");
  };
  try {
    await c.open();
    report(0.75, 1);
    const measured = await c.waitFor((m) => m.source === "QNX_LIVE_PHYSICAL");
    assert.equal(measured.position_norm, 0.25);
    assert.equal(measured.position_source, "MEASURED");
    assert.equal(measured.lab_model_force, null);
    assert.equal(measured.target_norm, null);
    c.send({ type: "arm" });
    const arm = await c.waitFor((m) => m.type === "ack" && m.for === "arm");
    assert.equal(arm.ok, false);
    report(NaN, 2);
    const missing = await c.waitFor((m) => m.source === "QNX_LIVE_PHYSICAL" && m.seq === 2);
    assert.equal(missing.position_norm, null);
    assert.equal(missing.position_source, null);
  } finally {
    c.ws.close();
    sock.close();
  }
});
