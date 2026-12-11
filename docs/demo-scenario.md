# Demo scenario: remote tissue palpation

Guardian is a safety supervisor for teleoperated surgery. The demo shows a
surgeon pressing a blunt probe into soft tissue (palpation) over a network
link. When the link degrades, QNX fades the operator's authority and then
disarms. Unity is only the operator console; QNX keeps actuator authority.

## What the headset shows

- A gantry-mounted probe over a tissue phantom in a 3D-printed tray, on a
  draped table under a surgical light.
- **Header:** data source badge (`LIVE QNX · V1` / `· SIMULATED PLANT` /
  `· PHYSICAL RIG`, violet `SIMULATION · NOT QNX DATA`, or red `NO LINK`) and
  the arm state.
- **Link health:** information age (large number plus a 10 s graph with the
  80 ms fade and 250 ms disarm lines), operator authority, link age, network
  scenario, supervisor, fault, session.
- **Probe:** depth gauge (commanded marker, actual bar, tissue surface),
  indentation, commanded depth, tissue load from the lab model, force sensor
  (`Not fitted` in v1), motor duty.
- **Control dock:** Arm, Disarm, network scenario (Nominal, +100, +200,
  +300 ms, Dropout), Recenter.

Everything shown comes from bridge telemetry. Stale (>1 s) or disconnected
telemetry hides the probe and blanks every value. Nothing is smoothed.

## How the axis maps to the probe

The v1 motor axis is the probe's depth axis
(`Guardian.Core.ProcedureGeometry`):

| Quantity | Value |
|---|---|
| Tissue surface | position_norm 0.35 (the v1 lab wall) |
| Probe travel | 60 mm for position_norm 0 → 1 (`TravelSpanMm`) |
| Above the surface | norm 0 is 21 mm above the tissue |
| Max indentation | norm 1 is 39 mm into the tissue |

The 60 mm span is a rig-geometry setting, not a calibration. Set
`TravelSpanMm` to the printed rig's real travel once the CAD is fixed.
`Tissue load (lab model)` is the v1 lab plant's spring-damper wall, not a
measurement. A real force sensor would populate `contact_force_n`.

## Physical twin (for CAD)

- Probe: printed shaft with a rounded tip (about 13 mm ball), driven by the
  existing motor through a lever or rack so motor travel moves the tip
  vertically.
- Phantom: a silicone pad (Shore 00-30 to A-10) cast in a printed tray about
  300 × 220 × 35 mm, matching the Unity tray.
- Mount the tray so the tip touches the silicone at the axis position the
  QNX lab wall uses (0.35 of travel).

## Controls

| Action | Quest | Desktop |
|---|---|---|
| Command depth | hold grip, move the hand down/up | hold Space (or H to latch), Down/Up or wheel |
| Press a panel button | point, trigger | click |
| Disarm | B, or the Disarm button | X, or the Disarm button |
| Arm | Arm button | R, or the Arm button |
| Recenter the scene | Recenter button (automatic at start and on return) | n/a |
