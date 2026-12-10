import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

import { parseClientMessage } from "../src/envelope.ts";
import { OperatorGate } from "../src/operator.ts";

const fx = JSON.parse(readFileSync(new URL("./fixtures/envelopes.json", import.meta.url), "utf8")) as {
  valid: object[];
  invalid: { raw: string; reason: string }[];
};

test("golden valid envelopes parse unchanged", () => {
  for (const m of fx.valid) {
    const r = parseClientMessage(JSON.stringify(m));
    assert.ok(r.ok, JSON.stringify(r));
    assert.deepEqual(r.msg, m);
  }
});

test("golden invalid envelopes are rejected with the documented reason", () => {
  for (const { raw, reason } of fx.invalid) {
    const r = parseClientMessage(raw);
    assert.equal(r.ok, false, raw);
    if (!r.ok) assert.equal(r.reason, reason, raw);
  }
});

test("oversized message rejected", () => {
  const r = parseClientMessage(`{"pad":"${"x".repeat(2000)}"}`);
  assert.equal(r.ok, false);
});

test("operator gate: single session, monotonic seq, replay rejected after release", () => {
  const g = new OperatorGate<string>();
  assert.deepEqual(g.admit("A", "op-1", 1, 0), { ok: true, claimed: true });
  assert.equal(g.admit("A", "op-1", 1, 1).ok, false); // repeat seq
  assert.equal(g.admit("A", "op-1", 0, 1).ok, false); // older seq
  assert.equal(g.admit("B", "op-2", 1, 1).ok, false); // second operator
  assert.equal(g.admit("B", "op-1", 9, 1).ok, false); // hijack same session from other socket
  assert.ok(g.admit("A", "op-1", 2, 2).ok);
  assert.equal(g.releaseSocket("B"), null);
  assert.equal(g.releaseSocket("A"), "op-1");
  assert.equal(g.admit("B", "op-1", 2, 3).ok, false); // stale seq replay after release
  assert.ok(g.admit("B", "op-2", 1, 3).ok);
  assert.equal(g.expireIdle(3 + 2001), "op-2");
});
