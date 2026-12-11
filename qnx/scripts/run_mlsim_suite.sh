#!/bin/sh
# Guardian v2 learned-residual evidence suite. Runs on the QNX 8.0 Pi
# (bin/pi, `on -p` priorities) or on a Linux host (bin/, host IPC).
#
#   QNX Pi:  make pi && sh scripts/run_mlsim_suite.sh
#   Linux:   make host && BIN=bin sh scripts/run_mlsim_suite.sh
#
# Starts the UNCHANGED guardian_supervisor, then runs guardian_mlsim
# (simulated plant, PID vs PID+ML, delay / dropout / ML-fault / CPU load).
# Writes logs/mlsim-<stamp>/summary.jsonl. Plant results are simulation;
# timing is measured on the machine that runs this script.
HERE=$(cd "$(dirname "$0")/.." && pwd)
if [ -z "$BIN" ]; then
  if [ "$(uname)" = QNX ]; then BIN=$HERE/bin/pi; else BIN=$HERE/bin; fi
fi
SECS=${SECS:-10}
SEED=${SEED:-7}
SUP_PRIO=${SUP_PRIO:-20}
RT_PRIO=${RT_PRIO:-15}
STAMP=$(date +%Y%m%d-%H%M%S)
OUT=${OUT:-$HERE/../logs/mlsim-$STAMP}
mkdir -p "$OUT"
for b in guardian_supervisor guardian_mlsim test_ml; do
  [ -x "$BIN/$b" ] || { echo "missing $BIN/$b (make pi / make host)" >&2; exit 2; }
done

if [ "$(uname)" = QNX ]; then PRIO_SUP="on -p $SUP_PRIO"; PRIO_RT="on -p $RT_PRIO"; else PRIO_SUP=""; PRIO_RT=""; fi

echo "== parity test" | tee "$OUT/parity.txt"
"$BIN/test_ml" >>"$OUT/parity.txt" 2>&1; PAR=$?
cat "$OUT/parity.txt"
[ $PAR -eq 0 ] || { echo "parity test FAILED; not running suite" >&2; exit 1; }

rm -f /tmp/guardian_supervisor.sock
$PRIO_SUP "$BIN/guardian_supervisor" 2>"$OUT/supervisor.log" &
SUP=$!
trap 'kill $SUP 2>/dev/null; wait $SUP 2>/dev/null' EXIT
sleep 1
kill -0 $SUP 2>/dev/null || { echo "supervisor failed to start" >&2; cat "$OUT/supervisor.log" >&2; exit 1; }

run() { # name args...
  name=$1; shift
  echo "== $name: $*"
  $PRIO_RT "$BIN/guardian_mlsim" --seconds "$SECS" --seed "$SEED" --csv "$OUT/$name.csv" "$@" \
    2>"$OUT/$name.err" | grep '^SUMMARY ' | sed "s/^SUMMARY {/{\"run\":\"$name\",/" | tee -a "$OUT/summary.jsonl"
}

for d in 0 100 200; do
  run "pid_delay${d}" --mode pid --delay-ms $d
  run "ml_delay${d}"  --mode ml  --delay-ms $d
done
run ml_delay300        --mode ml --delay-ms 300
run ml_dropout         --mode ml --dropout-at 4
run ml_fault_nan       --mode ml --ml-fault-at 4
run ml_load4           --mode ml --load-threads 4
run pid_load4          --mode pid --load-threads 4
echo "results: $OUT"
