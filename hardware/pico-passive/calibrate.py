"""Capture hand-positioned ADC references via the existing sensor-only script."""
import json
from pathlib import Path
import re
from statistics import median
import subprocess

HERE = Path(__file__).resolve().parent
OUTPUT = HERE / "jog-limits.json"


def parse(text):
    rows = re.findall(r"GP26 min=(\d+) median=(\d+) max=(\d+)", text)
    if len(rows) != 10:
        raise ValueError("Incomplete sensor data. Close other serial readers and retry.")
    rows = [tuple(map(int, row)) for row in rows]
    values = [mid for _, mid, _ in rows]
    if max(values) - min(values) > 600 or any(
        not 0 < lo <= mid <= hi < 65535 or hi - lo > 1500 for lo, mid, hi in rows
    ):
        raise ValueError("Unstable or clipped reading. Check the sensor and hold steady.")
    return round(median(values))


def limits(points):
    lo, hi = points["LOW"], points["HIGH"]
    if not all(type(x) is int and 0 < x < 65535 for x in (lo, hi)):
        raise ValueError("Invalid endpoint")
    span = hi - lo
    # Keep at least 1,000 ADC counts between the target and the physical end.
    if span < 10000:
        raise ValueError("Limits reversed or span too narrow for this rig. Do not force more travel.")
    margin = (span + 9) // 10
    guard = (span + 19) // 20
    return lo + guard, lo + margin, hi - margin, hi - guard


def main():
    print("Disconnect motor batteries. Leave USB connected. Move only by hand.")
    points = {}
    for label in ("LOW", "HIGH"):
        while True:
            input(f"Hold at {label} within comfortable travel. Press Enter and hold until captured. ")
            result = subprocess.run(["sh", "check-pot.sh"], cwd=HERE, stdout=subprocess.PIPE,
                                    timeout=90, check=True)
            try:
                points[label] = parse(result.stdout.decode(errors="replace"))
            except ValueError as error:
                print(error)
                continue
            print(label, points[label])
            break
    try:
        lower, bottom, top, upper = limits(points)
    except ValueError as error:
        raise SystemExit(str(error))
    temp = OUTPUT.with_suffix(".tmp")
    temp.write_text(json.dumps(points, indent=2) + "\n")
    temp.replace(OUTPUT)
    print(f"Turnarounds {bottom} to {top}. Powered travel guards {lower} to {upper}.")
    print("You can leave the paddle at HIGH. The first move is inward.")
    print("To start sweeping, connect the battery and keep the disconnect reachable.")
    if input("Type RUN to start, or Enter to finish without motion: ").strip() == "RUN":
        subprocess.run(["sh", "run-jog.sh"], cwd=HERE, check=True)


if __name__ == "__main__":
    main()
