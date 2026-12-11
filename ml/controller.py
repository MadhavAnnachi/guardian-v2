"""Controllers and the shared differentiable rollout.

Modes
  "A"  remote PID: the controller runs on the operator side, so its position
       feedback is delayed by the network round trip; it sees the operator's
       target fresh. Unprotected (no supervisor). Simulation-only baseline.
  "B"  local PID on the Pi: fresh local position/velocity, latest received
       target, v1 supervisor on information age.
  "G"  Guardian v2: the same local PID + bounded residual MLP, same supervisor.

Runtime features for the MLP: only quantities available on the Pi.
There is no load cell and no stiffness estimator, so contact force and
stiffness are NOT inputs (position-control configuration).
"""
from __future__ import annotations

import jax
import jax.numpy as jnp
import numpy as np

from plant import DT, plant_step, supervise

FEATURES = ["x", "v", "r_seen", "err", "u_prev_applied", "age_s", "u_pid"]
N_FEAT = len(FEATURES)
HIDDEN = (32, 16)
RESIDUAL_MAX = 0.25  # fraction of the [-1, 1] command range
INTEG_LIMIT = 0.5
HIST = 160  # feedback history ring buffer for mode A (640 ms)


def pid_init():
    # log-gains; tuned by gradient descent on the same objective (see train.py)
    return {"log_kp": jnp.log(3.0), "log_ki": jnp.log(1.0), "log_kd": jnp.log(0.3)}


def pid_gains(pid):
    return jnp.exp(pid["log_kp"]), jnp.exp(pid["log_ki"]), jnp.exp(pid["log_kd"])


def mlp_init(key, scale=0.5):
    sizes = (N_FEAT, *HIDDEN, 1)
    params = []
    for i, (a, b) in enumerate(zip(sizes[:-1], sizes[1:])):
        key, k = jax.random.split(key)
        w = jax.random.normal(k, (a, b)) * scale / jnp.sqrt(a)
        if i == len(sizes) - 2:
            w = w * 0.01  # start near zero residual
        params.append({"w": w, "b": jnp.zeros((b,))})
    return params


def mlp_apply(params, feat_norm):
    h = feat_norm
    for layer in params[:-1]:
        h = jnp.tanh(h @ layer["w"] + layer["b"])
    z = h @ params[-1]["w"] + params[-1]["b"]
    return RESIDUAL_MAX * jnp.tanh(z[..., 0])


def rollout(pid, mlp, norm, batch, mode: str, smooth: bool, use_supervisor: bool = True, substeps: int = 1):
    """substeps > 1 integrates the plant with dt/substeps while the controller stays at 4 ms."""
    """Run a batch. batch arrays are [n, T] (jnp). Returns dict of [T, n] traces."""
    p = batch["params"]
    n = batch["r_seen"].shape[0]
    kp, ki, kd = pid_gains(pid)
    x0 = batch["x0"]
    zeros = jnp.zeros(n)
    hist0 = jnp.tile(x0[None, :], (HIST, 1))
    carry0 = (x0, zeros, zeros, zeros, zeros, zeros, hist0)
    fb_steps = jnp.clip(2 * batch["delay_steps"], 0, HIST - 1)

    xs = (batch["r_seen"].T, batch["age_ms"].T, batch["r_true"].T)

    def step(carry, inp):
        x, v, f, integ, u_prev, latched, hist = carry
        r_seen, age_ms, r_true = inp
        if mode == "A":
            x_fb = hist[fb_steps, jnp.arange(n)]
            x_fb_prev = hist[jnp.clip(fb_steps + 1, 0, HIST - 1), jnp.arange(n)]
            v_fb = (x_fb - x_fb_prev) / DT
            r = r_true
            e = r - x_fb
            vd = v_fb
        else:
            r = r_seen
            e = r - x
            vd = v
        integ = jnp.clip(integ + e * DT, -INTEG_LIMIT, INTEG_LIMIT)
        u_pid = kp * e + ki * integ - kd * vd
        if mode == "G":
            feat = jnp.stack([x, v, r_seen, e, u_prev, age_ms / 1000.0, u_pid], axis=-1)
            delta = mlp_apply(mlp, (feat - norm["mean"]) / norm["std"])
        else:
            delta = zeros
        u_cmd = u_pid + delta
        if use_supervisor and mode != "A":
            applied, auth, latched = supervise(u_cmd, u_prev, age_ms, latched)
        else:
            applied = u_prev + jnp.clip(jnp.clip(u_cmd, -0.85, 0.85) - u_prev, -0.08, 0.08)
            auth = jnp.ones(n)
        st = (x, v, f)
        for _ in range(substeps):
            st, fc = plant_step(st, applied, p, smooth, DT / substeps)
        x2, v2, f2 = st
        hist = jnp.concatenate([x2[None, :], hist[:-1]], axis=0)
        out = {"x": x2, "v": v2, "u_pid": u_pid, "delta": delta, "u_cmd": u_cmd, "applied": applied,
               "auth": auth, "latched": latched, "fc": fc, "r": r_seen}
        return (x2, v2, f2, integ, applied, latched, hist), out

    _, trace = jax.lax.scan(step, carry0, xs)
    return trace


def to_jnp(batch):
    out = {}
    for k, v in batch.items():
        if k == "params":
            out[k] = {pk: jnp.asarray(pv) for pk, pv in v.items()}
        elif isinstance(v, np.ndarray) and v.dtype != bool:
            out[k] = jnp.asarray(v)
    return out
