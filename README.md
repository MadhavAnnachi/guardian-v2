# Guardian v2

GuardianXR is a Unity operator console for a remote tissue-palpation bench
prototype, built for the QNX Global Hackathon. It runs on Meta Quest 3S and
desktop. The console shows probe position and depth, information age, available
authority, motor duty, and the current fault and arm state.

```text
GuardianXR ⇄ WebSocket (TCP 47471) ⇄ laptop bridge ⇄ GUQ1/GUR1 (UDP 47470) ⇄ QNX on Pi 4 ⇄ Pico
```

The console starts disarmed. QNX retains final actuator authority. The bridge
supports an explicitly labeled offline mock, a live QNX simulated plant, and
Pico bench modes. In powered bench mode QNX checks heartbeat freshness
independently of intentionally delayed command age. Authority falls over
80–250 ms of command age, reducing trajectory speed. A real heartbeat gap
still trips the 80 ms motor gate.

The network scenarios are **Nominal**, **+20**, **+50**, **+70**, **+90**,
**+100**, **+120**, **+200**, **+300 ms**, and **Dropout**. Added delay is
separate from the measured information age. After a latched stop, return to
Nominal and explicitly re-arm under fresh, neutral conditions.

## Run the offline preview

```sh
cd bridge
npm ci
npm run start:mock
```

In Unity 6000.7.0f1, open `unity/GuardianXR`, run **Guardian → Build
GuardianLab Scene** to refresh the scenario buttons, then open the generated
`GuardianLab` scene and press Play. See the runbook for Quest and live QNX
setup.

| Component | Documentation |
| --- | --- |
| Unity desktop, Quest build and demo | [Runbook](docs/runbook.md) |
| Palpation scene and phantom concept | [Demo scenario](docs/demo-scenario.md) |
| Laptop bridge | [WebSocket protocol](docs/bridge-protocol.md) |
| QNX and Pico | [QNX target](qnx/README.md), [wire protocol](qnx/PROTOCOL.md), [hardware bring-up](hardware/BRINGUP.md) |
| Controller experiment | [ML study](docs/ml.md) |

## Host verification

```sh
make -C qnx test host
npm --prefix bridge test
npm --prefix bridge run typecheck
npm --prefix bridge run e2e:v1host
```

The host integration exercise and tracking benchmark use simulated contact.
PID remains the default controller.
