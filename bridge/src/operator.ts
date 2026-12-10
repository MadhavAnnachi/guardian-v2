/**
 * Single active operator session with strictly monotonic seq.
 * A second client (or an old session) is rejected while one is active; the
 * slot is released when the owning socket closes or goes idle.
 */
export const OPERATOR_IDLE_MS = 2000;

export type GateResult = { ok: true; claimed: boolean } | { ok: false; reason: string };

export class OperatorGate<Sock> {
  private active: { session: string; sock: Sock; lastAtMs: number } | null = null;
  /** Highest seq seen per session; kept after release so replays stay rejected. */
  private lastSeq = new Map<string, number>();

  get session(): string | null {
    return this.active?.session ?? null;
  }

  owns(sock: Sock): boolean {
    return this.active?.sock === sock;
  }

  admit(sock: Sock, session: string, seq: number, nowMs: number): GateResult {
    if (this.active && this.active.session !== session) {
      return { ok: false, reason: `operator session busy (${this.active.session} is active)` };
    }
    if (this.active && this.active.sock !== sock) {
      return { ok: false, reason: "session already bound to another connection" };
    }
    const last = this.lastSeq.get(session);
    if (last !== undefined && seq <= last) {
      return { ok: false, reason: `stale seq ${seq} (last ${last})` };
    }
    this.lastSeq.set(session, seq);
    if (this.lastSeq.size > 64) {
      const oldest = this.lastSeq.keys().next().value as string;
      if (oldest !== session) this.lastSeq.delete(oldest);
    }
    const claimed = this.active === null;
    this.active = { session, sock, lastAtMs: nowMs };
    return { ok: true, claimed };
  }

  /** Returns the released session, if the socket owned it. */
  releaseSocket(sock: Sock): string | null {
    if (!this.active || this.active.sock !== sock) return null;
    const s = this.active.session;
    this.active = null;
    return s;
  }

  /** Returns the released session if the operator went idle. */
  expireIdle(nowMs: number): string | null {
    if (!this.active || nowMs - this.active.lastAtMs <= OPERATOR_IDLE_MS) return null;
    const s = this.active.session;
    this.active = null;
    return s;
  }
}
