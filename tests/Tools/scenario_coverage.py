#!/usr/bin/env python3
"""场景覆盖：由特性清单、本轮计划与执行证据计算，不读取任何手写的覆盖状态。

清单只声明“应该测什么”（applicableDimensions）与“语义上不存在什么”（excludedDimensions），
“测了没有”一律由证据得出：

  covered      至少一个关联用例在其全部计划模式下通过
  defect_only  关联用例都执行了，但都是已登记的已知缺陷
  deferred     关联用例因本机缺少环境依赖而未执行
  gap          没有关联用例，或关联用例没有通过
  excluded     该维度在语义上不存在

现有缺口记录在 tests/Catalog/coverage-gaps.json，只减不增：出现新缺口、或已补上的缺口仍留在
基线中，都会使门禁失败。
"""
from __future__ import annotations

import json
import re
from collections import Counter, defaultdict
from pathlib import Path

COVERED, DEFECT_ONLY, DEFERRED, GAP, EXCLUDED = "covered", "defect_only", "deferred", "gap", "excluded"

# 覆盖状态必须由证据计算；出现这些字段说明有人又在手写状态。
HANDWRITTEN_FIELDS = ("status", "statusNote", "mappedCases")

# 只有“该维度在语义上不存在”才能豁免。出现以下措辞说明维度存在，只是没测、测在别处或三端不一致：
# 前两种应关联用例或计为缺口，后一种应登记缺陷。
INVALID_EXEMPTION_MARKERS = (
    "文件桥接", "共享文件契约", "套件覆盖", "测试覆盖",
    "缺口", "未建立", "未单列", "未纳入", "本轮",
    "无三模式", "无统一", "不一致", "缺陷", "不可被语言", "不可捕获", "框架禁止", "宿主异常", "changes/Todo",
)


def case_outcomes(evidence_rows: list[dict], planned_modes: dict[str, set[str]], run_id: str) -> dict[str, str]:
    """把逐模式证据合并为逐用例结论：passed / known_failure / failed / missing。"""
    by_case: dict[str, dict[str, str]] = defaultdict(dict)
    for row in evidence_rows:
        if row.get("runId") == run_id and row.get("caseId") and row.get("mode"):
            by_case[row["caseId"]][row["mode"]] = row.get("modeOutcome")

    outcomes: dict[str, str] = {}
    for case_id, modes in planned_modes.items():
        observed = by_case.get(case_id, {})
        values = {observed.get(mode) for mode in modes}
        if not modes or None in values:
            outcomes[case_id] = "missing"
        elif values == {"Passed"}:
            outcomes[case_id] = "passed"
        elif values <= {"Passed", "KnownFailure", "KnownDefectRecovered"}:
            outcomes[case_id] = "known_failure"
        else:
            outcomes[case_id] = "failed"
    return outcomes


def compute(
    syntax_catalog: dict,
    api_catalog: dict,
    inventory: dict | None,
    evidence_rows: list[dict],
    deferred_case_ids: set[str],
    run_id: str,
) -> dict:
    cases = (inventory or {}).get("cases", [])
    outcomes = case_outcomes(evidence_rows, {c["caseId"]: set(c.get("modes") or []) for c in cases}, run_id)
    by_scenario: dict[str, list[str]] = defaultdict(list)
    for case in cases:
        for scenario_id in case.get("scenarioIds") or []:
            by_scenario[scenario_id].append(case["caseId"])

    entries: list[dict] = []
    declared: set[str] = set()
    totals = {"syntax": Counter(), "api": Counter()}
    for kind, catalog in (("syntax", syntax_catalog), ("api", api_catalog)):
        for raw in catalog.get("entries", []):
            excluded = raw.get("excludedDimensions") or {}
            scenarios = []
            for dimension in raw.get("applicableDimensions") or []:
                scenario_id = f"{raw['id']}:{dimension}"
                declared.add(scenario_id)
                case_ids = sorted(by_scenario.get(scenario_id, []))
                status, reason = _resolve(case_ids, outcomes, deferred_case_ids)
                # 已有用例通过时以证据为准，豁免不再生效。
                if dimension in excluded and status != COVERED:
                    status, reason = EXCLUDED, excluded[dimension]
                totals[kind][status] += 1
                scenarios.append({"id": scenario_id, "status": status, "reason": reason, "caseIds": case_ids})
            entries.append({"id": raw["id"], "kind": kind, "name": raw.get("name"), "scenarios": scenarios})

    return {
        "runId": run_id,
        "summary": {kind: _summarize(counter) for kind, counter in totals.items()}
        | {"total": _summarize(totals["syntax"] + totals["api"])},
        "extraScenarios": sorted(set(by_scenario) - declared),
        "entries": entries,
    }


def _resolve(case_ids: list[str], outcomes: dict[str, str], deferred: set[str]) -> tuple[str, str | None]:
    if not case_ids:
        return GAP, "没有关联用例"
    results = {case_id: outcomes.get(case_id, "missing") for case_id in case_ids}
    if "passed" in results.values():
        return COVERED, None
    if "known_failure" in results.values():
        return DEFECT_ONLY, "只有已知缺陷用例"
    if all(case_id in deferred for case_id in case_ids):
        return DEFERRED, "本机缺少环境依赖"
    return GAP, "关联用例没有在全部计划模式下通过"


def _summarize(counter: Counter) -> dict:
    applicable = sum(count for status, count in counter.items() if status != EXCLUDED)
    return {
        "applicable": applicable,
        **{status: counter[status] for status in (COVERED, DEFECT_ONLY, DEFERRED, GAP, EXCLUDED)},
        "coverageRate": round(counter[COVERED] / applicable, 4) if applicable else 0.0,
    }


