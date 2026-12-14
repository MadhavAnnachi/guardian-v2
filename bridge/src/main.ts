import os from "node:os";
import { isIPv4 } from "node:net";

import { Bridge, DEFAULT_OPTIONS, type BridgeMode, type BridgeOptions } from "./bridge.ts";

const USAGE = `guardian-v2 bridge

  npm start -- [--mode v1|mock] [--bind IP] [--ws-port 47471]
               [--motor-pi IP --motor-quest IP]
               [--udp-bind 0.0.0.0] [--udp-port 47470] [--telemetry-hz 30]

  --mode v1    (default) act as the v1 lab for guardian_rt --lab <laptop-ip>
               telemetry is V1_COMPAT while GUQ1 arrives, DISCONNECTED otherwise
               (never falls back to mock)
  --mode mock  OFFLINE_MOCK simulator, no QNX involved, labeled as such
  --bind IP    WebSocket bind address (default 127.0.0.1 = Desktop only).
               For Quest, pass this laptop's Wi-Fi/hotspot LAN IP.
`;

function parseArgs(argv: string[]): Partial<BridgeOptions> {
  const o: Partial<BridgeOptions> = {};
  const num = (v: string | undefined, name: string): number => {
    const n = Number(v);
    if (!Number.isInteger(n) || n < 0 || n > 65535) throw new Error(`${name} needs an integer`);
    return n;
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    const v = argv[i + 1];
    switch (a) {
      case "--mode":
        if (v !== "v1" && v !== "mock") throw new Error("--mode must be v1 or mock");
        o.mode = v as BridgeMode;
        i++;
        break;
      case "--bind":
        if (!v) throw new Error("--bind needs an IP");
        o.wsHost = v;
        i++;
        break;
      case "--motor-pi":
      case "--motor-quest":
        if (!v || !isIPv4(v)) throw new Error(`${a} needs an IPv4 address`);
        if (a === "--motor-pi") o.motorPi = v;
        else o.motorQuest = v;
        i++;
        break;
      case "--ws-port":
        o.wsPort = num(v, a);
        i++;
        break;
      case "--udp-bind":
        if (!v) throw new Error("--udp-bind needs an IP");
        o.udpHost = v;
        i++;
        break;
      case "--udp-port":
        o.udpPort = num(v, a);
        i++;
        break;
      case "--telemetry-hz": {
        const hz = num(v, a);
        if (hz < 1 || hz > 60) throw new Error("--telemetry-hz must be 1..60");
        o.telemetryHz = hz;
        i++;
        break;
      }
      case "-h":
      case "--help":
        console.log(USAGE);
        process.exit(0);
      default:
        throw new Error(`unknown argument ${a}`);
    }
  }
  if (Boolean(o.motorPi) !== Boolean(o.motorQuest) || (o.motorPi && o.mode === "mock")) {
    throw new Error("motor mode needs both peer addresses and v1 UDP mode");
  }
  return o;
}

let opts: Partial<BridgeOptions>;
try {
  opts = parseArgs(process.argv.slice(2));
} catch (e) {
  console.error(`${(e as Error).message}\n\n${USAGE}`);
  process.exit(2);
}

const ips = Object.entries(os.networkInterfaces())
  .flatMap(([name, list]) => (list ?? []).filter((i) => i.family === "IPv4").map((i) => `${name}=${i.address}`))
  .join("  ");
console.log(`[bridge] IPv4 interfaces: ${ips}`);

const bridge = new Bridge({ ...DEFAULT_OPTIONS, ...opts });
bridge.start().catch((e: Error) => {
  console.error(`[bridge] failed to start: ${e.message}`);
  process.exit(1);
});
const shutdown = () => void bridge.stop().then(() => process.exit(0));
process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);
