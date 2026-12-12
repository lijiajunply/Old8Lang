#!/usr/bin/env python3
"""对账一次 runId 的计划、TRX 与 summary：完整、唯一终态、计数一致。"""
from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def count_trx(path: Path) -> dict:
    payload = path.read_bytes()
    if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
        raise ValueError(f"TRX 包含 DTD/实体: {path}")
    root = ET.fromstring(payload)
    outcomes: dict[str, int] = {}
    for element in root.iter(f"{NS}UnitTestResult"):
        outcome = element.get("outcome") or "Unknown"
        outcomes[outcome] = outcomes.get(outcome, 0) + 1
    return outcomes


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-dir", required=True)
    args = parser.parse_args()

    run_dir = Path(args.run_dir).resolve()
    plan_path = run_dir / "run-plan.json"
    summary_path = run_dir / "summary.json"
    problems: list[str] = []
    if not plan_path.exists():
        print(f"缺少 run-plan.json: {plan_path}", file=sys.stderr)
        return 2
    if not summary_path.exists():
        print(f"缺少 summary.json: {summary_path}", file=sys.stderr)
        return 2

    plan = json.loads(plan_path.read_text(encoding="utf-8"))
    summary = json.loads(summary_path.read_text(encoding="utf-8"))
    if len(plan.get("projects", [])) != 7:
        problems.append("本轮计划不是完整七项目执行")

    empty_projects = set(summary.get("emptyProjects", []))
    allow_empty = summary.get("profile") != "default" and plan.get("projectId") == "All"
    for project in plan.get("projects", []):
        project_dir = run_dir / project
        trx = project_dir / "results.trx"
        state = summary.get("projects", {}).get(project, {})
        if not trx.exists():
            problems.append(f"{project}: 缺少 TRX")
            continue
        try:
            outcomes = count_trx(trx)
        except (ValueError, ET.ParseError) as exc:
            problems.append(f"{project}: TRX 无效: {exc}")
            continue
        actual_total = sum(outcomes.values())
        if actual_total == 0:
            if not (allow_empty and project in empty_projects):
                problems.append(f"{project}: TRX 零结果")
        elif project in empty_projects:
            problems.append(f"{project}: 声明为空集但 TRX 有结果")
        if state.get("total") != actual_total:
            problems.append(f"{project}: summary total={state.get('total')} 与 TRX {actual_total} 不一致")
        if state.get("status") != "Completed":
            problems.append(f"{project}: 非完成终态 {state.get('status')}")
        if state.get("failed", 0) != sum(v for k, v in outcomes.items() if k == "Failed"):
            problems.append(f"{project}: failed 计数不一致")
        if state.get("skipped", 0) != sum(v for k, v in outcomes.items() if k in {"NotExecuted", "Skipped", "Inconclusive"}):
            problems.append(f"{project}: skipped 计数不一致")

    known = set(summary.get("knownFailures", []))
    failures = set(summary.get("failures", []))
    if known & failures:
        problems.append("同一失败同时出现在已知与未登记集合")
    if summary.get("infrastructureErrors"):
        problems.append("summary 含基础设施错误")

    report = {"ok": not problems, "runId": plan.get("runId"), "problems": problems}
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if not problems else 2


if __name__ == "__main__":
    sys.exit(main())
