"""Train Guardian v2: tune the PID baseline, then the residual MLP, by
differentiating through batched JAX rollouts of the smooth-contact plant.

    ~/nh-venv/bin/python train.py [--steps 1500] [--out results]
"""
from __future__ import annotations

import argparse
import json
import time
from pathlib import Path

import jax
import jax.numpy as jnp
import numpy as np
import optax

from controller import FEATURES, mlp_init, pid_gains, pid_init, rollout, to_jnp
from plant import TRAIN_RANGES
from scenarios import Impairment, make_batch

TRAIN_IMPAIRMENTS = [Impairment(d, jitter_ms=10.0, loss=0.01) for d in (0.0, 50.0, 100.0, 150.0, 200.0)]
LOSS_W = {"track": 1.0, "overshoot": 4.0, "smooth": 0.2, "force": 1e-3, "resid": 0.01}
FORCE_MAX = 2.0


def loss_terms(trace, batch):
    x = trace["x"]
    r = batch["r_seen"].T
    err = x - r
    d = batch["dir"].T
    terms = {
        "track": jnp.mean(err**2),
        "overshoot": jnp.mean(jax.nn.relu(d * err) ** 2),
        "smooth": jnp.mean(jnp.diff(trace["applied"], axis=0) ** 2),
        "force": jnp.mean(jax.nn.relu(trace["fc"] - FORCE_MAX) ** 2),
        "resid": jnp.mean(trace["delta"] ** 2),
    }
    total = sum(LOSS_W[k] * v for k, v in terms.items())
    return total, terms


def make_loss(mode, smooth=True):
    def f(pid, mlp, norm, batch):
        trace = rollout(pid, mlp, norm, batch, mode, smooth)
        return loss_terms(trace, batch)

    return f


