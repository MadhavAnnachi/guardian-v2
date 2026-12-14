"""Bounded bench motion commands loaded in RAM by the laptop launcher."""
from machine import ADC, Pin, PWM
from time import sleep_ms, ticks_ms, ticks_diff

a = Pin(14, Pin.OUT, value=0)
b = Pin(15, Pin.OUT, value=0)
sensor = ADC(26)
# Injected by run-jog.sh from the two measured endpoints.
MIN_POS, BOTTOM, TOP, MAX_POS = BOUNDS
LOW, HIGH = ENDPOINTS
# Aim to settle inside 10% and 90% of travel.
SLOW_ZONE = (TOP - BOTTOM) // 2
# The powered guards sit 5% inside the endpoints. A stopped motor may coast
# halfway into that final reserve and then recover inward on the next leg.
COAST_MIN = (LOW + MIN_POS + 1) // 2
COAST_MAX = (MAX_POS + HIGH) // 2
CRUISE_DUTY = 32768  # 50% PWM
APPROACH_DUTY = 19660  # 30% PWM
RAMP_MS = 250  # Time to ease up to the applicable duty ceiling.
REVERSE_TOLERANCE = 450  # ADC counts before timing a filtered reversal.
REVERSE_IMMEDIATE = 700  # ADC counts that trip without a confirmation delay.
REVERSE_CONFIRM_MS = 15
SETTLE_TIMEOUT_MS = 750
SETTLE_BLOCK_SAMPLES = 30
SETTLE_BLOCKS = 6
SETTLE_TOLERANCE = 450  # Maximum spread across the block medians.
# The largest logged change after PWM shut off was 1,904 counts.
COAST_ALLOWANCE = 2000


def checked_adc(lower=MIN_POS, upper=MAX_POS):
    x = sensor.read_u16()
    if not lower <= x <= upper:
        raise ValueError("ADC {} outside jog range {}..{}".format(x, lower, upper))
    return x


def measure(lower=MIN_POS, upper=MAX_POS):
    values = []
    for _ in range(15):
        values.append(checked_adc(lower, upper))
        sleep_ms(1)
    if max(values) - min(values) > 1000:
        raise ValueError("unstable ADC")
    return sorted(values)[7]


def smoothstep(fraction):
    return fraction * fraction * (3 - 2 * fraction)


def wait_until_settled():
    began = ticks_ms()
    recent = []
    samples = []
    while ticks_diff(ticks_ms(), began) < SETTLE_TIMEOUT_MS:
        samples.append(checked_adc(COAST_MIN, COAST_MAX))
        sleep_ms(1)
        if len(samples) < SETTLE_BLOCK_SAMPLES:
            continue

        samples.sort()
        if samples[-1] - samples[0] > 1000:
            recent.clear()
        else:
            midpoint = len(samples) // 2
            median = (samples[midpoint - 1] + samples[midpoint]) // 2
            recent.append(median)
            if len(recent) == SETTLE_BLOCKS:
                if max(recent) - min(recent) <= SETTLE_TOLERANCE:
                    return median
                recent.pop(0)
        samples.clear()
    raise ValueError("position did not settle within {} ms".format(SETTLE_TIMEOUT_MS))


