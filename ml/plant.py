"""1-D motor-driven paddle against a compliant wall, differentiable in JAX.

Units are normalized to Guardian's paddle: position 0..1 (1 unit == 1 rad of
paddle angle, wall near 0.35 like v1), command u in [-1, 1] (PWM duty),
force in model units. dt = 4 ms (QNX 250 Hz loop).

    f'   = (gain * u_applied - f) / tau          (first-order actuator lag)
    F_c  = k * max(0, x - w)                     (hard, evaluation)
         ~ k * softplus(beta (x - w)) / beta     (smooth, training)
    a    = (f + d - b v - F_c) / m
    v+   = v + dt a ; x+ = x + dt v+             (semi-implicit Euler)
"""
from __future__ import annotations

from dataclasses import dataclass, field

import jax.numpy as jnp
import numpy as np

DT = 0.004

# v1 supervisor constants (qnx/src/guardian_policy.c guardian_default_config)
T_FADE_MS = 80.0
T_OFF_MS = 250.0
DUTY_LIMIT = 0.85
SLEW_LIMIT = 0.08

SOFTPLUS_BETA = 200.0


@dataclass(frozen=True)
class ParamRanges:
    """Domain-randomization ranges (uniform)."""

    mass: tuple[float, float] = (0.08, 0.20)
    damping: tuple[float, float] = (0.3, 1.5)
    stiffness: tuple[float, float] = (50.0, 400.0)
    wall: tuple[float, float] = (0.30, 0.60)
    gain: tuple[float, float] = (6.0, 14.0)
    tau_s: tuple[float, float] = (0.008, 0.040)
    disturbance: tuple[float, float] = (-0.8, 0.8)

    def sample(self, rng: np.random.Generator, n: int) -> dict[str, np.ndarray]:
        out = {}
        for name in ("mass", "damping", "stiffness", "wall", "gain", "tau_s", "disturbance"):
            lo, hi = getattr(self, name)
            out[name] = rng.uniform(lo, hi, n).astype(np.float32)
        return out


TRAIN_RANGES = ParamRanges()
# Held-out "shifted" plant set: overlaps training but extends beyond it.
SHIFTED_RANGES = ParamRanges(
    mass=(0.15, 0.26),
    damping=(0.2, 0.6),
    stiffness=(300.0, 600.0),
    wall=(0.30, 0.60),
    gain=(5.0, 8.0),
    tau_s=(0.030, 0.055),
    disturbance=(-1.0, 1.0),
)


def contact_force(x, wall, k, smooth: bool):
    pen = x - wall
    if smooth:
        return k * jnp.logaddexp(0.0, SOFTPLUS_BETA * pen) / SOFTPLUS_BETA
    return k * jnp.maximum(0.0, pen)


def plant_step(state, applied, p, smooth: bool, dt: float = DT):
    """state = (x, v, f). Returns new state and contact force."""
    x, v, f = state
    f = f + dt * (p["gain"] * applied - f) / p["tau_s"]
    fc = contact_force(x, p["wall"], p["stiffness"], smooth)
    a = (f + p["disturbance"] - p["damping"] * v - fc) / p["mass"]
    v = v + dt * a
    x = x + dt * v
    return (x, v, f), fc


def authority_from_age(age_ms):
    """guardian_authority_from_age: 1 <= 80 ms, linear to 0 at 250 ms."""
    a = 1.0 - (age_ms - T_FADE_MS) / (T_OFF_MS - T_FADE_MS)
    return jnp.clip(a, 0.0, 1.0)


def supervise(u_cmd, u_prev_applied, age_ms, latched):
    """v1 guardian_supervise semantics for an armed session.

    Authority from information age; authority 0 latches disarm (no re-arm
    inside a rollout); applied = slew(prev, clamp(u) * authority, 0.08).
    """
    auth = authority_from_age(age_ms)
    latched = jnp.maximum(latched, (auth <= 0.0).astype(jnp.float32))
    target = jnp.clip(u_cmd, -DUTY_LIMIT, DUTY_LIMIT) * auth * (1.0 - latched)
    applied = u_prev_applied + jnp.clip(target - u_prev_applied, -SLEW_LIMIT, SLEW_LIMIT)
    return applied, auth, latched
