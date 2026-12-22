#!/usr/bin/env python3
"""P5 conformance gate: plan/evidence/TRX/scenario reconciliation and artifacts.

Gates (non-zero exit on failure):
  1. TRX exists, discovered > 0, failed == 0, skipped == 0.
  2. Inventory (本轮计划): unique CaseId, non-empty modes/scenarios, non-stale runId/catalogVersion.
  3. Evidence (逐 CaseId×Mode 记录): every planned item executed exactly once, same runId and
     catalogVersion, no unknown/duplicate/stale records; Failed/Blocked/SkippedEnvironment fail;
     KnownDefectRecovered and defect-linked Passed fail; KnownFailure fails in strict mode only.
  4. TRX <-> plan: every planned CaseId appears as a passed Theory row; TRX case rows not in
     the plan are rejected (declaration-only Facts cannot satisfy coverage).
  5. Scenario catalog: summary arithmetic, caseIndex/scenario consistency, covered scenarios
     must reference planned cases, inventory scenario ids must exist with a verdict.
  6. Shared stage contract: stage-vectors.json structural coverage of Parse/Compile/Execute;
     manifest error stages stay inside the contract.
Artifacts (written to --output):
  coverage.json, conformance-report.md, unrun.md, discrepancy.md

--self-test mutates the real inputs in memory (coverage/defect/evidence variants) and, when
--app is given, reruns the Python CLI bridge against a wrong-stage manifest; every mutation
must be detected or the gate itself fails. Runs whose evidence has no KnownFailure row (the
baseline may only carry other-platform defects) get one synthetic, in-memory defect row plus
its registry entry as the reverse-case carrier; it is never written to real evidence.
"""

from __future__ import annotations

import argparse
import copy
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

KNOWN_STATUSES = {"Mapped", "MappedUnexecuted", "MappedKnownDefect", "MappedSpecialized", "MappedEnvironmentGated"}
UNRUN_STATUSES = {"MappedUnexecuted", "MappedEnvironmentGated", "MappedKnownDefect", "MappedSpecialized"}
CASE_ID_RE = re.compile(r"^(?:API|SYN|P\d)-[A-Z0-9]+(?:-[A-Z0-9]+)+$")
FACT_REF_RE = re.compile(r"^([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*)$")
TRX_CASE_RE = re.compile(r'caseId: "([^"]+)"')
SCENARIO_STATUSES = {"covered", "declared", "excluded", "uncovered"}
MODES = ("Interpreter", "Il", "Vm", "VmRoundTrip")
CONTRACT_STAGES = ("Parse", "Compile", "Execute")
OUTCOMES = {"Passed", "Failed", "KnownFailure", "KnownDefectRecovered", "SkippedEnvironment", "Blocked"}
ASSERTION_STATUSES = {"Passed", "Failed", "Blocked"}


def fail(errors: list[str], message: str) -> None:
    errors.append(message)


# ---------------------------------------------------------------- inputs


def compute_catalog_version(catalog_dir: Path) -> str:
    digest = hashlib.sha256()
    for name in ("syntax-catalog.json", "api-catalog.json", "scenario-catalog.json"):
        path = catalog_dir / name
        if not path.exists():
            continue
        digest.update(name.encode("utf-8"))
        digest.update(path.read_bytes())
    return digest.hexdigest()[:16]


def parse_trx(paths: list[Path]) -> tuple[dict, list[str]]:
    totals = {"files": [], "total": 0, "executed": 0, "passed": 0, "failed": 0, "skipped": 0}
    passed_names: list[str] = []
    errors: list[str] = []
    for path in paths:
        if not path.exists():
            errors.append(f"TRX 不存在: {path}")
            continue
        try:
            raw = path.read_bytes()
            if b"<!DOCTYPE" in raw or b"<!ENTITY" in raw:
                errors.append(f"TRX 含 DTD/实体声明，已拒绝解析: {path}")
                continue
            root = ET.fromstring(raw)
        except ET.ParseError as exc:
            errors.append(f"TRX 解析失败 {path}: {exc}")
            continue
        counters = next((element for element in root.iter() if element.tag.endswith("Counters")), None)
        if counters is None:
            errors.append(f"TRX 缺少 Counters: {path}")
            continue
        read = lambda name: int(counters.attrib.get(name, "0"))  # noqa: E731
        entry = {
            "file": str(path),
            "total": read("total"),
            "executed": read("executed"),
            "passed": read("passed"),
            "failed": read("failed") + read("error") + read("timeout") + read("aborted"),
            "skipped": read("notExecuted"),
        }
        totals["files"].append(entry)
        for key in ("total", "executed", "passed", "failed", "skipped"):
            totals[key] += entry[key]
        for element in root.iter():
            if element.tag.endswith("UnitTestResult") and element.attrib.get("outcome") == "Passed":
                passed_names.append(element.attrib.get("testName", ""))
    totals["passed_names"] = passed_names
    return totals, errors


def load_evidence(path: Path) -> tuple[list[dict], list[str]]:
    errors: list[str] = []
    rows: list[dict] = []
    files: list[Path] = []
    if path.is_dir():
        files = sorted(path.glob("*.jsonl"))
        if not files:
            errors.append(f"证据目录为空: {path}")
    elif path.is_file():
        files = [path]
    else:
        errors.append(f"证据路径不存在: {path}")
        return rows, errors

    for file in files:
        for line_number, line in enumerate(file.read_text(encoding="utf-8").splitlines(), start=1):
            if not line.strip():
                continue
            try:
                record = json.loads(line)
            except json.JSONDecodeError as exc:
                errors.append(f"证据 JSON 解析失败 {file}:{line_number}: {exc}")
                continue
            record["_source"] = f"{file.name}:{line_number}"
            rows.append(record)
    return rows, errors


def load_json(path: Path, label: str, errors: list[str]) -> dict | None:
    if not path.exists():
        errors.append(f"{label}不存在: {path}")
        return None
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        errors.append(f"{label}解析失败 {path}: {exc}")
        return None


# ---------------------------------------------------------------- reconciliation


def environment_available(tag: str) -> bool | None:
    """与 Old8Lang.Tests DefaultEnvironmentProbe 保持一致；None 表示无法核验。"""
    if tag == "python_runtime":
        pydll = os.environ.get("PYTHONNET_PYDLL")
        return bool(pydll and Path(pydll).exists())
    if tag in {"temp_filesystem", "loopback_network", "sqlite_memory", "js_runtime", "env_var",
               "interactive_console", "os_shell"}:
        return True
    if tag == "native_c_abi":
        return sys.platform in {"darwin", "linux", "win32"}
    return None


def build_plan(inventory: dict | None, strict: bool, expected_run_id: str, catalog_version: str) -> tuple[dict, set[str], set[str], dict, list[str]]:
    errors: list[str] = []
    plan: dict[tuple[str, str], dict] = {}
    case_ids: set[str] = set()
    deferred: set[str] = set()
    environment_report: dict[str, list[str]] = {}
    if not inventory:
        return plan, case_ids, deferred, environment_report, errors

    if not inventory.get("runId"):
        errors.append("inventory 缺少 runId")
    elif inventory["runId"] != expected_run_id:
        errors.append(f"inventory runId={inventory['runId']} 与期望 {expected_run_id} 不一致（陈旧计划）")
    if inventory.get("catalogVersion") != catalog_version:
        errors.append(
            f"inventory catalogVersion={inventory.get('catalogVersion')} 与当前清单 {catalog_version} 不一致（陈旧计划，请重新运行套件）"
        )

    for case in inventory.get("cases", []):
        case_id = case.get("caseId", "")
        if case_id in case_ids:
            errors.append(f"inventory CaseId 重复: {case_id}")
            continue
        case_ids.add(case_id)
        scenario_ids = case.get("scenarioIds") or []
        modes = case.get("modes") or []
        if not scenario_ids:
            errors.append(f"{case_id}: 缺少场景映射（声明 Fact 不计行为覆盖）")
        if not modes:
            errors.append(f"{case_id}: 未声明执行模式")

        dependencies = case.get("environmentDependencies") or []
        unavailable: list[str] = []
        unknown: list[str] = []
        for tag in dependencies:
            available = environment_available(tag)
            if available is None:
                unknown.append(tag)
            elif not available:
                unavailable.append(tag)
        for tag in unknown:
            errors.append(f"{case_id}: 无法核验的环境依赖 {tag}（环境项必须显式调度并可验证）")
        if unavailable:
            deferred.add(case_id)
            environment_report[case_id] = unavailable
            continue

        assertion_ids_by_mode = case.get("assertionIdsByMode") or {}
        for mode in modes:
            if mode not in MODES:
                errors.append(f"{case_id}: 未知模式 {mode}")
                continue
            assertion_ids = assertion_ids_by_mode.get(mode)
            if not assertion_ids:
                errors.append(f"{case_id}: {mode} 缺少断言计划（assertionIdsByMode，逐断言证据无从对账）")
                continue
            if len(assertion_ids) != len(set(assertion_ids)):
                errors.append(f"{case_id}: {mode} 断言计划出现重复 ID")
                continue
            plan[(case_id, mode)] = list(assertion_ids)
    return plan, case_ids, deferred, environment_report, errors


