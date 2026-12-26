#!/usr/bin/env python3
"""按执行证据维护 known-defects.json 的 conformanceEntries。

缺陷归属由人在用例中用 KnownDefect("CMD-001", ...) 声明；本工具只把该用例实际的失败表现
（阶段、断言、原因片段）写成登记条目，免去手工抄写。没有声明归属的失败不会被登记。

  python3 tests/Tools/known_defects.py <证据目录或文件>          列出需要新增、更新或移除的条目
  python3 tests/Tools/known_defects.py <证据目录或文件> --write  写入

已有条目的失败表现变化时须先确认原因，再加 --accept-changes 写入。
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

import conformance_report
import scenario_coverage

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REGISTRY = Path(__file__).resolve().parents[1] / "Catalog" / "known-defects.json"
# 原因中随运行变化的部分：生成名、线程编号、崩溃退出码（134 或 139）、时间、终端颜色和临时路径。片段在它们之前截断。
VOLATILE = re.compile(r"__\w*\d|\(Code=EXIT_|Id: \d|Thread#\d|\d{4}-\d\d-\d\d|\x1b|/private/|/tmp/|/var/|[A-Z]:\\|\r|\n")
MAX_FRAGMENT = 160


def fragment(reason: str) -> str:
    match = VOLATILE.search(reason)
    return reason[:min(MAX_FRAGMENT, match.start() if match else len(reason))].strip()


def to_entry(row: dict) -> dict:
    """一条 KnownFailure 证据对应的登记条目；包含全部失败断言的原因。"""
    failed = [a for a in row["assertions"] if a["status"] == "Failed"]
    texts = [text for a in failed if len(text := fragment(a.get("detail") or "")) >= 8]
    if not texts:
        raise ValueError(f"失败原因中没有稳定片段: {row['caseId']} [{row['mode']}]")
    return {
        "defectId": row["knownDefectLink"], "caseId": row["caseId"], "mode": row["mode"],
        "stage": row["actualStage"], "assertionId": failed[0]["assertionId"], "failureContains": texts,
    }


def plan(rows: list[dict], entries: list[dict]) -> tuple[list[dict], list[dict], list[dict]]:
    """返回 (新增, 表现变化, 已通过或不再声明缺陷)。证据中没有的用例保持原样。"""
    registered = {(e["caseId"], e["mode"]): e for e in entries}
    added, changed, stale = [], [], []
    for row in rows:
        key = (row.get("caseId"), row.get("mode"))
        old = registered.get(key)
        if row.get("modeOutcome") != "KnownFailure":
            if old:
                stale.append(old)
        elif old is None:
            added.append(to_entry(row))
        elif old["defectId"] != row.get("knownDefectLink") or not conformance_report.match_conformance_defect(row, [old]):
            changed.append(to_entry(row))
    return added, changed, stale


def main() -> int:
    parser = argparse.ArgumentParser(description="按执行证据维护已知缺陷登记")
    parser.add_argument("evidence", type=Path)
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--accept-changes", action="store_true", help="接受已有条目的失败表现变化")
    args = parser.parse_args()

    rows, errors = conformance_report.load_evidence(args.evidence)
    if errors or not rows:
        print("\n".join(errors) or "没有证据", file=sys.stderr)
        return 1
    document = json.loads(REGISTRY.read_text(encoding="utf-8"))
    entries = document["conformanceEntries"]
    added, changed, stale = plan(rows, entries)
    for label, items in (("新增", added), ("表现变化", changed), ("移除", stale)):
        for item in items:
            print(f"{label} {item['defectId']} {item['caseId']} [{item['mode']}] {item['stage']}: {item['failureContains'][0]}")
    if changed and not args.accept_changes:
        print("已有条目的失败表现发生变化，确认原因后加 --accept-changes。", file=sys.stderr)
        return 1
    if args.write and (added or changed or stale):
        replaced = {(e["caseId"], e["mode"]) for e in (*changed, *stale)}
        kept = [e for e in entries if (e["caseId"], e["mode"]) not in replaced]
        document["conformanceEntries"] = sorted(
            [*kept, *added, *changed], key=lambda e: (e["defectId"], e["caseId"], e["mode"]))
        scenario_coverage.atomic_write(REGISTRY, json.dumps(document, ensure_ascii=False, indent=2) + "\n")
    print(f"新增 {len(added)}，变化 {len(changed)}，移除 {len(stale)}" + ("，已写入" if args.write else "，未写入"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
