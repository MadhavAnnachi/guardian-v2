"""Laptop only. Replay one synthetic paddle cycle through the passive firmware."""
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import sys

# Independent expected calibration, 20% inset on each side.
center, upper, lower = 20909, 25095, 13496
samples = [center]
for target in (upper, lower, center):
    start = samples[-1]
    samples.extend(round(start + (target - start) * k / 40) for k in range(1, 41))

frames = []
readings = iter(x + noise for x in samples for noise in
                (-300, 100, 50, -100, 300, 0, -50, 25, 0))


def adc(pin):
    assert pin == 26
    return SimpleNamespace(read_u16=lambda: next(readings))


code = Path(__file__).with_name("main.py").read_text()
with patch.dict(sys.modules, machine=SimpleNamespace(ADC=adc),
                time=SimpleNamespace(sleep_ms=lambda ms: None)):
    try:
        exec(code, {"print": frames.append})
    except StopIteration:
        pass

assert len(frames) == len(samples)
for i, (raw, frame) in enumerate(zip(samples, frames)):
    fields = frame.split()
    assert fields[:4] == ["STAT", "0", "0", str(raw)]
    assert fields[5:] == ["0", "0", "LATCHED"]
    value = float(fields[4])
    assert abs(value) <= .8
    expected = (raw - center) / (5233 if raw >= center else 9267)
    assert abs(value - expected) < .00001
    if i % 40 == 0:
        print("SIM", frame)
print("PASS: 121 synthetic frames, motor disabled")
