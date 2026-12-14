/**
 * Guardian v1 UDP wire format (qnx/include/guardian_udp.h). Unchanged in v2.
 * Packed little-endian, one datagram each way per Pi control tick.
 *   GUQ1 (Pi guardian_rt -> laptop lab), 52 bytes
 *   GUR1 (laptop lab -> Pi guardian_rt), 40 bytes
 */
export const V1_UDP_PORT = 47470;
export const GUQ1_MAGIC = 0x31515547; // "GUQ1"
export const GUR1_MAGIC = 0x31525547; // "GUR1"
export const GUQ1_BYTES = 52;
export const GUR1_BYTES = 40;
export const FLAG_ANGLE_FROM_LAB = 0x1;
export const FLAG_SUPERVISOR_DOWN = 0x2;
export const FLAG_PICO_PASSIVE = 0x4;
export const FLAG_PICO_MOTOR = 0x8;
export const MOTOR_TRAJECTORY_MARKER = -1;
export const MOTOR_DELAY_MARKER = -2;
export const FLAG_PICO_INHIBITED = 0x10;

export type ArmState = "ARMED" | "FADING" | "DISARMED";
export type FaultCode =
  | "NONE"
  | "STALE_INFO"
  | "DROPOUT"
  | "BAD_SEQUENCE"
  | "BAD_SESSION"
  | "OUT_OF_RANGE"
  | "CONTROLLER_DEAD"
  | "SUPERVISOR_HOLD"
  | "MANUAL_DISARM"
  | "UNKNOWN";

/** guardian_arm_state_t (guardian_msg.h). */
export const ARM_STATE_CODES: Record<ArmState, number> = {
  ARMED: 1,
  FADING: 2,
  DISARMED: 3,
};

/** guardian_fault_t (guardian_msg.h), index == wire value. */
export const FAULT_CODES: readonly FaultCode[] = [
  "NONE",
  "STALE_INFO",
  "DROPOUT",
  "BAD_SEQUENCE",
  "BAD_SESSION",
  "OUT_OF_RANGE",
  "CONTROLLER_DEAD",
  "SUPERVISOR_HOLD",
  "MANUAL_DISARM",
];

export interface Guq1 {
  sessionId: number;
  sequence: number;
  flags: number;
  /** Pi CLOCK_MONOTONIC (ns). Opaque to the bridge; echoed untouched. */
  generatedAtNs: bigint;
  requestedDuty: number;
  appliedDuty: number;
  authority: number;
  /** Raw wire value; unknown values decode to "DISARMED"/"UNKNOWN" (never ARMED). */
  armState: ArmState;
  fault: FaultCode;
  infoAgeMs: number;
  paddleAngle: number;
}

export interface Gur1 {
  sessionId: number;
  sequence: number;
  rearmToken: number;
  disarmToken: number;
  echoGeneratedAtNs: bigint;
  contactForce: number;
  paddleAngle: number;
  wallPosition: number;
}

function armFromWire(v: number): ArmState {
  if (v === 1) return "ARMED";
  if (v === 2) return "FADING";
  return "DISARMED";
}

export function decodeGuq1(buf: Buffer): Guq1 | null {
  if (buf.length !== GUQ1_BYTES) return null;
  if (buf.readUInt32LE(0) !== GUQ1_MAGIC) return null;
  return {
    sessionId: buf.readUInt32LE(4),
    sequence: buf.readUInt32LE(8),
    flags: buf.readUInt32LE(12),
    generatedAtNs: buf.readBigInt64LE(16),
    requestedDuty: buf.readFloatLE(24),
    appliedDuty: buf.readFloatLE(28),
    authority: buf.readFloatLE(32),
    armState: armFromWire(buf.readUInt32LE(36)),
    fault: FAULT_CODES[buf.readUInt32LE(40)] ?? "UNKNOWN",
    infoAgeMs: buf.readFloatLE(44),
    paddleAngle: buf.readFloatLE(48),
  };
}

/** Used by tests and the fake Pi; the real encoder is guardian_rt. */
export function encodeGuq1(req: Guq1): Buffer {
  const buf = Buffer.alloc(GUQ1_BYTES);
  buf.writeUInt32LE(GUQ1_MAGIC, 0);
  buf.writeUInt32LE(req.sessionId >>> 0, 4);
  buf.writeUInt32LE(req.sequence >>> 0, 8);
  buf.writeUInt32LE(req.flags >>> 0, 12);
  buf.writeBigInt64LE(req.generatedAtNs, 16);
  buf.writeFloatLE(req.requestedDuty, 24);
  buf.writeFloatLE(req.appliedDuty, 28);
  buf.writeFloatLE(req.authority, 32);
  buf.writeUInt32LE(ARM_STATE_CODES[req.armState], 36);
  buf.writeUInt32LE(Math.max(0, FAULT_CODES.indexOf(req.fault)), 40);
  buf.writeFloatLE(req.infoAgeMs, 44);
  buf.writeFloatLE(req.paddleAngle, 48);
  return buf;
}

export function encodeGur1(res: Gur1): Buffer {
  const buf = Buffer.alloc(GUR1_BYTES);
  buf.writeUInt32LE(GUR1_MAGIC, 0);
  buf.writeUInt32LE(res.sessionId >>> 0, 4);
  buf.writeUInt32LE(res.sequence >>> 0, 8);
  buf.writeUInt32LE(res.rearmToken >>> 0, 12);
  buf.writeUInt32LE(res.disarmToken >>> 0, 16);
  buf.writeBigInt64LE(res.echoGeneratedAtNs, 20);
  buf.writeFloatLE(res.contactForce, 28);
  buf.writeFloatLE(res.paddleAngle, 32);
  buf.writeFloatLE(res.wallPosition, 36);
  return buf;
}

export function decodeGur1(buf: Buffer): Gur1 | null {
  if (buf.length !== GUR1_BYTES) return null;
  if (buf.readUInt32LE(0) !== GUR1_MAGIC) return null;
  return {
    sessionId: buf.readUInt32LE(4),
    sequence: buf.readUInt32LE(8),
    rearmToken: buf.readUInt32LE(12),
    disarmToken: buf.readUInt32LE(16),
    echoGeneratedAtNs: buf.readBigInt64LE(20),
    contactForce: buf.readFloatLE(28),
    paddleAngle: buf.readFloatLE(32),
    wallPosition: buf.readFloatLE(36),
  };
}

/** True when `seq` is after `last` in uint32 space (wrap-safe). */
export function sequenceAfter(seq: number, last: number): boolean {
  const delta = (seq - last) >>> 0;
  return delta !== 0 && delta < 0x80000000;
}
