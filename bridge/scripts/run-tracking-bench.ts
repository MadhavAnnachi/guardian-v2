/** Attended bench test. Use a loopback bridge whose only operator is this process. */
import assert from "node:assert/strict";
import { writeFileSync } from "node:fs";
import { performance } from "node:perf_hooks";
import { WebSocket } from "ws";
import type { Ack, Telemetry } from "../src/envelope.ts";
import type { FaultPreset } from "../src/lab.ts";

const [mode, prefix] = process.argv.slice(2);
assert.ok((mode === "--dry" || mode === "--attended") && prefix,
  "Usage: tsx scripts/run-tracking-bench.ts --dry|--attended output-prefix");

const INITIAL = 0.28;
const TOP = 0.41;
const START_TOLERANCE = 0.035;
const periodMs = 25;
const presets: FaultPreset[] = [
  "healthy", "delay_20ms", "delay_50ms", "delay_70ms", "delay_90ms", "delay_120ms", "delay_200ms",
];

const socket = new WebSocket("ws://127.0.0.1:47471");
const session = "tracking-bench-" + process.pid + "-" + Date.now();
const acknowledgements = new Map<number, Ack>();
let sequence = 0;
let latest: Telemetry | undefined;
let lastAt = 0;
let stopping = false;
let trial: { preset: FaultPreset; start: number; initial: number } | null = null;
const rows: string[] = [];

const sleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));
const ease = (v: number) => {
  const x = Math.max(0, Math.min(1, v));
  return x * x * (3 - 2 * x);
};
const plannedDepth = (seconds: number) =>
  INITIAL + (TOP - INITIAL) * (ease((seconds - 0.5) / 1.4) - ease((seconds - 3) / 1.4));

socket.on("message", (data) => {
  const msg = JSON.parse(data.toString()) as Telemetry | Ack;
  if (msg.type === "ack") acknowledgements.set(msg.seq, msg);
  if (msg.type !== "telemetry" || msg.source !== "QNX_LIVE_PHYSICAL") return;
  latest = msg;
  lastAt = performance.now();
  if (trial === null) return;
  const elapsedMs = lastAt - trial.start;
  rows.push([
    trial.preset, trial.initial, elapsedMs.toFixed(2), plannedDepth(elapsedMs / 1000), msg.target_norm,
    msg.position_norm, msg.info_age_ms, msg.authority, msg.arm_state, msg.applied_duty, msg.fault,
  ].join(","));
});

function send(type: string, fields: object = {}) {
  assert.equal(socket.readyState, WebSocket.OPEN, "Bench bridge disconnected");
  const seq = ++sequence;
  socket.send(JSON.stringify({ version: 2, type, session, seq, ...fields }));
  return seq;
}

function target(position: number, enabled: boolean) {
  send("target", { target_mode: "position_norm", target: position, enabled });
}

async function waitFor(predicate: () => boolean, timeout = 2200) {
  const deadline = performance.now() + timeout;
  while (!stopping && performance.now() < deadline) {
    if (predicate()) return;
    await sleep(10);
  }
  throw new Error(stopping ? "Operator stopped the bench test" : "Timed out: " + JSON.stringify(latest));
}

async function command(type: string, fields?: object) {
  const seq = send(type, fields);
  await waitFor(() => acknowledgements.has(seq));
  assert.ok(acknowledgements.get(seq)?.ok, acknowledgements.get(seq)?.reason);
}

function checkPosition() {
  assert.ok(!stopping && performance.now() - lastAt < 150, "Telemetry lost during sweep");
  const depth = latest?.position_norm;
  assert.ok(depth != null && depth > 0.15 && depth < 0.56, "Paddle outside the attended test window");
  return depth;
}

async function settledDepth() {
  const samples: number[] = [];
  for (let i = 0; i < 9; i++) {
    samples.push(checkPosition());
    await sleep(periodMs);
  }
  return samples.sort((a, b) => a - b)[4]!;
}

async function stop() {
  if (socket.readyState !== WebSocket.OPEN) return;
  target(0.5, false);
  send("disarm");
  await sleep(120);
}

