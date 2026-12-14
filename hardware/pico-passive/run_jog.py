"""Request one bounded motion at a time over the Pico USB serial connection."""
import json
import os
from select import select
import shlex
import subprocess
import sys
from time import monotonic, sleep

from calibrate import HERE, OUTPUT, limits


RELAY = r"""
set -e
exec 3<> /dev/serusb1
stty raw -echo <&3
cat <&3 &
reader=$!
cleanup() {
    printf '\003' >&3 || :
    sleep 1
    printf '\002' >&3 || :
    kill "$reader" 2>/dev/null || :
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM
printf 'GUARDIAN_SERIAL_READY\n'
printf '\003\003' >&3
sleep 1
printf '\001' >&3
cat >&3
"""


class RawRepl:
    def __init__(self, process):
        self.process = process
        self.buffer = bytearray()

    def read_until(self, marker, timeout=5):
        deadline = None if timeout is None else monotonic() + timeout
        while True:
            index = self.buffer.find(marker)
            if index != -1:
                end = index + len(marker)
                result = bytes(self.buffer[:index])
                del self.buffer[:end]
                return result

            remaining = None if deadline is None else max(0, deadline - monotonic())
            output = self.process.stdout.fileno()
            if not select([output], [], [], remaining)[0]:
                raise RuntimeError("Timed out waiting for the Pico serial response")
            chunk = os.read(output, 4096)
            if not chunk:
                raise RuntimeError("Pi serial connection closed")
            self.buffer.extend(chunk)

    def execute(self, source):
        command = source.encode()
        for offset in range(0, len(command), 128):
            self.process.stdin.write(command[offset:offset + 128])
            # Give USB serial time to consume chunks during the RAM upload.
            if len(command) > 128:
                sleep(0.01)
        self.process.stdin.write(b"\x04")
        acknowledgement = self.read_until(b"OK")
        if acknowledgement.strip():
            raise RuntimeError(f"Unexpected Pico response {acknowledgement!r}")
        output = self.read_until(b"\x04").decode(errors="replace").strip()
        error = self.read_until(b"\x04").decode(errors="replace").strip()
        self.read_until(b">")
        if error:
            raise RuntimeError(error)
        return output


def main():
    points = json.loads(OUTPUT.read_text())
    bounds = limits(points)
    endpoints = points["LOW"], points["HIGH"]
    code = (HERE / "jog.py").read_text()
    code = f"BOUNDS = {bounds!r}\nENDPOINTS = {endpoints!r}\n" + code
    compile(code, "jog.py", "exec")

    process = subprocess.Popen(
        ["ssh", "-T", "-o", "StrictHostKeyChecking=yes", "qnxuser@192.168.86.79",
         "sh -c " + shlex.quote(RELAY)],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, bufsize=0,
    )
    try:
        pico = RawRepl(process)
        pico.read_until(b"GUARDIAN_SERIAL_READY\n", timeout=None)
        pico.read_until(b"raw REPL; CTRL-B to exit")
        pico.read_until(b">")
        pico.execute("exec(" + repr(code) + ")\nstate = start_jog()")
        print("Sweeping. Press Ctrl+C to stop.", flush=True)
        while True:
            result = pico.execute("state, stop = jog_leg(*state)\nprint(stop)")
            print(f"Motor off and settled ADC {result}", flush=True)
    except KeyboardInterrupt:
        print("\nStopping sweep.", flush=True)
    finally:
        # EOF tells the relay to interrupt the Pico. Even if the link is gone,
        # the Pico has only one bounded leg in flight.
        process.stdin.close()
        try:
            process.wait(timeout=3)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
        process.stdout.close()


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError) as error:
        print(error, file=sys.stderr)
        raise SystemExit(1)
