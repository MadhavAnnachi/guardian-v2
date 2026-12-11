"""Operator targets and network impairment schedules (NumPy, held fixed per rollout).

The operator (Unity) sends its target at 50 Hz. Each packet arrives at the Pi
after delay + jitter or is lost. At each 4 ms Pi tick the controller uses the
newest packet that has arrived: r_seen is its target, age_ms is now minus the
packet's generation time (the information age the v1 supervisor fades on).
Random packet selection is decided here, outside the differentiable rollout.
"""
from __future__ import annotations

from dataclasses import dataclass

import numpy as np

from plant import DT, ParamRanges

PACKET_PERIOD_S = 0.020


@dataclass(frozen=True)
class Impairment:
    delay_ms: float = 0.0
    jitter_ms: float = 0.0
    loss: float = 0.0
    dropout_at_s: float | None = None  # all packets lost from here on
    start_s: float = 0.0  # delay applies to packets generated after this (arm on a healthy link first)


def make_targets(rng: np.random.Generator, n: int, T: int, walls: np.ndarray, wall_independent: bool = False) -> tuple[np.ndarray, np.ndarray]:
    """Return (targets[n,T], is_step[n]). 70 % piecewise-constant steps, 30 % smooth.
    wall_independent: target range does not depend on the (unobserved) wall position."""
    t = np.arange(T) * DT
    out = np.empty((n, T), np.float32)
    is_step = rng.uniform(size=n) < 0.7
    for i in range(n):
        hi = 0.68 if wall_independent else walls[i] + 0.08  # allow pressing slightly into the wall
        if is_step[i]:
            r = np.empty(T, np.float32)
            k = 0
            level = rng.uniform(0.05, 0.25)
            while k < T:
                seg = int(rng.uniform(0.4, 1.0) / DT)
                r[k : k + seg] = level
                k += seg
                level = rng.uniform(0.05, hi)
            out[i] = r
        else:
            f1, f2 = rng.uniform(0.2, 1.2), rng.uniform(0.5, 2.0)
            ph1, ph2 = rng.uniform(0, 2 * np.pi, 2)
            base = 0.5 * (0.05 + hi)
            amp = 0.5 * (hi - 0.05)
            r = base + amp * (0.7 * np.sin(2 * np.pi * f1 * t + ph1) + 0.3 * np.sin(2 * np.pi * f2 * t + ph2))
            out[i] = np.clip(r, 0.05, hi)
    return out, is_step


def apply_network(rng: np.random.Generator, r_true: np.ndarray, imp: Impairment) -> tuple[np.ndarray, np.ndarray]:
    """Return (r_seen[n,T], age_ms[n,T]) for one impairment applied to every row."""
    n, T = r_true.shape
    step_per_pkt = int(round(PACKET_PERIOD_S / DT))
    # Packets from 1 s before t=0 (link already up, operator holding r_true[:,0]).
    pre = int(1.0 / PACKET_PERIOD_S)
    gen_steps = np.arange(-pre * step_per_pkt, T, step_per_pkt)
    P = len(gen_steps)
    # start_s <= 0: the delay applies to every packet, including the 1 s of pre-roll, so
    # the link is already impaired at t=0. start_s > 0: healthy until then, delayed after.
    if imp.start_s > 0:
        base = np.where(gen_steps * DT >= imp.start_s, imp.delay_ms, 0.0)[None, :]
    else:
        base = np.full((1, P), imp.delay_ms)
    delay = base + (rng.uniform(0, imp.jitter_ms, (n, P)) if imp.jitter_ms > 0 else 0.0)
    arrive = gen_steps[None, :] * DT + delay / 1000.0
    lost = rng.uniform(size=(n, P)) < imp.loss
    if imp.dropout_at_s is not None:
        lost |= (gen_steps[None, :] * DT) >= imp.dropout_at_s
    arrive = np.where(lost, np.inf, arrive)
    # newest-generation packet arrived by tick t
    tick_t = np.arange(T) * DT
    r_seen = np.empty((n, T), np.float32)
    age = np.empty((n, T), np.float32)
    src = np.clip(gen_steps, 0, T - 1)
    for i in range(n):
        # running max of generation index over packets sorted by arrival
        order = np.argsort(arrive[i], kind="stable")
        arr_sorted = arrive[i][order]
        best = np.maximum.accumulate(order)  # packet index == generation order
        idx = np.searchsorted(arr_sorted, tick_t, side="right") - 1
        valid = idx >= 0
        g = np.where(valid, best[np.maximum(idx, 0)], 0)
        r_seen[i] = r_true[i, src[g]]
        age[i] = (tick_t - gen_steps[g] * DT) * 1000.0
        age[i][~valid] = 1e4
    return r_seen, age


def step_direction(r_seen: np.ndarray) -> np.ndarray:
    """Sign of the most recent change of the seen target (for overshoot)."""
    d = np.diff(r_seen, axis=1, prepend=r_seen[:, :1])
    s = np.sign(d)
    out = np.zeros_like(s)
    cur = np.zeros(r_seen.shape[0], np.float32)
    for t in range(r_seen.shape[1]):
        cur = np.where(s[:, t] != 0, s[:, t], cur)
        out[:, t] = cur
    return out.astype(np.float32)


def make_batch(seed: int, n: int, T: int, ranges: ParamRanges, imps: list[Impairment], wall_independent: bool = False) -> dict:
    """Batch of n rollouts; impairment i is assigned to rows round-robin."""
    rng = np.random.default_rng(seed)
    params = ranges.sample(rng, n)
    r_true, is_step = make_targets(rng, n, T, params["wall"], wall_independent)
    r_seen = np.empty_like(r_true)
    age = np.empty_like(r_true)
    delay_steps = np.zeros(n, np.int32)
    for j, imp in enumerate(imps):
        rows = np.arange(j, n, len(imps))
        rs, ag = apply_network(rng, r_true[rows], imp)
        r_seen[rows], age[rows] = rs, ag
        delay_steps[rows] = int(round(imp.delay_ms / 1000.0 / DT))
    x0 = r_true[:, 0].copy()
    return {
        "params": params,
        "r_true": r_true,
        "r_seen": r_seen,
        "age_ms": age,
        "dir": step_direction(r_seen),
        "is_step": is_step,
        "delay_steps": delay_steps,
        "x0": x0.astype(np.float32),
    }
