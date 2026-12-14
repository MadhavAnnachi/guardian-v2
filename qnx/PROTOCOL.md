# Guardian message contract

Shared by the host simulator, QNX processes, and Pico peers.

## Processes

| Process | Role |
| --- | --- |
| `guardian_rt` | Accepts contact samples, produces signed requested duty + unique sequence |
| `guardian_supervisor` | Validates sequence/age/limits/arm; sole authorized actuator path |
| `guardian_io` (optional) | Serial TX/RX; must not renew authorization for stale commands |
| Pico watchdog | Local sequence/timeout latch; independent of QNX policy |

## Binary IPC (`include/guardian_msg.h`)

Packed little-endian structs, `version = 1`.

| Type | Direction | Struct |
| --- | --- | --- |
| `COMMAND` | rt → supervisor | `guardian_command_msg_t` |
| `REARM` | rt → supervisor | `guardian_command_msg_t` (neutral + fresh) |
| `DISARM` | any → supervisor | header only |
| `STATUS` | supervisor reply | `guardian_status_msg_t` |
| `IO_OUTPUT` | supervisor → io/pico | `guardian_io_output_msg_t` |

Fields: `session_id`, `sequence`, `generated_at_ns`, `echo_generated_at_ns`, `requested_duty` / `applied_duty`, `arm_state`, `fault`.

## UDP laptop link (`include/guardian_udp.h`, `../bridge/src/v1codec.ts`)

`guardian_rt --lab <laptop-ip>[:47470]` talks to the lab's spring-damper
simulator (`scripts/run_pi.sh` also takes `--host`, `--cable` = 10.47.0.1 for the
direct Ethernet cable, or `GUARDIAN_HOST`). The laptop bridge in v1 mode
listens on UDP 47470. Packed little-endian.

| Datagram | Direction | Bytes | Fields |
| --- | --- | --- | --- |
| `GUQ1` request | rt → lab, every tick | 52 | magic, session, seq, flags, `generated_at_ns` (i64), requested, applied, authority, arm_state, fault, info_age_ms, paddle_angle |
| `GUR1` response | lab → rt | 40 | magic, session, seq (echo), rearm_token, disarm_token, `echo_generated_at_ns` (i64), contact_force, paddle_angle, wall_position |

Flags: `0x1` angle comes from the lab, `0x2` supervisor IPC failed, and
`0x4` indicates passive Pico telemetry. With `0x4`, `paddle_angle` carries
calibrated travel on [0, 1] (neutral 0.5) or NaN after 250 ms without a sample.
The bridge does not send `GUR1` responses to passive reports.

- The lab echoes `generated_at_ns` untouched, so information age is
  `now - echo` on the Pi's own clock. rt always forwards the newest echo, so
  when responses stop the supervisor sees real age growth → fade → disarm.
- Scripted faults (dropout, 300 ms delay, stale session) are applied by the
  lab simulator to the responses, so they reach the real Pi supervisor.
- Re-arm / disarm from GuardianXR bump a token in every response; rt turns a
  token change into a `REARM` (with real age and duty) or `DISARM` IPC message.
  rt adopts the tokens it first sees, so connecting is never a re-arm, and a
  restarted rt gets a new session that stays disarmed until re-armed.

## ASCII serial (Pico) — keep 1:1 semantics

Host/QNX → Pico:

```text
CMD <session> <seq> <duty>\n
ARM <session>\n
DISARM\n
```

Pico → Host/QNX:

```text
STAT <session> <seq> <angle_raw> <angle_norm> <duty> <armed> <fault>\n
```

For the Quest motor bench, `GUQ1` flag `0x8` selects measured travel and
position control. The motor-mode `GUR1` uses `wall_position = -1` to
identify nominal motor mode. In an intentional delay preset, `wall_position = -2`
and the response sequence echoes the live request while the command timestamp
is delayed. QNX validates the live sequence against its own recent request
timestamps with the 80 ms cutoff and applies the 80–250 ms authority policy
to trajectory speed for delayed commands. The supervisor separately caps
authorized breakaway PWM. Its `paddle_angle` carries the requested normalized depth,
and `contact_force` carries the signed duty bound in the existing wire units.
A zero bound cancels the trajectory. With fresh data, `guardian_rt` advances
a speed- and acceleration-limited depth trajectory and requests bounded duty
from the supervisor. The simulated lab retains its original wire semantics. Its Pico firmware uses integer permille duty
and emits `MOTOR <raw> <angle> <armed> <duty_permille> <ready>`.
The Pico keeps reporting measured travel outside the powered guard and sets
`ready=0`. On the UDP side flag `0x10` means motion is inhibited. Bench commands use
the same four fields for each operation:

```text
ARM <session> <seq> 0
CMD <session> <seq> <duty_permille>
DISARM <session> <seq> 0
```

The supervisor must accept ARM, and the Pico must confirm its latch before
QNX forwards nonzero duty. QNX discards stale commands and the Pico latches
off on a 100 ms command gap. Motor bench position and applied duty are
reported by the Pico. The bench serial link is separate from the passive
`STAT` path above.

## Policy

1. Authority = 1 while info age ≤ `T_fade` (default 80 ms)
2. Linear fade to 0 between `T_fade` and `T_off` (default 250 ms)
3. Reconnect alone does not restore actuation
4. Re-arm requires fresh data and near-neutral requested duty
5. Controller death / bad session → latched disarm
6. Pico timeout is independent — never feed it by retransmitting an old `seq`

## Implementations

- TypeScript bridge and simulated lab: `../bridge/src/v1codec.ts`, `../bridge/src/lab.ts`
- C policy (QNX + Linux): `qnx/src/guardian_policy.c`