def feature_norm(pid, batch):
    """Normalization constants from PID-only rollouts (exported to C)."""
    tr = rollout(pid, None, None, batch, "B", True)
    x, v, r, u_pid = tr["x"], tr["v"], tr["r"], tr["u_pid"]
    # features use pre-step state; post-step x/v are within one tick and fine for scaling
    prev_applied = jnp.concatenate([jnp.zeros_like(tr["applied"][:1]), tr["applied"][:-1]], 0)
    feats = jnp.stack([x, v, r, r - x, prev_applied, batch["age_ms"].T / 1000.0, u_pid], -1).reshape(-1, len(FEATURES))
    mean = jnp.mean(feats, 0)
    std = jnp.maximum(jnp.std(feats, 0), 1e-3)
    return {"mean": mean, "std": std}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--steps", type=int, default=1500)
    ap.add_argument("--batch", type=int, default=512)
    ap.add_argument("--lr", type=float, default=5e-4)
    ap.add_argument("--val-every", type=int, default=50)
    ap.add_argument("--T", type=int, default=500)
    ap.add_argument("--seed", type=int, default=20261210)
    ap.add_argument("--out", default="results")
    args = ap.parse_args()
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    print("devices:", jax.devices())

    val = to_jnp(make_batch(args.seed + 999_999, args.batch, args.T, TRAIN_RANGES, TRAIN_IMPAIRMENTS))
    history = {"pid": [], "mlp": [], "val": []}
    t0 = time.time()

    # ---- Stage 1: PID baseline (derivative-free, deterministic) ----
    # Log-spaced grid + two rounds of local refinement on two fixed tuning batches
    # (disjoint from validation). Gradient-tuning the 3 gains through noisy
    # fresh batches proved unstable, so the strongest grid point is the baseline.
    loss_b = make_loss("B")
    eval_b = jax.jit(lambda pid, b: loss_b(pid, None, None, b))
    tune = [to_jnp(make_batch(args.seed + 500_000 + i, args.batch, args.T, TRAIN_RANGES, TRAIN_IMPAIRMENTS)) for i in range(2)]

    def score(kp, ki, kd):
        p = {"log_kp": jnp.log(kp), "log_ki": jnp.log(ki), "log_kd": jnp.log(kd)}
        return float(np.mean([float(eval_b(p, b)[0]) for b in tune]))

    best = (np.inf, None)
    for kp in np.geomspace(1.0, 16.0, 10):
        for ki in np.geomspace(0.2, 10.0, 8):
            for kd in np.geomspace(0.03, 2.0, 8):
                sc = score(kp, ki, kd)
                history["pid"].append([float(kp), float(ki), float(kd), sc])
                if sc < best[0]:
                    best = (sc, (kp, ki, kd))
    for span in (1.3, 1.1):
        kp0, ki0, kd0 = best[1]
        for f in np.geomspace(1 / span, span, 5):
            for g in np.geomspace(1 / span, span, 5):
                for h in np.geomspace(1 / span, span, 5):
                    sc = score(kp0 * f, ki0 * g, kd0 * h)
                    if sc < best[0]:
                        best = (sc, (kp0 * f, ki0 * g, kd0 * h))
    kp, ki, kd = best[1]
    pid = {"log_kp": jnp.log(kp), "log_ki": jnp.log(ki), "log_kd": jnp.log(kd)}
    best_val = float(eval_b(pid, val)[0])
    print(f"PID selected (grid): kp/ki/kd = {[float(g) for g in pid_gains(pid)]}  tune {best[0]:.6f}  val {best_val:.6f}  ({time.time()-t0:.0f}s)")

    # ---- Stage 2: normalization ----
    norm = feature_norm(pid, val)

    # ---- Stage 3: residual MLP, PID frozen ----
    loss_g = make_loss("G")
    grad_g = jax.jit(jax.value_and_grad(lambda m, b: loss_g(pid, m, norm, b)[0]))
    eval_g = jax.jit(lambda m, b: loss_g(pid, m, norm, b))
    mlp = mlp_init(jax.random.PRNGKey(args.seed))
    sched = optax.cosine_decay_schedule(args.lr, args.steps, alpha=0.05)
    opt = optax.chain(optax.clip_by_global_norm(1.0), optax.adam(sched))
    st = opt.init(mlp)
    best_mlp, best_mlp_val, best_step = mlp, np.inf, 0
    for s in range(args.steps):
        b = to_jnp(make_batch(args.seed + 1_000_000 + s, args.batch, args.T, TRAIN_RANGES, TRAIN_IMPAIRMENTS))
        l, g = grad_g(mlp, b)
        if not np.isfinite(float(l)):
            raise SystemExit(f"non-finite loss at step {s}")
        upd, st = opt.update(g, st, mlp)
        mlp = optax.apply_updates(mlp, upd)
        history["mlp"].append([s, float(l)])
        if s % args.val_every == 0 or s == args.steps - 1:
            v, terms = eval_g(mlp, val)
            history["val"].append([s, float(v), {k: float(t) for k, t in terms.items()}])
            print(f"step {s:5d} train {float(l):.6f} val {float(v):.6f} (PID-only val {best_val:.6f}) {time.time()-t0:.0f}s")
            if float(v) < best_mlp_val:
                best_mlp_val, best_mlp, best_step = float(v), mlp, s

    np.savez(
        out / "checkpoint.npz",
        **{f"pid_{k}": np.asarray(v) for k, v in pid.items()},
        **{f"mlp_{i}_{k}": np.asarray(layer[k]) for i, layer in enumerate(best_mlp) for k in ("w", "b")},
        norm_mean=np.asarray(norm["mean"]),
        norm_std=np.asarray(norm["std"]),
    )
    cfg = {
        "seed": args.seed,
        "steps": args.steps,
        "pid_tuning": "log grid 10x8x8 + 2x125 local refinement on 2 fixed tuning batches",
        "lr": args.lr,
        "batch": args.batch,
        "T": args.T,
        "loss_weights": LOSS_W,
        "force_max": FORCE_MAX,
        "train_impairments": [i.__dict__ for i in TRAIN_IMPAIRMENTS],
        "train_ranges": TRAIN_RANGES.__dict__,
        "features": FEATURES,
        "pid_gains": [float(g) for g in pid_gains(pid)],
        "pid_val_loss": best_val,
        "guardian_val_loss": best_mlp_val,
        "best_step": best_step,
        "devices": [str(d) for d in jax.devices()],
        "jax_version": jax.__version__,
        "wall_time_s": time.time() - t0,
    }
    (out / "config.json").write_text(json.dumps(cfg, indent=2))
    (out / "loss_history.json").write_text(json.dumps(history))
    print(json.dumps({k: cfg[k] for k in ("pid_gains", "pid_val_loss", "guardian_val_loss", "wall_time_s")}, indent=2))


if __name__ == "__main__":
    main()
