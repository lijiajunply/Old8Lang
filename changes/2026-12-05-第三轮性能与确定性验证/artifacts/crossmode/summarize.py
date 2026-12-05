#!/usr/bin/env python3
"""汇总三轮 cross_mode_*.json，校验口径并输出三端 Median 参考表。"""
import glob
import json
import statistics
import sys
from pathlib import Path


def load(path):
    with open(path, encoding="utf-8-sig") as fh:
        return json.load(fh)


def metric_key(m):
    return f"{m['Backend']}.{m['Phase']}"


def main(artifacts_dir):
    base = Path(artifacts_dir)
    files = sorted(glob.glob(str(base / "cross_mode_*.json")))
    if len(files) != 3:
        sys.exit(f"需要 3 个文件，实际 {len(files)}: {files}")

    reports = [load(p) for p in files]
    labels = [r["Label"] for r in reports]
    print(f"文件: {[Path(p).name for p in files]}")
    print(f"标签: {labels}")
    for r in reports:
        env = r["Environment"]
        print(
            f"- {r['Label']}: commit={env['GitCommit'][:12]} status={env['GitStatusShort']!r} "
            f"config={env['Configuration']} warmup={r['WarmupIterations']} "
            f"measure={r['MeasureIterations']} failedMetrics={r.get('FailedMetricCount', 'n/a')}"
        )

    scenarios = {}
    for r in reports:
        for sc in r["Scenarios"]:
            key = sc["Name"]
            scenarios.setdefault(key, {})[r["Label"]] = sc

    print("\n| Scenario | Backend.Phase | r1 Median ms | r2 Median ms | r3 Median ms | median-of-medians ms | r1 Alloc B | Supported r1/r2/r3 |")
    print("|---|---|---:|---:|---:|---:|---:|---|")

    failures = []
    for name in sorted(scenarios):
        per_label = scenarios[name]
        phase_keys = []
        for sc in per_label.values():
            for m in sc["CompilePhases"] + sc["ExecutePhases"]:
                k = metric_key(m)
                if k not in phase_keys:
                    phase_keys.append(k)
        for k in phase_keys:
            row = []
            alloc = "-"
            supported = []
            for label in labels:
                sc = per_label.get(label)
                found = None
                if sc:
                    for m in sc["CompilePhases"] + sc["ExecutePhases"]:
                        if metric_key(m) == k:
                            found = m
                            break
                if not found:
                    row.append("MISSING")
                    supported.append("MISSING")
                    failures.append(f"{name}/{k}/{label} 缺记录")
                elif not found["Supported"]:
                    row.append("UNSUPPORTED")
                    supported.append("no")
                    failures.append(
                        f"{name}/{k}/{label} 不支持: {found.get('ErrorMessage')}"
                    )
                else:
                    row.append(f"{found['MedianMs']:.3f}")
                    supported.append("yes")
                    if label == labels[0]:
                        alloc = f"{found['MedianAllocatedBytes']:,.0f}"
                    if found["SampleCount"] != reports[0]["MeasureIterations"]:
                        failures.append(
                            f"{name}/{k}/{label} SampleCount={found['SampleCount']}"
                        )
            numeric = [float(v) for v in row if v not in ("MISSING", "UNSUPPORTED")]
            combined = f"{statistics.median(numeric):.3f}" if len(numeric) == 3 else "-"
            print(
                f"| {name} | {k} | " + " | ".join(str(v) for v in row)
                + f" | {combined} | {alloc} | {'/'.join(supported)} |"
            )

    if failures:
        print("\n校验失败项:")
        for f in failures:
            print(f"- {f}")
        sys.exit(1)
    print("\n全部记录 Supported、SampleCount 与 MeasureIterations 一致。")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
