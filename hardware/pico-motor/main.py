"""RAM-only motor bench firmware. MOTOR_LOW and MOTOR_HIGH come from jog calibration."""
import select
import sys

from machine import ADC, PWM, Pin, WDT
from time import sleep_ms, ticks_diff, ticks_ms

a = Pin(14, Pin.OUT, value=0)
b = Pin(15, Pin.OUT, value=0)
if not 0 < MOTOR_LOW < MOTOR_HIGH < 65535 or MOTOR_HIGH - MOTOR_LOW < 10000:
    raise ValueError("invalid jog calibration")

# Retain the measured coast reserve at either end.
LOW = MOTOR_LOW + 2000
HIGH = MOTOR_HIGH - 2000
UPPER_RECOVERY_LIMIT = MOTOR_HIGH - 300
MAX_DUTY = 300
COMMAND_TIMEOUT_MS = 100
REVERSAL_PAUSE_MS = 250


def travel_ready(lowest, highest, duty=0):
    upper_limit = HIGH if duty > 0 else UPPER_RECOVERY_LIMIT
    return LOW <= lowest and highest <= upper_limit and highest - lowest < 1000


def run(up, down):
    sensor = ADC(26)
    incoming = select.poll()
    incoming.register(sys.stdin, select.POLLIN)
    watchdog = None
    line = ""
    discard = False
    session = 0
    sequence = 0
    demand = 0
    last_cmd = ticks_ms()
    last_status = last_cmd
    last_direction = 0
    stopped_at = last_cmd
    actual = 0
    checkpoint = 0
    progress_at = last_cmd
    drive_start = last_cmd
    while True:
        now = ticks_ms()
        readings = sorted(sensor.read_u16() for _ in range(5))
        raw = readings[2]
        lowest, highest = readings[0], readings[-1]
        healthy = travel_ready(lowest, highest)
        if session and (not travel_ready(lowest, highest, actual) or
                        ticks_diff(now, last_cmd) >= COMMAND_TIMEOUT_MS):
            session = demand = 0

        for _ in range(64):
            events = incoming.poll(0)
            if not events or not (events[0][1] & select.POLLIN):
                break
            c = sys.stdin.read(1)
            if not c:
                break
            if c in ("\r", "\n"):
                fields = line.split() if not discard else []
                line = ""
                discard = False
                if len(fields) != 4:
                    continue
                try:
                    command = fields[0]
                    command_session, seq, value = map(int, fields[1:])
                except ValueError:
                    continue
                if command == "DISARM":
                    session = demand = 0
                elif command == "ARM" and not session and healthy and value == 0 and command_session > 0:
                    if watchdog is None:
                        watchdog = WDT(timeout=300)
                    session, sequence, demand, last_cmd = command_session, seq, 0, now
                elif command == "CMD" and session and command_session == session and seq > sequence:
                    if abs(value) <= MAX_DUTY and travel_ready(lowest, highest, value):
                        sequence, demand, last_cmd = seq, value, now
                    else:
                        session = demand = 0
            elif len(line) < 75:
                line += c
            else:
                discard = True

        if not travel_ready(lowest, highest, demand):
            session = demand = 0
        direction = (demand > 0) - (demand < 0)
        if actual and (not direction or direction != last_direction):
            up.duty_u16(0)
            down.duty_u16(0)
            actual, stopped_at = 0, now
        if direction and (actual or ticks_diff(now, stopped_at) >= REVERSAL_PAUSE_MS):
            if not actual:
                checkpoint, progress_at, drive_start = raw, now, now
            progress = direction * (raw - checkpoint)
            if progress >= 220:
                checkpoint, progress_at = raw, now
            if progress < -700 or ticks_diff(now, progress_at) >= 350 or ticks_diff(now, drive_start) >= 1500:
                session = demand = 0
                up.duty_u16(0)
                down.duty_u16(0)
                actual, stopped_at = 0, now
            else:
                last_direction = direction
                actual = demand
                duty = abs(actual) * 65535 // 1000
                (up if actual > 0 else down).duty_u16(duty)

        if ticks_diff(now, last_status) >= 25:
            if MOTOR_LOW <= raw <= MOTOR_HIGH:
                normalized = 2 * (raw - MOTOR_LOW) / (MOTOR_HIGH - MOTOR_LOW) - 1
                print("MOTOR {} {:.6f} {} {} {}".format(raw, normalized, int(bool(session)), actual, int(healthy)))
            last_status = now
        if watchdog is not None:
            watchdog.feed()
        sleep_ms(2)


up = PWM(a, freq=1000, duty_u16=0)
down = PWM(b, freq=1000, duty_u16=0)
try:
    run(up, down)
finally:
    for pwm, pin in ((up, a), (down, b)):
        pwm.duty_u16(0)
        pwm.deinit()
        pin.init(Pin.OUT, value=0)
