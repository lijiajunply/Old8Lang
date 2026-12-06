#!/usr/bin/env python3
"""Interleaved end-to-end CLI startup benchmark: current vs Frozen-parent baseline."""
import argparse
import json
import random
import statistics
import subprocess
import time


def run_once(dotnet, target, script):
    if target["kind"] == "minimal":
        cmd = [dotnet, target["dll"]]
    else:
        cmd = [dotnet, target["dll"], target["mode"], script]
    start = time.perf_counter()
    subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=True)
    return (time.perf_counter() - start) * 1000.0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--current", required=True)
    parser.add_argument("--baseline", required=True)
    parser.add_argument("--minimal", required=True)
    parser.add_argument("--script", required=True)
    parser.add_argument("--runs", type=int, default=21)
    parser.add_argument("--out", required=True)
    args = parser.parse_args()

    targets = [{"name": "minimal", "kind": "minimal", "dll": args.minimal}]
    for prefix, dll in (("baseline", args.baseline), ("current", args.current)):
        for mode in ("-f", "-il", "-vm"):
            targets.append({"name": f"{prefix}{mode}", "kind": "cli", "dll": dll, "mode": mode})

    dotnet = "dotnet"
    for target in targets:
        run_once(dotnet, target, args.script)

    samples = {t["name"]: [] for t in targets}
    rng = random.Random(20261205)
    for _ in range(args.runs):
        order = targets[:]
        rng.shuffle(order)
        for target in order:
            samples[target["name"]].append(run_once(dotnet, target, args.script))

    summary = {}
    for name, values in samples.items():
        summary[name] = {
            "n": len(values),
            "medianMs": statistics.median(values),
            "meanMs": statistics.mean(values),
            "minMs": min(values),
            "maxMs": max(values),
        }
    for mode in ("-f", "-il", "-vm"):
        pairs = [c - b for c, b in zip(samples[f"current{mode}"], samples[f"baseline{mode}"])]
        summary[f"paired-median-delta{mode}Ms"] = statistics.median(pairs)
        summary[f"paired-mean-delta{mode}Ms"] = statistics.mean(pairs)

    with open(args.out, "w", encoding="utf-8") as handle:
        json.dump({"script": args.script, "runs": args.runs, "summary": summary, "samples": samples},
                  handle, indent=2)
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