def load_conformance_defects(path: Path, errors: list[str]) -> list[dict]:
    if not path.exists():
        fail(errors, f"缺陷基线不存在: {path}")
        return []
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        fail(errors, f"缺陷基线解析失败 {path}: {exc}")
        return []
    entries = data.get("conformanceEntries") or []
    for entry in entries:
        for field in ("defectId", "caseId", "mode", "stage", "failureContains"):
            if not entry.get(field):
                fail(errors, f"缺陷基线条目缺少 {field}: {entry.get('defectId', '<missing>')}")
    return entries


def load_persisted_il_gaps(path: Path, errors: list[str]) -> list[str]:
    if not path.exists():
        fail(errors, f"缺陷基线不存在: {path}")
        return []
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        fail(errors, f"缺陷基线解析失败 {path}: {exc}")
        return []
    gaps = data.get("persistedIlVerificationGaps", [])
    if not isinstance(gaps, list):
        fail(errors, f"缺陷基线 persistedIlVerificationGaps 必须是数组: {path}")
        return []
    case_ids: list[str] = []
    seen: set[str] = set()
    for entry in gaps:
        case_id = entry.get("caseId") if isinstance(entry, dict) else None
        if not case_id or not str(case_id).strip():
            fail(errors, f"persistedIlVerificationGaps 存在空 caseId: {path}")
            continue
        if case_id in seen:
            fail(errors, f"persistedIlVerificationGaps 存在重复 caseId: {case_id}")
            continue
        seen.add(case_id)
        case_ids.append(str(case_id))
    return sorted(case_ids)


def match_conformance_defect(row: dict, entries: list[dict]) -> dict | None:
    case_id = row.get("caseId")
    mode = row.get("mode")
    stage = row.get("actualStage")
    reasons = "\n".join(row.get("failureReasons") or [])
    failed_assertions = {
        assertion.get("assertionId")
        for assertion in row.get("assertions") or []
        if assertion.get("status") == "Failed"
    }
    for entry in entries:
        if entry.get("caseId") != case_id or entry.get("mode") != mode:
            continue
        if entry.get("stage") != stage:
            continue
        if entry.get("assertionId") and entry["assertionId"] not in failed_assertions:
            continue
        if not all(fragment in reasons for fragment in entry.get("failureContains") or []):
            continue
        return entry
    return None


def validate_assertions(row: dict, planned_ids: list[str] | None, stats: dict, errors: list[str]) -> None:
    """逐断言对账：计划断言必须各有唯一终态；缺失记为 MissingEvidence，不得默认通过。"""
    source = row.get("_source", "?")
    case_id = row.get("caseId")
    mode = row.get("mode")
    outcome = row.get("modeOutcome")
    assertions = row.get("assertions")
    if not isinstance(assertions, list) or not assertions:
        errors.append(f"缺少逐断言证据: {case_id} [{mode}] ({source})")
        return

    statuses: dict[str, str] = {}
    details: list[str] = []
    for assertion in assertions:
        if not isinstance(assertion, dict):
            errors.append(f"断言证据格式非法: {case_id} [{mode}] ({source})")
            continue
        assertion_id = assertion.get("assertionId")
        status = assertion.get("status")
        if not assertion_id:
            errors.append(f"断言证据缺少 assertionId: {case_id} [{mode}] ({source})")
            continue
        if assertion_id in statuses:
            errors.append(f"断言 ID 重复: {case_id} [{mode}] {assertion_id} ({source})")
            continue
        if status not in ASSERTION_STATUSES:
            errors.append(f"非法断言终态 {assertion_id}={status}: {case_id} [{mode}] ({source})")
            continue
        statuses[assertion_id] = status
        stats["assertions"]["observed"] += 1
        if status == "Failed":
            stats["assertions"]["failed"] += 1
            details.append(assertion.get("detail") or "")
        elif status == "Blocked":
            stats["assertions"]["blocked"] += 1

    if planned_ids is not None:
        missing = sorted(set(planned_ids) - set(statuses))
        extra = sorted(set(statuses) - set(planned_ids))
        if missing:
            errors.append(
                f"断言计划缺少证据（MissingEvidence，不得视为通过）: {case_id} [{mode}] -> "
                + ", ".join(missing[:10]) + (" ..." if len(missing) > 10 else "")
                + f" ({source})"
            )
        if extra:
            errors.append(
                f"证据出现计划外断言: {case_id} [{mode}] -> "
                + ", ".join(extra[:10]) + (" ..." if len(extra) > 10 else "")
                + f" ({source})"
            )

    failed = [assertion_id for assertion_id, status in statuses.items() if status == "Failed"]
    blocked = [assertion_id for assertion_id, status in statuses.items() if status == "Blocked"]
    if outcome in {"Passed", "KnownDefectRecovered"}:
        if failed or blocked:
            errors.append(f"断言终态与模式结果不一致（{outcome} 要求全部通过）: {case_id} [{mode}] ({source})")
    elif outcome in {"Failed", "KnownFailure"}:
        if not failed:
            errors.append(f"模式失败缺少失败断言: {case_id} [{mode}] ({source})")
    elif outcome in {"Blocked", "SkippedEnvironment"}:
        if failed or not blocked:
            errors.append(f"模式未执行但断言终态不合法: {case_id} [{mode}] ({source})")

    reasons = row.get("failureReasons") or []
    for detail in details:
        if detail and detail not in reasons:
            errors.append(f"失败断言未出现在 failureReasons: {case_id} [{mode}] {detail[:80]} ({source})")


