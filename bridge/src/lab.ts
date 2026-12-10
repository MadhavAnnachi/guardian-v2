import {
  FLAG_ANGLE_FROM_LAB,
  sequenceAfter,
  type Guq1,
  type Gur1,
} from "./v1codec.ts";

/**
 * Laptop "lab" role from Guardian v1 (src/lib/runtime.ts + remote-sim.ts),
 * re-hosted for v2: the operator's bounded target sets the paddle angle the lab
 * owns (FLAG_ANGLE_FROM_LAB: no encoder yet), the lab computes spring-damper
 * contact force, and scripted network faults are applied to GUR1 responses so
 * they reach the real Pi supervisor. QNX decides arm state and applied duty.
 */

export const FAULT_PRESETS = [
  "healthy",
  "delay_100ms",
  "delay_200ms",
  "delay_300ms",
  "dropout",
] as const;
export type FaultPreset = (typeof FAULT_PRESETS)[number];

export function presetDelayMs(p: FaultPreset): number {
  switch (p) {
    case "delay_100ms":
      return 100;
    case "delay_200ms":
      return 200;
    case "delay_300ms":
      return 300;
    default:
      return 0;
  }
}

/** Plant constants: v1 DEFAULT_CONFIG (src/lib/protocol.ts). */
export const LAB_CONFIG = {
  wallStiffness: 18,
  wallDamping: 0.35,
  /** Wall position, paddle radians. */
  wallPosition: 0.35,
  /** position_norm 0..1 maps to paddle angle 0..ANGLE_SPAN_RAD. */
  angleSpanRad: 1.0,
  /** Operator angle slew limit (rad/s), bridge-side bound on top of Unity's. */
  maxAngleRateRadS: 1.5,
  /** Operator target older than this is ignored (angle holds). */
  targetStaleMs: 250,
  /** Re-arm only when |requested duty| is below this (v1 rearm_neutral). */
  rearmNeutral: 0.05,
  /** Re-arm only with information age <= v1 T_fade (guardian_try_rearm). */
  rearmMaxAgeMs: 80,
  /** Link considered live while a GUQ1 arrived within this window. */
  linkLiveMs: 250,
  velocityAlpha: 0.4,
} as const;

export function springDamperForce(
  x: number,
  v: number,
  wall: number,
  k: number,
  b: number,
): number {
  const pen = Math.max(0, x - wall);
  if (pen <= 0) return 0;
  return -Math.max(0, k * pen + b * v);
}

type Order = "in-order" | "new-session" | "stale";

export interface LabReport {
  req: Guq1;
  atMs: number;
}

export interface OperatorTarget {
  positionNorm: number;
  enabled: boolean;
  atMs: number;
}

export class LabCore {
  private angle = 0;
  private lastAngleAtMs: number | null = null;
  private target: OperatorTarget | null = null;
  private prevForceAngle: number | null = null;
  private prevForceAtMs = 0;
  private velocity = 0;
  private lastForce = 0;
  private queue: { deliverAtMs: number; res: Omit<Gur1, "rearmToken" | "disarmToken"> }[] = [];

  preset: FaultPreset = "healthy";
  rearmToken = 0;
  disarmToken = 0;

  /** Order tracking (port of v1 classifyPiReport). */
  private sessionId = 0;
  private lastSeq = 0;
  private lastGenNs = 0n;
  private retired: number[] = [];

  latest: LabReport | null = null;
  staleReports = 0;
  sessionChanges = 0;

  setTarget(positionNorm: number, enabled: boolean, nowMs: number): void {
    this.target = { positionNorm, enabled, atMs: nowMs };
  }

  /** Operator released / lost: stop motion requests; angle holds. */
  clearTarget(): void {
    this.target = null;
  }

  get operatorTarget(): OperatorTarget | null {
    return this.target;
  }

  get labAngle(): number {
    return this.angle;
  }

  get labForce(): number {
    return this.lastForce;
  }

  /** Applies to responses generated from now on; already-queued ones keep their delay (v1 remote-sim). */
  setPreset(p: FaultPreset): void {
    this.preset = p;
  }

  linkLive(nowMs: number): boolean {
    return this.latest !== null && nowMs - this.latest.atMs <= LAB_CONFIG.linkLiveMs;
  }

