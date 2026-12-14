import dgram from "node:dgram";
import { performance } from "node:perf_hooks";
import { WebSocketServer, type WebSocket } from "ws";

import {
  MAX_CLIENT_MESSAGE_BYTES,
  finiteOrNull,
  parseClientMessage,
  type Ack,
  type ClientMsg,
  type ErrorMsg,
  type Source,
  type Telemetry,
} from "./envelope.ts";
import { LAB_CONFIG, LabCore } from "./lab.ts";
import { MockPi } from "./mock-pi.ts";
import { OperatorGate } from "./operator.ts";
import { FLAG_ANGLE_FROM_LAB, FLAG_PICO_MOTOR, FLAG_PICO_PASSIVE, FLAG_SUPERVISOR_DOWN, V1_UDP_PORT, decodeGuq1, encodeGur1 } from "./v1codec.ts";

export type BridgeMode = "v1" | "mock";

export interface BridgeOptions {
  mode: BridgeMode;
  /** WebSocket bind address. Pass the laptop's LAN IP for Quest; 127.0.0.1 for Desktop only. */
  wsHost: string;
  wsPort: number;
  /** UDP bind for the v1 GUQ1/GUR1 link (v1 lab binds 0.0.0.0). */
  udpHost: string;
  udpPort: number;
  telemetryHz: number;
  motorPi?: string;
  motorQuest?: string;
  log?: (line: string) => void;
  now?: () => number;
}

export const DEFAULT_OPTIONS: BridgeOptions = {
  mode: "v1",
  wsHost: "127.0.0.1",
  wsPort: 47471,
  udpHost: "0.0.0.0",
  udpPort: V1_UDP_PORT,
  telemetryHz: 30,
};

export class Bridge {
  readonly lab = new LabCore();
  readonly gate = new OperatorGate<WebSocket>();
  private readonly opts: BridgeOptions;
  private readonly now: () => number;
  private readonly log: (line: string) => void;
  private wss: WebSocketServer | null = null;
  private udp: dgram.Socket | null = null;
  private mock: MockPi | null = null;
  private readonly peer = new WeakMap<WebSocket, string>();
  private timers: NodeJS.Timeout[] = [];
  private lastSource: Source | null = null;
  rejectedDatagrams = 0;

  constructor(opts: Partial<BridgeOptions> = {}) {
    this.opts = { ...DEFAULT_OPTIONS, ...opts };
    this.now = this.opts.now ?? (() => performance.now());
    this.log = this.opts.log ?? ((l) => console.log(l));
  }

  get wsPort(): number {
    const a = this.wss?.address();
    return typeof a === "object" && a ? a.port : this.opts.wsPort;
  }

  get udpPort(): number {
    return this.udp?.address().port ?? this.opts.udpPort;
  }

  async start(): Promise<void> {
    if (this.opts.mode === "v1") await this.startUdp();
    else this.startMock();
    await this.startWs();
    this.timers.push(setInterval(() => this.broadcastTelemetry(), Math.round(1000 / this.opts.telemetryHz)));
    this.timers.push(setInterval(() => this.housekeeping(), 100));
    this.log(
      `[bridge] mode=${this.opts.mode} ws=ws://${this.opts.wsHost}:${this.wsPort}` +
        (this.opts.mode === "v1" ? ` udp=${this.opts.udpHost}:${this.udpPort} (waiting for guardian_rt --lab)` : " (OFFLINE_MOCK: no QNX)"),
    );
  }

  async stop(): Promise<void> {
    for (const t of this.timers) clearInterval(t);
    this.timers = [];
    this.udp?.close();
    this.udp = null;
    if (this.wss) {
      for (const c of this.wss.clients) c.terminate();
      await new Promise<void>((r) => this.wss!.close(() => r()));
      this.wss = null;
    }
  }

