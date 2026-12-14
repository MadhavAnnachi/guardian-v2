"""Passive paddle telemetry only. No motor control or travel enforcement."""
from machine import ADC
from time import sleep_ms

LOW, NEUTRAL, HIGH = 11642, 20909, 26142


def position(sample):
    span = HIGH - NEUTRAL if sample >= NEUTRAL else NEUTRAL - LOW
    return max(-1.0, min(1.0, (sample - NEUTRAL) / span))


angle = ADC(26)
while True:
    # Keep the latest raw count visible even when normalized travel saturates.
    samples = []
    for _ in range(9):
        samples.append(angle.read_u16())
        sleep_ms(2)
    raw = samples[-1]
    filtered = sorted(samples)[4]
    print("STAT 0 0 {} {:.6f} 0 0 LATCHED".format(raw, position(filtered)))
    sleep_ms(32)
