import { FAULT_PRESETS, type FaultPreset } from "./lab.ts";
import type { ArmState, FaultCode } from "./v1codec.ts";

/** v2 bridge schema (docs/bridge-protocol.md). */
export const BRIDGE_SCHEMA_VERSION = 2;
export const MAX_CLIENT_MESSAGE_BYTES = 1024;

export const SOURCES = [
  "QNX_LIVE_SIM",
  "QNX_LIVE_PHYSICAL",
  "V1_COMPAT",
  "OFFLINE_MOCK",
  "DISCONNECTED",
] as const;
export type Source = (typeof SOURCES)[number];

interface Base {
  version: 2;
  session: string;
  seq: number;
}
export interface TargetMsg extends Base {
  type: "target";
  target_mode: "position_norm";
  target: number;
  enabled: boolean;
}
export interface ArmMsg extends Base {
  type: "arm";
}
export interface DisarmMsg extends Base {
  type: "disarm";
}
export interface FaultPresetMsg extends Base {
  type: "set_fault_preset";
  preset: FaultPreset;
}
export type ClientMsg = TargetMsg | ArmMsg | DisarmMsg | FaultPresetMsg;

export type ParseResult =
  | { ok: true; msg: ClientMsg }
  | { ok: false; reason: string; seq: number | null };

const SESSION_RE = /^[A-Za-z0-9_.-]{1,64}$/;
const ALLOWED_KEYS: Record<ClientMsg["type"], readonly string[]> = {
  target: ["version", "type", "session", "seq", "target_mode", "target", "enabled"],
  arm: ["version", "type", "session", "seq"],
  disarm: ["version", "type", "session", "seq"],
  set_fault_preset: ["version", "type", "session", "seq", "preset"],
};

/** Strict parse: wrong types, unknown keys, non-finite or out-of-range values are rejected, never clamped. */
export function parseClientMessage(raw: string | Buffer): ParseResult {
  const text = typeof raw === "string" ? raw : raw.toString("utf8");
  if (Buffer.byteLength(text, "utf8") > MAX_CLIENT_MESSAGE_BYTES) {
    return { ok: false, reason: "message too large", seq: null };
  }
  let v: unknown;
  try {
    v = JSON.parse(text);
  } catch {
    return { ok: false, reason: "malformed JSON", seq: null };
  }
  if (typeof v !== "object" || v === null || Array.isArray(v)) {
    return { ok: false, reason: "message must be a JSON object", seq: null };
  }
  const o = v as Record<string, unknown>;
  const seq = Number.isSafeInteger(o.seq) && (o.seq as number) >= 0 ? (o.seq as number) : null;
  const fail = (reason: string): ParseResult => ({ ok: false, reason, seq });

  if (o.version !== BRIDGE_SCHEMA_VERSION) return fail("unsupported version (expected 2)");
  if (typeof o.type !== "string" || !(o.type in ALLOWED_KEYS)) return fail("unknown type");
  const type = o.type as ClientMsg["type"];
  for (const k of Object.keys(o)) {
    if (!ALLOWED_KEYS[type].includes(k)) return fail(`unexpected field '${k}'`);
  }
  if (typeof o.session !== "string" || !SESSION_RE.test(o.session)) return fail("invalid session");
  if (seq === null) return fail("seq must be a non-negative integer");

  const base = { version: 2 as const, session: o.session, seq };
  switch (type) {
    case "target": {
      if (o.target_mode !== "position_norm") return fail("target_mode must be 'position_norm'");
      if (typeof o.target !== "number" || !Number.isFinite(o.target)) return fail("target must be a finite number");
      if (o.target < 0 || o.target > 1) return fail("target out of range [0, 1]");
      if (typeof o.enabled !== "boolean") return fail("enabled must be boolean");
      return { ok: true, msg: { ...base, type, target_mode: "position_norm", target: o.target, enabled: o.enabled } };
    }
    case "set_fault_preset": {
      if (typeof o.preset !== "string" || !(FAULT_PRESETS as readonly string[]).includes(o.preset)) {
        return fail(`preset must be one of ${FAULT_PRESETS.join(", ")}`);
      }
      return { ok: true, msg: { ...base, type, preset: o.preset as FaultPreset } };
    }
    case "arm":
    case "disarm":
      return { ok: true, msg: { ...base, type } };
  }
}

export interface Telemetry {
  version: 2;
  type: "telemetry";
  source: Source;
  /** QNX controller session ("qnx-<id>"), "mock-<id>" in OFFLINE_MOCK, null when unknown. */
  session: string | null;
  /** guardian_rt sequence of the reported GUQ1. */
  seq: number | null;
  /** Paddle angle reported by guardian_rt, normalized by the 1 rad span. */
  position_norm: number | null;
  /** "LAB_ECHO": no encoder, Pi echoes the lab angle (flag 0x1). "MEASURED": encoder. */
  position_source: "LAB_ECHO" | "MEASURED" | null;
  /** Operator target accepted by the bridge, or null when no operator target is active. */
  target_norm: number | null;
  /** No load cell exists: always null in V1_COMPAT. Never substituted with duty. */
  contact_force_n: number | null;
  /** Spring-damper force computed by the bridge's lab model (model units, not newtons). */
  lab_model_force: number | null;
  requested_duty: number | null;
  applied_duty: number | null;
  authority: number | null;
  info_age_ms: number | null;
  arm_state: ArmState | null;
  fault: FaultCode | null;
  supervisor_down: boolean | null;
  /** Time since the bridge last received a report from the backend. */
  link_age_ms: number | null;
  fault_preset: FaultPreset | null;
  operator_session: string | null;
}

export interface Ack {
  version: 2;
  type: "ack";
  for: "arm" | "disarm" | "set_fault_preset";
  seq: number;
  ok: boolean;
  reason: string;
}

export interface ErrorMsg {
  version: 2;
  type: "error";
  seq: number | null;
  reason: string;
}

export function finiteOrNull(n: number): number | null {
  return Number.isFinite(n) ? n : null;
}
