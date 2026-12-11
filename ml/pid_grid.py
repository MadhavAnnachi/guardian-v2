"""Derivative-free cross-check of the PID baseline (fairness audit).

Grid-searches (kp, ki, kd) on log-spaced grids with the same objective,
training distribution and validation batch used by train.py, and compares the
best grid point to the gradient-tuned gains in the checkpoint.

    ~/nh-venv/bin/python pid_grid.py [--ckpt results/checkpoint.npz]
"""
from __future__ import annotations

import argparse
import itertools
import json
from pathlib import Path

import jax
import jax.numpy as jnp
import numpy as np

from controller import pid_gains, to_jnp
from evaluate import load_ckpt
from plant import TRAIN_RANGES
from scenarios import make_batch
from train import TRAIN_IMPAIRMENTS, make_loss


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", default="results/checkpoint.npz")
    ap.add_argument("--seed", type=int, default=20261210)
    args = ap.parse_args()
    cfg = json.loads(Path("results/config.json").read_text())
    pid, _, _ = load_ckpt(args.ckpt)
    # Same validation batch as train.py (seed + 999_999), plus a second fresh batch.
    vals = [to_jnp(make_batch(args.seed + 999_999, cfg["batch"], cfg["T"], TRAIN_RANGES, TRAIN_IMPAIRMENTS)),
            to_jnp(make_batch(args.seed + 5_555_555, cfg["batch"], cfg["T"], TRAIN_RANGES, TRAIN_IMPAIRMENTS))]
    loss_b = make_loss("B")
    ev = jax.jit(lambda p, b: loss_b(p, None, None, b)[0])

    def score(kp, ki, kd):
        p = {"log_kp": jnp.log(kp), "log_ki": jnp.log(ki), "log_kd": jnp.log(kd)}
        return float(np.mean([float(ev(p, b)) for b in vals]))

    kps, kis, kds = np.geomspace(1.0, 16.0, 10), np.geomspace(0.2, 10.0, 8), np.geomspace(0.03, 2.0, 8)
    best = (np.inf, None)
    for kp, ki, kd in itertools.product(kps, kis, kds):
        s = score(kp, ki, kd)
        if s < best[0]:
            best = (s, (float(kp), float(ki), float(kd)))
    # local refinement around the best grid point
    kp0, ki0, kd0 = best[1]
    for f in itertools.product(*(np.geomspace(0.8, 1.25, 5),) * 3):
        s = score(kp0 * f[0], ki0 * f[1], kd0 * f[2])
        if s < best[0]:
            best = (s, (kp0 * f[0], ki0 * f[1], kd0 * f[2]))
    tuned = tuple(float(g) for g in pid_gains(pid))
    out = {
        "gradient_tuned_gains": tuned,
        "gradient_tuned_loss": score(*tuned),
        "grid_best_gains": best[1],
        "grid_best_loss": best[0],
        "grid_points": len(kps) * len(kis) * len(kds) + 125,
    }
    out["gradient_tuned_is_at_least_as_good"] = out["gradient_tuned_loss"] <= out["grid_best_loss"] * 1.001
    Path("results/pid_grid.json").write_text(json.dumps(out, indent=2))
    print(json.dumps(out, indent=2))


if __name__ == "__main__":
    main()
