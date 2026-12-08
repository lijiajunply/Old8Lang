#!/usr/bin/env python3
"""比较两份三端对照 JSON 报告的 HotExecute 中位耗时与分配。

用法: compare_reports.py <off.json> <on.json> <output.md> [--phase HotExecute]
off = 对照报告（O8L_SEQ_PLAN=0 构建或 HEAD 基线），on = 候选（融合开启或交付构建）。
正值表示 on 相对 off 的改善百分比。
"""
import json
import sys
from collections import defaultdict

PHASE_DEFAULT = "HotExecute"


def load(path):
    with open(path, encoding="utf-8-sig") as handle:
        return json.load(handle)


def index(report, phase):
    metrics = {}
    for scenario in report["Scenarios"]:
        for item in scenario.get("ExecutePhases", []):
            if item.get("Phase") != phase:
                continue
            metrics[(scenario["Name"], item["Backend"])] = item
    return metrics


def pct(new, old):
    if old == 0:
        return None
    return (old - new) / old * 100.0


def fmt(value):
    if value is None:
        return "n/a"
    return f"{value:+.1f}%"


def main():
    off_path, on_path, out_path = sys.argv[1:4]
    phase = PHASE_DEFAULT
    if "--phase" in sys.argv:
        phase = sys.argv[sys.argv.index("--phase") + 1]

    off = index(load(off_path), phase)
    on = index(load(on_path), phase)

    rows = []
    for key in sorted(off):
        if key not in on:
            continue
        a, b = off[key], on[key]
        if not (a.get("Supported") and b.get("Supported")):
            continue
        scenario, backend = key
        time_pct = pct(b["MedianMs"], a["MedianMs"])
        alloc_pct = pct(b["MedianAllocatedBytes"], a["MedianAllocatedBytes"])
        rows.append({
            "scenario": scenario,
            "backend": backend,
            "off_ms": a["MedianMs"],
            "on_ms": b["MedianMs"],
            "time_pct": time_pct,
            "off_alloc": a["MedianAllocatedBytes"],
            "on_alloc": b["MedianAllocatedBytes"],
            "alloc_pct": alloc_pct,
        })

    lines = [
        f"# HotExecute A/B 对比（{phase}）",
        "",
        f"- 对照(off): `{off_path}`",
        f"- 候选(on): `{on_path}`",
        "- 改善 = (off - on) / off × 100%，正值表示候选更快/更省。",
        "",
        "| Scenario | Backend | off ms | on ms | Δtime | off B | on B | Δalloc |",
        "|---|---|---:|---:|---:|---:|---:|---:|",
    ]
    for row in rows:
        lines.append(
            f"| {row['scenario']} | {row['backend']} | {row['off_ms']:.4f} | {row['on_ms']:.4f} "
            f"| {fmt(row['time_pct'])} | {row['off_alloc']:.0f} | {row['on_alloc']:.0f} "
            f"| {fmt(row['alloc_pct'])} |"
        )

    groups = defaultdict(list)
    for row in rows:
        shape = row["scenario"].rsplit("_", 1)[0]
        groups[shape].append(row)

    lines += ["", "## 形状汇总（三后端 × 五规模）", "",
              "| Shape | metrics | ≥15% (time or alloc) | median Δtime | median Δalloc |", "|---|---:|---:|---:|---:|"]
    import statistics
    for shape in sorted(groups):
        items = groups[shape]
        passed = sum(
            1 for r in items
            if (r["time_pct"] is not None and r["time_pct"] >= 15)
            or (r["alloc_pct"] is not None and r["alloc_pct"] >= 15)
        )
        times = [r["time_pct"] for r in items if r["time_pct"] is not None]
        allocs = [r["alloc_pct"] for r in items if r["alloc_pct"] is not None]
        lines.append(
            f"| {shape} | {len(items)} | {passed} | {fmt(statistics.median(times) if times else None)} "
            f"| {fmt(statistics.median(allocs) if allocs else None)} |"
        )

    with open(out_path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print("\n".join(lines[-12:]))


if __name__ == "__main__":
    main()
