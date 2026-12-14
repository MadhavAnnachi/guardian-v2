#!/bin/sh
# Send a single RAM-only command via MicroPython raw REPL.
set -eu
cd "$(dirname "$0")"
python3 - <<'PY' | ssh -o StrictHostKeyChecking=yes qnxuser@192.168.86.79 'sh -s'
import pathlib, shlex
code = pathlib.Path('check-pot.py').read_text()
compile(code, 'check-pot.py', 'exec')
# A truncated transfer cannot execute the jog.
payload = 'exec(' + repr(code) + ')'
print(r"""set -e
exec 3<> /dev/serusb1
stty raw -echo <&3
printf '\003\003' >&3
sleep 1
printf '\001' >&3
sleep 1
cat <&3 &
reader=$!
trap 'kill "$reader" 2>/dev/null || :' EXIT
""")
for i in range(0, len(payload), 200):
    print("printf '%s' " + shlex.quote(payload[i:i+200]) + " >&3")
print(r"""printf '\004' >&3
sleep 8
printf '\002' >&3
sleep 1""")
PY
