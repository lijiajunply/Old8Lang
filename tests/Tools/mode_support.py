#!/usr/bin/env python3
"""核对 Docs/MODE_SUPPORT.md 的每一行都有用例支撑。

绑定登记在 tests/Catalog/mode-support-bindings.json，按“章节 → 行首单元格”索引。

  行与绑定一一对应          新增、改名或删除一行都须同步绑定
  绑定目标存在              清单编号、已登记的“编号:维度”、用例编号、缺陷编号，或 @ 开头的专项测试文件
  缺陷表与用例一致          用例登记的每个缺陷、每个待裁定问题都有一行；缺陷修复、用例清理后该行须删除
  支持状态有执行证据        标为 ✅ 或 ⚠️ 的模式，至少有一个绑定用例在该模式通过（提供证据时检查）

  python3 tests/Tools/mode_support.py [--inventory 文件] [--evidence 目录 --run-id 编号]
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

import conformance_report
import coverage_history
import scenario_coverage

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
DOC = "Docs/MODE_SUPPORT.md"
BINDINGS = "tests/Catalog/mode-support-bindings.json"
DEFECTS = "已登记缺陷"
SECTION = re.compile(r"\d+\. |" + DEFECTS)
CELL = re.compile(r"(?<!\\)\|")
DEFECT_ID = re.compile(r"CMD-\d+")
MODES = ("Interpreter", "Il", "Vm")


def table_rows(text: str) -> dict[tuple[str, str], list[str]]:
    """（章节, 首列）→ 其余单元格；跳过表头、分隔行和缺陷表的小标题。"""
    rows: dict[tuple[str, str], list[str]] = {}
    section = None
    for line in text.splitlines():
        if heading := re.match(r"(#+) (.+)", line):
            section = heading[2].strip() if len(heading[1]) == 3 and SECTION.match(heading[2]) else None
            continue
        if section is None or not line.startswith("|"):
            continue
        first, *rest = [cell.strip() for cell in CELL.split(line)[1:-1]]
        if first in ("特性", "场景") or not first.strip("-") or (section == DEFECTS and not any(rest[1:])):
            continue
        if (section, first) in rows:
            raise ValueError(f"重复的行: {section} / {first}")
        rows[section, first] = rest
    return rows


def check(rows: dict[tuple[str, str], list[str]], bindings: dict[str, dict[str, list[str]]], known: set[str],
          inventory: dict | None, evidence: list[dict] | None = None) -> list[str]:
    bound = {(section, name): targets for section, items in bindings.items() for name, targets in items.items()}
    errors = [f"未绑定用例: {section} / {name}" for section, name in rows if not bound.get((section, name))]
    errors += [f"绑定的行不存在: {section} / {name}" for section, name in bound if (section, name) not in rows]

    cases = (inventory or {}).get("cases", [])
    defects = {defect for case in cases for defect in case.get("defectIds") or []}
    open_cases = {case["caseId"] for case in cases if case.get("openQuestion")}
    targets_of = defaultdict(list)
    for case in cases:
        for target in (case["caseId"], *case.get("featureIds", []), *case.get("apiIds", []), *case.get("scenarioIds", []),
                       *(case.get("defectIds") or [])):
            targets_of[target].append(case["caseId"])
    for (section, name), targets in bound.items():
        for target in targets:
            if target.startswith("@"):
                exists = (REPO / target[1:]).is_file()
            elif inventory is None:
                exists = target in known or DEFECT_ID.match(target)
            else:
                # 清单条目可以暂时没有用例（计为缺口），场景、用例和缺陷必须真实存在。
                exists = target in targets_of or (target in known and ":" not in target)
            if not exists:
                errors.append(f"绑定目标不存在: {section} / {name} -> {target}")

    if inventory is not None:
        listed = {target for (section, _), targets in bound.items() if section == DEFECTS for target in targets}
        errors += [f"缺陷没有写入 {DOC} 的缺陷表: {item}" for item in sorted((defects | open_cases) - listed)]
    if evidence is not None:
        passed = {(row["caseId"], row["mode"]) for row in evidence if row.get("modePassed")}
        for (section, name), cells in rows.items():
            targets = bound.get((section, name)) or []
            if section == DEFECTS or not targets or targets[0].startswith("@"):
                continue
            ids = {case_id for target in targets for case_id in targets_of[target]}
            for mode, cell in zip(MODES, cells):
                if cell in ("✅", "⚠️") and not any((case_id, mode) in passed for case_id in ids):
                    errors.append(f"标为支持但没有通过的用例: {section} / {name} [{mode}]")
    return errors


def run(repo: Path, inventory: dict | None, evidence: list[dict] | None) -> list[str]:
    read = lambda relative: json.loads((repo / relative).read_text(encoding="utf-8"))  # noqa: E731
    syntax, api = read(coverage_history.FILES["syntax"]), read(coverage_history.FILES["api"])
    ledger = scenario_coverage.load_ledger(repo / coverage_history.FILES["ledger"])
    known = {entry["id"] for catalog in (syntax, api) for entry in catalog["entries"]}
    known |= scenario_coverage.scenario_ids(ledger["registered"]) | scenario_coverage.scenario_ids(ledger["supplementary"])
    try:
        rows = table_rows((repo / DOC).read_text(encoding="utf-8"))
    except ValueError as exc:
        return [str(exc)]
    return check(rows, read(BINDINGS)["sections"], known, inventory, evidence)


def main() -> int:
    parser = argparse.ArgumentParser(description="核对 MODE_SUPPORT 与用例的绑定")
    parser.add_argument("--inventory", type=Path)
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--run-id")
    args = parser.parse_args()
    inventory = json.loads(args.inventory.read_text(encoding="utf-8")) if args.inventory else None
    evidence = None
    if args.evidence:
        evidence, load_errors = conformance_report.load_evidence(args.evidence)
        if load_errors:
            print("\n".join(load_errors), file=sys.stderr)
            return 1
        evidence = [row for row in evidence if not args.run_id or row.get("runId") == args.run_id]
    errors = run(REPO, inventory, evidence)
    for error in errors:
        print(f"- {error}", file=sys.stderr)
    if not errors:
        print("MODE_SUPPORT 绑定通过" + ("" if inventory else "（未提供本轮计划，只核对了静态部分）"))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