def reconcile_evidence(
    rows: list[dict],
    plan: dict[tuple[str, str], dict],
    expected_run_id: str,
    catalog_version: str,
    strict: bool,
    deferred_case_ids: set[str] | None = None,
    catalog_entry_ids: set[str] | None = None,
    defect_entries: list[dict] | None = None,
) -> tuple[list[str], dict]:
    errors: list[str] = []
    deferred = deferred_case_ids or set()
    registry = catalog_entry_ids or set()
    defects = defect_entries or []
    seen_defect_rows: dict[str, str] = {}
    stats = {
        "records": len(rows),
        "executed": 0,
        "passed": 0,
        "supplemental": 0,
        "knownFailures": [],
        "knownDefectRecovered": [],
        "stale": 0,
        "duplicates": 0,
        "unknown": 0,
        "missing": 0,
        "environmentDeferred": sorted(deferred),
        "assertions": {
            "planned": sum(len(ids) for ids in plan.values()),
            "observed": 0,
            "failed": 0,
            "blocked": 0,
        },
        "byMode": {mode: {"planned": 0, "executed": 0, "passed": 0} for mode in MODES},
    }
    for mode in MODES:
        stats["byMode"][mode]["planned"] = sum(1 for (_, item_mode) in plan if item_mode == mode)

    seen: dict[tuple[str, str], str] = {}
    outcomes_by_key: dict[tuple[str, str], str] = {}
    for row in rows:
        source = row.get("_source", "?")
        case_id = row.get("caseId")
        mode = row.get("mode")
        outcome = row.get("modeOutcome")
        if not case_id or not mode:
            errors.append(f"证据缺少 caseId/mode: {source}")
            continue
        if row.get("runId") != expected_run_id:
            stats["stale"] += 1
            errors.append(f"陈旧证据 runId={row.get('runId')}（期望 {expected_run_id}）: {source}")
            continue
        if row.get("catalogVersion") != catalog_version:
            stats["stale"] += 1
            errors.append(f"陈旧证据 catalogVersion={row.get('catalogVersion')}（期望 {catalog_version}）: {source}")
            continue
        if outcome not in OUTCOMES:
            errors.append(f"非法 modeOutcome={outcome}: {case_id} [{mode}] ({source})")
            continue

        if row.get("postconditionsPassed") is not True:
            errors.append(f"后置检查缺失或失败: {case_id} [{mode}] ({source})")
            continue

        key = (case_id, mode)
        in_plan = key in plan
        validate_assertions(row, plan.get(key), stats, errors)
        if not in_plan and case_id not in deferred:
            declared_ids = set(row.get("featureIds") or []) | set(row.get("apiIds") or [])
            if not declared_ids:
                stats["unknown"] += 1
                errors.append(f"证据缺少可识别入口，无法对账: {case_id} [{mode}] ({source})")
                continue
            if declared_ids <= registry:
                stats["unknown"] += 1
                errors.append(f"盘点范围内用例出现在证据中但未进入本轮计划（计划与发现不一致）: {case_id} [{mode}] ({source})")
                continue
        if key in seen:
            stats["duplicates"] += 1
            errors.append(f"重复执行记录: {case_id} [{mode}]（{seen[key]} 与 {source}）")
            continue
        seen[key] = source
        outcomes_by_key[key] = outcome

        if not in_plan:
            stats["supplemental"] += 1
        else:
            stats["executed"] += 1
            stats["byMode"][mode]["executed"] += 1

        if outcome == "Passed":
            if row.get("knownDefectLink"):
                errors.append(f"缺陷用例被计为通过（禁止 Success 覆写）: {case_id} [{mode}] ({source})")
                continue
            stats["passed"] += 1
            if in_plan:
                stats["byMode"][mode]["passed"] += 1
        elif outcome == "KnownDefectRecovered":
            stats["knownDefectRecovered"].append(f"{case_id} [{mode}]")
            if strict:
                errors.append(f"UNEXPECTED_PASS：已知缺陷已修复仍按缺陷记录，必须更新预期: {case_id} [{mode}] ({source})")
        elif outcome == "KnownFailure":
            stats["knownFailures"].append(f"{case_id} [{mode}]")
            matched = match_conformance_defect(row, defects)
            if matched is None:
                errors.append(
                    f"KnownFailure 表现与登记基线不一致或未登记: {case_id} [{mode}] ({source})"
                )
            else:
                seen_defect_rows[matched["defectId"]] = outcome
            if strict:
                errors.append(f"严格档不允许 KnownFailure: {case_id} [{mode}] ({source})")
        elif outcome == "Failed":
            detail = "; ".join(row.get("failureReasons") or [])
            errors.append(f"执行失败: {case_id} [{mode}] {detail}".strip())
        else:  # Blocked / SkippedEnvironment
            errors.append(f"未真正执行（{outcome}）不得计入证据: {case_id} [{mode}] ({source})")

    for entry in defects:
        key = (entry.get("caseId"), entry.get("mode"))
        outcome = outcomes_by_key.get(key)
        defect_id = entry.get("defectId")
        if outcome is None:
            if entry.get("caseId") not in deferred:
                errors.append(
                    f"Incomplete：缺陷基线指向的用例未执行: {defect_id} ({key[0]} [{key[1]}])"
                )
        elif outcome in {"Passed", "KnownDefectRecovered"}:
            errors.append(
                f"RecoveredNeedsReview：缺陷基线指向的用例已通过，必须清理基线: {defect_id} ({key[0]} [{key[1]}])"
            )
        elif outcome == "KnownFailure" and defect_id not in seen_defect_rows:
            errors.append(
                f"ChangedFailure：缺陷基线未精确匹配实际失败: {defect_id} ({key[0]} [{key[1]}])"
            )

    missing = [key for key in plan if key not in seen and key[0] not in deferred]
    stats["missing"] = len(missing)
    for case_id, mode in missing:
        errors.append(f"缺少执行记录: {case_id} [{mode}]")
    return errors, stats


def reconcile_trx(
    trx: dict,
    case_ids: set[str],
    known_case_ids: set[str] | None = None,
    deferred_case_ids: set[str] | None = None,
    evidence_case_ids: set[str] | None = None,
) -> list[str]:
    """计划 → TRX 通过行必须齐全；TRX → 计划/证据 之外的行视为旧产物。"""
    errors: list[str] = []
    passed_names = trx.get("passed_names", [])
    trx_case_ids = set()
    for name in passed_names:
        trx_case_ids.update(TRX_CASE_RE.findall(name))

    required = case_ids - (deferred_case_ids or set())
    missing_in_trx = sorted(required - trx_case_ids)
    if missing_in_trx:
        errors.append(
            f"TRX 缺少 {len(missing_in_trx)} 个计划用例的通过行（只剩声明 Fact 不构成覆盖）: "
            + ", ".join(missing_in_trx[:20])
            + (" ..." if len(missing_in_trx) > 20 else "")
        )
    # 动态生成的补充用例（P4 组合/文件入口）以本轮证据中出现过的 CaseId 为准；
    # 证据自身已校验 runId/版本与套件归属，因此能区分“旧 TRX 产物”和合法动态 ID。
    known = case_ids | (evidence_case_ids or set())
    if known_case_ids is not None:
        known |= known_case_ids
    unknown_in_trx = sorted(trx_case_ids - known)
    if unknown_in_trx:
        errors.append(f"TRX 出现套件中不存在的用例（可能混入旧产物）: {', '.join(unknown_in_trx[:20])}")
    return errors


def reconcile_scenarios(
    catalog: dict | None,
    inventory: dict | None,
    plan_case_ids: set[str],
    executed_case_ids: set[str],
    strict: bool,
) -> tuple[list[str], dict]:
    errors: list[str] = []
    stats = {
        "entries": 0,
        "registrationRate": 0.0,
        "mappingRate": 0.0,
        "executionRate": 0.0,
        "correctPassRate": 0.0,
        "covered": 0,
        "declared": 0,
        "uncovered": 0,
        "excluded": 0,
        "applicable": 0,
        "executedScenarios": 0,
        "passedScenarios": 0,
        "uncoveredByEntry": {},
    }
    if not catalog:
        return errors, stats

    summary = catalog.get("summary", {})
    entries = catalog.get("entries", [])
    case_index = catalog.get("caseIndex", {})
    stats["entries"] = len(entries)

    # 登记率：条目必须带稳定 ID、至少一个场景，且每个场景都有维度与状态（无空记录）。
    registered = sum(
        1
        for entry in entries
        if entry.get("id")
        and entry.get("scenarios")
        and all(
            scenario.get("id") and scenario.get("dimension") and scenario.get("status")
            for scenario in entry["scenarios"]
        )
    )
    stats["registrationRate"] = round(registered / len(entries), 4) if entries else 0.0
    if registered != len(entries):
        errors.append(f"登记不完整: {len(entries) - registered}/{len(entries)} 个条目缺少 ID、场景或维度")

    covered = int(summary.get("coveredScenarios", 0))
    declared = int(summary.get("declaredScenarios", 0))
    uncovered = int(summary.get("uncoveredScenarios", 0))
    applicable = int(summary.get("applicableScenarios", 0))
    stats.update({"covered": covered, "declared": declared, "uncovered": uncovered, "applicable": applicable})
    stats["mappingRate"] = round(covered / applicable, 4) if applicable else 0.0
    if covered + declared + uncovered != applicable:
        errors.append(
            f"场景清单算术不一致: covered({covered}) + declared({declared}) + uncovered({uncovered}) "
            f"!= applicable({applicable})"
        )
    if int(summary.get("executableCases", 0)) != len(case_index):
        errors.append(f"场景清单 executableCases={summary.get('executableCases')} 与 caseIndex={len(case_index)} 不一致")

    scenario_ids: set[str] = set()
    covered_scenarios: list[tuple[str, dict]] = []
    for entry in entries:
        for scenario in entry.get("scenarios", []):
            scenario_id = scenario.get("id")
            scenario_ids.add(scenario_id)
            status = scenario.get("status")
            if status not in SCENARIO_STATUSES:
                errors.append(f"场景状态非法: {scenario_id} -> {status}")
            if status == "covered":
                covered_scenarios.append((scenario_id, scenario))
        for scenario in entry.get("extraScenarios", []):
            scenario_ids.add(scenario.get("id"))

    for scenario_id, scenario in covered_scenarios:
        refs = scenario.get("caseIds") or []
        if not refs:
            errors.append(f"covered 场景没有映射用例: {scenario_id}")
            continue
        dangling = [ref for ref in refs if ref not in plan_case_ids]
        if dangling:
            errors.append(f"covered 场景引用了计划外用例: {scenario_id} -> {', '.join(dangling[:5])}")

    if inventory:
        for case in inventory.get("cases", []):
            case_id = case.get("caseId")
            index_entry = case_index.get(case_id)
            if index_entry is None:
                errors.append(f"场景清单 caseIndex 缺少用例: {case_id}")
                continue
            if set(index_entry.get("scenarioIds") or []) != set(case.get("scenarioIds") or []):
                errors.append(f"场景清单与计划场景不一致: {case_id}")
            if set(index_entry.get("modes") or []) != set(case.get("modes") or []):
                errors.append(f"场景清单与计划模式不一致: {case_id}")
            for scenario_id in case.get("scenarioIds") or []:
                if scenario_id not in scenario_ids:
                    errors.append(f"计划用例引用未知场景: {case_id} -> {scenario_id}")

    # 未覆盖明细（按入口聚合前 200 条）
    for entry in entries:
        for scenario in entry.get("scenarios", []):
            if scenario.get("status") == "uncovered":
                stats["uncoveredByEntry"].setdefault(entry.get("id", "?"), []).append(scenario.get("id"))

    if strict:
        if uncovered:
            errors.append(f"严格档存在未覆盖场景: {uncovered}（适用场景必须映射并执行）")
        if declared:
            errors.append(f"严格档存在仅有声明的场景: {declared}（声明不计行为覆盖）")
    return errors, stats


