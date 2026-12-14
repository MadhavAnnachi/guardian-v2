# Guardian hardware bring-up

## Quest and QNX simulation

The headset connects over Wi-Fi to the laptop bridge on TCP 47471. The Pi 4
running QNX 8 connects to the same bridge on UDP 47470. The Pico connects to
the Pi over USB serial for the first bench check. See the
[Guardian runbook](../docs/runbook.md) for the Unity build and Pi commands.

1. Build the ARM64 APK with Unity 6000.7.0f1, Android Build Support, OpenJDK,
   and Android SDK & NDK Tools. Use the laptop Wi-Fi IP for `-bridgeUrl`
   (observed on this laptop: `ws://192.168.86.59:47471`). Recheck it before building.
2. Enable Quest Developer Mode, plug in a USB data cable, and approve USB
   debugging in the headset. Check `adb devices -l`, then run
   `adb install -r unity/GuardianXR/Builds/Android/GuardianXR.apk`
   from the repo root. Open GuardianXR under Unknown Sources.
3. From `bridge/`, run `npm start -- --mode mock --bind 192.168.86.59`
   with the current Wi-Fi address. Put the headset on the same LAN.
   Verify the simulation badge, controller input, and Disarm.
4. Stop the mock bridge. Start the bridge in its default v1 mode with
   `npm start -- --bind 192.168.86.59`. On the Pi, build with `make pi`
   in `qnx/`, then run `scripts/run_pi.sh --host 192.168.86.59` if both
   machines are reachable on the LAN. Use the runbook's cable setup if
   using direct Ethernet. Verify the Quest shows V1_COMPAT, starts
   disarmed, and returns to a latched disarm under dropout.
   This stage uses the simulated lab angle and contact.

## Bench assembly and passive angle check

Use the workspace's compact individual STL package and its print quantities
as a matched set. The local OpenSCAD file has newer options and build notes.
The compact direct-drive geometry is sized for a Pololu 3 mm D-shaft.
The team brief lists a TT motor. Verify the actual shaft, motor body and
pot bushing against the fit coupons before printing the full set.

1. Clamp the base, install the pivot, paddle, stops and potentiometer, and
   hand-sweep the paddle with the motor disconnected. Center the pot at
   neutral and check that both stops engage before the pot's travel limits.
   Mount the Pi beside the rig with access to its power and Ethernet ports.
   Use the base tie-downs for the Pico, driver and strain relief.
2. With the Pico unplugged, connect the B10K pot outer terminals to Pico
   3V3(OUT) and AGND and the wiper to GP26/ADC0. Leave motor power disconnected.
   Run `mpremote run hardware/pico-passive/main.py` from the repo root
   on a computer with a MicroPython-flashed Pico attached. Record the ADC
   count at both stops and neutral, and check for smooth readings.
   To run it on boot for a Pi serial check, save it as `main.py` on a Pico
   you have set aside for this test. Preserve any existing firmware first.
3. Move the Pico USB cable to the Pi. Identify the QNX serial device and
   capture the same `STAT` lines while manually moving the paddle.
   These bench frames report a fixed disarmed state and a filtered position from -1 (low) through 0 (neutral) to +1 (high).
   This check establishes transport and sensing before powered testing.

## Quest live paddle telemetry

Run the existing passive Pico firmware, with motor power disconnected and one
reader on the Pico USB serial port. Start the v1 bridge on the laptop's LAN IP
and point GuardianXR at that address using the runbook's bridge URL override.

On QNX, build and start the passive sensor mode:

```sh
cd qnx
make pi
scripts/run_pi.sh --host 192.168.86.59 --pico-passive /dev/serusb1
```

Use the current laptop IP and Pico serial device. The Quest should show
**LIVE QNX · PHYSICAL RIG**, with the probe rising as the paddle rises. The console shows depth from
0% at the raised stop through 50% at neutral to 100% at the lowered stop.
Arm and fault injection are unavailable in this mode. Loss of Pico samples
clears the position after 250 ms. Loss of Pi reports clears the live link.
The RT process issues a supervisor disarm on startup and only opens the Pico
serial device for reading.

## Powered integration gate

The repo documents `CMD`, `ARM`, `DISARM`, and `STAT` in
[qnx/PROTOCOL.md](../qnx/PROTOCOL.md). Powered integration needs the QNX
serial path driven by fresh supervisor decisions, calibrated Pico angle
feedback, and Pico motor firmware with an independent latched watchdog.
Match the driver and motor supply to the actual motor and breakout before
wiring VM. Fit a reachable hard power cutoff. Verify zero output on boot,
manual disarm, serial loss, repeated sequences, and reconnect with motor
power disconnected. Repeat the cutoff and timeout checks with the motor
secured and unloaded before attaching the paddle.

### Quest motor bench

Use the calibrated endpoints in `pico-passive/jog-limits.json` for
`MOTOR_LOW` and `MOTOR_HIGH` when loading `pico-motor/main.py` into the
Pico's RAM. This firmware starts with both driver inputs at zero. The
Pico stops on a serial command gap, stale sequence stream, travel guard,
stall, reverse travel, or continuous motion timeout. The upper target is
24% of normalized depth. If the paddle coasts past the upper powered
guard, release the grip, re-arm, and command downward to recover inward.
The Pico blocks further upward drive in the recovery zone.

Use the direct Pi Ethernet link for powered testing. The Pi uses
`10.47.0.2/24` and the laptop's Ethernet adapter uses `10.47.0.1/24`,
without a default gateway on that adapter. The Quest stays on the laptop's
Wi-Fi LAN. Start the bridge with the current laptop and headset Wi-Fi
addresses:

```sh
npm --prefix bridge start -- --bind 192.168.86.59 \
  --udp-bind 10.47.0.1 --motor-pi 10.47.0.2 --motor-quest 192.168.86.72
```

On the Pi, run `scripts/run_pi.sh --cable --pico-motor /dev/serusb1 --hz 100`.
The supervisor authorizes each duty update. On the Quest, Arm with the
right grip released. Hold the side grip and tilt the right controller down to lower the probe,
or up to retract it. The angle at grip press sets the starting reference.
The target uses half gain and a limited speed. Release the
grip to stop commanding motion. Tilt the other way to reverse while holding
the grip. The Pico pauses before reversing. Press **B** or **Disarm** to
latch the supervisor disarmed.

Use the Quest's **Nominal**, **+100 ms**, **+200 ms**, **+300 ms**, and
**Dropout** options to demonstrate the live QNX link. Run the fault demo with
motor power off. The bridge inserts delay into the actual reply path while
QNX keeps measuring information age from its original timestamp. Each delay
exceeds the motor path's 80 ms freshness limit and causes a disarm.
An explicit Disarm can still reach the Pi during a fault. Select **Nominal**
and explicitly arm again to resume. For the supervisor's 80–250 ms gradual
fade demonstration, use the unpowered [simulated lab run](../docs/runbook.md#4-fault-demo-script-v1_compat).

With motor power disconnected, verify startup disarmed, command direction,
release to zero duty and explicit disarm. Scope or meter the driver input
pins to verify the Pico output independently from the QNX duty readout.
Keep the hard power cutoff within reach during the unloaded powered check.
