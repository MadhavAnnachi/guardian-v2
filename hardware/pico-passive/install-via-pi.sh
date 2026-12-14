#!/bin/sh
# Run on the Linux laptop with all other serial readers stopped.
set -eu
cd "$(dirname "$0")"
python3 - <<'PY' | ssh -o StrictHostKeyChecking=yes qnxuser@192.168.86.79 'sh -s'
import pathlib, shlex
source = pathlib.Path("main.py").read_bytes()
compile(source, "main.py", "exec")
program = f"""import os, hashlib, binascii
data = {source!r}
files = os.listdir()
if 'main.py' in files and open('main.py','rb').read() != data:
    old = open('main.py','rb').read()
    if binascii.hexlify(hashlib.sha256(old).digest()) == b'2909afa9d420ea6365b381327df7ddf8b9adf9a0a07be6fe24edd6aa74a2f246':
        backup = 'guardian-passive.bak'
    elif b'INA219' in old:
        backup = 'ina219-old.bak'
    else:
        raise RuntimeError('Unexpected main.py; stopped')
    if backup in files:
        raise RuntimeError('Existing backup; stopped')
    if 'guardian.tmp' in files:
        raise RuntimeError('Temporary file exists; stopped')
    with open('guardian.tmp','wb') as f:
        f.write(data)
    if open('guardian.tmp','rb').read() != data:
        raise RuntimeError('Verification failed')
    os.rename('main.py',backup)
    try:
        os.rename('guardian.tmp','main.py')
    except:
        os.rename(backup,'main.py')
        raise
if 'main.py' not in os.listdir() or open('main.py','rb').read() != data:
    raise RuntimeError('No verified main.py')
print('Guardian installed')
exec(data.decode())
"""
print(r"""set -e
exec 3<> /dev/serusb1
stty raw -echo <&3
printf '\003\003' >&3
sleep 1
printf '\001' >&3
sleep 1
printf '%s' """ + shlex.quote(program) + r""" >&3
printf '\004' >&3
sleep 2
head -n 14 <&3""")
PY