def summarize_scenario_execution(
    inventory: dict | None,
    evidence_rows: list[dict],
    expected_run_id: str,
) -> dict:
    if not inventory:
        return {"executed": 0, "passed": 0}
    case_scenarios = {
        case.get("caseId"): case.get("scenarioIds") or [] for case in inventory.get("cases", [])
    }
    executed: set[str] = set()
    passed: dict[str, bool] = {}
    for row in evidence_rows:
        if row.get("runId") != expected_run_id:
            continue
        case_id = row.get("caseId")
        outcome = row.get("modeOutcome")
        if outcome in {"SkippedEnvironment", "Blocked"}:
            continue
        for scenario_id in case_scenarios.get(case_id, []):
            executed.add(scenario_id)
            passed[scenario_id] = passed.get(scenario_id, True) and outcome == "Passed"
    return {"executed": len(executed), "passed": sum(1 for ok in passed.values() if ok)}


def validate_stage_contract(stage_vectors: list[dict] | None, manifest: dict | None, errors: list[str]) -> dict:
    stats = {"vectors": 0, "stages": []}
    if stage_vectors is not None:
        if not stage_vectors:
            errors.append("阶段契约向量为空")
        ids = [vector.get("id") for vector in stage_vectors]
        if len(ids) != len(set(ids)):
            errors.append("阶段契约向量 id 重复")
        stages = {vector.get("expectedStage") for vector in stage_vectors}
        stats["vectors"] = len(stage_vectors)
        stats["stages"] = sorted(stages)
        for stage in CONTRACT_STAGES:
            if stage not in stages:
                errors.append(f"阶段契约向量缺少 {stage} 覆盖")
        for vector in stage_vectors:
            if vector.get("mode") not in MODES:
                errors.append(f"阶段向量 {vector.get('id')}: 未知模式 {vector.get('mode')}")
            if vector.get("expectedStage") not in CONTRACT_STAGES:
                errors.append(f"阶段向量 {vector.get('id')}: 非法阶段 {vector.get('expectedStage')}")
            if vector.get("expectFailure") and not (vector.get("expectedErrorCode") or vector.get("expectedExceptionType")):
                errors.append(f"阶段向量 {vector.get('id')}: 负例必须声明稳定错误码或异常类型")
    if manifest is not None:
        for entry in manifest.get("entries", []):
            expectation = entry.get("expectation") or {}
            if expectation.get("kind") == "error" and expectation.get("stage") not in CONTRACT_STAGES:
                errors.append(f"manifest {entry.get('id')}: 错误阶段超出共享契约 {expectation.get('stage')}")
    return stats


# ---------------------------------------------------------------- artifacts


def build_report_lines(
    trx: dict,
    inventory: dict | None,
    evidence_stats: dict,
    scenario_stats: dict,
    execution_stats: dict,
    stage_stats: dict,
    manifest_summary: dict,
    strict: bool,
    errors: list[str],
    persisted_gap_ids: list[str] | None = None,
    warnings: list[str] | None = None,
) -> list[str]:
    applicable = scenario_stats.get("applicable", 0) or 0
    lines = [
        "# Conformance 覆盖与门禁报告",
        "",
        f"- 模式: {'严格收口档' if strict else '默认档（KnownFailure 容忍并单列）'}",
        f"- 严格档持久化 IL 缺口策略: {'单列 WARN（要求清单精确登记，归零目标见 Todo）' if strict else '登记项跳过 ILVerify'}",
        f"- TRX: total={trx['total']} passed={trx['passed']} failed={trx['failed']} skipped={trx['skipped']}",
    ]
    if inventory:
        cases = inventory.get("cases", [])
        planned = sum(len(case.get("modes") or []) for case in cases)
        lines.extend(
            [
                f"- 本轮计划: runId={inventory.get('runId')} catalogVersion={inventory.get('catalogVersion')} "
                f"cases={len(cases)} caseModes={planned}",
                f"- 执行证据: records={evidence_stats['records']} executed={evidence_stats['executed']} "
                f"passed={evidence_stats['passed']} knownFailure={len(evidence_stats['knownFailures'])} "
                f"knownDefectRecovered={len(evidence_stats['knownDefectRecovered'])} "
                f"missing={evidence_stats['missing']} duplicate={evidence_stats['duplicates']} "
                f"unknown={evidence_stats['unknown']} stale={evidence_stats['stale']}",
                f"- 逐断言证据: planned={evidence_stats['assertions']['planned']} "
                f"observed={evidence_stats['assertions']['observed']} "
                f"failed={evidence_stats['assertions']['failed']} "
                f"blocked={evidence_stats['assertions']['blocked']}",
            ]
        )
        lines.append(
            "- 分模式: "
            + "; ".join(
                f"{mode} planned={data['planned']} executed={data['executed']} passed={data['passed']}"
                for mode, data in evidence_stats["byMode"].items()
            )
        )
    lines.extend(
        [
            f"- 场景登记/映射: entries={scenario_stats['entries']} applicable={applicable} "
            f"covered={scenario_stats['covered']} declared={scenario_stats['declared']} "
            f"uncovered={scenario_stats['uncovered']} mappingRate={scenario_stats['mappingRate']:.2%}",
            f"- 场景执行率: executed={execution_stats['executed']}/{applicable}"
            f"（{execution_stats['executed'] / applicable:.2%}）" if applicable else "- 场景执行率: n/a",
            f"- 正确契约通过率: passed={execution_stats['passed']}/{applicable}"
            f"（{execution_stats['passed'] / applicable:.2%}）" if applicable else "- 正确契约通过率: n/a",
            f"- 共享文件清单: entries={manifest_summary.get('entries')} resources={manifest_summary.get('resources')}",
            f"- 阶段契约向量: {stage_stats['vectors']} 条，覆盖 {', '.join(stage_stats['stages'])}",
            f"- 持久化 IL 校验缺口: cases={len(persisted_gap_ids or [])} (persistedIlVerificationGaps；按精确 CaseId 跳过 ILVerify，非静默通过)",
            "- 未预期跨模式差异由 ConformanceRunner 的差分比较直接判失败，本报告不重复计算。",
            "",
            "## 门禁结果",
            "",
        ]
    )
    lines.extend(f"- WARN: {warning}" for warning in (warnings or []))
    lines.extend(f"- FAIL: {error}" for error in errors) if errors else lines.append("- PASS: 全部门禁通过")
    return lines


# ---------------------------------------------------------------- manifest


def validate_manifest(manifest_path: Path, suite_root: Path, errors: list[str]) -> tuple[dict, dict | None]:
    if not manifest_path.exists():
        fail(errors, f"共享文件清单不存在: {manifest_path}")
        return {"entries": 0, "resources": 0}, None
    data = json.loads(manifest_path.read_text(encoding="utf-8"))
    entries = data.get("entries", [])
    resources = data.get("resources", [])
    resource_files = {resource.get("path") for resource in resources}
    entry_files = {entry.get("file") for entry in entries}
    if len(entry_files) != len(entries):
        fail(errors, "manifest: 入口文件重复声明")
    if None in entry_files:
        fail(errors, "manifest: 存在缺少 file 的入口")
    overlap = entry_files & resource_files
    if overlap:
        fail(errors, f"manifest: 入口与资源重名: {sorted(overlap)}")
    registered = entry_files | resource_files
    disk_files = {str(path.relative_to(suite_root)).replace("\\", "/") for path in suite_root.rglob("*.old8")}
    dangling_disk = disk_files - registered
    if dangling_disk:
        fail(errors, f"manifest: 未登记的 .old8 文件: {sorted(dangling_disk)}")
    missing_disk = {path for path in registered if path is not None and not (suite_root / path).exists()}
    if missing_disk:
        fail(errors, f"manifest: 已登记但不存在于磁盘的文件: {sorted(missing_disk)}")
    for entry in entries:
        entry_file = entry.get("file", "")
        modes = entry.get("modes") or []
        if not modes or any(mode not in MODES for mode in modes):
            fail(errors, f"manifest: {entry_file} modes 非法: {modes}")
        for resource in entry.get("resources") or []:
            if resource not in resource_files:
                fail(errors, f"manifest: {entry_file} 依赖未列入 resources 总表: {resource}")
        expectation = entry.get("expectation") or {}
        kind = expectation.get("kind")
        if kind == "success":
            if not expectation.get("stdout") and not expectation.get("expectedFiles"):
                fail(errors, f"manifest: {entry_file} success 预期缺少 stdout/expectedFiles")
        elif kind == "error":
            if not expectation.get("stage") or not (expectation.get("errorCode") or expectation.get("exceptionType")):
                fail(errors, f"manifest: {entry_file} error 预期缺少 stage/code/type")
            entry_path = suite_root / entry_file
            if entry_path.exists():
                lines = [line.strip() for line in entry_path.read_text(encoding="utf-8").splitlines() if line.strip()]
                if not lines or lines[-1].lower() not in {"error", "// error"}:
                    fail(errors, f"manifest: {entry_file} 负例末行缺少 error 标记")
        else:
            fail(errors, f"manifest: {entry_file} expectation.kind 非法: {kind}")
    return {"entries": len(entries), "resources": len(resources)}, data


