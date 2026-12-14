import csv
import statistics
import sys
from collections import defaultdict
from pathlib import Path
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

folder = Path(sys.argv[1])

def read(name):
    with (folder / name).open() as file:
        return list(csv.DictReader(file))

sim = read("qnx-simulation-summary.csv")
on = [r for r in sim if r["age_correction"] == "on"]
off = [r for r in sim if r["age_correction"] == "off"]
field = lambda rows, key: [float(r[key]) for r in rows]

plt.rcParams.update({"font.size": 13, "font.family": "DejaVu Sans",
                     "axes.spines.top": False, "axes.spines.right": False})
fig, axes = plt.subplots(1, 2, figsize=(13, 5.3))
fig.suptitle("Guardian  |  QNX response to command delay", x=0.06, ha="left", fontsize=22, weight="bold")
fig.text(.06, .87, "Fixed probe path · 100 Hz controller · Simulated paddle, benchmark executed on the Pi", color="#46586a")
for ax in axes:
    ax.grid(axis="y", alpha=.23)
    ax.set_xlabel("Injected command delay (ms)")
axes[0].plot(field(on, "injected_ms"), field(on, "rmse_travel_pct"), "o-", c="#087f8c", label="QNX correction")
axes[0].plot(field(off, "injected_ms"), field(off, "rmse_travel_pct"), "o--", c="#b35d2b", label="Correction off (model)")
axes[0].set_ylabel("RMS tracking error (% of travel)")
axes[0].legend(frameon=False, loc="upper left")
axes[1].plot(field(on, "injected_ms"), field(on, "mean_authority_pct"), "o-", c="#2e56a5")
axes[1].set_ylabel("Mean QNX authority (%)")
axes[1].set_ylim(-4, 106)
axes[1].axvline(70, color="#59717c", linestyle=":", linewidth=1)
axes[1].annotate("Fade starts at ~80 ms age", (70, 100), xytext=(104, 95), fontsize=11, color="#46586a")
fig.text(.06, .035, "Each condition includes 10 ms modeled wired baseline. Error is relative to the same undelayed reference.", fontsize=11, color="#46586a")
fig.subplots_adjust(top=.78, bottom=.19, left=.08, right=.97, wspace=.30)
fig.savefig(folder / "qnx-delay-performance.png", dpi=180, facecolor="white")
plt.close(fig)

prefix = sys.argv[2] if len(sys.argv) > 2 else "physical-run-2"
path = folder / (prefix + "-trace.csv")
if path.exists():
    traces = defaultdict(list)
    for row in read(path.name):
        if row["measured_depth"] and row["info_age_ms"]:
            traces[row["preset"]].append(row)
    summaries = []
    for preset, rows in traces.items():
        measured = field(rows, "measured_depth")
        errors = sorted(abs(a-b) for a,b in zip(measured, field(rows, "reference_depth")))
        peak_depth = max(statistics.median(measured[max(0, i-2):i+3]) for i in range(len(measured)))
        rmse = (sum(e*e for e in errors)/len(errors))**0.5
        ages = sorted(field(rows, "info_age_ms"))
        duration = float(rows[-1]["elapsed_ms"])
        summaries.append(dict(preset=preset, start_depth=rows[0]["start_depth"],
                              samples=len(rows), duration_ms=f"{duration:.0f}",
                              completed=duration >= 5400, rmse_travel_pct=f"{100*rmse:.2f}",
                              p95_error_travel_pct=f"{100*errors[int(.95*(len(errors)-1))]:.2f}",
                              overshoot_travel_pct=f"{100*max(0, peak_depth-.41):.2f}",
                              peak_depth=f"{peak_depth:.4f}",
                              p95_info_age_ms=f"{ages[int(.95*(len(ages)-1))]:.1f}",
                              mean_authority_pct=f"{100*statistics.mean(field(rows,'authority')):.1f}",
                              last_state=rows[-1]["arm_state"], last_fault=rows[-1]["fault"]))
    if summaries:
        baseline = next((float(r["rmse_travel_pct"]) for r in summaries if r["preset"] == "healthy" and r["completed"]), None)
        for row in summaries:
            rmse = float(row["rmse_travel_pct"])
            row["nominal_index"] = f"{100*baseline/rmse:.1f}" if row["completed"] and baseline and rmse else ""
        with (folder / (prefix + "-summary.csv")).open("w", newline="") as file:
            out = csv.DictWriter(file, fieldnames=list(summaries[0]))
            out.writeheader()
            out.writerows(summaries)

        completed = [row for row in summaries if row["completed"]]
        if completed:
            labels = ["Nominal" if row["preset"] == "healthy" else "+" + row["preset"][6:-2] + " ms"
                      for row in completed]
            x = list(range(len(completed)))
            figure, panels = plt.subplots(1, 2, figsize=(13, 5.3))
            figure.suptitle("Guardian  |  Fixed-path powered paddle test", x=.07, ha="left",
                            fontsize=22, weight="bold")
            figure.text(.07, .87, "Real Quest-to-QNX command path and real paddle telemetry · One sweep per delay",
                        color="#46586a")
            panels[0].bar([i - .18 for i in x], [float(r["rmse_travel_pct"]) for r in completed],
                          width=.36, color="#087f8c", label="RMS error")
            panels[0].bar([i + .18 for i in x], [float(r["overshoot_travel_pct"]) for r in completed],
                          width=.36, color="#b35d2b", label="Peak overshoot")
            panels[0].set_ylabel("Error (% of full travel)")
            panels[0].legend(frameon=False)
            panels[1].plot(x, [float(r["mean_authority_pct"]) for r in completed], "o-", color="#2e56a5")
            panels[1].set_ylabel("Mean QNX authority (%)")
            panels[1].set_ylim(0, 108)
            for ax in panels:
                ax.set_xticks(x, labels)
                ax.set_xlabel("Injected command delay")
                ax.grid(axis="y", alpha=.23)
            figure.text(.07, .035, "Start position varied within the bench tolerance. Results are descriptive for this rig and run.", fontsize=11, color="#46586a")
            figure.subplots_adjust(top=.78, bottom=.19, left=.08, right=.97, wspace=.30)
            figure.savefig(folder / "physical-delay-performance.png", dpi=180, facecolor="white")
            plt.close(figure)