def gap_ids(coverage: dict) -> set[str]:
    return {s["id"] for entry in coverage["entries"] for s in entry["scenarios"] if s["status"] == GAP}


def validate_catalogs(syntax_catalog: dict, api_catalog: dict, inventory: dict | None) -> list[str]:
    """清单自身的规则：唯一 ID、至少一个 normal 类维度、无手写状态、无“由别处覆盖”的豁免。"""
    errors: list[str] = []
    known: set[str] = set()
    for name, catalog in (("syntax-catalog.json", syntax_catalog), ("api-catalog.json", api_catalog)):
        for entry in catalog.get("entries", []):
            entry_id = entry.get("id") or "<missing>"
            if entry_id in known:
                errors.append(f"{name}: 重复 ID {entry_id}")
            known.add(entry_id)
            dimensions = entry.get("applicableDimensions") or []
            if not dimensions:
                errors.append(f"{name}: {entry_id} 没有声明任何适用维度")
            elif name.startswith("syntax") and not any(d.startswith("normal") for d in dimensions):
                errors.append(f"{name}: {entry_id} 缺少必需维度 normal")
            for field in HANDWRITTEN_FIELDS:
                if field in entry:
                    errors.append(f"{name}: {entry_id} 含手写覆盖状态字段 {field}（覆盖状态只能由证据计算）")
            for dimension, reason in (entry.get("excludedDimensions") or {}).items():
                if dimension not in dimensions:
                    errors.append(f"{name}: {entry_id} 豁免了未声明的维度 {dimension}")
                marker = next((m for m in INVALID_EXEMPTION_MARKERS if m in str(reason)), None)
                if marker:
                    errors.append(f"{name}: {entry_id}:{dimension} 的豁免理由无效（含“{marker}”），应关联用例或计为缺口")

    for case in (inventory or {}).get("cases", []):
        for scenario_id in case.get("scenarioIds") or []:
            if scenario_id.split(":", 1)[0] not in known:
                errors.append(f"用例引用了未登记的特性: {case.get('caseId')} -> {scenario_id}")
    return errors


def ebnf_rules(text: str) -> set[str]:
    without_comments = re.sub(r"\(\*.*?\*\)", "", text, flags=re.S)
    return set(re.findall(r"^\s*([A-Za-z][A-Za-z0-9_]*)\s*=(?!=)", without_comments, re.M))


def validate_ebnf(syntax_catalog: dict, rules: set[str]) -> list[str]:
    """EBNF 的每条规则必须归属某个特性，或列入带理由的 auxiliaryEbnfRules。"""
    auxiliary = syntax_catalog.get("auxiliaryEbnfRules") or {}
    owned = {rule for entry in syntax_catalog.get("entries", []) for rule in entry.get("ebnfRules") or []}
    errors = [f"EBNF 规则未归属任何特性: {rule}" for rule in sorted(rules - owned - set(auxiliary))]
    errors += [f"语法清单引用了不存在的 EBNF 规则: {rule}" for rule in sorted((owned | set(auxiliary)) - rules)]
    errors += [f"辅助 EBNF 规则缺少理由: {rule}" for rule, reason in auxiliary.items() if not str(reason).strip()]
    return errors


def load_baseline(path: Path) -> set[str]:
    if not path.exists():
        return set()
    return set(json.loads(path.read_text(encoding="utf-8")).get("gaps") or [])


def write_baseline(path: Path, gaps: set[str]) -> None:
    document = {
        "description": "已知覆盖缺口，只减不增。补上用例后用 conformance_report.py --write-gaps 更新，不得为通过门禁而手工新增。",
        "gaps": sorted(gaps),
    }
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def check_gaps(coverage: dict, baseline: set[str], strict: bool) -> list[str]:
    status = {s["id"]: s["status"] for entry in coverage["entries"] for s in entry["scenarios"]}
    gaps = gap_ids(coverage)
    errors = [f"新增覆盖缺口: {scenario_id}（请补充用例）" for scenario_id in sorted(gaps - baseline)]
    for scenario_id in sorted(baseline - gaps):
        # 环境缺失时无法判断缺口是否已补上，保留基线。
        if status.get(scenario_id) != DEFERRED:
            errors.append(f"缺口基线过期: {scenario_id} 已不是缺口，请从 coverage-gaps.json 移除")
    if strict and gaps:
        errors.append(f"严格档存在 {len(gaps)} 个覆盖缺口")
    return errors


def report_lines(coverage: dict) -> list[str]:
    labels = (("syntax", "语法"), ("api", "API"), ("total", "合计"))
    lines = ["| 范围 | 适用 | 已覆盖 | 仅缺陷 | 缺环境 | 缺口 | 不适用 | 覆盖率 |", "|---|---:|---:|---:|---:|---:|---:|---:|"]
    for key, label in labels:
        s = coverage["summary"][key]
        lines.append(
            f"| {label} | {s['applicable']} | {s[COVERED]} | {s[DEFECT_ONLY]} | {s[DEFERRED]} | {s[GAP]} "
            f"| {s[EXCLUDED]} | {s['coverageRate']:.2%} |"
        )
    return lines


def gap_lines(coverage: dict) -> list[str]:
    lines: list[str] = []
    for entry in coverage["entries"]:
        missing = [s["id"].split(":", 1)[1] for s in entry["scenarios"] if s["status"] == GAP]
        if missing:
            lines.append(f"- {entry['id']} {entry['name']}：{', '.join(missing)}")
    return lines or ["- 无"]
