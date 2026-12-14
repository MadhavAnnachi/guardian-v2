"""Read GP26 for five seconds without starting PWM."""
from machine import ADC, Pin
from time import sleep_ms

Pin(14, Pin.OUT, value=0)
Pin(15, Pin.OUT, value=0)
pot = ADC(26)
for i in range(10):
    samples = []
    for _ in range(100):
        samples.append(pot.read_u16())
        sleep_ms(5)
    samples.sort()
    bad = sum(1 for x in samples if not 13496 <= x <= 25095)
    print("GP26 min={} median={} max={} outside={}/100".format(
        samples[0], samples[50], samples[-1], bad))