  private startUdp(): Promise<void> {
    return new Promise((resolve, reject) => {
      const sock = dgram.createSocket("udp4");
      sock.once("error", reject);
      sock.on("message", (msg, rinfo) => {
        const req = decodeGuq1(msg);
        if (!req || (req.flags & FLAG_PICO_MOTOR
          ? rinfo.address !== this.opts.motorPi || !this.opts.motorQuest
          : !!this.opts.motorPi)) {
          this.rejectedDatagrams += 1;
          return;
        }
        const res = this.lab.handleRequest(req, this.now());
        if (res) sock.send(encodeGur1(res), rinfo.port, rinfo.address);
      });
      sock.bind(this.opts.udpPort, this.opts.udpHost, () => {
        sock.off("error", reject);
        sock.on("error", (e) => this.log(`[bridge] udp error (ignored): ${e.message}`));
        this.udp = sock;
        resolve();
      });
    });
  }

  private startMock(): void {
    this.mock = new MockPi();
    const step = () => {
      const nowMs = this.now();
      const req = this.mock!.tick(BigInt(Math.round(nowMs * 1e6)));
      const res = this.lab.handleRequest(req, nowMs);
      if (res) this.mock!.deliver(res);
    };
    this.timers.push(setInterval(step, 4)); // ~250 Hz
  }

  private startWs(): Promise<void> {
    return new Promise((resolve, reject) => {
      const wss = new WebSocketServer({
        host: this.opts.wsHost,
        port: this.opts.wsPort,
        maxPayload: MAX_CLIENT_MESSAGE_BYTES,
      });
      wss.once("error", reject);
      wss.on("listening", () => {
        wss.off("error", reject);
        this.wss = wss;
        resolve();
      });
      wss.on("connection", (ws, req) => {
        this.peer.set(ws, req.socket.remoteAddress ?? "");
        this.log(`[bridge] client connected from ${req.socket.remoteAddress}`);
        ws.on("message", (data, isBinary) => {
          if (isBinary) return this.send(ws, { version: 2, type: "error", seq: null, reason: "binary frames not accepted" });
          this.onClientMessage(ws, data as Buffer);
        });
        ws.on("close", () => {
          const s = this.gate.releaseSocket(ws);
          if (s) this.onOperatorLost(s, "connection closed");
        });
        ws.on("error", () => {});
        this.send(ws, this.telemetry());
      });
    });
  }

