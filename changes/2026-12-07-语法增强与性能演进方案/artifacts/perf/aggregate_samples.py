#!/usr/bin/env python3
"""聚合多独立进程样本：每进程取场景中位数，再跨进程取中位数与极差。

用法: aggregate_samples.py <samples_dir> <output.md>
目录内 JSON 文件名需包含 "-on-" 或 "-off-"。
"""
import glob
import json
import os
import statistics
import sys
from collections import defaultdict


def Main():
    samples_dir, out_path = sys.argv[1:3]
    buckets = defaultdict(lambda: {"on": [], "off": []})
    files = sorted(glob.glob(os.path.join(samples_dir, "**", "*.json"), recursive=True))
    for path in files:
        state = "on" if "-on-" in os.path.basename(os.path.dirname(path)) else "off"
        with open(path, encoding="utf-8-sig") as handle:
            report = json.load(handle)
        for scenario in report["Scenarios"]:
            for item in scenario["ExecutePhases"]:
                if item["Phase"] != "HotExecute" or not item.get("Supported"):
                    continue
                key = (scenario["Name"], item["Backend"])
                buckets[key][state].append((item["MedianMs"], item["MedianAllocatedBytes"]))

    lines = [
        "# 多进程样本聚合（每进程 1 预热 + 5 轮，中位数再跨进程聚合）",
        "",
        f"- 文件数: {len(files)}",
        "- Δ 为 on 相对 off 的改善百分比（正=融合更快/更省）；误差覆盖收益则不启用。",
        "",
        "| Scenario | Backend | n(on/off) | time off | time on | Δtime | alloc off | alloc on | Δalloc |",
        "|---|---|---:|---:|---:|---:|---:|---:|---:|",
    ]
    rows = []
    for key in sorted(buckets):
        entry = buckets[key]
        if not entry["on"] or not entry["off"]:
            continue
        def med(pairs, idx):
            return statistics.median(p[idx] for p in pairs)
        off_ms, on_ms = med(entry["off"], 0), med(entry["on"], 0)
        off_alloc, on_alloc = med(entry["off"], 1), med(entry["on"], 1)
        dt = (off_ms - on_ms) / off_ms * 100 if off_ms else None
        da = (off_alloc - on_alloc) / off_alloc * 100 if off_alloc else None
        row = (key[0], key[1], f'{len(entry["on"])}/{len(entry["off"])}', off_ms, on_ms, dt, off_alloc, on_alloc, da)
        rows.append(row)
        lines.append(
            f"| {key[0]} | {key[1]} | {row[2]} | {off_ms:.4f} | {on_ms:.4f} | "
            f"{'n/a' if dt is None else f'{dt:+.1f}%'} | {off_alloc:.0f} | {on_alloc:.0f} | "
            f"{'n/a' if da is None else f'{da:+.1f}%'} |"
        )

    with open(out_path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print("\n".join(lines[-10:]))


if __name__ == "__main__":
    Main()
