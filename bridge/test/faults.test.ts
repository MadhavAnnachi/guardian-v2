import assert from "node:assert/strict";
import { test } from "node:test";

import { LabCore } from "../src/lab.ts";
import { MockPi, authorityFromAge } from "../src/mock-pi.ts";
import { FLAG_PICO_MOTOR, type Guq1 } from "../src/v1codec.ts";

/** Lab + OFFLINE_MOCK Pi on a simulated 250 Hz clock. */
class Rig {
  lab = new LabCore();
  pi = new MockPi(0x1001);
  t = 0;
  last!: Guq1;
  run(ms: number): Guq1 {
    const end = this.t + ms;
    while (this.t < end) {
      this.t += 4;
      this.last = this.pi.tick(BigInt(this.t) * 1_000_000n);
      const res = this.lab.handleRequest(this.last, this.t);
      if (res) this.pi.deliver(res);
    }
    return this.last;
  }
  target(x: number, enabled = true) {
    this.lab.setTarget(x, enabled, this.t);
  }
  hold(x: number, ms: number): Guq1 {
    // Unity re-sends targets at 30-60 Hz; emulate at 50 Hz.
    let q = this.last;
    for (let i = 0; i < ms; i += 20) {
      this.target(x);
      q = this.run(20);
    }
    return q;
  }
  armedHealthy(): void {
    this.hold(0.1, 500);
    const r = this.lab.requestRearm(this.t);
    assert.ok(r.ok, r.reason);
    const q = this.hold(0.1, 200);
    assert.equal(q.armState, "ARMED");
    assert.equal(q.fault, "NONE");
  }
}

test("policy port: authority fade 80 -> 250 ms", () => {
  assert.equal(authorityFromAge(0.08), 1);
  assert.equal(authorityFromAge(0.25), 0);
  assert.ok(Math.abs(authorityFromAge(0.165) - 0.5) < 1e-9);
  assert.equal(authorityFromAge(Number.NaN), 0);
});

test("connect never auto-arms", () => {
  const r = new Rig();
  const q = r.hold(0.1, 1000);
  assert.equal(q.armState, "DISARMED");
  assert.equal(q.fault, "SUPERVISOR_HOLD");
  assert.equal(q.appliedDuty, 0);
});

test("healthy: armed, wall contact produces requested and applied duty", () => {
  const r = new Rig();
  r.armedHealthy();
  const q = r.hold(0.7, 1000);
  assert.equal(q.armState, "ARMED");
  assert.ok(q.requestedDuty < -0.1, `requested ${q.requestedDuty}`);
  assert.ok(q.appliedDuty < -0.1, `applied ${q.appliedDuty}`);
  assert.ok(Math.abs(q.paddleAngle - 0.7) < 0.02, `angle ${q.paddleAngle}`);
  assert.ok(q.infoAgeMs >= 0 && q.infoAgeMs <= 8, `age ${q.infoAgeMs}`);
});

test("100 ms delay degrades authority (FADING), 200 ms degrades further", () => {
  const r = new Rig();
  r.armedHealthy();
  r.lab.setPreset("delay_100ms");
  let q = r.hold(0.1, 1000);
  assert.equal(q.armState, "FADING");
  assert.ok(q.authority > 0.8 && q.authority < 0.9, `auth ${q.authority} age ${q.infoAgeMs}`);
  r.lab.setPreset("delay_200ms");
  q = r.hold(0.1, 1000);
  assert.equal(q.armState, "FADING");
  assert.ok(q.authority > 0.2 && q.authority < 0.3, `auth ${q.authority} age ${q.infoAgeMs}`);
});

test("300 ms delay latches DISARMED; healthy link alone does not re-arm", () => {
  const r = new Rig();
  r.armedHealthy();
  r.lab.setPreset("delay_300ms");
  let q = r.hold(0.1, 1000);
  assert.equal(q.armState, "DISARMED");
  assert.equal(q.fault, "STALE_INFO");
  assert.equal(q.appliedDuty, 0);
  r.lab.setPreset("healthy");
  q = r.hold(0.1, 1000);
  assert.equal(q.armState, "DISARMED");
  assert.equal(q.fault, "SUPERVISOR_HOLD");
  // explicit neutral re-arm restores
  assert.ok(r.lab.requestRearm(r.t).ok);
  assert.equal(r.hold(0.1, 100).armState, "ARMED");
});

test("re-arm refused while 300 ms delay keeps information stale", () => {
  const r = new Rig();
  r.armedHealthy();
  r.lab.setPreset("delay_300ms");
  r.hold(0.1, 1000);
  const res = r.lab.requestRearm(r.t);
  assert.equal(res.ok, false);
  assert.match(res.reason, /not fresh/);
});

