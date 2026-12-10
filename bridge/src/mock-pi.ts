import {
  FLAG_ANGLE_FROM_LAB,
  type ArmState,
  type FaultCode,
  type Guq1,
  type Gur1,
} from "./v1codec.ts";

/**
 * OFFLINE_MOCK ONLY. A TypeScript port of guardian_rt's --lab loop and
 * qnx/src/guardian_policy.c so the bridge and Unity can be exercised with no
 * Pi attached. Its output is always labeled OFFLINE_MOCK and is never
 * presented as QNX output.
 */

const CFG = {
  tFadeS: 0.08,
  tOffS: 0.25,
  dutyLimit: 0.85,
  slewLimit: 0.08,
  rearmNeutral: 0.05,
};

export function authorityFromAge(ageS: number, tFade = CFG.tFadeS, tOff = CFG.tOffS): number {
  if (!Number.isFinite(ageS) || ageS < 0) return 0;
  if (ageS <= tFade) return 1;
  if (ageS >= tOff) return 0;
  return 1 - (ageS - tFade) / (tOff - tFade);
}

function armFromAuthority(authority: number, fault: FaultCode): ArmState {
  if (fault !== "NONE" && fault !== "STALE_INFO") return "DISARMED";
  if (authority <= 0) return "DISARMED";
  if (authority < 1) return "FADING";
  return "ARMED";
}

function slew(cur: number, target: number, limit: number): number {
  const d = target - cur;
  return Math.abs(d) <= limit ? target : cur + Math.sign(d) * limit;
}

/** Supervisor state, guardian_supervisor_state_t. */
class MockSupervisor {
  armedLatch = false;
  lastSession = 0;
  lastSeq = 0;
  applied = 0;
  authority = 0;
  fault: FaultCode = "NONE";
  arm: ArmState = "DISARMED";

  command(session: number, seq: number, nowNs: bigint, echoNs: bigint, requested: number, fresh: boolean): void {
    let fault: FaultCode = "NONE";
    let authority = 0;
    if (!fresh) {
      // guardian_rt --lab before the first response: no packet ever seen.
      fault = "DROPOUT";
    } else if (this.lastSession !== 0 && session !== this.lastSession) {
      fault = "BAD_SESSION";
      this.armedLatch = false;
    } else if (this.lastSeq !== 0 && seq <= this.lastSeq) {
      fault = "BAD_SEQUENCE";
    } else if (!Number.isFinite(requested)) {
      fault = "OUT_OF_RANGE";
      this.armedLatch = false;
    } else {
      const age = Math.max(0, Number(nowNs - echoNs) / 1e9);
      authority = authorityFromAge(age);
      if (authority <= 0) {
        fault = "STALE_INFO";
        this.armedLatch = false;
      } else if (!this.armedLatch) {
        fault = "SUPERVISOR_HOLD";
        authority = 0;
      } else {
        this.lastSeq = seq;
        this.lastSession = session;
        if (authority < 1) fault = "STALE_INFO";
      }
    }
    const limited = Math.min(CFG.dutyLimit, Math.max(-CFG.dutyLimit, requested));
    const target = this.armedLatch ? limited * authority : 0;
    this.applied = slew(this.applied, target, CFG.slewLimit);
    this.authority = authority;
    this.fault = fault;
    this.arm = armFromAuthority(authority, fault);
  }

  rearm(requested: number, fresh: boolean, ageS: number): boolean {
    const ok =
      Math.abs(requested) < CFG.rearmNeutral && fresh && Number.isFinite(ageS) && ageS <= CFG.tFadeS;
    if (ok) {
      this.armedLatch = true;
      this.fault = "NONE";
    }
    return ok;
  }

  disarm(): void {
    this.armedLatch = false;
    this.fault = "MANUAL_DISARM";
    this.applied = 0;
    this.arm = "DISARMED";
  }
}

/** guardian_rt --lab, one tick per call. */
export class MockPi {
  readonly sessionId: number;
  private seq = 0;
  private latest: Gur1 | null = null;
  private inbox: Gur1[] = [];
  private rearmToken = 0;
  private disarmToken = 0;
  readonly sup = new MockSupervisor();

  constructor(sessionId = (Date.now() & 0x7fffffff) | 1) {
    this.sessionId = sessionId >>> 0;
  }

  deliver(res: Gur1): void {
    if (res.sessionId === this.sessionId) this.inbox.push(res);
  }

  tick(nowNs: bigint): Guq1 {
    let force = 0;
    let echoNs = nowNs;
    let angle = 0.05;
    let fresh = false;
    for (const r of this.inbox) {
      if (!this.latest) {
        // Adopt the lab's tokens: connecting is not a re-arm.
        this.rearmToken = r.rearmToken;
        this.disarmToken = r.disarmToken;
      }
      if (!this.latest || r.echoGeneratedAtNs >= this.latest.echoGeneratedAtNs) this.latest = r;
    }
    this.inbox = [];
    if (this.latest) {
      force = this.latest.contactForce;
      echoNs = this.latest.echoGeneratedAtNs;
      angle = this.latest.paddleAngle;
      fresh = true;
    }
    const requested = fresh ? Math.max(-1, Math.min(1, force / 8)) : 0;
    if (this.latest) {
      if (this.latest.disarmToken !== this.disarmToken) {
        this.disarmToken = this.latest.disarmToken;
        this.sup.disarm();
      }
      if (this.latest.rearmToken !== this.rearmToken) {
        this.rearmToken = this.latest.rearmToken;
        this.sup.rearm(requested, fresh, Math.max(0, Number(nowNs - echoNs) / 1e9));
      }
    }
    this.seq = (this.seq + 1) >>> 0;
    this.sup.command(this.sessionId, this.seq, nowNs, echoNs, requested, fresh);
    return {
      sessionId: this.sessionId,
      sequence: this.seq,
      flags: FLAG_ANGLE_FROM_LAB,
      generatedAtNs: nowNs,
      requestedDuty: requested,
      appliedDuty: this.sup.applied,
      authority: this.sup.authority,
      armState: this.sup.arm,
      fault: this.sup.fault,
      infoAgeMs: fresh ? Number(nowNs - echoNs) / 1e6 : -1,
      paddleAngle: angle,
    };
  }
}