async function armNominal() {
  target(0.5, false);
  await command("set_fault_preset", { preset: "healthy" });
  await waitFor(() => latest?.arm_state === "DISARMED" && latest.info_age_ms !== null && latest.info_age_ms < 80);
  checkPosition();
  await command("arm");
  await waitFor(() => latest?.arm_state === "ARMED");
}

/** Use short nominal return nudges between trials. Stop each nudge before the start depth. */
async function returnToStart() {
  for (let attempt = 0; attempt < 3; attempt++) {
    const start = await settledDepth();
    if (Math.abs(start - INITIAL) <= START_TOLERANCE) return;
    await armNominal();
    target(0.5, true);
    await sleep(55);
    const goal = Math.max(0.26, Math.min(0.32, INITIAL + Math.sign(start - INITIAL) * 0.012));
    const input = Math.max(0, Math.min(1, 0.5 + 2 * (goal - start)));
    const deadline = performance.now() + 800;
    while (!stopping && performance.now() < deadline) {
      const position = checkPosition();
      if (Math.abs(position - INITIAL) <= 0.042 || latest!.arm_state === "DISARMED") break;
      target(input, true);
      await sleep(periodMs);
    }
    await stop();
    await sleep(450);
  }
  assert.ok(Math.abs(await settledDepth() - INITIAL) <= START_TOLERANCE, "Paddle could not settle at the common start");
}

process.on("SIGINT", () => { stopping = true; });
process.on("SIGTERM", () => { stopping = true; });
socket.on("error", () => { stopping = true; });

try {
  await waitFor(() => socket.readyState === WebSocket.OPEN && latest?.position_norm != null);
  if (mode === "--dry") {
    await armNominal();
    await command("set_fault_preset", { preset: "delay_90ms" });
    await waitFor(() => latest?.arm_state === "FADING");
    target(0.5, true);
    await sleep(55);
    const start = performance.now();
    while (performance.now() - start < 1100 && !(latest?.applied_duty)) {
      checkPosition();
      assert.ok(latest?.arm_state === "FADING", "QNX left FADING before applying duty");
      target(0.72, true);
      await sleep(periodMs);
    }
    assert.ok(latest?.applied_duty, "No PWM during the dry command");
    target(0.5, false);
    await waitFor(() => latest?.applied_duty === 0, 250);
    console.log("Dry run passed: +90 ms FADING with Pico PWM, then zero on release.");
  } else {
    for (const preset of presets) {
      await returnToStart();
      await armNominal();
      if (preset !== "healthy") {
        await command("set_fault_preset", { preset });
        await sleep(250);
      }
      const initial = await settledDepth();
      assert.ok(Math.abs(initial - INITIAL) <= START_TOLERANCE, "Starting depth drifted outside the common window");
      assert.notEqual(latest?.arm_state, "DISARMED", "Rig disarmed before the trial started");
      target(0.5, true);
      await sleep(55);
      trial = { preset, start: performance.now(), initial };
      let maxPwm = 0;
      while (performance.now() - trial.start < 5500 && !stopping) {
        const elapsed = performance.now() - trial.start;
        checkPosition();
        maxPwm = Math.max(maxPwm, Math.abs(latest?.applied_duty ?? 0));
        if (latest?.arm_state === "DISARMED") {
          console.log(preset, "disarmed at", Math.round(elapsed), "ms");
          break;
        }
        const reference = plannedDepth(elapsed / 1000);
        const input = 0.5 + 2 * (reference - INITIAL);
        target(input, true);
        await sleep(periodMs);
      }
      trial = null;
      await stop();
      await sleep(450);
      console.log(preset, "peak PWM", maxPwm.toFixed(3));
      if (stopping) throw new Error("Operator stopped the bench test");
    }
  }
} finally {
  try {
    await stop();
  } finally {
    socket.close();
    const header = "preset,start_depth,elapsed_ms,reference_depth,bridge_target_depth,measured_depth,info_age_ms,authority,arm_state,pwm,fault";
    writeFileSync(prefix + "-trace.csv", [header, ...rows].join("\n") + "\n", { flag: "wx" });
  }
}
