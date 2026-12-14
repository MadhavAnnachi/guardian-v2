# Guardian v2 bridge protocol (schema version 2)

The bridge (`bridge/`) sits between the operator app (Unity, Desktop or Quest)
and the unchanged Guardian v1 QNX link.

```text
Unity  <-- WebSocket JSON, TCP 47471 -->  bridge  <-- v1 UDP GUQ1/GUR1, 47470 -->  guardian_rt --lab (QNX 8.0 Pi)
                                            \-- --mode mock: OFFLINE_MOCK simulator (no QNX)
```

QNX keeps all control, supervision and safety authority. The bridge only moves
the lab-owned paddle angle (v1 `FLAG_ANGLE_FROM_LAB`: no encoder yet), computes
the v1 spring-damper contact force, applies scripted network faults to `GUR1`
responses, and turns operator Arm/Disarm into the v1 `rearm_token` /
`disarm_token` bumps. `guardian_rt` turns force into requested duty and the
supervisor decides authority, arm state and applied duty.

## Transport

- One WebSocket server, default `ws://127.0.0.1:47471`. Bind it to the laptop's
  Wi-Fi / hotspot LAN IP with `--bind <ip>` for the Quest. It never binds
  `0.0.0.0` unless asked to.
- Text frames only, one JSON object per frame, at most 1024 bytes. Binary
  frames are rejected.
- The bridge sends `telemetry` to every connected client at `--telemetry-hz`
  (default 30, max 60) and immediately on connect.

## Unity -> bridge

All client messages carry `version: 2`, `session` (1–64 chars of
`[A-Za-z0-9_.-]`) and `seq` (non-negative integer, strictly increasing per
session). Unknown fields, wrong types, non-finite numbers and out-of-range
values are rejected, never clamped.

```json
{"version":2,"type":"target","session":"op-1","seq":42,"target_mode":"position_norm","target":0.35,"enabled":true}
{"version":2,"type":"arm","session":"op-1","seq":43}
{"version":2,"type":"disarm","session":"op-1","seq":44}
{"version":2,"type":"set_fault_preset","session":"op-1","seq":45,"preset":"delay_300ms"}
```

| type | fields | effect |
| --- | --- | --- |
| `target` | `target_mode` = `"position_norm"`, `target` in [0, 1], `enabled` bool | Sent at 30–60 Hz. While `enabled`, the lab paddle angle slews (≤ 1.5 rad/s) toward `target × 1 rad`. `enabled:false`, or no target for 250 ms, means the angle holds (no motion requests). |
| `arm` | — | Asks QNX to re-arm: bumps `rearm_token`. The bridge refuses (ack `ok:false`) unless the link is live, `info_age_ms ≤ 80` and `abs(requested_duty) < 0.05`. The Pi supervisor checks the same things again. |
| `disarm` | — | Bumps `disarm_token`, and `guardian_rt` sends `DISARM` to the supervisor. |
| `set_fault_preset` | `preset`: `healthy`, `delay_20ms`, `delay_50ms`, `delay_70ms`, `delay_90ms`, `delay_100ms`, `delay_120ms`, `delay_200ms`, `delay_300ms`, `dropout` | Delays or drops the `GUR1` responses created from now on. Responses already queued keep their delay. |

### Operator session

- Only one operator session is active at a time. The first valid message
  claims it. Messages from any other session, or the same session from a
  second connection, get `error` ("operator session busy").
- A `seq` that is not higher than the last one accepted for that session is
  rejected. This is remembered after release, so old sessions can't be
  replayed. Unity makes a new session id at every launch.
- When the operator's connection closes, or it sends nothing for 2 s, the
  bridge clears the target **and sends a disarm**.
- Connecting or reconnecting never arms.

### Replies

```json
{"version":2,"type":"ack","for":"arm","seq":43,"ok":false,"reason":"requested duty not neutral (move probe out of the wall)"}
{"version":2,"type":"error","seq":null,"reason":"malformed JSON"}
```

## bridge -> Unity telemetry

```json
{"version":2,"type":"telemetry","source":"V1_COMPAT","session":"qnx-1639256371","seq":431,
 "position_norm":0.31,"position_source":"LAB_ECHO","target_norm":0.35,
 "contact_force_n":null,"lab_model_force":-0.52,
 "requested_duty":-0.065,"applied_duty":-0.056,"authority":0.86,"info_age_ms":104.0,
 "arm_state":"FADING","fault":"STALE_INFO","supervisor_down":false,"link_age_ms":3.1,
 "fault_preset":"delay_100ms","operator_session":"op-1"}
```

| field | meaning |
| --- | --- |
| `source` | `V1_COMPAT`: a `GUQ1` from `guardian_rt` arrived within the last 250 ms. `DISCONNECTED`: v1 mode with no live Pi; every backend field is `null`. `OFFLINE_MOCK`: started with `--mode mock`; the data comes from the TypeScript simulator, **not QNX**. `QNX_LIVE_PHYSICAL`: a fresh passive Pico report (flag `0x4`). `QNX_LIVE_SIM` is reserved. v1 mode **never** falls back to mock. |
| `session`, `seq` | `guardian_rt` session (`qnx-<id>` or `mock-<id>`) and the `GUQ1` sequence number. |
| `position_norm` | Paddle angle reported in `GUQ1`, divided by 1 rad. With `position_source: "LAB_ECHO"` (flag `0x1`), this is the lab angle echoed back by the Pi, so it lags by the injected delay. With flag `0x4`, the bridge maps measured Pico travel to probe depth as `1 - travel`, with neutral at 0.5. Missing sensor samples produce null. |
| `target_norm` | The operator target the bridge accepted (`null` when not enabled). |
| `contact_force_n` | Measured contact force in newtons. There is no load cell, so this is **always `null`** in v1. Never substitute it with duty. |
| `lab_model_force` | The bridge's own spring-damper force in v1 model units (not newtons). This is what `GUR1.contact_force` carries. |
| `requested_duty`, `applied_duty`, `authority`, `info_age_ms`, `arm_state`, `fault`, `supervisor_down` | Copied from the latest `GUQ1` as reported by QNX. `info_age_ms` is `null` before the first response. Arm states are v1's `ARMED`, `FADING` and `DISARMED`. Unknown wire values decode as `DISARMED` / `UNKNOWN`. |
| `link_age_ms` | Bridge time since the last `GUQ1`. |
| `fault_preset`, `operator_session` | Bridge state. |

## v1 UDP (unchanged)

See `qnx/PROTOCOL.md` and `qnx/include/guardian_udp.h`. The bridge binds UDP
47470 (`--udp-bind`, default `0.0.0.0` like the v1 lab), answers each in-order
`GUQ1` with the newest due `GUR1`, echoes `generated_at_ns` untouched, and drops
out-of-order, repeated and retired-session reports without answering them
(port of v1 `classifyPiReport`). Malformed datagrams are counted and ignored.

## Golden fixtures

- `bridge/test/fixtures/v1-wire.json`: `GUQ1`/`GUR1` bytes generated by
  `bridge/tools/gen_v1_fixtures.c` from the unchanged C header.
- `bridge/test/fixtures/envelopes.json`: valid envelopes, plus invalid ones with
  the exact rejection reason for each.
