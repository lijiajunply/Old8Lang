#!/bin/bash
# P0 基线复现：对 artifacts/p0 下每个 .old8 依次跑 -f / -il / -vm
cd "$(dirname "$0")/../../../.." || exit 1
APP=Old8Lang.App/bin/Debug/net10.0/Old8Lang.App
DIR=changes/2026-12-07-Todo确定性缺口修复方案/artifacts/p0
LOG=$DIR/baseline-run.log
: > "$LOG"
for f in "$DIR"/t*.old8; do
  name=$(basename "$f")
  for mode in f il vm; do
    echo "===== $name [$mode] =====" >> "$LOG"
    timeout 60 "$APP" -$mode "$f" >> "$LOG" 2>&1
    echo "[exit=$?]" >> "$LOG"
  done
done
echo DONE >> "$LOG"
