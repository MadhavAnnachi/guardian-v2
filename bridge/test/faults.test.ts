import assert from "node:assert/strict";
import { test } from "node:test";

import { LabCore } from "../src/lab.ts";
import { MockPi, authorityFromAge } from "../src/mock-pi.ts";
import type { Guq1 } from "../src/v1codec.ts";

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
