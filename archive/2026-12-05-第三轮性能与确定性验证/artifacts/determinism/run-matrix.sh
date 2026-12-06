#!/bin/bash
# B1 独立进程矩阵运行器：每个进程运行一个 .old8 脚本，带外部超时。
# 用法：run-matrix.sh <script.old8> <runs> [timeout-sec] [out-dir]
set -u
SCRIPT="$1"
RUNS="${2:-20}"
TIMEOUT_SEC="${3:-120}"
OUT_DIR="${4:-$(dirname "$0")/results}"
APP="Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll"
BASE="$(cd "$(dirname "$0")/../../../.." && pwd)"
NAME="$(basename "$SCRIPT" .old8)"
mkdir -p "$OUT_DIR"
fail=0
for i in $(seq 1 "$RUNS"); do
    LOG="$OUT_DIR/${NAME}-$(printf '%03d' "$i").log"
    START=$(date +%s%N)
    timeout "$TIMEOUT_SEC" dotnet "$BASE/$APP" -vm "$SCRIPT" >"$LOG" 2>&1
    RC=$?
    END=$(date +%s%N)
    MS=$(( (END - START) / 1000000 ))
    if [ "$RC" -ne 0 ]; then
        fail=$((fail + 1))
        echo "RUN $i FAIL rc=$RC ${MS}ms $LOG"
    else
        echo "RUN $i PASS ${MS}ms $(tail -n 1 "$LOG")"
    fi
done
echo "SUMMARY script=$NAME runs=$RUNS failed=$fail"
[ "$fail" -eq 0 ]