# ---------------------------------------------------------------- catalog checks


def load_catalog(path: Path, summary_key: str, errors: list[str]) -> dict:
    if not path.exists():
        fail(errors, f"清单不存在: {path}")
        return {"entries": []}
    data = json.loads(path.read_text(encoding="utf-8"))
    entries = data.get("entries", [])
    summary = data.get("summary", {})
    if summary.get(summary_key) != len(entries):
        fail(errors, f"{path.name}: summary.{summary_key}={summary.get(summary_key)} 与 entries={len(entries)} 不一致")
    if not entries:
        fail(errors, f"{path.name}: 清单为空")
    return data


def scan_sources(source_root: Path) -> tuple[set[str], dict[str, set[str]]]:
    case_ids: set[str] = set()
    class_methods: dict[str, set[str]] = {}
    case_re = re.compile(r'CaseId\s*=\s*"([^"]+)"')
    class_re = re.compile(r"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)")
    method_re = re.compile(r"\b(?:public|private|internal|protected)\b[^;{}()]*?\b([A-Za-z_][A-Za-z0-9_]*)\s*\(")
    for path in source_root.rglob("*.cs"):
        text = path.read_text(encoding="utf-8", errors="ignore")
        case_ids.update(case_re.findall(text))
        for class_name in class_re.findall(text):
            class_methods.setdefault(class_name, set()).update(method_re.findall(text))
    return case_ids, class_methods


def declared_fact_matches(test_name: str, class_name: str, method_name: str) -> bool:
    """TRX 显示名可能是 Theory 带参形式；只比较类.方法后缀。"""
    short = test_name.split("(", 1)[0]
    return short == f"{class_name}.{method_name}" or short.endswith(f".{class_name}.{method_name}")


def validate_catalog_references(
    catalog: dict,
    catalog_name: str,
    case_ids: set[str],
    class_methods: dict[str, set[str]],
    passed_names: list[str] | None,
    errors: list[str],
) -> None:
    seen_ids: set[str] = set()
    for entry in catalog.get("entries", []):
        entry_id = entry.get("id", "<missing>")
        if entry_id in seen_ids:
            fail(errors, f"{catalog_name}: 重复 ID {entry_id}")
        seen_ids.add(entry_id)
        status = entry.get("status")
        if status not in KNOWN_STATUSES:
            fail(errors, f"{catalog_name}: {entry_id} 状态非法或未裁决: {status}")
        mapped = entry.get("mappedCases") or []
        if not mapped:
            fail(errors, f"{catalog_name}: {entry_id} 缺少 mappedCases")
            continue
        for reference in mapped:
            if CASE_ID_RE.match(reference):
                if reference not in case_ids:
                    fail(errors, f"{catalog_name}: {entry_id} 引用不存在的 CaseId: {reference}")
                continue
            match = FACT_REF_RE.match(reference)
            if not match:
                fail(errors, f"{catalog_name}: {entry_id} 无法识别的映射引用: {reference}")
                continue
            class_name, method_name = match.groups()
            if method_name not in class_methods.get(class_name, set()):
                fail(errors, f"{catalog_name}: {entry_id} 引用不存在的声明方法: {reference}")
                continue
            if status in UNRUN_STATUSES and passed_names is not None:
                if not any(declared_fact_matches(name, class_name, method_name) for name in passed_names):
                    fail(
                        errors,
                        f"{catalog_name}: {entry_id} 仅有声明但声明用例未在本轮 TRX 通过: {reference}",
                    )


def build_coverage(catalog: dict) -> dict:
    statuses = Counter(entry.get("status") for entry in catalog.get("entries", []))
    modes = Counter()
    scenarios = 0
    for entry in catalog.get("entries", []):
        for mode, support in (entry.get("modeExpectation") or {}).items():
            if support == "supported":
                modes[mode] += 1
        scenarios += len(entry.get("applicableDimensions") or [])
    registered = sum(count for status, count in statuses.items() if status in KNOWN_STATUSES)
    return {
        "statuses": dict(statuses),
        "supportedModes": dict(modes),
        "scenarioDimensions": scenarios,
        "registered": registered,
        "entries": len(catalog.get("entries", [])),
    }


# ---------------------------------------------------------------- self test


def _expect(errors: list[str], needle: str, label: str, failures: list[str]) -> None:
    if not any(needle in error for error in errors):
        failures.append(f"{label}: 未检出预期错误（期望包含 {needle!r}，实际 {len(errors)} 条）")


def build_synthetic_defect_snapshot(snapshot: dict) -> tuple[dict, str]:
    """为 R-DEFECT-PRECISE 构造一条合成 KnownFailure 基线（仅存在于自检内存副本）。

    合成行挂在不进入计划的独立用例上，并配套一条 conformance 缺陷登记；它不写入真实证据，
    也不参与正式门禁判定，只用来在全绿运次里反向验证「表现漂移 / 缺陷恢复 / 基线未执行」三条规则。
    """
    case_id = "SELFTEST-SYN-DEFECT-001"
    mode = "Interpreter"
    stage = "Execute"
    assertion_id = "selftest.synthetic"
    detail = "自检合成失败"
    synthetic = copy.deepcopy(snapshot)
    # 严格档按契约拒绝一切 KnownFailure，合成基线改在非严格口径下验证规则本身。
    synthetic["strict"] = False
    synthetic["evidence_rows"].append({
        "caseId": case_id,
        "mode": mode,
        "actualStage": stage,
        "modeOutcome": "KnownFailure",
        "runId": snapshot.get("expected_run_id"),
        "catalogVersion": snapshot.get("catalog_version"),
        "postconditionsPassed": True,
        "knownDefectLink": "changes/Todo.md#selftest-synthetic",
        "failureReasons": [detail],
        "assertions": [
            {"assertionId": assertion_id, "status": "Failed", "stage": stage, "detail": detail}
        ],
        "featureIds": ["SELFTEST-SYN-FEATURE"],
        "apiIds": [],
    })
    synthetic["defect_entries"] = list(snapshot.get("defect_entries") or []) + [{
        "defectId": "DEF-SELFTEST-SYNTHETIC",
        "caseId": case_id,
        "mode": mode,
        "stage": stage,
        "assertionId": assertion_id,
        "failureContains": [detail],
    }]
    return synthetic, case_id


