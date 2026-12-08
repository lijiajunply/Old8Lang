#!/usr/bin/env python3
"""P2/P3 性能实验运行器：同一 Release 构建内 A/B 对比，输出原始耗时与统计。"""
import json
import platform
import statistics
import subprocess
import sys
import time

DLL = "Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll"
WARMUP = 1
ROUNDS = 5


def run_once(path):
    start = time.perf_counter()
    proc = subprocess.run(
        ["dotnet", DLL, "-f", path],
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        check=False,
    )
    elapsed = time.perf_counter() - start
    if proc.returncode != 0:
        raise SystemExit(f"{path} failed rc={proc.returncode}\n{proc.stdout}")
    return elapsed, proc.stdout.strip().splitlines()[-1] if proc.stdout.strip() else ""


def bench(path):
    for _ in range(WARMUP):
        run_once(path)
    samples = []
    last_output = ""
    for _ in range(ROUNDS):
        elapsed, last_output = run_once(path)
        samples.append(elapsed)
    return {
        "file": path,
        "output": last_output,
        "samples_s": [round(s, 4) for s in samples],
        "min_s": round(min(samples), 4),
        "median_s": round(statistics.median(samples), 4),
        "mean_s": round(statistics.mean(samples), 4),
        "max_s": round(max(samples), 4),
    }


def main(paths):
    results = [bench(p) for p in paths]
    report = {
        "when": time.strftime("%Y-%m-%d %H:%M:%S"),
        "host": platform.platform(),
        "machine": platform.machine(),
        "dotnet": subprocess.run(["dotnet", "--version"], capture_output=True, text=True).stdout.strip(),
        "warmup": WARMUP,
        "rounds": ROUNDS,
        "results": results,
    }
    print(json.dumps(report, ensure_ascii=False, indent=2))
    base = results[0]
    for other in results[1:]:
        speedup = other["median_s"] / base["median_s"] if base["median_s"] else 0
        print(
            f"{other['file']} vs {base['file']}: median {other['median_s']}s / {base['median_s']}s = {speedup:.3f}x",
            file=sys.stderr,
        )


if __name__ == "__main__":
    main(sys.argv[1:])
