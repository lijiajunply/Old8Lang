#!/usr/bin/env python3
"""P5 conformance gate: plan/evidence/TRX/scenario reconciliation and artifacts.

Gates (non-zero exit on failure):
  1. TRX exists, discovered > 0, failed == 0, skipped == 0.
  2. Inventory (本轮计划): unique CaseId, non-empty modes/scenarios, non-stale runId/catalogVersion.
  3. Evidence (逐 CaseId×Mode 记录): every planned item executed exactly once, same runId and
     catalogVersion, no unknown/duplicate/stale records; Failed/Blocked/SkippedEnvironment fail;
     KnownDefectRecovered and defect-linked Passed fail; KnownFailure fails in strict mode only.
     AwaitingBaseline (等待清洁基线) and Undecided (待裁定) are listed, never count as coverage, and
     fail in strict mode.
  4. TRX <-> plan: every planned CaseId appears as a passed Theory row; TRX case rows not in
     the plan are rejected (declaration-only Facts cannot satisfy coverage).
  5. Scenario coverage (scenario_coverage.py): computed from the catalogs, the plan and this run's
     evidence. Hand-written status is rejected; gaps outside coverage-gaps.json fail the gate, and
     --write-gaps only ever removes entries. scenario-dimensions.json catches deleted or unknown
     dimensions. coverage_history.py compares baseline, ledger and exemptions with Git history,
     so editing several of these files together cannot hide a gap.
  6. MODE_SUPPORT.md 每一行都绑定用例（mode_support.py），历史用例都登记了对应特性。
  7. Shared stage contract: stage-vectors.json structural coverage of Parse/Compile/Execute;
     manifest error stages stay inside the contract.
Artifacts (written to --output):
  coverage.json, scenarios.json, conformance-report.md, unrun.md, discrepancy.md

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
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

import coverage_history
import scenario_coverage

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

TRX_CASE_PARAM_RE = re.compile(r'caseId: "([^"]+)"(···)?')
TRX_CASE_DEF_RE = re.compile(r'caseDef:\s*ConformanceCase\s*\{\s*CaseId\s*=\s*([^,}]+?)\s*(?:,|\})')
MODES = ("Interpreter", "Il", "Vm", "VmRoundTrip", scenario_coverage.CLI_MODE)
CONTRACT_STAGES = ("Parse", "Compile", "Execute")
OUTCOMES = {"Passed", "Failed", "KnownFailure", "KnownDefectRecovered", "SkippedEnvironment", "Blocked",
            "AwaitingBaseline", "Undecided"}
ASSERTION_STATUSES = {"Passed", "Failed", "Blocked"}


def fail(errors: list[str], message: str) -> None:
    errors.append(message)


# ---------------------------------------------------------------- inputs


def compute_catalog_version(catalog_dir: Path) -> str:
    digest = hashlib.sha256()
    for name in ("syntax-catalog.json", "api-catalog.json"):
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
    if outcome in {"Passed", "KnownDefectRecovered", "Undecided"}:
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
        "awaiting": [],
        "awaitingPassed": [],
        "undecided": [],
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
        elif outcome == "AwaitingBaseline":
            if mode not in {"Vm", "VmRoundTrip"} or not row.get("awaitingDefect"):
                errors.append(f"只有 VM 与字节码往返可以等待清洁基线，且须写明缺陷编号: {case_id} [{mode}] ({source})")
            stats["awaitingPassed" if row.get("modePassed") else "awaiting"].append(f"{case_id} [{mode}]")
            if strict:
                errors.append(f"严格档不接受等待清洁基线的模式: {case_id} [{mode}] ({source})")
        elif outcome == "Undecided":
            stats["undecided"].append(f"{case_id} [{mode}]")
            if strict:
                errors.append(f"严格档不接受待裁定用例: {case_id} [{mode}] ({source})")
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


def validated_evidence_case_ids(
    rows: list[dict], expected_run_id: str, catalog_version: str
) -> set[str]:
    """本轮证据中可用于截断 CaseId 交叉核验的 CaseId 集合（fail closed）。

    证据必须全部同 runId、同 catalogVersion、后置检查通过、模式合法且没有重复模式记录，
    并至少有一条真正 Passed 且未挂已知缺陷的证据；陈旧/跨 run/未执行/失败/重复的记录
    不能为截断 TRX 行提供覆盖依据。
    """
    by_case: dict[str, list[dict]] = {}
    for row in rows:
        case_id = row.get("caseId")
        if isinstance(case_id, str) and case_id:
            by_case.setdefault(case_id, []).append(row)
    valid: set[str] = set()
    for case_id, items in by_case.items():
        modes: set[str] = set()
        has_passed = False
        ok = True
        for row in items:
            mode = row.get("mode")
            if not isinstance(mode, str) or not mode or mode in modes:
                ok = False
                break
            modes.add(mode)
            if row.get("runId") != expected_run_id or row.get("catalogVersion") != catalog_version:
                ok = False
                break
            if row.get("postconditionsPassed") is not True:
                ok = False
                break
            outcome = row.get("modeOutcome")
            if outcome not in OUTCOMES or outcome in {"Failed", "Blocked", "SkippedEnvironment"}:
                ok = False
                break
            if outcome == "Passed":
                if row.get("knownDefectLink"):
                    ok = False
                    break
                has_passed = True
        if ok and has_passed:
            valid.add(case_id)
    return valid


def extract_trx_case_ids(
    trx: dict,
    required_case_ids: set[str],
    evidence_case_ids: set[str] | None,
) -> tuple[set[str], list[str]]:
    """从已通过 TRX 行提取完整 CaseId；xUnit 截断项只在可唯一还原时恢复。

    恢复条件（全部满足，否则 fail closed，不把任何截断前缀或猜测 ID 计作覆盖）：
    - 同一真实 Passed 行里 caseId 参数紧跟显式截断标记 ``···``；
    - 该行只有一个 caseId 参数，且恰有一个结构化的 ``caseDef...CaseId = 完整ID``；
    - 完整 ID 以前缀开头且严格更长；
    - 完整 ID 属于本轮必需计划（非延迟）且存在于本轮已验证证据中；
    - 同一完整 ID 没有重复通过行/与其他完整行冲突。
    """
    errors: list[str] = []
    extracted: set[str] = set()
    normal_ids: set[str] = set()
    recovered: list[tuple[str, str]] = []
    passed_names = trx.get("passed_names", [])
    if not isinstance(passed_names, list):
        return extracted, ["TRX passed_names 格式非法"]
    for raw_name in passed_names:
        if not isinstance(raw_name, str):
            errors.append("TRX 通过行 testName 格式非法")
            continue
        params = list(TRX_CASE_PARAM_RE.finditer(raw_name))
        if not params:
            continue
        if len(params) != 1:
            errors.append(
                f"TRX 通过行包含多个 caseId 参数（{len(params)} 个），存在歧义，拒绝提取: {raw_name[:160]}"
            )
            continue
        match = params[0]
        case_id, marker = match.group(1), match.group(2)
        structured = [value.strip() for value in TRX_CASE_DEF_RE.findall(raw_name) if value.strip()]
        if marker is None:
            if len(structured) > 1 or (len(structured) == 1 and structured[0] != case_id):
                errors.append(
                    f"TRX caseId 与结构化 CaseId 不一致或存在多个结构化值（无截断标记）: {case_id}"
                )
                continue
            normal_ids.add(case_id)
            continue
        if not case_id:
            errors.append("TRX 截断 CaseId 前缀为空，拒绝恢复")
            continue
        if len(structured) != 1:
            errors.append(
                f"TRX 截断 CaseId {case_id!r} 缺少唯一完整结构化 CaseId（发现 {len(structured)} 个），不能计作覆盖"
            )
            continue
        full_id = structured[0]
        if not full_id.startswith(case_id) or len(full_id) <= len(case_id):
            errors.append(
                f"TRX 截断 CaseId 前缀冲突或伪造: {case_id!r} -> {full_id!r}，不能计作覆盖"
            )
            continue
        if full_id not in required_case_ids:
            errors.append(
                f"TRX 截断 CaseId 完整 ID 不属于本轮必需计划: {full_id}（前缀 {case_id}）"
            )
            continue
        if not evidence_case_ids or full_id not in evidence_case_ids:
            errors.append(
                f"TRX 截断 CaseId 完整 ID 缺少本轮已验证证据: {full_id}（前缀 {case_id}）"
            )
            continue
        recovered.append((case_id, full_id))

    recovered_counts: dict[str, int] = {}
    for _, full_id in recovered:
        recovered_counts[full_id] = recovered_counts.get(full_id, 0) + 1
    for prefix, full_id in recovered:
        if recovered_counts[full_id] > 1:
            errors.append(f"TRX 截断 CaseId 存在重复通过行，不能计作覆盖: {full_id}（前缀 {prefix}）")
            continue
        if full_id in normal_ids:
            errors.append(f"TRX 截断 CaseId 与其他完整通过行重复，不能计作覆盖: {full_id}（前缀 {prefix}）")
            continue
        extracted.add(full_id)
    extracted.update(normal_ids)
    return extracted, errors


def reconcile_trx(
    trx: dict,
    case_ids: set[str],
    known_case_ids: set[str] | None = None,
    deferred_case_ids: set[str] | None = None,
    evidence_case_ids: set[str] | None = None,
) -> list[str]:
    """计划 → TRX 通过行必须齐全；TRX → 计划/证据 之外的行视为旧产物。"""
    errors: list[str] = []
    required = case_ids - (deferred_case_ids or set())
    trx_case_ids, extract_errors = extract_trx_case_ids(trx, required, evidence_case_ids)
    errors.extend(extract_errors)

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
    coverage: dict,
    stage_stats: dict,
    manifest_summary: dict,
    strict: bool,
    errors: list[str],
    persisted_gap_ids: list[str] | None = None,
    warnings: list[str] | None = None,
) -> list[str]:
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
                f"- 不算覆盖: 等待 VM 清洁基线 {len(evidence_stats['awaiting'])} 个模式"
                f"（另有 {len(evidence_stats['awaitingPassed'])} 个已通过，可在基线就绪后转正），"
                f"待裁定 {len(evidence_stats['undecided'])} 个模式",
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
            f"- 共享文件清单: entries={manifest_summary.get('entries')} resources={manifest_summary.get('resources')}",
            f"- 阶段契约向量: {stage_stats['vectors']} 条，覆盖 {', '.join(stage_stats['stages'])}",
            f"- 持久化 IL 校验缺口: cases={len(persisted_gap_ids or [])} (persistedIlVerificationGaps；按精确 CaseId 跳过 ILVerify，非静默通过)",
            "- 未预期跨模式差异由 ConformanceRunner 的差分比较直接判失败，本报告不重复计算。",
            "",
            "## 场景覆盖（由本轮证据计算）",
            "",
            *scenario_coverage.report_lines(coverage),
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


def scan_case_ids(source_root: Path) -> set[str]:
    case_re = re.compile(r'CaseId\s*=\s*"([^"]+)"')
    return {
        case_id
        for path in source_root.rglob("*.cs")
        for case_id in case_re.findall(path.read_text(encoding="utf-8", errors="ignore"))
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
    failures.extend(run_trx_probe())
    if base_snapshot.get("_load_errors"):
        return 1
    if not (base_snapshot.get("inventory") or {}).get("cases"):
        print("SELFTEST FAIL 缺少 inventory，无法执行反例", file=sys.stderr)
        return 1
    if not base_snapshot.get("evidence_rows"):
        print("SELFTEST FAIL 缺少证据记录，无法执行反例", file=sys.stderr)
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

    # R-COVERAGE：未登记维度、删除唯一用例、过期基线、手写状态、“由别处覆盖”的豁免、引用未登记特性
    def first_covered(snapshot: dict) -> dict:
        coverage = compute_snapshot_coverage(snapshot)
        return next(
            s for entry in coverage["entries"] for s in entry["scenarios"]
            if s["status"] == scenario_coverage.COVERED and len(s["caseIds"]) == 1
        )

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["syntax_catalog"]["entries"].append(
        {"id": "SYN-SELFTEST-001", "name": "自检语法", "applicableDimensions": ["normal"], "excludedDimensions": {}})
    _expect(evaluate(snapshot), "新增覆盖缺口: SYN-SELFTEST-001:normal", "R-COVERAGE(new-syntax)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["syntax_catalog"]["entries"].append(
        {"id": "SYN-SELFTEST-002", "name": "自检语法", "applicableDimensions": ["negative"], "excludedDimensions": {}})
    _expect(evaluate(snapshot), "SYN-SELFTEST-002 缺少必需维度", "R-COVERAGE(missing-dimension)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    target = first_covered(snapshot)
    snapshot["inventory"]["cases"] = [
        case for case in snapshot["inventory"]["cases"] if case["caseId"] != target["caseIds"][0]]
    _expect(evaluate(snapshot), f"新增覆盖缺口: {target['id']}", "R-COVERAGE(removed-case)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["gap_baseline"] = set(snapshot["gap_baseline"]) | {first_covered(snapshot)["id"]}
    _expect(evaluate(snapshot), "缺口基线过期", "R-COVERAGE(stale-baseline)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["syntax_catalog"]["entries"][0]["status"] = "Mapped"
    _expect(evaluate(snapshot), "含手写覆盖状态字段 status", "R-COVERAGE(handwritten)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    entry = snapshot["syntax_catalog"]["entries"][0]
    entry["excludedDimensions"] = {entry["applicableDimensions"][0]: "由文件桥接共享入口覆盖。"}
    _expect(evaluate(snapshot), "的豁免理由无效", "R-COVERAGE(invalid-exemption)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["inventory"]["cases"][0]["scenarioIds"] = ["SYN-UNKNOWN-999:normal"]
    _expect(evaluate(snapshot), "用例引用了未登记的特性", "R-COVERAGE(unknown-feature)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["ebnf_rules"] = set(snapshot["ebnf_rules"]) | {"selfTestStatement"}
    _expect(evaluate(snapshot), "EBNF 规则未归属任何特性: selfTestStatement", "R-COVERAGE(new-ebnf-rule)", failures)

    # R-DIMENSION：删除已覆盖维度、删除缺口维度并同步改基线、降级为补充证据、错误维度、悬空补充场景
    def drop_dimension(snapshot: dict, scenario_id: str) -> None:
        entry_id, dimension = scenario_id.split(":", 1)
        for catalog in (snapshot["syntax_catalog"], snapshot["api_catalog"]):
            for entry in catalog["entries"]:
                if entry["id"] == entry_id:
                    entry["applicableDimensions"].remove(dimension)

    snapshot = copy.deepcopy(base_snapshot)
    covered_id = first_covered(snapshot)["id"]
    drop_dimension(snapshot, covered_id)
    found = evaluate(snapshot)
    _expect(found, f"已登记的维度被删除: {covered_id}", "R-DIMENSION(deleted-covered)", failures)
    _expect(found, "用例引用了已删除的维度", "R-DIMENSION(deleted-reference)", failures)

    entry_id, dimension = covered_id.split(":", 1)
    snapshot["dimension_ledger"]["supplementary"].setdefault(entry_id, []).append(dimension)
    _expect(evaluate(snapshot), "登记过的维度不能降级为补充证据", "R-DIMENSION(demoted)", failures)

    if base_snapshot["gap_baseline"]:
        snapshot = copy.deepcopy(base_snapshot)
        gap_id = min(snapshot["gap_baseline"])
        drop_dimension(snapshot, gap_id)
        snapshot["gap_baseline"].discard(gap_id)
        _expect(evaluate(snapshot), f"已登记的维度被删除: {gap_id}", "R-DIMENSION(deleted-gap)", failures)
        for record in (" ", "自检：语义上不存在，无法构造", {"kind": "other", "reason": "自检理由，长度足够用于检查"}):
            snapshot["dimension_ledger"]["retired"][gap_id] = record
            _expect(evaluate(snapshot), f"撤销记录无效: {gap_id}", f"R-DIMENSION(retired {record!r})", failures)

    snapshot = copy.deepcopy(base_snapshot)
    explicit_case = next(c for c in snapshot["inventory"]["cases"] if c.get("hasExplicitScenarioIds"))
    wrong_id = explicit_case["scenarioIds"][0].split(":", 1)[0] + ":selftest_wrong_dimension"
    explicit_case["scenarioIds"].append(wrong_id)
    _expect(evaluate(snapshot), f"用例引用了未声明的维度: {explicit_case['caseId']} -> {wrong_id}", "R-DIMENSION(unknown)", failures)

    # 显式引用推导维度名同样必须声明；只有自动推导的附注可以例外。
    snapshot = copy.deepcopy(base_snapshot)
    derived_case = next(
        (c for c in snapshot["inventory"]["cases"] if not c.get("hasExplicitScenarioIds")
         and any(s in set(compute_snapshot_coverage(snapshot)["extraScenarios"]) for s in c["scenarioIds"])), None)
    if derived_case:
        derived_case["hasExplicitScenarioIds"] = True
        _expect(evaluate(snapshot), f"用例引用了未声明的维度: {derived_case['caseId']}", "R-DIMENSION(explicit-derived)", failures)

    snapshot = copy.deepcopy(base_snapshot)
    snapshot["dimension_ledger"]["supplementary"]["SYN-LEX-001"] = ["selftest_unused"]
    _expect(evaluate(snapshot), "补充场景没有任何用例: SYN-LEX-001:selftest_unused", "R-DIMENSION(dangling)", failures)

    failures.extend(run_baseline_probe(base_snapshot))
    failures.extend(run_history_probe(base_snapshot))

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
        print("门禁自检：R-COVERAGE / R-DIMENSION / R-BASELINE / R-HISTORY / R-DEFECT / R-DEFECT-PRECISE / R-EVIDENCE / R-ASSERTION / R-STAGE 反例全部检出")
    return 1 if failures else 0


def run_trx_probe() -> list[str]:
    """真实 xUnit 截断结构的正例与 fail-closed 反例（独立于真实产物，可在 --self-test 中运行）。"""
    failures: list[str] = []
    real_cases = (
        ("ARG-API-GLB-017-CreateCancellationTokenSource-Extr", "ARG-API-GLB-017-CreateCancellationTokenSource-Extra"),
        ("ARG-API-GLB-020-DisposeCancellationTokenSource-Nul", "ARG-API-GLB-020-DisposeCancellationTokenSource-Null"),
        ("ARG-API-GLB-020-DisposeCancellationTokenSource-Mis", "ARG-API-GLB-020-DisposeCancellationTokenSource-Missing"),
        ("ARG-API-GLB-035-CountDownLatchWaitTimeout-WrongTyp", "ARG-API-GLB-035-CountDownLatchWaitTimeout-WrongType"),
        ("ARG-API-GLB-041-CyclicBarrierGetParticipantCount-E", "ARG-API-GLB-041-CyclicBarrierGetParticipantCount-Extra"),
    )
    suite = "Old8Lang.Tests.Conformance.Combinatorial.Matrix.ApiArgumentMatrixTests.InvalidArguments_RaiseCatchableLanguageError"

    def theory_name(prefix: str, *, marker: bool = True, case_defs: tuple[str, ...] = (),
                    extra_case_id: str | None = None) -> str:
        case_id_part = f'caseId: "{prefix}"' + ("···" if marker else "")
        if extra_case_id is not None:
            case_id_part += f', caseId: "{extra_case_id}"'
        blocks = "".join(
            f", caseDef: ConformanceCase {{ CaseId = {full}, FeatureIds = System.String[], "
            f"ApiIds = <>z__ReadOnlySingleElementList`1[System.String], ScenarioIds = System.String[], "
            f"FileName = case.old8 }}"
            for full in case_defs
        )
        return f"{suite}({case_id_part}{blocks})"

    def write_trx(root: Path, label: str, rows: list[tuple[str, str]]) -> Path:
        test_run = ET.Element("TestRun")
        results = ET.SubElement(test_run, "Results")
        total = executed = passed = failed = skipped = 0
        for name, outcome in rows:
            total += 1
            if outcome == "Passed":
                executed += 1
                passed += 1
            elif outcome == "Failed":
                executed += 1
                failed += 1
            else:
                skipped += 1
            ET.SubElement(results, "UnitTestResult", {"testName": name, "outcome": outcome})
        summary = ET.SubElement(test_run, "ResultSummary")
        ET.SubElement(summary, "Counters", {
            "total": str(total), "executed": str(executed), "passed": str(passed),
            "failed": str(failed), "notExecuted": str(skipped),
        })
        path = root / f"{label}.trx"
        path.write_bytes(ET.tostring(test_run, encoding="utf-8", xml_declaration=True))
        return path

    def run_case(root: Path, label: str, rows: list[tuple[str, str]], required: set[str],
                 evidence: set[str] | None) -> tuple[dict, list[str]]:
        path = write_trx(root, label, rows)
        trx, load_errors = parse_trx([path])
        if load_errors:
            failures.append(f"R-TRX({label}): 合成 TRX 解析失败 {load_errors}")
        return trx, reconcile_trx(trx, required, None, set(), evidence)

    with tempfile.TemporaryDirectory(prefix="o8_trx_probe_") as temp:
        root = Path(temp)
        for prefix, full in real_cases:
            name = theory_name(prefix, marker=True, case_defs=(full,))
            trx, errors = run_case(root, f"ok-{prefix[-8:]}", [(name, "Passed")], {full}, {full})
            if errors:
                failures.append(f"R-TRX(real-format): {full} 未被真实结构恢复: {errors}")
            if trx.get("total") != 1 or trx.get("passed") != 1:
                failures.append(f"R-TRX(real-format): {full} 计数不符 {trx.get('total')}/{trx.get('passed')}")

        # 前缀冲突：结构化 ID 虽是计划内且已举证，仍不得替代前缀不符的行。
        other = "ARG-API-GLB-041-CyclicBarrierGetParticipantCount-Other"
        name = theory_name("ARG-API-GLB-041-CyclicBarrierGetParticipantCount-E", marker=True, case_defs=(other,))
        _, errors = run_case(root, "conflict", [(name, "Passed")], {other}, {other})
        _expect(errors, "前缀冲突", "R-TRX(conflict)", failures)

        # 无显式截断标记：不能靠 CaseId 前缀/结构化值猜测。
        prefix, full = real_cases[-1]
        name = theory_name(prefix, marker=False, case_defs=(full,))
        _, errors = run_case(root, "no-marker", [(name, "Passed")], {full}, {full})
        _expect(errors, "无截断标记", "R-TRX(no-marker)", failures)
        _expect(errors, "TRX 缺少", "R-TRX(no-marker-missing)", failures)

        # 未知完整 ID。
        unknown = "ARG-API-GLB-041-CyclicBarrierGetParticipantCount-Extraunknown"
        name = theory_name(prefix, marker=True, case_defs=(unknown,))
        _, errors = run_case(root, "unknown", [(name, "Passed")], {full}, {full})
        _expect(errors, "不属于本轮必需计划", "R-TRX(unknown)", failures)

        # 歧义：同一行出现两个结构化 CaseId（含两个不同完整 ID，均匹配前缀）。
        ambiguous = "ARG-API-GLB-041-CyclicBarrierGetParticipantCount-Extra2"
        name = theory_name(prefix, marker=True, case_defs=(full, ambiguous))
        _, errors = run_case(root, "ambiguous", [(name, "Passed")], {full, ambiguous}, {full, ambiguous})
        _expect(errors, "缺少唯一完整结构化 CaseId", "R-TRX(ambiguous)", failures)

        # 缺结构化 CaseId（或位于另一行）。
        name = theory_name(prefix, marker=True, case_defs=())
        _, errors = run_case(root, "missing-case-def", [(name, "Passed")], {full}, {full})
        _expect(errors, "缺少唯一完整结构化 CaseId", "R-TRX(missing-case-def)", failures)
        other_row = f"SomeSuite.Other(caseDef: ConformanceCase {{ CaseId = {full} }})"
        _, errors = run_case(root, "other-row-case-def", [(name, "Passed"), (other_row, "Passed")], {full}, {full})
        _expect(errors, "缺少唯一完整结构化 CaseId", "R-TRX(other-row-case-def)", failures)

        # 缺证据 / 跨 run 证据 / 重复证据均不得作为截断恢复依据。
        name = theory_name(prefix, marker=True, case_defs=(full,))
        _, errors = run_case(root, "missing-evidence", [(name, "Passed")], {full}, set())
        _expect(errors, "缺少本轮已验证证据", "R-TRX(missing-evidence)", failures)
        base_row = {
            "caseId": full, "mode": "Interpreter", "modeOutcome": "Passed", "runId": "r1",
            "catalogVersion": "v1", "postconditionsPassed": True,
        }
        stale_row = base_row | {"runId": "r0"}
        duplicate_row = base_row | {"mode": "Interpreter"}
        if validated_evidence_case_ids([stale_row], "r1", "v1") != set():
            failures.append("R-TRX(cross-run): 跨 run 证据被验证集合接受")
        if validated_evidence_case_ids([base_row, duplicate_row], "r1", "v1") != set():
            failures.append("R-TRX(duplicate-evidence): 重复证据被验证集合接受")
        _, errors = run_case(root, "cross-run", [(name, "Passed")], {full},
                             validated_evidence_case_ids([stale_row], "r1", "v1"))
        _expect(errors, "缺少本轮已验证证据", "R-TRX(cross-run)", failures)

        # 非 Passed / 未执行行不进入 passed_names，必须报缺少。
        name = theory_name(prefix, marker=False, case_defs=(full,))
        trx, errors = run_case(root, "failed-row", [(name, "Failed")], {full}, {full})
        if trx.get("failed") != 1 or trx.get("passed") != 0:
            failures.append(f"R-TRX(not-passed): 失败行计数不符 {trx.get('failed')}/{trx.get('passed')}")
        _expect(errors, "TRX 缺少", "R-TRX(not-passed)", failures)

        # 旧产物：通过行不属于本轮计划/证据/已有用例。
        old_name = theory_name("OLD-ARG-001", marker=False)
        _, errors = run_case(root, "old-trx", [(old_name, "Passed")], {full}, {full})
        _expect(errors, "TRX 出现套件中不存在的用例", "R-TRX(old-trx)", failures)

        # 多 caseId 参数 / 重复通过行。
        name = theory_name(prefix, marker=True, case_defs=(full,), extra_case_id="ARG-API-GLB-041-Extra")
        _, errors = run_case(root, "multi-param", [(name, "Passed")], {full}, {full})
        _expect(errors, "多个 caseId 参数", "R-TRX(multi-param)", failures)
        name = theory_name(prefix, marker=True, case_defs=(full,))
        _, errors = run_case(root, "duplicate-row", [(name, "Passed"), (name, "Passed")], {full}, {full})
        _expect(errors, "重复通过行", "R-TRX(duplicate-row)", failures)
    return failures


def run_baseline_probe(base_snapshot: dict) -> list[str]:
    """R-BASELINE：真实运行 --write-gaps，任何失败路径都不得改动基线，成功时只能移除条目。"""
    failures: list[str] = []
    with tempfile.TemporaryDirectory(prefix="o8_baseline_probe_") as temp:
        root = Path(temp)
        baseline_path = root / "gaps.json"
        inventory_path = root / "inventory.json"

        def write_gaps(label: str, inventory: dict | None, gaps: set[str], raw: str | None = None) -> tuple[int, str, bytes, bytes]:
            if raw is None:
                scenario_coverage.write_baseline(baseline_path, gaps)
            else:
                baseline_path.write_text(raw, encoding="utf-8")
            inventory_path.unlink(missing_ok=True)
            if inventory is not None:
                inventory_path.write_text(json.dumps(inventory, ensure_ascii=False), encoding="utf-8")
            before = baseline_path.read_bytes()
            command = [sys.executable, "-B", str(Path(__file__).resolve()), "--repo-root", base_snapshot["_repo"]]
            for path in base_snapshot["_trx_paths"]:
                command += ["--trx", path]
            command += [
                "--inventory", str(inventory_path), "--evidence", base_snapshot["_evidence_path"],
                "--run-id", base_snapshot["expected_run_id"], "--coverage-gaps", str(baseline_path),
                "--output", str(root / label), "--write-gaps",
            ]
            result = subprocess.run(command, capture_output=True, text=True, timeout=180, cwd=base_snapshot["_repo"])
            return result.returncode, result.stdout + result.stderr, before, baseline_path.read_bytes()

        # 以本轮真实缺口为起点，使探针不依赖仓库基线是否已更新。
        coverage = compute_snapshot_coverage(base_snapshot)
        gaps = scenario_coverage.gap_ids(coverage)
        inventory = base_snapshot["inventory"]
        scenario_count = {case["caseId"]: len(case["scenarioIds"]) for case in inventory["cases"]}
        # 目标用例还关联其他场景，解除关联后只会产生一个新缺口，不会触发别的错误。
        covered = next(
            s for entry in coverage["entries"] for s in entry["scenarios"]
            if s["status"] == scenario_coverage.COVERED and len(s["caseIds"]) == 1 and scenario_count[s["caseIds"][0]] > 1)
        unlinked = copy.deepcopy(inventory)
        for case in unlinked["cases"]:
            if case["caseId"] == covered["caseIds"][0]:
                case["scenarioIds"].remove(covered["id"])
        for label, plan, raw, reason in (
            ("new-gap", unlinked, None, f"新增覆盖缺口: {covered['id']}"),
            ("missing-inventory", None, None, "本轮计划 inventory不存在"),
            ("invalid-baseline", inventory, '{"gaps": "broken"}', "缺口基线无法读取"),
        ):
            code, output, before, after = write_gaps(label, plan, gaps, raw)
            if code == 0 or reason not in output:
                failures.append(f"R-BASELINE({label}): --write-gaps 未以“{reason}”失败（exit={code}）")
            if before != after:
                failures.append(f"R-BASELINE({label}): 失败时仍改写了基线")

        # 给一条通过的用例补上某个缺口的关联，该缺口应当且只有它被移除。
        if gaps:
            filled = min(gaps)
            linked = copy.deepcopy(inventory)
            next(c for c in linked["cases"] if c["caseId"] == covered["caseIds"][0])["scenarioIds"].append(filled)
            code, _, _, after = write_gaps("shrink", linked, gaps)
            if code != 0 or set(json.loads(after)["gaps"]) != gaps - {filled}:
                failures.append(f"R-BASELINE(shrink): 未能只移除已补上的缺口（exit={code}）")

        # 写入中途失败时保留原文件，且不遗留临时文件。
        before = baseline_path.read_bytes()
        original_replace = os.replace
        os.replace = lambda *_: (_ for _ in ()).throw(OSError("自检注入失败"))
        try:
            scenario_coverage.write_baseline(baseline_path, set())
            failures.append("R-BASELINE(atomic): 注入的替换失败被吞掉")
        except OSError:
            pass
        finally:
            os.replace = original_replace
        if baseline_path.read_bytes() != before or list(root.glob(".gaps.json.*")):
            failures.append("R-BASELINE(atomic): 写入失败后基线被改动或遗留临时文件")
    return failures


def run_history_probe(base_snapshot: dict) -> list[str]:
    """R-HISTORY：在临时仓库视图中修改清单、基线与台账，再真实运行本脚本。

    临时目录以 .git 文件指向原仓库，只读取历史；同时核对合法变更不会被误报。
    """
    failures: list[str] = []
    repo = Path(base_snapshot["_repo"])
    names = {"syntax": "syntax-catalog.json", "api": "api-catalog.json", "ledger": "scenario-dimensions.json", "gaps": "coverage-gaps.json"}
    git_dir = subprocess.run(
        ["git", "-C", str(repo), "rev-parse", "--absolute-git-dir"], capture_output=True, text=True, check=True).stdout.strip()
    coverage = compute_snapshot_coverage(base_snapshot)
    # 语法入口优先，不足时取 API 入口。只取没有任何用例的缺口，且所属入口的 normal 已覆盖：
    # 删除 normal 会先触发“缺少必需维度”，删除有用例的维度会先触发引用检查，都会掩盖要验证的规则。
    targets = []
    for entry in coverage["entries"]:
        unbound = [s["id"] for s in entry["scenarios"] if s["status"] == scenario_coverage.GAP and not s["caseIds"]]
        if unbound and any(s["id"].endswith(":normal") and s["status"] == scenario_coverage.COVERED for s in entry["scenarios"]):
            targets.append(unbound[-1])
    targets = targets[:3]
    passing = next(
        s for entry in coverage["entries"] if entry["kind"] == "syntax" for s in entry["scenarios"]
        if s["status"] == scenario_coverage.COVERED)

    def entry_of(files: dict, scenario_id: str) -> dict:
        return next(e for name in ("syntax", "api") for e in files[name]["entries"] if e["id"] == scenario_id.split(":")[0])

    def drop(files: dict, scenario_id: str) -> None:
        entry_of(files, scenario_id)["applicableDimensions"].remove(scenario_id.split(":", 1)[1])
        files["gaps"]["gaps"].remove(scenario_id)

    def register(files: dict, entry_id: str, dimensions: list[str]) -> None:
        files["ledger"]["registered"][entry_id] = sorted({*files["ledger"]["registered"].get(entry_id, []), *dimensions})

    # ---- 应当被拦截
    def grow_baseline(files: dict, _: dict) -> None:
        dimensions = ["boundary", "normal"]
        files["syntax"]["entries"].append(
            {"id": "SYN-SELFTEST-900", "name": "自检语法", "ebnfRules": [], "applicableDimensions": dimensions, "excludedDimensions": {}})
        files["syntax"]["summary"]["totalFeatures"] += 1
        register(files, "SYN-SELFTEST-900", dimensions)
        files["gaps"]["gaps"] += [f"SYN-SELFTEST-900:{d}" for d in dimensions]

    def exempt(reason: str):
        def apply(files: dict, _: dict) -> None:
            entry_of(files, targets[0])["excludedDimensions"][targets[0].split(":", 1)[1]] = reason
            files["gaps"]["gaps"].remove(targets[0])
        return apply

    def retire(reason: object):
        def apply(files: dict, _: dict) -> None:
            drop(files, targets[1])
            files["ledger"]["retired"][targets[1]] = reason
        return apply

    def erase(files: dict, _: dict) -> None:
        drop(files, targets[2])
        entry_id, dimension = targets[2].split(":", 1)
        files["ledger"]["registered"][entry_id].remove(dimension)

    def combined(files: dict, inventory: dict) -> None:
        for apply in (grow_baseline, exempt(""), retire("由其他用例覆盖"), erase):
            apply(files, inventory)

    # ---- 应当放行
    def bind(inventory: dict, scenario_id: str) -> None:
        next(c for c in inventory["cases"] if c["caseId"] in passing["caseIds"])["scenarioIds"].append(scenario_id)

    def add_covered(files: dict, inventory: dict) -> None:
        entry_id = passing["id"].split(":")[0]
        entry_of(files, passing["id"])["applicableDimensions"].append("selftest_added")
        register(files, entry_id, ["selftest_added"])
        bind(inventory, f"{entry_id}:selftest_added")

    def replace_gap(files: dict, inventory: dict) -> None:
        entry_id = targets[1].split(":")[0]
        drop(files, targets[1])
        entry_of(files, targets[1])["applicableDimensions"].append("selftest_split")
        register(files, entry_id, ["selftest_split"])
        files["ledger"]["retired"][targets[1]] = {
            "kind": "replaced", "by": [f"{entry_id}:selftest_split"], "reason": "自检：原维度改名，范围不变，另列新名称"}
        bind(inventory, f"{entry_id}:selftest_split")

    grown = "缺口基线只减不增，SYN-SELFTEST-900:normal"
    variants: list[tuple[str, object, list[str] | None]] = [
        ("control", lambda *_: None, None),
        ("covered-dimension-added", add_covered, None),
        ("baseline-grown", grow_baseline, [grown]),
        ("no-git", lambda *_: None, ["历史校验无法完成"]),
    ]
    if len(targets) == 3:
        variants += [
            ("dimension-replaced", replace_gap, None),
            ("exempt-empty", exempt(""), ["的豁免理由为空或过短", f"豁免只减不增，{targets[0]}"]),
            ("exempt-elsewhere", exempt("由 normal 用例覆盖，无需单独断言。"), [f"豁免只减不增，{targets[0]}"]),
            ("retired-text", retire("由其他用例覆盖"), [f"撤销记录无效: {targets[1]}"]),
            ("retired-shared-entry", retire({"kind": "replaced", "by": [f"{targets[1].split(':')[0]}:normal"], "reason": "共享入口已经有对应的用例说明"}),
             ["不能借用原有维度"]),
            ("erased-everywhere", erase, [f"维度台账只增不减，{targets[2]}"]),
            ("combined", combined, [grown, f"豁免只减不增，{targets[0]}", f"撤销记录无效: {targets[1]}", f"维度台账只增不减，{targets[2]}"]),
        ]
    else:
        print("R-HISTORY: 有缺口的入口不足 3 个，缺口类变体改由 test_coverage_history.py 单独验证")

    with tempfile.TemporaryDirectory(prefix="o8_history_probe_") as temp:
        root = Path(temp).resolve() / "repo"
        ignore = shutil.ignore_patterns("bin", "obj", "TestResults")
        for relative in ("tests/Catalog", "tests/Old8Lang.Tests.Conformance", "tests/TestFiles/Conformance", "libs",
                         "Old8Lang.Modules.Official"):
            shutil.copytree(repo / relative, root / relative, ignore=ignore)
        (root / "Docs").mkdir()
        for document in ("Old8Lang.ebnf", "MODE_SUPPORT.md"):
            shutil.copyfile(repo / "Docs" / document, root / "Docs" / document)
        catalog_dir = root / "tests" / "Catalog"
        original = {key: (catalog_dir / name).read_text(encoding="utf-8") for key, name in names.items()}
        for label, mutate, expected in variants:
            files = {key: json.loads(text) for key, text in original.items()}
            inventory = copy.deepcopy(base_snapshot["inventory"])
            mutate(files, inventory)
            for key, name in names.items():
                (catalog_dir / name).write_text(json.dumps(files[key], ensure_ascii=False), encoding="utf-8")
            # 等价于修改后重跑测试：计划与证据都换成新的清单版本。
            version = inventory["catalogVersion"] = compute_catalog_version(catalog_dir)
            rows = [{k: v for k, v in row.items() if k != "_source"} | {"catalogVersion": version} for row in base_snapshot["evidence_rows"]]
            work = root.parent / label
            work.mkdir()
            (work / "inventory.json").write_text(json.dumps(inventory, ensure_ascii=False), encoding="utf-8")
            (work / "evidence.jsonl").write_text("\n".join(json.dumps(row, ensure_ascii=False) for row in rows), encoding="utf-8")
            pointer = root / ".git"
            pointer.unlink(missing_ok=True)
            if label != "no-git":
                pointer.write_text(f"gitdir: {git_dir}\n", encoding="utf-8")
            command = [sys.executable, "-B", str(Path(__file__).resolve()), "--repo-root", str(root)]
            for path in base_snapshot["_trx_paths"]:
                command += ["--trx", path]
            command += [
                "--inventory", str(work / "inventory.json"), "--evidence", str(work / "evidence.jsonl"),
                "--run-id", base_snapshot["expected_run_id"], "--output", str(work / "out"),
            ]
            result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8", timeout=180, cwd=root)
            output = result.stdout + result.stderr
            if expected is None:
                if result.returncode != 0:
                    failures.append(f"R-HISTORY({label}): 合法变更被误报: {output.strip()[:300]}")
                continue
            missing = [text for text in expected if text not in output]
            if result.returncode == 0 or missing:
                failures.append(f"R-HISTORY({label}): 未被正确拦截（exit={result.returncode}，缺少 {missing}）")
    return failures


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


def apply_gap_update(
    path: Path, coverage: dict, baseline: set[str], errors: list[str],
) -> tuple[list[str], set[str]]:
    """在全部检查之后收缩基线；除“基线过期”外还有任何错误时不写入。"""
    blocking = [error for error in errors if not error.startswith("缺口基线过期: ")]
    updated = scenario_coverage.shrink_baseline(path, coverage, baseline, blocking)
    if blocking:
        print(f"缺口基线未更新：存在 {len(blocking)} 项门禁错误", file=sys.stderr)
        return errors, baseline
    print(f"缺口基线: {len(updated)} 项（移除 {len(baseline - updated)}）")
    return blocking, updated


def compute_snapshot_coverage(snapshot: dict) -> dict:
    _, _, deferred, _, _ = build_plan(
        snapshot["inventory"], snapshot["strict"], snapshot["expected_run_id"], snapshot["catalog_version"])
    return scenario_coverage.compute(
        snapshot["syntax_catalog"], snapshot["api_catalog"], snapshot["inventory"],
        snapshot["evidence_rows"], deferred, snapshot["expected_run_id"])


def coverage_errors(snapshot: dict, coverage: dict) -> list[str]:
    """覆盖登记的全部检查；正式报告与反向自测共用，避免两处不一致。"""
    syntax, api, ledger = snapshot["syntax_catalog"], snapshot["api_catalog"], snapshot["dimension_ledger"]
    errors = scenario_coverage.validate_catalogs(syntax, api, snapshot["inventory"])
    errors += scenario_coverage.validate_ebnf(syntax, snapshot["ebnf_rules"])
    errors += scenario_coverage.validate_dimensions(syntax, api, snapshot["inventory"], ledger)
    errors += scenario_coverage.check_gaps(coverage, snapshot["gap_baseline"], snapshot["strict"])
    errors += scenario_coverage.disproved_exemptions(coverage, syntax, api)
    if snapshot["history"] is None:
        errors.append(f"历史校验无法完成: {snapshot['_history_error']}")
    else:
        statuses = {s["id"]: s["status"] for entry in coverage["entries"] for s in entry["scenarios"]}
        errors += coverage_history.validate(
            snapshot["history"], snapshot["gap_baseline"], syntax, api, ledger,
            snapshot["ebnf_rules"], Path(snapshot["_repo"]), statuses)
    return errors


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
        validated_evidence_case_ids(
            snapshot["evidence_rows"], snapshot["expected_run_id"], snapshot["catalog_version"]),
    ))
    errors.extend(coverage_errors(snapshot, compute_snapshot_coverage(snapshot)))
    validate_stage_contract(snapshot["stage_vectors"], snapshot["manifest"], errors)
    return errors


# ---------------------------------------------------------------- main


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo-root", default=".")
    parser.add_argument("--trx", action="append", required=True, help="可重复传入多个 TRX")
    parser.add_argument("--output", default="conformance-artifacts")
    parser.add_argument("--inventory", default="TestResults/conformance-inventory.json")
    parser.add_argument("--coverage-gaps", default="tests/Catalog/coverage-gaps.json")
    parser.add_argument("--write-gaps", action="store_true", help="从基线移除已补上的缺口；有新缺口或其他门禁错误时不写入")
    parser.add_argument("--dimensions", default="tests/Catalog/scenario-dimensions.json")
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

    stage_document = load_json(Path(args.stage_vectors).resolve(), "阶段契约向量", errors)
    stage_vectors = (stage_document or {}).get("vectors") if stage_document else None

    manifest_summary, manifest_data = validate_manifest(
        Path(args.manifest).resolve(), Path(args.manifest).resolve().parent, errors
    )

    source_root = repo / "tests" / "Old8Lang.Tests.Conformance"
    source_case_ids = scan_case_ids(source_root)
    api_catalog = load_catalog(catalog_dir / "api-catalog.json", "totalEntries", errors)
    syntax_catalog = load_catalog(catalog_dir / "syntax-catalog.json", "totalFeatures", errors)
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

    gaps_path = Path(args.coverage_gaps).resolve()
    gap_baseline: set[str] = set()
    ledger: dict = {}
    for label, path, loader in (
        ("缺口基线", gaps_path, scenario_coverage.load_baseline),
        ("维度台账", Path(args.dimensions).resolve(), scenario_coverage.load_ledger),
    ):
        try:
            loaded = loader(path)
        except (OSError, ValueError, AttributeError) as exc:
            errors.append(f"{label}无法读取 {path}: {exc}")
            continue
        if loader is scenario_coverage.load_baseline:
            gap_baseline = loaded
        else:
            ledger = loaded
    history: list | None = None
    history_error = ""
    try:
        history = coverage_history.load_history(repo)
    except coverage_history.HistoryError as exc:
        history_error = str(exc)
    snapshot = {
        "trx": trx,
        "inventory": inventory,
        "evidence_rows": evidence_rows,
        "ebnf_rules": scenario_coverage.ebnf_rules((repo / "Docs" / "Old8Lang.ebnf").read_text(encoding="utf-8")),
        "gap_baseline": gap_baseline,
        "dimension_ledger": ledger,
        "history": history,
        "_history_error": history_error,
        "_trx_paths": [str(path) for path in trx_paths],
        "_evidence_path": str(evidence_path),
        "stage_vectors": stage_vectors,
        "manifest": manifest_data,
        "expected_run_id": expected_run_id,
        "catalog_version": catalog_version,
        "strict": args.strict,
        "_manifest_path": str(Path(args.manifest).resolve()),
        "_app": str(Path(args.app).resolve()) if args.app else None,
        "_repo": str(repo),
        "source_case_ids": source_case_ids,
        "api_catalog": api_catalog,
        "syntax_catalog": syntax_catalog,
        "catalog_entry_ids": catalog_entry_ids,
        "defect_entries": defect_entries,
        "persistedIlVerificationGaps": persisted_gap_ids,
        "_load_errors": bool(trx_errors or evidence_load_errors),
    }

    coverage = compute_snapshot_coverage(snapshot)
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
        validated_evidence_case_ids(evidence_rows, expected_run_id, catalog_version),
    ))
    errors.extend(coverage_errors(snapshot, coverage))
    stage_stats = validate_stage_contract(stage_vectors, manifest_data, errors)
    migrated = load_json(catalog_dir / "migrated-feature-map.json", "历史用例特性登记", errors) or {}
    errors.extend(scenario_coverage.validate_migrated(migrated, source_root, catalog_entry_ids))
    import mode_support  # 延后导入：它复用本模块的证据读取

    errors.extend(mode_support.run(repo, inventory, evidence_rows))
    if args.write_gaps:
        errors, gap_baseline = apply_gap_update(gaps_path, coverage, gap_baseline, errors)
        snapshot["gap_baseline"] = gap_baseline

    anchor_count = sum(
        path.read_text(encoding="utf-8", errors="ignore").count("differenceDocAnchor:")
        for path in source_root.rglob("*.cs")
    )

    summary = {
        "runId": expected_run_id,
        "catalogVersion": catalog_version,
        "strict": args.strict,
        "trx": trx,
        "inventory": {
            "cases": len((inventory or {}).get("cases", [])),
            "caseModes": len(plan),
        },
        "evidence": evidence_stats,
        "scenarios": coverage["summary"],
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
        "fileManifest": manifest_summary,
        "declaredDifferences": {
            "differenceDocAnchors": anchor_count,
            "apiKnownDifferences": sum(1 for e in api_catalog.get("entries", []) if e.get("knownDifferences")),
            "syntaxKnownDifferences": sum(1 for e in syntax_catalog.get("entries", []) if e.get("knownDifferences")),
            "syntaxDocConflicts": sum(1 for e in syntax_catalog.get("entries", []) if e.get("docConflicts")),
        },
        "errors": errors,
    }
    (output / "coverage.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    (output / "scenarios.json").write_text(json.dumps(coverage, ensure_ascii=False, indent=2), encoding="utf-8")

    report = build_report_lines(
        trx, inventory, evidence_stats, coverage, stage_stats,
        manifest_summary, args.strict, errors, persisted_gap_ids, warnings,
    )
    (output / "conformance-report.md").write_text("\n".join(report) + "\n", encoding="utf-8")

    unrun_lines = ["# 未覆盖清单", "", "## 环境缺失而未执行的用例", ""]
    unrun_lines.extend(
        [f"- {case_id}: 缺少 {', '.join(tags)}" for case_id, tags in sorted(environment_report.items())] or ["- 无"])
    unrun_lines.extend(["", "## 覆盖缺口（按入口）", "", *scenario_coverage.gap_lines(coverage)])
    unrun_lines.extend(["", "## 有缺口、另有历史用例的特性（仅供参考，不计入覆盖）", "", *scenario_coverage.migrated_lines(coverage, migrated)])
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
    # 放在正式检查之后：存在真实错误时先如实报告，不被自测输出掩盖。
    if args.self_test and run_self_test(snapshot, errors) != 0:
        return 1
    total = coverage["summary"]["total"]
    print(
        f"conformance gate passed: {trx['passed']} tests, scenarios covered {total['covered']}/{total['applicable']} "
        f"({total['coverageRate']:.2%}), gaps {total['gap']}, defect-only {total['defect_only']}, "
        f"deferred {total['deferred']}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