  private send(ws: WebSocket, msg: Telemetry | Ack | ErrorMsg): void {
    if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(msg));
  }

  private onOperatorLost(session: string, why: string): void {
    this.lab.clearTarget();
    const r = this.lab.requestDisarm();
    this.log(`[bridge] operator ${session} lost (${why}): target cleared, ${r.reason}`);
  }

  /** Exposed for tests. */
  onClientMessage(ws: WebSocket, data: Buffer | string): void {
    const parsed = parseClientMessage(data);
    if (!parsed.ok) {
      return this.send(ws, { version: 2, type: "error", seq: parsed.seq, reason: parsed.reason });
    }
    const msg = parsed.msg;
    if (this.opts.motorPi && this.peer.get(ws) !== this.opts.motorQuest) {
      return this.send(ws, { version: 2, type: "error", seq: msg.seq, reason: "motor control reserved for the bench headset" });
    }
    const nowMs = this.now();
    const admit = this.gate.admit(ws, msg.session, msg.seq, nowMs);
    if (!admit.ok) return this.send(ws, { version: 2, type: "error", seq: msg.seq, reason: admit.reason });
    if (admit.claimed) this.log(`[bridge] operator session ${msg.session} active (never auto-arms)`);
    this.apply(ws, msg, nowMs);
  }

  private apply(ws: WebSocket, msg: ClientMsg, nowMs: number): void {
    const flags = this.lab.latest?.req.flags ?? 0;
    if ((flags & FLAG_PICO_MOTOR) && msg.type === "arm" && this.lab.operatorTarget?.enabled) {
      return this.send(ws, {
        version: 2, type: "ack", for: "arm", seq: msg.seq, ok: false,
        reason: "Release the grip before arming",
      });
    }
    if (flags & FLAG_PICO_PASSIVE) {
      if (msg.type === "target") return;
      return this.send(ws, {
        version: 2,
        type: "ack",
        for: msg.type,
        seq: msg.seq,
        ok: msg.type === "disarm",
        reason: "Pico bench mode: paddle telemetry only, motor disabled",
      });
    }
    switch (msg.type) {
      case "target":
        if (msg.enabled) this.lab.setTarget(msg.target, true, nowMs);
        else this.lab.clearTarget(); // release = stop motion requests, hold angle
        return;
      case "arm": {
        const r = this.lab.requestRearm(nowMs);
        this.log(`[bridge] arm request seq=${msg.seq}: ${r.ok ? "forwarded" : "refused"} (${r.reason})`);
        return this.send(ws, { version: 2, type: "ack", for: "arm", seq: msg.seq, ...r });
      }
      case "disarm": {
        const r = this.lab.requestDisarm();
        this.log(`[bridge] disarm seq=${msg.seq}: ${r.reason}`);
        return this.send(ws, { version: 2, type: "ack", for: "disarm", seq: msg.seq, ...r });
      }
      case "set_fault_preset":
        this.lab.setPreset(msg.preset);
        this.log(`[bridge] fault preset -> ${msg.preset}`);
        return this.send(ws, {
          version: 2,
          type: "ack",
          for: "set_fault_preset",
          seq: msg.seq,
          ok: true,
          reason: `preset ${msg.preset} applied to GUR1 responses`,
        });
    }
  }

  private housekeeping(): void {
    const s = this.gate.expireIdle(this.now());
    if (s) this.onOperatorLost(s, "idle");
    const src = this.source();
    if (src !== this.lastSource) {
      this.log(`[bridge] source -> ${src}`);
      this.lastSource = src;
    }
  }

  source(nowMs = this.now()): Source {
    if (this.opts.mode === "mock") return "OFFLINE_MOCK";
    const latest = this.lab.latest;
    if (!latest || !this.lab.linkLive(nowMs)) return "DISCONNECTED";
    return latest.req.flags & (FLAG_PICO_PASSIVE | FLAG_PICO_MOTOR) ? "QNX_LIVE_PHYSICAL" : "V1_COMPAT";
  }

  telemetry(nowMs = this.now()): Telemetry {
    const source = this.source(nowMs);
    const latest = this.lab.latest;
    const live = source !== "DISCONNECTED" && latest !== null;
    const r = live ? latest!.req : null;
    const t = this.lab.operatorTarget;
    const physical = source === "QNX_LIVE_PHYSICAL";
    const passive = !!(r && r.flags & FLAG_PICO_PASSIVE);
    // Probe depth increases downward, opposite to the rig's measured travel.
    const position = r
      ? finiteOrNull(physical ? 1 - r.paddleAngle : r.paddleAngle / LAB_CONFIG.angleSpanRad)
      : null;
    return {
      version: 2,
      type: "telemetry",
      source,
      session: r ? `${source === "OFFLINE_MOCK" ? "mock" : "qnx"}-${r.sessionId}` : null,
      seq: r ? r.sequence : null,
      position_norm: position,
      position_source: r && position !== null ? (r.flags & FLAG_ANGLE_FROM_LAB ? "LAB_ECHO" : "MEASURED") : null,
      target_norm: !passive && t && t.enabled ? t.positionNorm : null,
      contact_force_n: null,
      lab_model_force: live && !physical ? finiteOrNull(this.lab.labForce) : null,
      requested_duty: r ? finiteOrNull(r.requestedDuty) : null,
      applied_duty: r ? finiteOrNull(r.appliedDuty) : null,
      authority: r ? finiteOrNull(r.authority) : null,
      info_age_ms: r && r.infoAgeMs >= 0 ? finiteOrNull(r.infoAgeMs) : null,
      arm_state: r ? r.armState : null,
      fault: r ? r.fault : null,
      supervisor_down: r ? (r.flags & FLAG_SUPERVISOR_DOWN) !== 0 : null,
      link_age_ms: latest ? Math.max(0, nowMs - latest.atMs) : null,
      fault_preset: passive ? null : this.lab.preset,
      operator_session: this.gate.session,
    };
  }

  private broadcastTelemetry(): void {
    if (!this.wss || this.wss.clients.size === 0) return;
    const msg = JSON.stringify(this.telemetry());
    for (const c of this.wss.clients) if (c.readyState === c.OPEN) c.send(msg);
  }
}
