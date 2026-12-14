# Demo scenario: remote tissue palpation

Guardian is a safety supervisor for teleoperated surgery. The demo shows a
surgeon pressing a blunt probe into soft tissue (palpation) over a network
link. When the link degrades, QNX fades the operator's authority and then
disarms. Unity is only the operator console; QNX keeps actuator authority.

## What the headset shows

- A white surgical robot arm pressing a blunt probe into the anterior thigh
  of a printed leg phantom, lying supine on a draped operating table under a
  surgical light. Towels frame an iodine-prepped window on the thigh.
- **Header:** data source badge (`LIVE QNX · V1` / `· SIMULATED PLANT` /
  `· PHYSICAL RIG`, violet `SIMULATION · NOT QNX DATA`, or red `NO LINK`) and
  the arm state.
- **Link health:** information age (large number plus a 10 s graph with the
  80 ms fade and 250 ms disarm lines), operator authority, link age, network
  scenario, supervisor, fault, session.
- **Probe:** depth gauge (commanded marker, actual bar, tissue surface),
  indentation, commanded depth, estimated tissue load from the lab model,
  probe position as a percentage of travel, motor duty.
- **Control dock:** Arm, Disarm, network scenario (Nominal, +20, +50, +70, +90,
  +100, +120, +200, +300 ms, Dropout), Move.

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

The 60 mm span is a design target, not a calibration: build the rig so the
full motor travel moves the tip 60 mm (or change `TravelSpanMm` to match
what is built).
`Estimated tissue load` is the v1 lab plant's spring-damper wall, not a
measurement. A real force sensor would populate `contact_force_n`.

## Physical twin (build spec)

Nothing has been printed yet; the physical demo is built to match this scene.
All sizes come from the Unity geometry (`MeshFactory.PatientLeg`,
`SiteView`, `ProcedureGeometry`), full adult scale, in millimetres.

### Leg phantom

One leg (either side), hip to ankle, lying straight on a flat board. The
leg runs along the board; x is measured along the leg from the probe site
(mid-thigh, x = 0), toward the foot positive.

| x (mm) | Where | Width (mm) | Height above board (mm) |
|---|---|---|---|
| −400 | hip (hidden by the torso drape) | 180 | 137 |
| −300 | upper thigh | 172 | 130 |
| −150 | thigh | 156 | 118 |
| 0 | **probe site**, mid-thigh | 140 | 107 |
| +100 | above knee | 116 | 89 |
| +170 | knee | 100 | 81 |
| +210 | patella (add a 14 mm bump on top) | 100 | 85 + 14 |
| +250 | below knee | 106 | 83 |
| +330 | calf | 118 | 85 |
| +420 | lower calf | 104 | 76 |
| +520 | | 76 | 61 |
| +620 | ankle | 64 | 54 |

- Each cross-section is two half-ellipses sharing the same width: upper
  semi-axis = height ÷ 1.85, lower semi-axis = 0.85 × upper, so the leg is
  slightly flattened where it rests on the board. Blend smoothly between rows.
- Print as a hollow shell (PLA or PETG, 3 mm wall) in sections no longer than
  your printer bed, joined with dowel pins. The foot can be a simple printed
  block in a cream stockinette sleeve, toes pointing up.
- The top of the thigh at the probe site sits **107 mm above the board**.

### Silicone insert (the tissue)

- Pocket in the top of the thigh at x = 0: **140 mm along the leg × 120 mm
  across** (measured over the curve), **at least 45 mm deep**.
- Fill with skin-coloured silicone, Shore 00-30 to A-10, cast flush with the
  shell's outer curve.
- Optional for looks: brown iodine-coloured tint over the insert, a purple
  dashed 36 mm circle at the probe point, and blue towels around the pocket
  edge (they hide the shell seam).

### Probe and axis

- Probe: rigid shaft with a **13 mm ball tip** (`TipRadius` 6.5 mm), moving
  only vertically, directly above the centre of the insert.
- Travel: **60 mm** over the full motor range (`TravelSpanMm`).
- Contact: the tip touches the skin at **0.35 of travel**, so at norm 0 it is
  21 mm above the skin and at norm 1 it is 39 mm into the silicone. The
  insert depth (≥ 45 mm) keeps the tip off the shell at full travel.
- Drive it from the existing motor through a rack or lead screw on a vertical
  slide. In the headset the slide hangs from a white robot arm; the physical
  mount can be any rigid arm or gantry that holds the slide over the thigh.

## Controls

| Action | Quest | Desktop |
|---|---|---|
| Command depth | hold grip, move the hand down/up | hold Space (or H to latch), Down/Up or wheel |
| Press a panel button | point, trigger | click |
| Disarm | B, or the Disarm button | X, or the Disarm button |
| Arm | Arm button | R, or the Arm button |
| Recenter the scene | Recenter button (automatic at start and on return) | n/a |
