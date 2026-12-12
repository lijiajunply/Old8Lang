#!/usr/bin/env python3
"""对账一次 runId 的计划、TRX 与 summary：完整、唯一终态、逐数据行与失败集合一致。"""
from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
REPO = Path(__file__).resolve().parents[2]
TERMINAL_OUTCOMES = {
    "Passed", "Failed", "NotExecuted", "Skipped", "Inconclusive",
    "Error", "Timeout", "Aborted",
}
SKIPPED_OUTCOMES = {"NotExecuted", "Skipped", "Inconclusive"}
KNOWN_SUFFIX_RE = re.compile(r"\s+\[[^\]]+\]$")


def load_skipped_entries(path: Path) -> list[dict]:
    if not path.exists():
        return []
    data = json.loads(path.read_text(encoding="utf-8"))
    return data.get("skippedEntries") or []


def matches_skipped(row: dict, entries: list[dict]) -> bool:
    for entry in entries:
        if entry.get("testId") != row["testName"]:
            continue
        reason = entry.get("reasonContains")
        if reason and reason not in row["message"]:
            continue
        return True
    return False


def read_trx(path: Path) -> tuple[list[dict], list[str]]:
    problems: list[str] = []
    payload = path.read_bytes()
    if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
        raise ValueError(f"TRX 包含 DTD/实体: {path}")
    root = ET.fromstring(payload)
    rows = []
    for element in root.iter(f"{NS}UnitTestResult"):
        message = element.find(f"{NS}Output/{NS}ErrorInfo/{NS}Message")
        rows.append(
            {
                "testId": element.get("testId") or "",
                "executionId": element.get("executionId") or "",
                "testName": element.get("testName") or "",
                "outcome": element.get("outcome") or "Unknown",
                "message": (message.text or "") if message is not None else "",
            }
        )
    return rows, problems


def parse_summary_entry(entry: str) -> tuple[str, str]:
    project, _, test_name = entry.partition(": ")
    return project, KNOWN_SUFFIX_RE.sub("", test_name)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-dir", required=True)
    parser.add_argument("--known-defects", default=str(REPO / "tests" / "Catalog" / "known-defects.json"))
    args = parser.parse_args()

    run_dir = Path(args.run_dir).resolve()
    skipped_entries = load_skipped_entries(Path(args.known_defects).resolve())
    seen_skips: set[str] = set()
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
    if summary.get("runId") != plan.get("runId"):
        problems.append(f"summary runId={summary.get('runId')} 与计划 {plan.get('runId')} 不一致")
    if summary.get("platform") != plan.get("platform"):
        problems.append(f"summary platform={summary.get('platform')} 与计划 {plan.get('platform')} 不一致")

    empty_projects = set(summary.get("emptyProjects", []))
    allow_empty = summary.get("profile") != "default" and plan.get("projectId") == "All"
    trx_failed: set[tuple[str, str]] = set()
    global_execution_ids: set[str] = set()
    data_row_keys: set[tuple[str, str, str]] = set()
    data_rows = 0
    for project in plan.get("projects", []):
        project_dir = run_dir / project
        trx = project_dir / "results.trx"
        state = summary.get("projects", {}).get(project, {})
        if not trx.exists():
            problems.append(f"{project}: 缺少 TRX")
            continue
        try:
            rows, row_problems = read_trx(trx)
        except (ValueError, ET.ParseError) as exc:
            problems.append(f"{project}: TRX 无效: {exc}")
            continue
        problems.extend(f"{project}: {item}" for item in row_problems)
        data_rows += len(rows)
        outcomes: dict[str, int] = {}
        for row in rows:
            outcome = row["outcome"]
            outcomes[outcome] = outcomes.get(outcome, 0) + 1
            if not row["testId"] or not row["executionId"] or not row["testName"]:
                problems.append(f"{project}: 数据行缺少 testId/executionId/testName: {row['testName'][:80]}")
                continue
            if outcome not in TERMINAL_OUTCOMES:
                problems.append(f"{project}: 数据行非终态 {outcome}: {row['testName'][:80]}")
            execution_id = row["executionId"]
            if execution_id in global_execution_ids:
                problems.append(f"{project}: executionId 重复: {execution_id}")
            global_execution_ids.add(execution_id)
            key = (project, row["testId"], row["testName"])
            if key in data_row_keys:
                problems.append(f"{project}: 数据行重复（同 testId+显示名）: {row['testName'][:100]}")
            data_row_keys.add(key)
            if outcome == "Failed":
                if not row["message"].strip():
                    problems.append(f"{project}: 失败数据行缺少失败信息: {row['testName'][:100]}")
                trx_failed.add((project, row["testName"]))
            elif outcome in SKIPPED_OUTCOMES:
                if matches_skipped(row, skipped_entries):
                    seen_skips.add(row["testName"])
                else:
                    problems.append(
                        f"{project}: 未声明或理由不匹配的跳过: {row['testName'][:100]}"
                    )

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
        for label, expected in (
            ("passed", outcomes.get("Passed", 0)),
            ("failed", outcomes.get("Failed", 0)),
            ("skipped", sum(outcomes.get(key, 0) for key in SKIPPED_OUTCOMES)),
        ):
            if state.get(label) != expected:
                problems.append(f"{project}: summary {label}={state.get(label)} 与 TRX {expected} 不一致")

    summary_known = {parse_summary_entry(entry) for entry in summary.get("knownFailures", [])}
    summary_failed = {parse_summary_entry(entry) for entry in summary.get("failures", [])}
    if summary_known & summary_failed:
        problems.append("同一失败同时出现在已知与未登记集合")
    if trx_failed != summary_known | summary_failed:
        missing = sorted(trx_failed - (summary_known | summary_failed))[:10]
        extra = sorted((summary_known | summary_failed) - trx_failed)[:10]
        if missing:
            problems.append(f"TRX 失败未登记到 summary: {missing}")
        if extra:
            problems.append(f"summary 登记了 TRX 中不存在的失败: {extra}")
    for entry in skipped_entries:
        if entry.get("testId") not in seen_skips:
            problems.append(f"声明跳过的用例未在本轮出现: {entry.get('testId')}")
    if summary.get("infrastructureErrors"):
        problems.append("summary 含基础设施错误")

    report = {
        "ok": not problems,
        "runId": plan.get("runId"),
        "dataRows": data_rows,
        "failedRows": len(trx_failed),
        "knownFailureRows": len(summary_known),
        "problems": problems,
    }
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if not problems else 2


if __name__ == "__main__":
    sys.exit(main())