def drive(sign, target, origin):
    cutoff = target - sign * COAST_ALLOWANCE
    pin = a if sign > 0 else b
    if sign * (cutoff - origin) <= 0:
        return (origin, origin)
    # Calibration can leave the paddle in the outermost buffer. Only an
    # inward first leg can use that buffer, and the endpoint still applies.
    lower = LOW if sign > 0 and origin < MIN_POS else MIN_POS
    upper = HIGH if sign < 0 and origin > MAX_POS else MAX_POS
    reversed_reading = False
    fault = None
    x = origin
    pwm = PWM(pin, freq=1000, duty_u16=0)
    try:
        best = checkpoint = origin
        recent = [origin] * 5
        index = 0
        reverse_since = None
        began = last_progress = ticks_ms()
        cruise_ramp_start = began
        duty = 0
        while True:
            # Check every raw sample against the outer limits.
            samples = sorted([checked_adc(lower, upper) for _ in range(5)])
            x = samples[2]
            if (lower, upper) != (MIN_POS, MAX_POS) and samples[0] >= BOTTOM and samples[-1] <= TOP:
                lower, upper = MIN_POS, MAX_POS
                cruise_ramp_start = ticks_ms()
            now = ticks_ms()
            if sign * (x - cutoff) >= 0:
                break
            # Ignore brief fluctuations but stop on a large or sustained reversal.
            recent[index] = x
            index = (index + 1) % len(recent)
            trend = sorted(recent)[2]
            retreat = sign * (best - trend)
            if retreat < REVERSE_TOLERANCE:
                reverse_since = None
            elif reverse_since is None:
                reverse_since = now
            sustained = reverse_since is not None and ticks_diff(now, reverse_since) >= REVERSE_CONFIRM_MS
            if sign * (origin - x) >= REVERSE_IMMEDIATE or retreat >= REVERSE_IMMEDIATE or sustained:
                reversed_reading = True
                break
            if sign * (trend - best) > 0:
                best = trend
            if sign * (trend - checkpoint) >= 220:
                checkpoint, last_progress = trend, now
            stall_timeout = 200 + (RAMP_MS if checkpoint == origin else 0)
            if ticks_diff(now, last_progress) >= stall_timeout:
                raise ValueError("no clear movement")
            if ticks_diff(now, began) >= 1800:
                raise ValueError("leg timeout")
            # Ease from cruise to approach duty as the distance closes.
            remaining = min(SLOW_ZONE, sign * (cutoff - best))
            eased = smoothstep(remaining / SLOW_ZONE)
            requested = APPROACH_DUTY + int((CRUISE_DUTY - APPROACH_DUTY) * eased)
            if (lower, upper) != (MIN_POS, MAX_POS):
                requested = APPROACH_DUTY
            # Ease from rest. When leaving the outer buffer, ease separately
            # from the approach duty toward the normal travel duty.
            startup = smoothstep(min(1, ticks_diff(now, began) / RAMP_MS))
            cruise = smoothstep(min(1, ticks_diff(now, cruise_ramp_start) / RAMP_MS))
            cruise_ceiling = APPROACH_DUTY + int((CRUISE_DUTY - APPROACH_DUTY) * cruise)
            requested = min(int(CRUISE_DUTY * startup), cruise_ceiling, requested)
            if requested != duty:
                pwm.duty_u16(requested)
                duty = requested
            sleep_ms(1)
    except ValueError as error:
        fault = error
    finally:
        pwm.duty_u16(0)
        pwm.deinit()
        pin.init(Pin.OUT, value=0)
    if fault is not None:
        raise ValueError(
            "{} GP{} start={} target={} last_median={} duty={} elapsed={}ms: {}".format(
                "up" if sign > 0 else "down", 14 if sign > 0 else 15,
                origin, cutoff, x, duty, ticks_diff(ticks_ms(), began), fault
            )
        )
    if reversed_reading:
        raise ValueError(
            "unexpected travel GP{} start={} target={} best={} now={} trend={} elapsed={}ms".format(
                14 if sign > 0 else 15, origin, cutoff, best, x, trend, ticks_diff(now, began)
            )
        )
    # Check coast before permitting a reversal.
    try:
        settled = wait_until_settled()
    except ValueError as error:
        raise ValueError("after motor off at ADC {}: {}".format(x, error))
    # A small overrun is allowed. The next leg always points inward.
    return (x, settled)


def start_jog():
    first = measure(LOW, HIGH)
    start = measure(LOW, HIGH)
    if abs(start - first) > 200:
        raise ValueError("hold paddle still before starting")
    sign = 1 if TOP - start >= start - BOTTOM else -1
    return sign, start


def jog_leg(sign, settled):
    try:
        target = TOP if sign > 0 else BOTTOM
        cutoff, settled = drive(sign, target, settled)
        return (-sign, settled), (cutoff, settled)
    finally:
        a.init(Pin.OUT, value=0)
        b.init(Pin.OUT, value=0)
