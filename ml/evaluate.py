"""Evaluate Baseline A (remote PID), Baseline B (local PID) and Guardian v2
(local PID + residual MLP) on identical held-out scenarios with HARD contact.

    ~/nh-venv/bin/python evaluate.py [--ckpt results/checkpoint.npz] [--n 512]

Every controller sees the same batch (same plant parameters, targets, jitter
and packet-loss draws) for a scenario. Results are simulation only.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import jax
import jax.numpy as jnp
import numpy as np

from controller import rollout, to_jnp
from plant import DT, SHIFTED_RANGES, TRAIN_RANGES, DUTY_LIMIT
from scenarios import Impairment, make_batch

SETTLE_BAND = 0.02
EVAL_SEED = 777_000_000  # development seed set (looked at while iterating; also used for C golden fixtures)
FINAL_SEED = 913_000_000  # untouched final test set: reported numbers come from here
VARIANTS = [  # name, plant ranges, wall-independent targets, plant substeps
    ("heldout_in_distribution", TRAIN_RANGES, False, 1),
    ("heldout_shifted_plant", SHIFTED_RANGES, False, 1),
    ("wall_independent_targets", TRAIN_RANGES, True, 1),
    ("plant_substep_1ms", TRAIN_RANGES, False, 4),
]


def load_ckpt(path):
    z = np.load(path)
    pid = {k[4:]: jnp.asarray(z[k]) for k in z.files if k.startswith("pid_")}
    n_layers = len({k.split("_")[1] for k in z.files if k.startswith("mlp_")})
    mlp = [{"w": jnp.asarray(z[f"mlp_{i}_w"]), "b": jnp.asarray(z[f"mlp_{i}_b"])} for i in range(n_layers)]
    norm = {"mean": jnp.asarray(z["norm_mean"]), "std": jnp.asarray(z["norm_std"])}
    return pid, mlp, norm


def settling_times(x, r_true, is_step):
    """Mean time (s) after each target step until |x - r| stays within band for the rest of
    the segment. Segments that never settle count as their full length (censored)."""
    out, censored = [], 0
    for i in np.where(is_step)[0]:
        r = r_true[i]
        edges = np.flatnonzero(np.diff(r) != 0) + 1
        bounds = list(edges) + [len(r)]
        for a, b in zip(bounds[:-1], bounds[1:]):
            inside = np.abs(x[i, a:b] - r[a]) <= SETTLE_BAND
            outside = np.flatnonzero(~inside)
            if len(outside) == 0:
                out.append(0.0)
            elif outside[-1] == b - a - 1:
                out.append((b - a) * DT)
                censored += 1
            else:
                out.append((outside[-1] + 1) * DT)
    return float(np.mean(out)) if out else float("nan"), censored, len(out)


def metrics(trace, batch_np):
    x = np.asarray(trace["x"]).T
    r_true = batch_np["r_true"]
    r_seen = batch_np["r_seen"]
    d = batch_np["dir"]
    over = np.maximum(0.0, d * (x - r_seen))
    over_step = over[batch_np["is_step"]].max(axis=1)
    rms_true_row = np.sqrt(np.mean((x - r_true) ** 2, axis=1))
    st, cens, nseg = settling_times(x, r_true, batch_np["is_step"])
    u_cmd = np.asarray(trace["u_cmd"]).T
    return {
        "rms_vs_operator_target": float(np.mean(rms_true_row)),
        "rms_vs_received_target": float(np.mean(np.sqrt(np.mean((x - r_seen) ** 2, axis=1)))),
        "max_overshoot_mean": float(np.mean(over_step)),
        "max_overshoot_p95": float(np.percentile(over_step, 95)),
        "settling_time_s": st,
        "unsettled_segments": f"{cens}/{nseg}",
        "saturation_frac": float(np.mean(np.abs(u_cmd) >= DUTY_LIMIT)),
        "disarmed_frac": float(np.mean(np.asarray(trace["latched"]))),
        "mean_abs_residual": float(np.mean(np.abs(np.asarray(trace["delta"])))),
        "peak_contact_force_mean": float(np.mean(np.asarray(trace["fc"]).max(axis=0))),
        "_rms_row": rms_true_row,
    }


SCENARIOS = {
    **{f"delay_{d}ms": Impairment(float(d), jitter_ms=10.0, loss=0.01) for d in (0, 50, 100, 150, 200)},
    "armed_then_delay_300ms_at_1s": Impairment(300.0, jitter_ms=10.0, loss=0.01, start_s=1.0),
    "dropout_at_1.5s": Impairment(0.0, jitter_ms=10.0, loss=0.01, dropout_at_s=1.5),
}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", default="results/checkpoint.npz")
    ap.add_argument("--n", type=int, default=512)
    ap.add_argument("--T", type=int, default=1000)
    ap.add_argument("--out", default="results")
    ap.add_argument("--seed", type=int, default=FINAL_SEED)
    args = ap.parse_args()
    pid, mlp, norm = load_ckpt(args.ckpt)
    runs = {sub: {m: jax.jit(lambda b, m=m, sub=sub: rollout(pid, mlp, norm, b, m, smooth=False, substeps=sub))
                  for m in ("A", "B", "G")} for sub in (1, 4)}

    results = {}
    for vi, (plant_name, ranges, wall_indep, sub) in enumerate(VARIANTS):
        run = runs[sub]
        for si, (sname, imp) in enumerate(SCENARIOS.items()):
            bnp = make_batch(args.seed + 1000 * si + 100 * vi, args.n, args.T, ranges, [imp], wall_independent=wall_indep)
            b = to_jnp(bnp)
            row = {}
            for m in ("A", "B", "G"):
                row[m] = metrics(run[m](b), bnp)
            g, bb = row["G"].pop("_rms_row"), row["B"].pop("_rms_row")
            row["A"].pop("_rms_row")
            diff = g - bb
            rng = np.random.default_rng(0)
            boots = [np.mean(diff[rng.integers(0, len(diff), len(diff))]) for _ in range(1000)]
            row["G_vs_B"] = {
                "paired_rms_diff_mean": float(np.mean(diff)),
                "paired_rms_diff_ci95": [float(np.percentile(boots, 2.5)), float(np.percentile(boots, 97.5))],
                "G_better_frac": float(np.mean(diff < 0)),
            }
            if imp.dropout_at_s is not None:
                row["A"] = {"note": "N/A: baseline A model does not route feedback through the packet stream"}
            results[f"{plant_name}/{sname}"] = row
            a_rms = row["A"].get("rms_vs_operator_target", float("nan"))
            print(f"{plant_name:24s} {sname:28s} RMS A {a_rms:.4f}  "
                  f"B {row['B']['rms_vs_operator_target']:.4f}  G {row['G']['rms_vs_operator_target']:.4f}  "
                  f"disarmed B {row['B']['disarmed_frac']:.2f} G {row['G']['disarmed_frac']:.2f}  "
                  f"G<B {row['G_vs_B']['G_better_frac']:.2f}")

    out = Path(args.out)
    (out / "eval.json").write_text(json.dumps(results, indent=2))
    write_markdown(results, out / "eval.md", args)
    plot_example(pid, mlp, norm, out)


def write_markdown(results, path, args):
    lines = [
        "# Guardian v2 controller evaluation (SIMULATION ONLY)",
        "",
        f"Final untouched seed set {args.seed}, n={args.n} rollouts x {args.T*DT:.1f} s per scenario, hard (non-smoothed) contact. "
        "A = remote PID with round-trip-delayed feedback, no supervisor (simulation-only). "
        "B = local PID + v1 supervisor. G = local PID + residual MLP + v1 supervisor. "
        "RMS is measured against the operator's actual target, so it includes the unavoidable network delay.",
        "",
        "| plant / scenario | RMS A | RMS B | RMS G | G-B paired (95% CI) | G better | overshoot B / G | settle s B / G | sat B / G | disarmed B / G |",
        "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |",
    ]
    for k, r in results.items():
        a, b, g, c = r["A"], r["B"], r["G"], r["G_vs_B"]
        a_txt = f"{a['rms_vs_operator_target']:.4f}" if "rms_vs_operator_target" in a else "N/A"
        lines.append(
            f"| {k} | {a_txt} | {b['rms_vs_operator_target']:.4f} | {g['rms_vs_operator_target']:.4f} | "
            f"{c['paired_rms_diff_mean']:+.4f} [{c['paired_rms_diff_ci95'][0]:+.4f}, {c['paired_rms_diff_ci95'][1]:+.4f}] | "
            f"{c['G_better_frac']:.0%} | {b['max_overshoot_mean']:.4f} / {g['max_overshoot_mean']:.4f} | "
            f"{b['settling_time_s']:.3f} / {g['settling_time_s']:.3f} | {b['saturation_frac']:.3f} / {g['saturation_frac']:.3f} | "
            f"{b['disarmed_frac']:.2f} / {g['disarmed_frac']:.2f} |"
        )
    path.write_text("\n".join(lines) + "\n")


def plot_example(pid, mlp, norm, out):
    import matplotlib

    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    fig, axes = plt.subplots(3, 1, figsize=(10, 9), sharex=True)
    for ax, (name, imp) in zip(axes, [("delay 0 ms", Impairment(0, 10, 0.01)), ("delay 150 ms", Impairment(150, 10, 0.01)),
                                      ("delay 300 ms (supervisor disarm)", Impairment(300, 10, 0.01))]):
        bnp = make_batch(EVAL_SEED + 42, 8, 1000, TRAIN_RANGES, [imp])
        i = int(np.flatnonzero(bnp["is_step"])[0])
        b = to_jnp(bnp)
        t = np.arange(1000) * DT
        ax.plot(t, bnp["r_true"][i], "k--", lw=1, label="operator target")
        ax.plot(t, bnp["r_seen"][i], "k:", lw=1, label="received target")
        for m, c in (("A", "tab:red"), ("B", "tab:blue"), ("G", "tab:green")):
            tr = rollout(pid, mlp, norm, b, m, smooth=False)
            ax.plot(t, np.asarray(tr["x"])[:, i], c, lw=1.2, label={"A": "A remote PID", "B": "B local PID", "G": "G PID+MLP"}[m])
        ax.axhline(float(bnp["params"]["wall"][i]), color="grey", lw=0.8, alpha=0.6)
        ax.set_title(f"{name} (simulation)")
        ax.set_ylabel("position")
    axes[0].legend(loc="upper right", fontsize=8)
    axes[-1].set_xlabel("time (s)")
    fig.tight_layout()
    fig.savefig(out / "tracking_example.png", dpi=120)


if __name__ == "__main__":
    main()
