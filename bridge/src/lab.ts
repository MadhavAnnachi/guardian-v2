import {
  FLAG_ANGLE_FROM_LAB,
  FLAG_PICO_PASSIVE,
  FLAG_PICO_MOTOR,
  MOTOR_TRAJECTORY_MARKER,
  MOTOR_DELAY_MARKER,
  FLAG_PICO_INHIBITED,
  sequenceAfter,
  type Guq1,
  type Gur1,
} from "./v1codec.ts";

/**
 * Laptop lab role from Guardian v1,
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
  "delay_20ms",
  "delay_50ms",
  "delay_70ms",
  "delay_90ms",
  "delay_120ms",
  "dropout",
] as const;
export type FaultPreset = (typeof FAULT_PRESETS)[number];

export function presetDelayMs(p: FaultPreset): number {
  switch (p) {
    case "delay_20ms": return 20;
    case "delay_50ms": return 50;
    case "delay_70ms": return 70;
    case "delay_90ms": return 90;
    case "delay_120ms": return 120;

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

/** Plant constants inherited from the v1 simulator. */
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
  private motorClutch: { input: number; depth: number; direction: number; driving: boolean; furthestDepth: number; pwmStartedAt: number | null } | null = null;
  private prevForceAngle: number | null = null;
  private prevForceAtMs = 0;
  private velocity = 0;
  private lastForce = 0;
  private motorVelocity = 0;
  private motorDisarmPending = false;
  private motorDelayed: Gur1 | null = null;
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
    const req = this.latest?.req;
    if (req && (req.flags & FLAG_PICO_MOTOR)) {
      if (!enabled || !this.linkLive(nowMs) || !Number.isFinite(req.paddleAngle)) {
        this.clearTarget();
        return;
      }
      if (this.target && nowMs - this.target.atMs > 120) {
        this.clearTarget();
        this.requestDisarm();
      }
      if (!this.motorClutch) {
        const depth = 1 - req.paddleAngle;
        this.motorClutch = { input: positionNorm, depth, direction: 0, driving: false, furthestDepth: depth, pwmStartedAt: null };
      }
      const { input, depth } = this.motorClutch;
      const minimum = Math.min(0.24, depth);
      const maximum = Math.max(0.70, depth);
      const goal = Math.max(minimum, Math.min(maximum, depth + (positionNorm - input) * 0.5));
      const previous = this.target?.positionNorm ?? depth;
      const dt = this.target ? Math.max(0, nowMs - this.target.atMs) / 1000 : 0;
      // Slow the requested depth around contact with a continuous transition.
      const clearance = Math.min(1, Math.abs(previous - LAB_CONFIG.wallPosition) / 0.08);
      const speed = 0.14 + 0.31 * clearance * clearance * (3 - 2 * clearance);
      const maxStep = speed * dt;
      positionNorm = previous + Math.max(-maxStep, Math.min(maxStep, goal - previous));
    }
    this.target = { positionNorm, enabled, atMs: nowMs };
  }

  /** Operator released / lost: stop motion requests; angle holds. */
  clearTarget(): void {
    if (this.motorClutch) {
      for (const entry of this.queue) entry.res.contactForce = 0;
      if (this.motorDelayed) this.motorDelayed.contactForce = 0;
    }
    this.target = null;
    this.motorClutch = null;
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

  /** Applies to responses generated from now on; already-queued ones keep their delay. */
  setPreset(p: FaultPreset): void {
    if (this.latest && (this.latest.req.flags & FLAG_PICO_MOTOR) && p !== this.preset) {
      this.clearTarget();
      this.queue = [];
      this.motorDelayed = null;
      if (p === "healthy") this.requestDisarm();
    }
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
    if ((r.flags & FLAG_PICO_MOTOR) && this.preset !== "healthy") {
      return { ok: false, reason: "Select Nominal before arming the motor" };
    }
    if ((r.flags & FLAG_PICO_MOTOR) && !Number.isFinite(r.paddleAngle)) {
      return { ok: false, reason: "Pico position unavailable" };
    }
    if (r.flags & FLAG_PICO_INHIBITED) {
      return { ok: false, reason: "Paddle outside the powered travel guard or ADC unstable" };
    }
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
    if (this.latest && (this.latest.req.flags & FLAG_PICO_MOTOR)) {
      this.clearTarget();
      this.motorDisarmPending = true;
    }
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
    if (order === "new-session" && this.latest) {
      this.sessionChanges += 1;
      if (req.flags & FLAG_PICO_MOTOR) {
        this.clearTarget();
        this.queue = [];
        this.motorDelayed = null;
      }
    }
    const previous = this.latest?.req;
    this.latest = { req, atMs: nowMs };

    if (req.flags & FLAG_PICO_PASSIVE) {
      this.clearTarget();
      this.queue = [];
      this.prevForceAngle = null;
      this.lastForce = 0;
      return null; // passive sensor reports are one-way
    }

    if (req.flags & FLAG_PICO_MOTOR) {
      if (this.motorDisarmPending) {
        // An explicit stop must still reach the Pi during a fault demo.
        this.motorDisarmPending = false;
        this.queue = [];
        this.motorDelayed = null;
        return {
          sessionId: req.sessionId, sequence: req.sequence, echoGeneratedAtNs: req.generatedAtNs,
          rearmToken: this.rearmToken, disarmToken: this.disarmToken,
          contactForce: 0, paddleAngle: 0.5, wallPosition: MOTOR_TRAJECTORY_MARKER,
        };
      }
      if (this.target && nowMs - this.target.atMs > 120) {
        this.clearTarget();
        this.requestDisarm();
      }
      const t = this.target;
      const canMove = !(req.flags & FLAG_PICO_INHIBITED) && t?.enabled && nowMs - t.atMs <= 120 && Number.isFinite(req.paddleAngle);
      const targetDepth = t?.positionNorm ?? 0.5;
      const measuredDepth = 1 - req.paddleAngle;
      const error = measuredDepth - targetDepth;
      const dt = previous ? Number(req.generatedAtNs - previous.generatedAtNs) / 1e9 : 0;
      if (order === "in-order" && previous && dt > 0 && dt <= 0.08 &&
          Number.isFinite(previous.paddleAngle) && Number.isFinite(req.paddleAngle)) {
        const velocity = (previous.paddleAngle - req.paddleAngle) / dt;
        const alpha = 1 - Math.exp(-dt / 0.065);
        this.motorVelocity += alpha * (velocity - this.motorVelocity);
      } else {
        this.motorVelocity = 0;
      }
      // Start farther from the target than we stop, so sensor noise does not
      // toggle the drive near the target. Reverse only when the hand reverses.
      const clutch = this.motorClutch;
      let force = 0;
      if (clutch) {
        const direction = Math.sign(error);
        const distance = Math.abs(error);
        const stopError = 0.011;
        const startError = 0.020;
        if (canMove && clutch.direction !== 0) {
          const retreat = (targetDepth - clutch.furthestDepth) * clutch.direction;
          if (retreat < 0) {
            clutch.furthestDepth = targetDepth;
          } else if (retreat >= startError && direction === -clutch.direction && distance > startError) {
            clutch.direction = direction;
            clutch.furthestDepth = targetDepth;
            clutch.driving = false;
            clutch.pwmStartedAt = null;
          }
        }
        // Near contact, cut PWM before the target to account for motor coast.
        const contactProximity = Math.max(0, 1 - Math.abs(measuredDepth - LAB_CONFIG.wallPosition) / 0.08);
        const speedTowardTarget = Math.max(0, -direction * this.motorVelocity);
        const coast = Math.min(0.06, speedTowardTarget * 0.09);
        const remaining = distance - coast * contactProximity;
        const threshold = clutch.driving ? stopError : startError;
        const handMoved = Math.abs(targetDepth - clutch.depth) >= startError;
        clutch.driving = !!canMove && remaining > threshold &&
                          (clutch.direction !== 0 || handMoved) &&
                          (clutch.direction === 0 || clutch.direction === direction);
        if (clutch.driving) {
          if (clutch.direction === 0) clutch.furthestDepth = targetDepth;
          clutch.direction = direction;
          const approach = Math.min(1, (remaining - stopError) / 0.115);
          // Give the motor enough PWM to break static friction, then blend
          // back to the gentle approach profile as the paddle starts moving.
          const moving = Math.min(1, speedTowardTarget / 0.15);
          const breakawayDuty = 0.245 - 0.041 * moving;
          const duty = Math.max(breakawayDuty, 0.204 + 0.051 * approach);
          // Start the ramp only after the Pico reports PWM, so its reversal pause
          // cannot consume the ramp before the motor actually starts.
          if (Math.sign(req.appliedDuty) === direction) {
            clutch.pwmStartedAt ??= nowMs;
          } else {
            clutch.pwmStartedAt = null;
          }
          const startupDuty = 0.225;
          const ramp = clutch.pwmStartedAt === null ? 0 : Math.min(1, (nowMs - clutch.pwmStartedAt) / 75);
          const eased = ramp * ramp * (3 - 2 * ramp);
          force = direction * (startupDuty + (duty - startupDuty) * eased) * 8;
        } else {
          clutch.pwmStartedAt = null;
        }
      }
      const response = {
        sessionId: req.sessionId, sequence: req.sequence, echoGeneratedAtNs: req.generatedAtNs,
        rearmToken: this.rearmToken, disarmToken: this.disarmToken,
        contactForce: force, paddleAngle: targetDepth, wallPosition: MOTOR_TRAJECTORY_MARKER,
      };
      if (this.preset === "healthy") return response;
      if (this.preset === "dropout") return null;

      const due = this.scheduleResponse(nowMs, response);
      // At 100 Hz, timer jitter may leave a tick with no newly due command.
      // Refresh the heartbeat while retaining the command's original age.
      const delayed = this.motorDelayed = due ?? this.motorDelayed;
      if (!delayed) return { ...response, contactForce: 0 }; // priming: fresh heartbeat, stationary
      // The sequence echoes the current heartbeat. Only the command stamp and
      // target are delayed. A current release or reversal gates off old drive.
      return {
        ...delayed, sequence: req.sequence, wallPosition: MOTOR_DELAY_MARKER,
        contactForce: Math.sign(force) === Math.sign(delayed.contactForce) ? delayed.contactForce : 0,
      };
    }

    this.advanceAngle(nowMs);
    const angle = req.flags & FLAG_ANGLE_FROM_LAB ? this.angle : req.paddleAngle;
    const force = this.computeForce(angle, nowMs);
    this.lastForce = force;

    return this.scheduleResponse(nowMs, {
      sessionId: req.sessionId, sequence: req.sequence,
      echoGeneratedAtNs: req.generatedAtNs, // untouched echo
      contactForce: force, paddleAngle: angle, wallPosition: LAB_CONFIG.wallPosition,
    });
  }

  private scheduleResponse(nowMs: number, response: Omit<Gur1, "rearmToken" | "disarmToken">): Gur1 | null {
    if (this.preset !== "dropout") {
      this.queue.push({ deliverAtMs: nowMs + presetDelayMs(this.preset), res: response });
    }
    // v1 RemoteSimulator.poll: deliver the newest ready response; older ready
    // ones are superseded, not-yet-due ones stay queued.
    const ready = this.queue.filter((q) => q.deliverAtMs <= nowMs).at(-1);
    if (!ready) return null;
    this.queue = this.queue.filter((q) => q.deliverAtMs > nowMs);
    return { ...ready.res, rearmToken: this.rearmToken, disarmToken: this.disarmToken };
  }
}