test("dropout fades then latches DISARMED", () => {
  const r = new Rig();
  r.armedHealthy();
  r.lab.setPreset("dropout");
  const mid = r.hold(0.1, 150);
  assert.equal(mid.armState, "FADING");
  const q = r.hold(0.1, 500);
  assert.equal(q.armState, "DISARMED");
  assert.ok(q.infoAgeMs > 250);
});

test("non-neutral re-arm refused (probe in wall)", () => {
  const r = new Rig();
  r.hold(0.8, 1000);
  const res = r.lab.requestRearm(r.t);
  assert.equal(res.ok, false);
  assert.match(res.reason, /not neutral/);
});

test("manual disarm", () => {
  const r = new Rig();
  r.armedHealthy();
  r.lab.requestDisarm();
  const q = r.hold(0.1, 100);
  assert.equal(q.armState, "DISARMED");
});

test("restarted controller (new session) stays disarmed; late old-session reports are stale", () => {
  const r = new Rig();
  r.armedHealthy();
  const old = r.last;
  r.pi = new MockPi(0x2002);
  const q = r.hold(0.1, 1000);
  assert.equal(q.sessionId, 0x2002);
  assert.equal(q.armState, "DISARMED");
  const before = r.lab.staleReports;
  assert.equal(r.lab.handleRequest({ ...old, sequence: old.sequence + 1 }, r.t), null);
  assert.equal(r.lab.staleReports, before + 1);
});

test("out-of-order / repeated sequence is dropped, not answered", () => {
  const r = new Rig();
  r.hold(0.1, 100);
  const q = r.last;
  const before = r.lab.staleReports;
  assert.equal(r.lab.handleRequest(q, r.t), null);
  assert.equal(r.lab.handleRequest({ ...q, sequence: q.sequence - 5 }, r.t), null);
  assert.equal(r.lab.staleReports, before + 2);
});

test("released or stale operator target holds the angle (no motion requests)", () => {
  const r = new Rig();
  r.hold(0.3, 1000);
  r.lab.clearTarget();
  r.run(500);
  assert.ok(Math.abs(r.lab.labAngle - 0.3) < 1e-9);
  r.target(0.9);
  r.run(1000); // target never refreshed -> goes stale after 250 ms
  assert.ok(r.lab.labAngle < 0.3 + 1.5 * 0.26, `angle ${r.lab.labAngle}`);
});

test("lab angle slew is bounded (1.5 rad/s)", () => {
  const r = new Rig();
  r.target(1.0);
  r.run(100);
  assert.ok(r.lab.labAngle <= 0.151, `angle ${r.lab.labAngle}`);
});

test("motor mode anchors the grip and disarms when movement packets stop", () => {
  const lab = new LabCore();
  const pi = new MockPi(0x1001);
  const step = (time: number, position = 0.5) => lab.handleRequest({
    ...pi.tick(BigInt(time) * 1_000_000n), flags: FLAG_PICO_MOTOR, paddleAngle: position,
  }, time)!;

  assert.equal(step(1).contactForce, 0);
  lab.setTarget(0.1, true, 2);
  assert.equal(step(3).contactForce, 0);
  assert.equal(step(4, 0.47).contactForce, 0, "sensor drift alone must not start drive");
  lab.setTarget(0.16, true, 12);
  assert.equal(step(13).contactForce, 0, "a quick twitch is slew limited");
  lab.setTarget(0.16, true, 80);
  assert.ok(Math.abs(lab.operatorTarget!.positionNorm - 0.53) < 1e-9, "half-gain target");
  const approach = step(81).contactForce;
  assert.ok(approach < 0 && approach > -2.4, "taper duty on approach");
  assert.ok(step(82, 0.485).contactForce < 0, "continue below the start threshold");
  assert.equal(step(83, 0.475).contactForce, 0, "stop inside the tighter threshold");
  assert.equal(step(84, 0.485).contactForce, 0, "noise must not restart the drive");
  assert.equal(step(85, 0.25).contactForce, 0, "overshoot must not reverse drive");
  lab.setTarget(0.148, true, 92);
  assert.equal(step(93, 0.25).contactForce, 0, "small hand jitter must not reverse drive");
  lab.setTarget(0.10, true, 160);
  assert.ok(step(161, 0.25).contactForce > 0, "deliberate hand reversal works within the same grip");
  lab.clearTarget();
  assert.equal(step(162).contactForce, 0);
  lab.setTarget(0.9, true, 163);
  for (let time = 263; time <= 1463; time += 100) {
    lab.setTarget(0, true, time);
    assert.ok(step(time + 1).contactForce > 0);
  }
  assert.equal(lab.operatorTarget?.positionNorm, 0.24);
  assert.equal(step(1584).contactForce, 0);
  assert.equal(lab.disarmToken, 1);
});

