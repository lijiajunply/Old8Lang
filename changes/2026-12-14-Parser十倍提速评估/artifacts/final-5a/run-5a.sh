#!/bin/bash
set -u

ROOT="/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang"
BASE="/private/tmp/o8-parser-baseline-670bab13"
TMP="/private/tmp/o8-5a"
OUT="$ROOT/changes/2026-12-14-Parser十倍提速评估/artifacts/final-5a"

mkdir -p "$OUT"
{
  echo "date: $(date -Iseconds)"
  echo "candidate_tree: $ROOT"
  echo "baseline_tree: $BASE"
  echo "baseline_git: $(git -C "$BASE" rev-parse HEAD)"
  echo "candidate_git: $(git -C "$ROOT" rev-parse HEAD) (dirty working tree)"
  uname -a
  dotnet --version
  sysctl -n machdep.cpu.brand_string
} > "$OUT/environment.txt" 2>&1

echo "run,version,order_in_run,group,exit,start_epoch,end_epoch,seconds,rows,na_count,issues" > "$OUT/manifest.csv"

BENCH_GROUPS=(CorpusBatch Hotspot LargeValid)

expected_rows() {
  case "$1" in
    CorpusBatch) echo 3 ;;
    Hotspot) echo 24 ;;
    LargeValid) echo 3 ;;
  esac
}

run_one() {
  local run=$1 version=$2 tree=$3 order=$4 group=$5
  local dir="$OUT/$run/$version"
  mkdir -p "$dir"
  local tmpa="$TMP/artifacts/$run-$version-$group"
  rm -rf "$tmpa"
  local start
  start=$(date +%s)
  (
    cd "$tree" || exit 90
    dotnet run -c Release --no-build --project "$tree/Old8Lang.Benchmarks" -- \
      --filter "*Parser${group}Benchmark*" -a "$tmpa"
  ) > "$dir/$group.console.log" 2>&1
  local rc=$?
  cp "$tmpa"/results/*-report.csv "$dir"/ 2>/dev/null || true
  cp "$tmpa"/results/*-report-github.md "$dir"/ 2>/dev/null || true
  cp "$tmpa"/*.log "$dir/$group.bdn.log" 2>/dev/null || true
  local end
  end=$(date +%s)
  local md rows=0 na=0 issues=0
  md=$(ls "$tmpa"/results/*-report-github.md 2>/dev/null | head -1)
  if [ -n "$md" ]; then
    rows=$(awk '/^\|/ && !/^\| Method/ && !/^\| *-/' "$md" | wc -l | tr -d ' ')
    na=$(grep -c ' NA ' "$md" || true)
    issues=$(grep -c 'Benchmarks with issues' "$md" || true)
  fi
  local expected
  expected=$(expected_rows "$group")
  echo "$run,$version,$order,$group,$rc,$start,$end,$((end-start)),$rows,$na,$issues" >> "$OUT/manifest.csv"
  echo "[$(date +%H:%M:%S)] $run $version $group rc=$rc rows=$rows na=$na issues=$issues secs=$((end-start))"
  if [ "$rc" -ne 0 ] || [ "$rows" -ne "$expected" ] || [ "$na" -ne 0 ] || [ "$issues" -ne 0 ]; then
    echo "ABORT: $run $version $group unexpected result (rc=$rc rows=$rows expected=$expected na=$na issues=$issues)"
    exit 2
  fi
}

for run in run1 run2 run3; do
  if [ "$run" = "run2" ]; then
    order="candidate baseline"
  else
    order="baseline candidate"
  fi
  idx=0
  for version in $order; do
    idx=$((idx + 1))
    if [ "$version" = "baseline" ]; then
      tree="$BASE"
    else
      tree="$ROOT"
    fi
    for g in "${BENCH_GROUPS[@]}"; do
      run_one "$run" "$version" "$tree" "$idx" "$g"
    done
  done
done

echo "DONE,$(date -Iseconds)" >> "$OUT/manifest.csv"
echo "ALL RUNS DONE"