def run_self_test(base_snapshot: dict, errors: list[str]) -> int:
    """四项强制反例：覆盖缺失、缺陷计为通过、证据缺失/重复/陈旧/声明 Fact、阶段错位。"""
    failures: list[str] = []
    if base_snapshot.get("_load_errors"):
        return 1
    if not (base_snapshot.get("inventory") or {}).get("cases"):
        print("SELFTEST FAIL 缺少 inventory，无法执行反例", file=sys.stderr)
        return 1
    if not base_snapshot.get("evidence_rows"):
        print("SELFTEST FAIL 缺少证据记录，无法执行反例", file=sys.stderr)
        return 1
    if not base_snapshot.get("scenario_catalog"):
        print("SELFTEST FAIL 缺少场景清单，无法执行反例", file=sys.stderr)
        return 1
    def evaluate(snapshot: dict) -> list[str]:
        return reconcile_snapshot(snapshot)

    # 后置清理及模式检查必须明确完成，已知缺陷也不能掩盖。
    for status in (False, None):
        snapshot = copy.deepcopy(base_snapshot)
        row = snapshot["evidence_rows"][0]
        row["postconditionsPassed"] = status
        row["knownDefectLink"] = "changes/Todo.md#cleanup"
        row["modeOutcome"] = "KnownFailure"
        _expect(evaluate(snapshot), "后置检查缺失或失败", "R-EVIDENCE(postconditions)", failures)

    # R-COVERAGE：covered 场景移除映射后必须报缺口
    snapshot = copy.deepcopy(base_snapshot)
    for entry in snapshot["scenario_catalog"].get("entries", []):
        target = next((s for s in entry.get("scenarios", []) if s.get("status") == "covered" and s.get("caseIds")), None)
        if target:
            target["caseIds"] = []
            break
    _expect(evaluate(snapshot), "covered 场景没有映射用例", "R-COVERAGE", failures)

    # R-DEFECT：缺陷用例计为通过 / KnownDefectRecovered 都必须失败
    snapshot = copy.deepcopy(base_snapshot)
    row = snapshot["evidence_rows"][0]
    row["knownDefectLink"] = "anchor"
    row["modeOutcome"] = "Passed"
    _expect(evaluate(snapshot), "缺陷用例被计为通过", "R-DEFECT(Passed)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    row = snapshot["evidence_rows"][0]
    row["knownDefectLink"] = "anchor"
    row["modeOutcome"] = "KnownDefectRecovered"
    snapshot["strict"] = True
    _expect(evaluate(snapshot), "UNEXPECTED_PASS", "R-DEFECT(Recovered)", failures)

    # R-EVIDENCE：漏模式/重复/旧 runId/旧版本/计划外记录/只剩声明 Fact
    snapshot = copy.deepcopy(base_snapshot)
    planned_ids = {case.get("caseId") for case in (snapshot["inventory"] or {}).get("cases", [])}
    target_index = next(
        (index for index, row in enumerate(snapshot["evidence_rows"]) if row.get("caseId") in planned_ids), 0
    )
    snapshot["evidence_rows"].pop(target_index)
    _expect(evaluate(snapshot), "缺少执行记录", "R-EVIDENCE(missing)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["evidence_rows"].append(copy.deepcopy(snapshot["evidence_rows"][0]))
    _expect(evaluate(snapshot), "重复执行记录", "R-EVIDENCE(duplicate)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["evidence_rows"][0]["runId"] = "stale-run"
    _expect(evaluate(snapshot), "陈旧证据 runId", "R-EVIDENCE(stale-run)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["evidence_rows"][0]["catalogVersion"] = "deadbeefdeadbeef"
    _expect(evaluate(snapshot), "陈旧证据 catalogVersion", "R-EVIDENCE(stale-version)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    unknown_row = snapshot["evidence_rows"][0]
    unknown_row["caseId"] = "SYN-UNKNOWN-999-N1"
    unknown_row["featureIds"] = []
    unknown_row["apiIds"] = []
    _expect(evaluate(snapshot), "证据缺少可识别入口", "R-EVIDENCE(unknown)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["trx"] = {"total": 1, "executed": 1, "passed": 1, "failed": 0, "skipped": 0,
                       "passed_names": ["SomeSuite.DeclarationFact"], "files": []}
    _expect(evaluate(snapshot), "TRX 缺少", "R-EVIDENCE(declaration-fact-trx)", failures)

    # R-ASSERTION：缺断言证据 / 断言 ID 重复 / 终态与模式结果不一致 / 计划外断言都必须阻断
    def planned_row(snapshot: dict, predicate=None) -> dict | None:
        ids = {case.get("caseId") for case in (snapshot["inventory"] or {}).get("cases", [])}
        for row in snapshot["evidence_rows"]:
            if row.get("caseId") in ids and row.get("assertions"):
                if predicate is None or predicate(row):
                    return row
        return None

    if planned_row(base_snapshot) is None:
        failures.append("R-ASSERTION: 证据中没有带逐断言记录的已计划行")
    else:
        snapshot = copy.deepcopy(base_snapshot)
        planned_row(snapshot)["assertions"] = []
        _expect(evaluate(snapshot), "缺少逐断言证据", "R-ASSERTION(missing)", failures)

        snapshot = copy.deepcopy(base_snapshot)
        row = planned_row(snapshot)
        row["assertions"].append(copy.deepcopy(row["assertions"][0]))
        _expect(evaluate(snapshot), "断言 ID 重复", "R-ASSERTION(duplicate)", failures)

        snapshot = copy.deepcopy(base_snapshot)
        row = planned_row(snapshot, lambda item: item.get("modeOutcome") in {"Passed", "KnownDefectRecovered"})
        if row is None:
            failures.append("R-ASSERTION: 没有可用的通过行构造终态不一致反例")
        else:
            row["assertions"][0]["status"] = "Failed"
            row["assertions"][0]["detail"] = "注入失败"
            _expect(evaluate(snapshot), "断言终态与模式结果不一致", "R-ASSERTION(outcome)", failures)

        snapshot = copy.deepcopy(base_snapshot)
        row = planned_row(snapshot)
        row["assertions"].append({"assertionId": "injected.extra", "status": "Passed", "stage": "Observe"})
        _expect(evaluate(snapshot), "证据出现计划外断言", "R-ASSERTION(extra)", failures)

        snapshot = copy.deepcopy(base_snapshot)
        row = planned_row(snapshot)
        row["assertions"] = row["assertions"][1:]
        _expect(evaluate(snapshot), "断言计划缺少证据", "R-ASSERTION(plan-missing)", failures)

    # R-DECLARED：仅有声明/未执行的目录项，其声明 Fact 必须在本轮 TRX 真实通过
    declared_ref = None
    for catalog in (base_snapshot.get("api_catalog") or {}, base_snapshot.get("syntax_catalog") or {}):
        for entry in catalog.get("entries", []):
            if entry.get("status") not in UNRUN_STATUSES:
                continue
            for reference in entry.get("mappedCases") or []:
                if FACT_REF_RE.match(reference):
                    declared_ref = reference
                    break
            if declared_ref:
                break
        if declared_ref:
            break
    if declared_ref:
        class_name, method_name = declared_ref.split(".")
        snapshot = copy.deepcopy(base_snapshot)
        snapshot["trx"]["passed_names"] = [
            name for name in snapshot["trx"].get("passed_names", [])
            if not declared_fact_matches(name, class_name, method_name)
        ]
        _expect(evaluate(snapshot), "仅有声明但声明用例未在本轮 TRX 通过", "R-DECLARED", failures)
    else:
        failures.append("R-DECLARED: 目录中没有可用的声明 Fact 反例")

    # R-DEFECT-PRECISE：缺陷表现变化 / 缺陷恢复 / 基线用例未执行都必须阻断。
    # 全绿运次不会产生 KnownFailure 行（当前基线只剩非本平台缺陷），此时在内存副本里
    # 追加一条合成 KnownFailure 及其登记项作为反例载体；它不会写入真实证据，也不影响正式判定。
    known_rows = [
        row for row in base_snapshot.get("evidence_rows", [])
        if row.get("modeOutcome") == "KnownFailure"
    ]
    synthetic_case_id = None
    if known_rows:
        defect_base = base_snapshot
    else:
        defect_base, synthetic_case_id = build_synthetic_defect_snapshot(base_snapshot)
        synthetic_errors = [error for error in evaluate(defect_base) if synthetic_case_id in error]
        if synthetic_errors:
            failures.append(
                "R-DEFECT-PRECISE: 合成的 KnownFailure 基线未被接受: " + synthetic_errors[0]
            )
            defect_base = None
    if defect_base is not None:
        snapshot = copy.deepcopy(defect_base)
        target = next(row for row in snapshot["evidence_rows"] if row.get("modeOutcome") == "KnownFailure")
        target["failureReasons"] = ["未登记的额外失败"]
        _expect(
            evaluate(snapshot), "表现与登记基线不一致或未登记",
            "R-DEFECT-PRECISE(changed)", failures,
        )

        snapshot = copy.deepcopy(defect_base)
        target = next(row for row in snapshot["evidence_rows"] if row.get("modeOutcome") == "KnownFailure")
        target["modeOutcome"] = "Passed"
        target.pop("knownDefectLink", None)
        _expect(evaluate(snapshot), "RecoveredNeedsReview", "R-DEFECT-PRECISE(recovered)", failures)

        snapshot = copy.deepcopy(defect_base)
        index = next(
            i for i, row in enumerate(snapshot["evidence_rows"])
            if row.get("modeOutcome") == "KnownFailure"
        )
        snapshot["evidence_rows"].pop(index)
        _expect(
            evaluate(snapshot), "缺陷基线指向的用例未执行",
            "R-DEFECT-PRECISE(incomplete)", failures,
        )

    # R-STAGE：真实 Parse 负例把 manifest 预期改成 Compile/Execute 后必须失败
    stage_errors = run_stage_mutation_probe(base_snapshot.get("_manifest_path"), base_snapshot.get("_app"), base_snapshot.get("_repo"))
    failures.extend(stage_errors)

    for failure in failures:
        print(f"SELFTEST FAIL {failure}", file=sys.stderr)
    if not failures:
        print("门禁自检：R-COVERAGE / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-DECLARED / R-STAGE 反例全部检出")
    return 1 if failures else 0


def run_stage_mutation_probe(manifest_path: str | None, app: str | None, repo: str | None) -> list[str]:
    failures: list[str] = []
    if not manifest_path or not app or not repo:
        return ["R-STAGE: 缺少 --app/--manifest，无法执行真实阶段错位反例"]
    manifest = json.loads(Path(manifest_path).read_text(encoding="utf-8"))
    error_entry = next(
        (entry for entry in manifest.get("entries", [])
         if (entry.get("expectation") or {}).get("kind") == "error"
         and (entry.get("expectation") or {}).get("stage") == "Parse"),
        None,
    )
    if error_entry is None:
        return ["R-STAGE: manifest 中没有 Parse 负例，无法构造错位反例"]

    runner = Path(repo) / "tests" / "TestFiles" / "Conformance" / "run_conformance_tests.py"
    suite_root = Path(repo) / "tests" / "TestFiles" / "Conformance"
    with tempfile.TemporaryDirectory(prefix="o8_stage_probe_") as temp:
        temp_path = Path(temp)
        mutated = copy.deepcopy(manifest)
        target = next(entry for entry in mutated["entries"] if entry["id"] == error_entry["id"])
        target["expectation"]["stage"] = "Compile"
        mutated["entries"] = [target]
        # manifest 与被引用入口必须同目录，才能让 runner 正确读取负例源码
        for relative in [target["file"], *(target.get("resources") or [])]:
            source = suite_root / relative
            destination = temp_path / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(source.read_bytes())
        mutated_path = temp_path / "manifest.json"
        mutated_path.write_text(json.dumps(mutated, ensure_ascii=False), encoding="utf-8")
        result = subprocess.run(
            [sys.executable, str(runner), "--manifest", str(mutated_path), "--app", app],
            capture_output=True, text=True, timeout=180,
        )
        if result.returncode == 0:
            failures.append("R-STAGE: 阶段错位的 manifest 未被 CLI runner 拒绝")
        if "错误阶段不匹配" not in (result.stdout + result.stderr):
            failures.append("R-STAGE: CLI runner 未输出错误阶段不匹配诊断")
    return failures


def reconcile_snapshot(snapshot: dict) -> list[str]:
    errors: list[str] = []
    trx = snapshot["trx"]
    if trx["total"] <= 0:
        fail(errors, "TRX 发现的用例数为 0：必需套件未执行")
    if trx["failed"] > 0:
        fail(errors, f"TRX 存在失败用例: {trx['failed']}")
    if trx["skipped"] > 0:
        fail(errors, f"TRX 存在未执行用例: {trx['skipped']}（环境项必须声明为契约，不能 Skip）")

    plan, plan_case_ids, deferred, _, plan_errors = build_plan(
        snapshot["inventory"], snapshot["strict"], snapshot["expected_run_id"], snapshot["catalog_version"]
    )
    errors.extend(plan_errors)
    evidence_errors, _ = reconcile_evidence(
        snapshot["evidence_rows"], plan, snapshot["expected_run_id"], snapshot["catalog_version"],
        snapshot["strict"], deferred, snapshot.get("catalog_entry_ids"),
        snapshot.get("defect_entries"),
    )
    errors.extend(evidence_errors)
    errors.extend(reconcile_trx(
        trx, plan_case_ids, snapshot.get("source_case_ids"), deferred,
        {row.get("caseId") for row in snapshot["evidence_rows"] if row.get("caseId")},
    ))
    scenario_errors, _ = reconcile_scenarios(
        snapshot["scenario_catalog"], snapshot["inventory"], plan_case_ids, set(), snapshot["strict"]
    )
    errors.extend(scenario_errors)
    for name, catalog in (
        ("api-catalog.json", snapshot.get("api_catalog") or {"entries": []}),
        ("syntax-catalog.json", snapshot.get("syntax_catalog") or {"entries": []}),
    ):
        validate_catalog_references(
            catalog, name, snapshot.get("source_case_ids") or set(),
            snapshot.get("class_methods") or {}, trx.get("passed_names"), errors,
        )
    validate_stage_contract(snapshot["stage_vectors"], snapshot["manifest"], errors)
    return errors


# ---------------------------------------------------------------- main


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo-root", default=".")
    parser.add_argument("--trx", action="append", required=True, help="可重复传入多个 TRX")
    parser.add_argument("--output", default="conformance-artifacts")
    parser.add_argument("--inventory", default="TestResults/conformance-inventory.json")
    parser.add_argument("--scenario-catalog", default="tests/Catalog/scenario-catalog.json")
    parser.add_argument("--evidence", default="TestResults/conformance-evidence")
    parser.add_argument("--known-defects", default="tests/Catalog/known-defects.json")
    parser.add_argument("--run-id", default=None)
    parser.add_argument("--stage-vectors", default="tests/TestFiles/Conformance/stage-vectors.json")
    parser.add_argument("--manifest", default="tests/TestFiles/Conformance/manifest.json")
    parser.add_argument("--app", default=None, help="Old8Lang.App.dll，用于阶段错位反例探针")
    parser.add_argument("--strict", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()

    repo = Path(args.repo_root).resolve()
    output = Path(args.output).resolve()
    output.mkdir(parents=True, exist_ok=True)
    errors: list[str] = []

    catalog_dir = repo / "tests" / "Catalog"
    catalog_version = compute_catalog_version(catalog_dir)

    trx_paths = [Path(path).resolve() for path in args.trx]
    trx, trx_errors = parse_trx(trx_paths)
    errors.extend(trx_errors)

    inventory_path = Path(args.inventory).resolve()
    inventory = load_json(inventory_path, "本轮计划 inventory", errors)
    expected_run_id = args.run_id or (inventory or {}).get("runId") or "<missing-run-id>"

    evidence_path = Path(args.evidence).resolve()
    evidence_rows, evidence_load_errors = load_evidence(evidence_path)
    errors.extend(evidence_load_errors)

    scenario_catalog = load_json(Path(args.scenario_catalog).resolve(), "场景清单", errors)
    stage_document = load_json(Path(args.stage_vectors).resolve(), "阶段契约向量", errors)
    stage_vectors = (stage_document or {}).get("vectors") if stage_document else None

    manifest_summary, manifest_data = validate_manifest(
        Path(args.manifest).resolve(), Path(args.manifest).resolve().parent, errors
    )

    source_root = repo / "tests" / "Old8Lang.Tests.Conformance"
    source_case_ids, class_methods = scan_sources(source_root)
    api_catalog = load_catalog(catalog_dir / "api-catalog.json", "totalEntries", errors)
    syntax_catalog = load_catalog(catalog_dir / "syntax-catalog.json", "totalFeatures", errors)
    for name, catalog in (("api-catalog.json", api_catalog), ("syntax-catalog.json", syntax_catalog)):
        validate_catalog_references(
            catalog, name, source_case_ids, class_methods, trx.get("passed_names"), errors
        )
    catalog_entry_ids = {
        entry.get("id") for catalog in (api_catalog, syntax_catalog) for entry in catalog.get("entries", [])
    }
    defect_entries = load_conformance_defects(Path(args.known_defects).resolve(), errors)
    persisted_gap_ids = load_persisted_il_gaps(Path(args.known_defects).resolve(), errors)
    warnings: list[str] = []
    if args.strict and persisted_gap_ids:
        preview = ", ".join(persisted_gap_ids[:12]) + (" ..." if len(persisted_gap_ids) > 12 else "")
        warnings.append(
            f"严格档存在 {len(persisted_gap_ids)} 项已登记持久化 IL 校验缺口 "
            f"(persistedIlVerificationGaps，精确 CaseId 跳过 ILVerify): {preview}"
        )

    snapshot = {
        "trx": trx,
        "inventory": inventory,
        "evidence_rows": evidence_rows,
        "scenario_catalog": scenario_catalog,
        "stage_vectors": stage_vectors,
        "manifest": manifest_data,
        "expected_run_id": expected_run_id,
        "catalog_version": catalog_version,
        "strict": args.strict,
        "_manifest_path": str(Path(args.manifest).resolve()),
        "_app": str(Path(args.app).resolve()) if args.app else None,
        "_repo": str(repo),
        "source_case_ids": source_case_ids,
        "class_methods": class_methods,
        "api_catalog": api_catalog,
        "syntax_catalog": syntax_catalog,
        "catalog_entry_ids": catalog_entry_ids,
        "defect_entries": defect_entries,
        "persistedIlVerificationGaps": persisted_gap_ids,
        "_load_errors": bool(trx_errors or evidence_load_errors),
    }

    if args.self_test:
        if run_self_test(snapshot, errors) != 0:
            return 1

    plan, plan_case_ids, deferred, environment_report, plan_errors = build_plan(
        inventory, args.strict, expected_run_id, catalog_version
    )
    errors.extend(plan_errors)
    evidence_errors, evidence_stats = reconcile_evidence(
        evidence_rows, plan, expected_run_id, catalog_version, args.strict, deferred,
        catalog_entry_ids, defect_entries,
    )
    errors.extend(evidence_errors)
    errors.extend(reconcile_trx(
        trx, plan_case_ids, source_case_ids, deferred,
        {row.get("caseId") for row in evidence_rows if row.get("caseId")},
    ))
    scenario_errors, scenario_stats = reconcile_scenarios(scenario_catalog, inventory, plan_case_ids, set(), args.strict)
    errors.extend(scenario_errors)
    stage_stats = validate_stage_contract(stage_vectors, manifest_data, errors)

    execution_stats = summarize_scenario_execution(inventory, evidence_rows, expected_run_id)
    api_coverage = build_coverage(api_catalog)
    syntax_coverage = build_coverage(syntax_catalog)
    anchor_count = sum(
        path.read_text(encoding="utf-8", errors="ignore").count("differenceDocAnchor:")
        for path in source_root.rglob("*.cs")
    )

    unrun = []
    for catalog_name, catalog in (("api", api_catalog), ("syntax", syntax_catalog)):
        for entry in catalog.get("entries", []):
            if entry.get("status") in UNRUN_STATUSES:
                unrun.append(
                    {
                        "catalog": catalog_name,
                        "id": entry.get("id"),
                        "name": entry.get("name"),
                        "status": entry.get("status"),
                        "mappedCases": entry.get("mappedCases", []),
                        "knownDefectLink": entry.get("knownDefectLink")
                        or ("knownDifferences" if entry.get("knownDifferences") else None),
                    }
                )

    declared_scenarios = []
    for entry in (scenario_catalog or {}).get("entries", []):
        scenarios = [scenario for scenario in entry.get("scenarios", []) if scenario.get("status") == "declared"]
        if not scenarios:
            continue
        declared_scenarios.append(
            {
                "id": entry.get("id"),
                "name": entry.get("name"),
                "status": entry.get("status"),
                "reason": next((scenario.get("reason") for scenario in scenarios if scenario.get("reason")), None),
                "scenarioCount": len(scenarios),
                "scenarios": [scenario.get("id") for scenario in scenarios],
                "mappedCases": next(
                    (
                        catalog_entry.get("mappedCases") or []
                        for catalog in (api_catalog, syntax_catalog)
                        for catalog_entry in catalog.get("entries", [])
                        if catalog_entry.get("id") == entry.get("id")
                    ),
                    [],
                ),
            }
        )

    applicable = scenario_stats.get("applicable", 0) or 0
    scenario_stats["executionRate"] = round(execution_stats["executed"] / applicable, 4) if applicable else 0.0
    scenario_stats["correctPassRate"] = round(execution_stats["passed"] / applicable, 4) if applicable else 0.0
    scenario_stats["executedScenarios"] = execution_stats["executed"]
    scenario_stats["passedScenarios"] = execution_stats["passed"]

    coverage = {
        "runId": expected_run_id,
        "catalogVersion": catalog_version,
        "strict": args.strict,
        "trx": trx,
        "inventory": {
            "cases": len((inventory or {}).get("cases", [])),
            "caseModes": len(plan),
        },
        "evidence": evidence_stats,
        "scenarios": scenario_stats,
        "environmentDeferred": {
            "count": len(deferred),
            "cases": environment_report,
        },
        "stageContract": stage_stats,
        "persistedIlVerificationGaps": {
            "count": len(persisted_gap_ids),
            "caseIds": persisted_gap_ids,
            "strictPolicy": "warn" if args.strict else "registered-skip",
        },
        "syntax": syntax_coverage,
        "api": api_coverage,
        "fileManifest": manifest_summary,
        "declaredDifferences": {
            "differenceDocAnchors": anchor_count,
            "apiKnownDifferences": sum(1 for e in api_catalog.get("entries", []) if e.get("knownDifferences")),
            "syntaxKnownDifferences": sum(1 for e in syntax_catalog.get("entries", []) if e.get("knownDifferences")),
            "syntaxDocConflicts": sum(1 for e in syntax_catalog.get("entries", []) if e.get("docConflicts")),
        },
        "unrun": unrun,
        "uncoveredScenarios": scenario_stats.get("uncoveredByEntry", {}),
        "errors": errors,
    }
    (output / "coverage.json").write_text(json.dumps(coverage, ensure_ascii=False, indent=2), encoding="utf-8")

    report = build_report_lines(
        trx, inventory, evidence_stats, scenario_stats, execution_stats, stage_stats,
        manifest_summary, args.strict, errors, persisted_gap_ids, warnings,
    )
    (output / "conformance-report.md").write_text("\n".join(report) + "\n", encoding="utf-8")

    unrun_lines = ["# 未执行 / 特殊覆盖清单", ""]
    unrun_lines.extend([
        "## 本轮真实执行（对照）",
        "",
        f"- 证据记录: executed={evidence_stats['executed']} passed={evidence_stats['passed']} "
        f"knownFailure={len(evidence_stats['knownFailures'])} "
        f"supplemental={evidence_stats['supplemental']} missing={evidence_stats['missing']}",
        f"- 场景: executed={execution_stats['executed']} passed={execution_stats['passed']} "
        f"applicable={applicable}",
        f"- 仅声明/未执行目录项 {len(unrun)} 项：其声明用例均须在本轮 TRX 通过（R-DECLARED）",
        "",
    ])
    known_defect_items = [item for item in unrun if item["status"] == "MappedKnownDefect"]
    other_items = [item for item in unrun if item["status"] != "MappedKnownDefect"]
    unrun_lines.extend(["## 已知缺陷（声明为缺陷，不计为通过）", ""])
    if known_defect_items:
        for item in known_defect_items:
            link = f"（缺陷记录: {item['knownDefectLink']}）" if item["knownDefectLink"] else ""
            unrun_lines.append(
                f"- {item['id']} {item['name']} — 声明用例: {', '.join(item['mappedCases'])}{link}"
            )
    else:
        unrun_lines.append("- 无")
    unrun_lines.extend(["", "## 声明未执行 / 平台或环境限定", ""])
    if other_items:
        for item in other_items:
            unrun_lines.append(
                f"- [{item['status']}] {item['id']} {item['name']} — 声明用例: {', '.join(item['mappedCases'])}"
            )
    else:
        unrun_lines.append("- 无")
    unrun_lines.extend(["", "## 环境缺失待调度用例（不计入通过分子）", ""])
    if environment_report:
        for case_id, tags in sorted(environment_report.items()):
            unrun_lines.append(f"- {case_id}: 缺少 {', '.join(tags)}")
    else:
        unrun_lines.append("- 无")
    unrun_lines.extend(["", "## 场景级仅声明（scenario-catalog declared，逐入口分类）", ""])
    declared_known = [item for item in declared_scenarios if item["status"] == "MappedKnownDefect"]
    declared_env = [item for item in declared_scenarios if item["status"] == "MappedEnvironmentGated"]
    declared_other = [
        item for item in declared_scenarios
        if item["status"] not in {"MappedKnownDefect", "MappedEnvironmentGated"}
    ]
    unrun_lines.append(
        f"- 入口 {len(declared_scenarios)} 个：已知缺陷 {len(declared_known)} / 环境限定 {len(declared_env)} / "
        f"其他声明未执行 {len(declared_other)}"
    )
    for label, items in (("已知缺陷", declared_known), ("环境限定", declared_env), ("声明未执行", declared_other)):
        if not items:
            continue
        unrun_lines.append(f"- {label}:")
        for item in items:
            reason = f"；原因: {item['reason']}" if item["reason"] else ""
            cases = ", ".join(item["mappedCases"]) if item["mappedCases"] else "无声明用例"
            unrun_lines.append(
                f"  - {item['id']} {item['name']} — {item['scenarioCount']} 项场景；声明用例: {cases}{reason}"
            )
    unrun_lines.extend(["", "## 未覆盖场景（按入口，最多每入口 12 条）", ""])
    for entry_id, scenarios in sorted(scenario_stats.get("uncoveredByEntry", {}).items())[:400]:
        shown = ", ".join(scenarios[:12])
        suffix = " ..." if len(scenarios) > 12 else ""
        unrun_lines.append(f"- {entry_id}: {len(scenarios)} 项 — {shown}{suffix}")
    (output / "unrun.md").write_text("\n".join(unrun_lines) + "\n", encoding="utf-8")

    discrepancy_lines = ["# 计划 / 证据 / TRX 对账差异", ""]
    discrepancy_lines.extend(f"- {error}" for error in errors)
    if not errors:
        discrepancy_lines.append("- 无差异：计划、证据、TRX 与场景清单一致")
    (output / "discrepancy.md").write_text("\n".join(discrepancy_lines) + "\n", encoding="utf-8")

    if errors:
        print("conformance gate FAILED:", file=sys.stderr)
        for error in errors:
            print(f"  - {error}", file=sys.stderr)
        return 1
    print(
        f"conformance gate passed: {trx['passed']} tests, {len(unrun)} declared unrun entries, "
        f"scenarios mapped {scenario_stats['covered']}/{applicable}, executed {execution_stats['executed']}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
