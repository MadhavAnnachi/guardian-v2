/** Observe the live rig without claiming the operator session or sending commands. */
import { createWriteStream } from "node:fs";
import { performance } from "node:perf_hooks";
import { WebSocket } from "ws";
import type { Telemetry } from "../src/envelope.ts";
import type { FaultPreset } from "../src/lab.ts";

const [url = "ws://192.168.86.59:47471", seconds = "60", output = "guardian-physical-tracking.csv"] =
  process.argv.slice(2);
const duration = Number(seconds);
if (!Number.isFinite(duration) || duration <= 0) throw new Error("Recording duration must be positive");

const csv = createWriteStream(output, { flags: "wx" });
const ws = new WebSocket(url);
const started = performance.now();
const results = new Map<FaultPreset, { samples: number; squaredError: number; within: number }>();

csv.write("elapsed_ms,preset,requested_depth,measured_depth,information_age_ms,authority,arm_state,pwm\n");
ws.on("message", (data) => {
  const t = JSON.parse(data.toString()) as Telemetry;
  if (t.type !== "telemetry" || t.source !== "QNX_LIVE_PHYSICAL" ||
      t.target_norm === null || t.position_norm === null || t.fault_preset === null) return;

  csv.write([
    Math.round(performance.now() - started), t.fault_preset, t.target_norm, t.position_norm,
    t.info_age_ms, t.authority, t.arm_state, t.applied_duty,
  ].join(",") + "\n");
  const error = t.target_norm - t.position_norm;
  const group = results.get(t.fault_preset) ?? { samples: 0, squaredError: 0, within: 0 };
  group.samples++;
  group.squaredError += error * error;
  group.within += Math.abs(error) <= 0.03 ? 1 : 0;
  results.set(t.fault_preset, group);
});

const timer = setTimeout(() => ws.close(), duration * 1000);
ws.on("error", (error) => {
  console.error(error.message);
  process.exitCode = 1;
});
ws.on("close", () => {
  clearTimeout(timer);
  csv.end();
  const baseline = results.get("healthy");
  const nominal = baseline ? Math.sqrt(baseline.squaredError / baseline.samples) : null;
  const rows = Array.from(results, ([preset, group]) => {
    const rmse = Math.sqrt(group.squaredError / group.samples);
    return {
      preset, samples: group.samples, rmseTravelPct: (100 * rmse).toFixed(2),
      withinThreePct: (100 * group.within / group.samples).toFixed(1),
      nominalIndex: nominal !== null && rmse > 0 ? (100 * nominal / rmse).toFixed(1) : "—",
    };
  });
  console.table(rows);
  if (rows.length === 0) console.log("No active tracking samples were recorded.");
});
