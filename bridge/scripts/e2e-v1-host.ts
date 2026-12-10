/**
 * End-to-end check of the V1_COMPAT path against the UNMODIFIED v1 C code:
 *   bridge (this package)  <-UDP GUQ1/GUR1->  qnx/bin/guardian_rt --lab
 *                                             qnx/bin/guardian_supervisor
 * built for the Linux host (`cd qnx && make host`). This exercises the real v1
 * policy/rt code and wire format, but it is NOT QNX and NOT the Pi: results are
 * reported as "v1 C host build", never as QNX output.
 *
 *   cd qnx && make host && cd ../bridge && npm run e2e:v1host
 */
import { spawn, type ChildProcess } from "node:child_process";
import { existsSync, rmSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { WebSocket } from "ws";

import { Bridge } from "../src/bridge.ts";
import type { Telemetry } from "../src/envelope.ts";

const QNX_BIN = fileURLToPath(new URL("../../qnx/bin/", import.meta.url));
const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

for (const b of ["guardian_supervisor", "guardian_rt"]) {
  if (!existsSync(QNX_BIN + b)) {
    console.error(`missing ${QNX_BIN + b}: run 'cd qnx && make host' first`);
    process.exit(2);
  }
}

const procs: ChildProcess[] = [];
let failures = 0;
const rows: string[] = [];

function check(step: string, t: Telemetry, ok: boolean, expect: string) {
  if (!ok) failures += 1;
  rows.push(
    `${ok ? "PASS" : "FAIL"} | ${step.padEnd(34)} | src=${t.source} arm=${t.arm_state} fault=${t.fault} ` +
      `auth=${t.authority?.toFixed(3) ?? null} age=${t.info_age_ms?.toFixed(1) ?? null}ms pos=${t.position_norm?.toFixed(3) ?? null} ` +
      `req=${t.requested_duty?.toFixed(3) ?? null} applied=${t.applied_duty?.toFixed(3) ?? null} | expect ${expect}`,
  );
}

async function main() {
  rmSync("/tmp/guardian_supervisor.sock", { force: true });
  const bridge = new Bridge({ mode: "v1", wsHost: "127.0.0.1", wsPort: 0, udpHost: "127.0.0.1", udpPort: 0, telemetryHz: 50, log: (l) => console.log(l) });
  await bridge.start();

  const sup = spawn(QNX_BIN + "guardian_supervisor", [], { stdio: ["ignore", "ignore", "pipe"] });
  procs.push(sup);
  await sleep(300);
  const rt = spawn(QNX_BIN + "guardian_rt", ["--lab", `127.0.0.1:${bridge.udpPort}`], { stdio: ["ignore", "ignore", "pipe"] });
  procs.push(rt);
  rt.stderr!.on("data", (d) => process.stdout.write(`  [rt] ${d}`));

  const ws = new WebSocket(`ws://127.0.0.1:${bridge.wsPort}`);
  await new Promise((r) => ws.once("open", r));
  let latest: Telemetry | null = null;
  const acks: any[] = [];
  ws.on("message", (d) => {
    const m = JSON.parse(d.toString());
    if (m.type === "telemetry") latest = m;
    else acks.push(m);
  });
  let seq = 0;
  const session = `e2e-${process.pid}`;
  const send = (o: object) => ws.send(JSON.stringify({ version: 2, session, seq: ++seq, ...o }));
  let target = 0.1;
  const pump = setInterval(() => send({ type: "target", target_mode: "position_norm", target, enabled: true }), 20);
  const settle = async (ms: number) => {
    await sleep(ms);
    return latest!;
  };

  let t = await settle(1500);
  check("connect (no arm request)", t, t.source === "V1_COMPAT" && t.arm_state === "DISARMED", "V1_COMPAT, DISARMED");

  send({ type: "arm" });
  t = await settle(500);
  check("explicit neutral re-arm", t, t.arm_state === "ARMED" && t.fault === "NONE", "ARMED/NONE");

  target = 0.7;
  t = await settle(1200);
  check("push into wall (healthy)", t, t.arm_state === "ARMED" && (t.applied_duty ?? 0) < -0.1, "ARMED, applied<-0.1");
  target = 0.1;
  await settle(800);

  send({ type: "set_fault_preset", preset: "delay_100ms" });
  t = await settle(1200);
  check("delay 100 ms", t, t.arm_state === "FADING" && (t.authority ?? 0) > 0.75 && (t.authority ?? 1) < 0.95, "FADING, auth~0.85");

  send({ type: "set_fault_preset", preset: "delay_200ms" });
  t = await settle(1200);
  check("delay 200 ms", t, t.arm_state === "FADING" && (t.authority ?? 0) > 0.15 && (t.authority ?? 1) < 0.35, "FADING, auth~0.27");

  send({ type: "set_fault_preset", preset: "delay_300ms" });
  t = await settle(1200);
  check("delay 300 ms", t, t.arm_state === "DISARMED" && t.applied_duty === 0, "latched DISARMED, applied=0");

  send({ type: "set_fault_preset", preset: "healthy" });
  t = await settle(1200);
  check("healthy again, no re-arm", t, t.arm_state === "DISARMED", "stays DISARMED");

  target = 0.8;
  await settle(1000);
  send({ type: "arm" });
  await settle(300);
  const refused = acks.filter((a) => a.for === "arm").at(-1);
  t = latest!;
  check("re-arm while in wall", t, refused?.ok === false && t.arm_state === "DISARMED", `refused (${refused?.reason})`);

  target = 0.1;
  await settle(1000);
  send({ type: "arm" });
  t = await settle(500);
  check("neutral re-arm", t, t.arm_state === "ARMED", "ARMED");

  send({ type: "set_fault_preset", preset: "dropout" });
  t = await settle(1000);
  check("dropout", t, t.arm_state === "DISARMED" && (t.info_age_ms ?? 0) > 250, "DISARMED, age>250");
  send({ type: "set_fault_preset", preset: "healthy" });
  await settle(300); // let fresh responses arrive before asking to re-arm
  send({ type: "arm" });
  t = await settle(500);
  check("recover + re-arm", t, t.arm_state === "ARMED", "ARMED");

  send({ type: "disarm" });
  t = await settle(300);
  check("operator disarm", t, t.arm_state === "DISARMED" && t.fault !== "NONE", "DISARMED");

  // controller restart: new session must stay disarmed
  send({ type: "arm" });
  await settle(300);
  rt.kill("SIGTERM");
  await settle(600);
  t = latest!;
  check("rt killed -> link lost", t, t.source === "DISCONNECTED" && t.arm_state === null, "DISCONNECTED, nulls");
  const rt2 = spawn(QNX_BIN + "guardian_rt", ["--lab", `127.0.0.1:${bridge.udpPort}`], { stdio: ["ignore", "ignore", "pipe"] });
  procs.push(rt2);
  t = await settle(1500);
  check("rt restarted (new session)", t, t.source === "V1_COMPAT" && t.arm_state === "DISARMED", "V1_COMPAT, DISARMED");

  clearInterval(pump);
  ws.close();
  for (const p of procs) p.kill("SIGTERM");
  await bridge.stop();
  console.log("\nV1_COMPAT e2e against v1 C host build (Linux, NOT QNX):");
  for (const r of rows) console.log(r);
  console.log(`\n${rows.length - failures}/${rows.length} steps passed`);
  process.exit(failures === 0 ? 0 : 1);
}

main().catch((e) => {
  console.error(e);
  for (const p of procs) p.kill("SIGTERM");
  process.exit(1);
});