  /**
   * Ask QNX to re-arm. Mirrors v1 rearmPi(): needs a live link, a non-stale
   * age report and near-neutral requested duty. The Pi supervisor re-checks
   * freshness and neutrality itself; this is only a pre-filter.
   */
  requestRearm(nowMs: number): { ok: boolean; reason: string } {
    if (!this.latest || !this.linkLive(nowMs)) {
      return { ok: false, reason: "no live QNX link" };
    }
    const r = this.latest.req;
    if (!(Math.abs(r.requestedDuty) < LAB_CONFIG.rearmNeutral)) {
      return { ok: false, reason: "requested duty not neutral (move probe out of the wall)" };
    }
    if (!(r.infoAgeMs >= 0 && r.infoAgeMs <= LAB_CONFIG.rearmMaxAgeMs)) {
      return { ok: false, reason: `information age not fresh (need <= ${LAB_CONFIG.rearmMaxAgeMs} ms)` };
    }
    this.rearmToken = (this.rearmToken + 1) >>> 0;
    return { ok: true, reason: `re-arm token ${this.rearmToken} sent to QNX` };
  }

  requestDisarm(): { ok: boolean; reason: string } {
    this.disarmToken = (this.disarmToken + 1) >>> 0;
    return { ok: true, reason: `disarm token ${this.disarmToken} sent to QNX` };
  }

  private classify(req: Guq1): Order {
    if (this.sessionId !== 0 && req.sessionId === this.sessionId) {
      if (!sequenceAfter(req.sequence, this.lastSeq)) return "stale";
      this.lastSeq = req.sequence;
      if (req.generatedAtNs > this.lastGenNs) this.lastGenNs = req.generatedAtNs;
      return "in-order";
    }
    if (this.retired.includes(req.sessionId)) return "stale";
    if (this.sessionId !== 0 && req.generatedAtNs < this.lastGenNs) return "stale";
    if (this.sessionId !== 0) {
      this.retired.push(this.sessionId);
      if (this.retired.length > 8) this.retired.shift();
    }
    this.sessionId = req.sessionId;
    this.lastSeq = req.sequence;
    this.lastGenNs = req.generatedAtNs;
    return "new-session";
  }

  private advanceAngle(nowMs: number): void {
    const dtS =
      this.lastAngleAtMs === null ? 0 : Math.min(0.1, Math.max(0, (nowMs - this.lastAngleAtMs) / 1000));
    this.lastAngleAtMs = nowMs;
    const t = this.target;
    if (!t || !t.enabled || nowMs - t.atMs > LAB_CONFIG.targetStaleMs) return; // hold
    const goal = Math.min(1, Math.max(0, t.positionNorm)) * LAB_CONFIG.angleSpanRad;
    const step = LAB_CONFIG.maxAngleRateRadS * dtS;
    const d = goal - this.angle;
    this.angle = Math.abs(d) <= step ? goal : this.angle + Math.sign(d) * step;
  }

  private computeForce(x: number, nowMs: number): number {
    if (this.prevForceAngle === null) {
      this.velocity = 0;
    } else {
      const dt = (nowMs - this.prevForceAtMs) / 1000;
      if (dt > 0) {
        const raw = (x - this.prevForceAngle) / dt;
        const a = LAB_CONFIG.velocityAlpha;
        this.velocity = a * raw + (1 - a) * this.velocity;
      }
    }
    this.prevForceAngle = x;
    this.prevForceAtMs = nowMs;
    return springDamperForce(
      x,
      this.velocity,
      LAB_CONFIG.wallPosition,
      LAB_CONFIG.wallStiffness,
      LAB_CONFIG.wallDamping,
    );
  }

  /**
   * One GUQ1 from guardian_rt at bridge time nowMs. Returns the GUR1 to send
   * now (newest response whose injected delay has elapsed), or null.
   */
  handleRequest(req: Guq1, nowMs: number): Gur1 | null {
    const order = this.classify(req);
    if (order === "stale") {
      this.staleReports += 1;
      return null;
    }
    if (order === "new-session" && this.latest) this.sessionChanges += 1;
    this.latest = { req, atMs: nowMs };

    this.advanceAngle(nowMs);
    const angle = req.flags & FLAG_ANGLE_FROM_LAB ? this.angle : req.paddleAngle;
    const force = this.computeForce(angle, nowMs);
    this.lastForce = force;

    if (this.preset !== "dropout") {
      this.queue.push({
        deliverAtMs: nowMs + presetDelayMs(this.preset),
        res: {
          sessionId: req.sessionId,
          sequence: req.sequence,
          echoGeneratedAtNs: req.generatedAtNs, // untouched echo
          contactForce: force,
          paddleAngle: angle,
          wallPosition: LAB_CONFIG.wallPosition,
        },
      });
    }
    // v1 RemoteSimulator.poll: deliver the newest ready response; older ready
    // ones are superseded, not-yet-due ones stay queued.
    const ready = this.queue.filter((q) => q.deliverAtMs <= nowMs).at(-1);
    if (!ready) return null;
    this.queue = this.queue.filter((q) => q.deliverAtMs > nowMs);
    return { ...ready.res, rearmToken: this.rearmToken, disarmToken: this.disarmToken };
  }
}