test("physical drive uses the same gentle approach profile across the stroke", () => {
  const driveAt = (depth: number) => {
    const lab = new LabCore();
    const pi = new MockPi(0x1001);
    const step = (time: number) => lab.handleRequest({
      ...pi.tick(BigInt(time) * 1_000_000n), flags: FLAG_PICO_MOTOR, paddleAngle: 1 - depth, appliedDuty: -0.225,
    }, time)!;
    step(1);
    lab.setTarget(0.2, true, 2);
    for (let time = 102; time <= 1002; time += 100) {
      step(time - 1);
      lab.setTarget(0.4, true, time);
    }
    return Math.abs(step(1003).contactForce);
  };
  const force = driveAt(0.35);
  assert.ok(force > 1.632 && force < 2.04);
  for (const depth of [0.25, 0.349, 0.351, 0.5, 0.58]) {
    assert.ok(Math.abs(force - driveAt(depth)) < 1e-6);
  }
});

test("contact approach eases off earlier when the measured probe is moving toward the target", () => {
  const driveAt = (moving: boolean) => {
    const lab = new LabCore();
    const pi = new MockPi(0x1001);
    const step = (time: number, depth: number) => lab.handleRequest({
      ...pi.tick(BigInt(time) * 1_000_000n), flags: FLAG_PICO_MOTOR, paddleAngle: 1 - depth, appliedDuty: -0.225,
    }, time)!;
    step(1, 0.30);
    lab.setTarget(0.2, true, 2);
    for (let time = 102; time <= 602; time += 50) {
      step(time - 1, 0.30);
      lab.setTarget(0.36, true, time);
    }
    assert.ok(lab.operatorTarget!.positionNorm > 0.375);
    return Math.abs(step(moving ? 611 : 701, 0.34).contactForce);
  };
  assert.ok(driveAt(false) >= 0.245 * 8 - 1e-9, "stationary probe gets breakaway duty");
  assert.equal(driveAt(true), 0, "coasting probe gets room to settle");
});

test("motor startup waits for Pico output and ramps without delaying a stop", () => {
  const lab = new LabCore();
  const pi = new MockPi(0x1001);
  const step = (time: number, appliedDuty = 0) => lab.handleRequest({
    ...pi.tick(BigInt(time) * 1_000_000n), flags: FLAG_PICO_MOTOR, paddleAngle: 0.5, appliedDuty,
  }, time)!.contactForce / 8;
  step(1);
  lab.setTarget(0.5, true, 2);
  lab.setTarget(0.8, true, 102);
  assert.equal(step(103), -0.225);
  lab.setTarget(0.8, true, 200);
  assert.equal(step(201), -0.225, "Pico has not started generating PWM");
  assert.equal(step(211, -0.225), -0.225);
  lab.setTarget(0.8, true, 245);
  const halfway = step(248, -0.225);
  assert.ok(halfway < -0.225 && halfway > -0.245);
  lab.clearTarget();
  assert.equal(step(249, halfway), 0);
});

test("motor presets delay commands while keeping the heartbeat and stop current", () => {
  for (const [preset, delay] of [["delay_100ms", 100], ["delay_200ms", 200], ["delay_300ms", 300]] as const) {
    const lab = new LabCore();
    const pi = new MockPi(0x1001);
    const step = (time: number) => lab.handleRequest({
      ...pi.tick(BigInt(time) * 1_000_000n), flags: FLAG_PICO_MOTOR, paddleAngle: 0.5,
    }, time);
    step(1);
    lab.setTarget(0.2, true, 2);
    lab.setTarget(0.8, true, 102);
    assert.ok(step(103)!.contactForce < 0);
    lab.setPreset(preset);
    assert.equal(lab.operatorTarget, null);
    const priming = step(110)!;
    assert.equal(priming.contactForce, 0);
    lab.setTarget(0.2, true, 111);
    lab.setTarget(0.8, true, 211);
    const drive = step(212)!;
    for (let time = 261; time + 1 < 212 + delay; time += 50) {
      lab.setTarget(0.8, true, time);
      step(time + 1);
    }
    lab.setTarget(0.8, true, 211 + delay);
    const delayed = step(212 + delay)!;
    assert.equal(delayed.echoGeneratedAtNs, 212_000_000n);
    assert.notEqual(delayed.sequence, drive.sequence);
    assert.ok(delayed.contactForce < 0);
    assert.equal(lab.requestRearm(212 + delay).ok, false);
    lab.clearTarget();
    const released = step(213 + delay)!;
    assert.equal(released.echoGeneratedAtNs, delayed.echoGeneratedAtNs);
    assert.equal(released.contactForce, 0);

    lab.setPreset("dropout");
    assert.equal(step(600), null);
    lab.requestDisarm();
    const stop = step(601)!;
    assert.equal(stop.disarmToken, 1);
    assert.equal(stop.contactForce, 0);
    assert.equal(step(602), null);
    lab.setPreset("healthy");
    const reset = step(603)!;
    assert.equal(reset.echoGeneratedAtNs, 603_000_000n);
    assert.equal(reset.disarmToken, 2);
    assert.equal(reset.contactForce, 0);
    assert.equal(reset.rearmToken, 0);
  }
});
