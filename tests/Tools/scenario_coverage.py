#!/usr/bin/env python3
"""场景覆盖：由特性清单、本轮计划与执行证据计算，不读取任何手写的覆盖状态。

清单只声明“应该测什么”（applicableDimensions）与“语义上不存在什么”（excludedDimensions），
“测了没有”一律由证据得出：

  covered      至少一个关联用例在其全部计划模式下通过
  defect_only  关联用例都执行了，但都是已登记的已知缺陷
  undecided    关联用例只记录了现状，正确行为待裁定
  deferred     关联用例因本机缺少环境依赖而未执行
  gap          没有关联用例，或关联用例没有通过；等待 VM 清洁基线登记的用例同样计为缺口
  excluded     该维度在语义上不存在

现有缺口记录在 tests/Catalog/coverage-gaps.json，只减不增：出现新缺口、或已补上的缺口仍留在
基线中，都会使门禁失败；--write-gaps 只能移除条目，不能新增。

登记过的维度记录在 tests/Catalog/scenario-dimensions.json（台账，只增不减）。删除维度会同时减少
覆盖率的分母与缺口，因此必须在台账的 retired 中登记可核验的依据（见 retirement_problem）。
基线、台账和豁免另由 coverage_history.py 与 Git 历史比较，不能靠同时修改几个文件绕过。登记新维度：

  python3 tests/Tools/scenario_coverage.py --register-dimensions
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import tempfile
from collections import Counter, defaultdict
from pathlib import Path

COVERED, DEFECT_ONLY, UNDECIDED, DEFERRED, GAP, EXCLUDED = (
    "covered", "defect_only", "undecided", "deferred", "gap", "excluded")

# 覆盖状态必须由证据计算，缺陷必须写成可执行用例；出现这些字段说明有人又在手写状态。
HANDWRITTEN_FIELDS = ("status", "statusNote", "mappedCases", "knownDefects")

# 只有“该维度在语义上不存在”才能豁免。出现以下措辞说明维度存在，只是没测、测在别处或三端不一致：
# 前两种应关联用例或计为缺口，后一种应登记缺陷。
INVALID_EXEMPTION_MARKERS = (
    "文件桥接", "共享文件契约", "套件覆盖", "测试覆盖",
    "缺口", "未建立", "未单列", "未纳入", "本轮",
    "无三模式", "无统一", "不一致", "缺陷", "不可被语言", "不可捕获", "框架禁止", "宿主异常", "changes/Todo",
)


# 新写或改写的理由还不得声称由别处覆盖。存量豁免中有同类措辞，尚待复核，暂不追溯。
ELSEWHERE_PATTERN = re.compile(r"(由|被|已).{0,24}(覆盖|承担|验证|断言|测试)|无需(单独)?(测试|断言|覆盖)")
MIN_REASON_LENGTH = 12

# 命令行契约（CliContract）的证据模式：在真实进程中运行一次，不区分执行模式。
CLI_MODE = "Cli"
CLI_DIMENSIONS = frozenset({"static_check_export"})

RETIREMENT_KINDS = {
    "replaced": "by 列出同一入口在其后新增、且本轮有用例通过的维度",
    "feature_removed": "整个入口已从清单移除，且 EBNF 规则或实现也已删除",
    "never_existed": "锚点提交即标记 phantom 的误收条目；member 写明该成员，它在每个历史版本中都不存在",
}
# 除 kind 与 reason 外，各类别还须写明的字段。
RETIREMENT_EVIDENCE = {"replaced": {"by"}, "never_existed": {"member"}}


def reason_problem(reason: object) -> str | None:
    """检查理由文字；文字合格不代表事实成立。"""
    if not isinstance(reason, str) or not reason.strip():
        return "理由为空"
    if len(reason.strip()) < MIN_REASON_LENGTH:
        return "理由过短，缺少可审计依据"
    marker = next((m for m in INVALID_EXEMPTION_MARKERS if m in reason), None)
    if marker or (match := ELSEWHERE_PATTERN.search(reason)):
        return f"含“{marker or match[0]}”，说明维度存在，应关联用例或计为缺口"
    return None


def retirement_problem(record: object) -> str | None:
    """撤销记录的结构：{"kind", "reason"}，replaced 另有 "by"，never_existed 另有 "member"。单凭一段文字不能撤销维度。"""
    if not isinstance(record, dict):
        return "须为对象并写明 kind，不能只写文字理由"
    kind = record.get("kind")
    if kind not in RETIREMENT_KINDS:
        return f"kind 须为 {' 或 '.join(RETIREMENT_KINDS)}"
    if set(record) != {"kind", "reason"} | RETIREMENT_EVIDENCE.get(kind, set()):
        return "字段不符"
    if kind == "replaced":
        by = record["by"]
        if not isinstance(by, list) or not by or not all(isinstance(x, str) and ":" in x for x in by) or len(by) != len(set(by)):
            return "by 须为不重复的场景 ID 列表"
    if kind == "never_existed" and not isinstance(record["member"], str):
        return "member 须为“模块.类.成员”"
    return reason_problem(record["reason"])


# 用例未显式声明 ScenarioIds 时，ConformanceCase.ResolveScenarioIds 按 ScenarioKind 推导的维度。
# 它们是执行证据的附注，清单没有对应维度时不计入覆盖，也不算引用错误。
DERIVED_DIMENSIONS = frozenset({
    "normal", "boundary", "side_effect", "return_value_and_side_effect",
    "error", "difference", "unsupported", "environment",
})


def case_outcomes(evidence_rows: list[dict], planned_modes: dict[str, set[str]], run_id: str) -> dict[str, str]:
    """把逐模式证据合并为逐用例结论：passed / known_failure / awaiting / undecided / failed / missing。"""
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
        elif values <= {"Passed", "KnownFailure", "KnownDefectRecovered", "Undecided", "AwaitingBaseline"}:
            outcomes[case_id] = "awaiting" if "AwaitingBaseline" in values else "undecided"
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
        # 清单未声明、但有用例执行的场景；合法性由 validate_dimensions 判定。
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
    if "undecided" in results.values():
        return UNDECIDED, "正确行为待裁定"
    if all(case_id in deferred for case_id in case_ids):
        return DEFERRED, "本机缺少环境依赖"
    if "awaiting" in results.values():
        return GAP, "用例等待 VM 清洁基线登记"
    return GAP, "关联用例没有在全部计划模式下通过"


def _summarize(counter: Counter) -> dict:
    applicable = sum(count for status, count in counter.items() if status != EXCLUDED)
    return {
        "applicable": applicable,
        **{status: counter[status] for status in (COVERED, DEFECT_ONLY, UNDECIDED, DEFERRED, GAP, EXCLUDED)},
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
                if len(str(reason or "").strip()) < MIN_REASON_LENGTH:
                    errors.append(f"{name}: {entry_id}:{dimension} 的豁免理由为空或过短")
                marker = next((m for m in INVALID_EXEMPTION_MARKERS if m in str(reason)), None)
                if marker:
                    errors.append(f"{name}: {entry_id}:{dimension} 的豁免理由无效（含“{marker}”），应关联用例或计为缺口")

    for case in (inventory or {}).get("cases", []):
        for scenario_id in case.get("scenarioIds") or []:
            if scenario_id.split(":", 1)[0] not in known:
                errors.append(f"用例引用了未登记的特性: {case.get('caseId')} -> {scenario_id}")
    return errors + validate_cli_cases(api_catalog, inventory)


def validate_cli_cases(api_catalog: dict, inventory: dict | None) -> list[str]:
    """命令行场景只能由命令行契约覆盖，其他场景不能用它代替各执行模式的证据。"""
    cli_entries = {entry.get("id") for entry in api_catalog.get("entries", []) if entry.get("callForm") == "CliIntegration"}
    errors: list[str] = []
    for case in (inventory or {}).get("cases", []):
        modes = set(case.get("modes") or [])
        for scenario_id in case.get("scenarioIds") or []:
            entry_id, _, dimension = scenario_id.partition(":")
            is_cli = entry_id in cli_entries or dimension in CLI_DIMENSIONS
            if modes != {CLI_MODE} if is_cli else CLI_MODE in modes:
                errors.append(f"命令行场景与执行方式不符: {case.get('caseId')} -> {scenario_id}，模式 {', '.join(sorted(modes)) or '无'}")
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


def catalog_dimensions(syntax_catalog: dict, api_catalog: dict) -> dict[str, set[str]]:
    return {
        entry["id"]: set(entry.get("applicableDimensions") or [])
        for catalog in (syntax_catalog, api_catalog)
        for entry in catalog.get("entries", [])
        if entry.get("id")
    }


def scenario_ids(mapping: dict) -> set[str]:
    return {f"{entry_id}:{dimension}" for entry_id, dimensions in mapping.items() for dimension in dimensions}


def validate_dimensions(syntax_catalog: dict, api_catalog: dict, inventory: dict | None, ledger: dict) -> list[str]:
    """维度有效性：清单与台账一致，用例引用的维度必须已声明，或登记为补充证据。

    registered     登记过的适用维度，只增不减
    retired        已撤销的维度及可核验的依据
    supplementary  用例显式引用、但不属于覆盖要求的补充场景
    """
    declared = scenario_ids(catalog_dimensions(syntax_catalog, api_catalog))
    registered = scenario_ids(ledger.get("registered") or {})
    supplementary = scenario_ids(ledger.get("supplementary") or {})
    retired = ledger.get("retired") or {}

    errors = [
        f"维度未登记到台账: {s}（运行 scenario_coverage.py --register-dimensions）" for s in sorted(declared - registered)]
    errors += [
        f"已登记的维度被删除: {s}（恢复该维度，或在台账 retired 中登记依据）"
        for s in sorted(registered - declared - set(retired))]
    # 撤销依据是否成立由 coverage_history.py 核对，这里只看与清单、台账是否一致。
    for scenario_id in sorted(retired):
        if scenario_id not in registered:
            errors.append(f"撤销了从未登记的维度: {scenario_id}")
        if scenario_id in declared:
            errors.append(f"维度已撤销但仍在清单中: {scenario_id}")
    errors += [
        f"补充场景与登记维度重复: {s}（登记过的维度不能降级为补充证据）" for s in sorted(supplementary & registered)]

    referenced: set[str] = set()
    for case in (inventory or {}).get("cases", []):
        explicit = case.get("hasExplicitScenarioIds", True)
        for scenario_id in case.get("scenarioIds") or []:
            referenced.add(scenario_id)
            if scenario_id in declared or scenario_id in supplementary:
                continue
            if scenario_id in registered:
                errors.append(f"用例引用了已删除的维度: {case.get('caseId')} -> {scenario_id}")
            elif explicit or scenario_id.split(":", 1)[-1] not in DERIVED_DIMENSIONS:
                errors.append(f"用例引用了未声明的维度: {case.get('caseId')} -> {scenario_id}")
    if inventory is not None:
        errors += [f"补充场景没有任何用例: {s}" for s in sorted(supplementary - referenced)]
    return errors


def validate_migrated(feature_map: dict, suite: Path, known: set[str]) -> list[str]:
    """历史用例的特性登记：每个含测试的 Migrated 文件都有登记，且引用的特性存在。只作参考，不计入覆盖。"""
    root = suite / "Language" / "Migrated"
    files = {
        path.relative_to(root).as_posix() for path in root.rglob("*.cs")
        if not {"bin", "obj"} & set(path.parts) and re.search(r"^\s*\[(?:Fact|Theory)", path.read_text(encoding="utf-8"), re.M)}
    registered = feature_map.get("files") or {}
    errors = [f"历史用例未登记特性: {name}（tests/Catalog/migrated-feature-map.json）" for name in sorted(files - registered.keys())]
    errors += [f"登记的历史用例不存在: {name}" for name in sorted(registered.keys() - files)]
    for name, entry in registered.items():
        if not entry.get("features"):
            errors.append(f"历史用例没有对应特性: {name}")
        errors += [f"历史用例引用了未登记的特性: {name} -> {i}" for i in entry.get("features") or [] if i not in known]
    return errors


def migrated_lines(coverage: dict, feature_map: dict) -> list[str]:
    """有历史用例、但仍有缺口的特性，供补用例时参考。"""
    by_feature: dict[str, list[str]] = defaultdict(list)
    for name, entry in (feature_map.get("files") or {}).items():
        for feature in entry["features"]:
            by_feature[feature].append(name)
    lines = [
        f"- {entry['id']} {entry['name']}：{', '.join(by_feature[entry['id']])}" for entry in coverage["entries"]
        if entry["id"] in by_feature and any(s["status"] == GAP for s in entry["scenarios"])]
    return lines or ["- 无"]


def load_ledger(path: Path) -> dict:
    document = json.loads(path.read_text(encoding="utf-8"))
    for key in ("registered", "supplementary", "retired"):
        if not isinstance(document.get(key), dict):
            raise ValueError(f"缺少对象字段 {key}")
    return document


def dump_ledger(ledger: dict) -> str:
    """每个入口一行，便于评审增减并减少合并冲突。"""
    def block(mapping: dict) -> str:
        rows = [f"    {json.dumps(k, ensure_ascii=False)}: {json.dumps(v, ensure_ascii=False)}" for k, v in sorted(mapping.items())]
        return "{\n" + ",\n".join(rows) + "\n  }" if rows else "{}"

    parts = [f'  "description": {json.dumps(ledger["description"], ensure_ascii=False)}']
    parts += [f'  "{key}": {block(ledger[key])}' for key in ("retired", "supplementary", "registered")]
    return "{\n" + ",\n".join(parts) + "\n}\n"


def register_dimensions(ledger: dict, dimensions: dict[str, set[str]]) -> list[str]:
    """把清单中的新维度补入台账；从不移除已有登记。"""
    added = sorted(scenario_ids(dimensions) - scenario_ids(ledger["registered"]))
    for scenario_id in added:
        entry_id, dimension = scenario_id.split(":", 1)
        ledger["registered"][entry_id] = sorted({*ledger["registered"].get(entry_id, []), dimension})
    return added


def atomic_write(path: Path, text: str) -> None:
    """同目录临时文件加 os.replace；中途失败时原文件保持不变。"""
    descriptor, temporary = tempfile.mkstemp(dir=path.parent, prefix=f".{path.name}.")
    try:
        with os.fdopen(descriptor, "w", encoding="utf-8") as handle:
            handle.write(text)
            handle.flush()
            os.fsync(handle.fileno())
        os.chmod(temporary, path.stat().st_mode & 0o777 if path.exists() else 0o644)
        os.replace(temporary, path)
    except BaseException:
        Path(temporary).unlink(missing_ok=True)
        raise


def load_baseline(path: Path) -> set[str]:
    """基线缺失或格式错误时抛出异常，不能当作空基线。"""
    gaps = json.loads(path.read_text(encoding="utf-8")).get("gaps")
    if not isinstance(gaps, list) or not all(isinstance(item, str) for item in gaps):
        raise ValueError("gaps 必须是字符串数组")
    if len(gaps) != len(set(gaps)):
        raise ValueError("gaps 含重复条目")
    return set(gaps)


def write_baseline(path: Path, gaps: set[str]) -> None:
    document = {
        "description": "已知覆盖缺口，只减不增。补上用例后用 conformance_report.py --write-gaps 移除条目，不得为通过门禁而新增。",
        "gaps": sorted(gaps),
    }
    atomic_write(path, json.dumps(document, ensure_ascii=False, indent=2) + "\n")


def new_gaps(coverage: dict, baseline: set[str]) -> list[str]:
    return sorted(gap_ids(coverage) - baseline)


def stale_gaps(coverage: dict, baseline: set[str]) -> list[str]:
    status = {s["id"]: s["status"] for entry in coverage["entries"] for s in entry["scenarios"]}
    # 环境缺失时无法判断缺口是否已补上，保留基线。
    return sorted(s for s in baseline if status.get(s) not in (GAP, DEFERRED))


def disproved_exemptions(coverage: dict, *catalogs: dict) -> list[str]:
    """已有用例通过的维度显然存在，豁免必须移除，否则用例删除后会重新变成“不适用”。"""
    covered = {s["id"] for entry in coverage["entries"] for s in entry["scenarios"] if s["status"] == COVERED}
    exempted = {
        f"{entry['id']}:{dimension}" for catalog in catalogs for entry in catalog.get("entries", [])
        for dimension in entry.get("excludedDimensions") or {}}
    return [f"豁免的维度已有通过的用例，请移除豁免: {scenario_id}" for scenario_id in sorted(covered & exempted)]


def check_gaps(coverage: dict, baseline: set[str], strict: bool) -> list[str]:
    errors = [f"新增覆盖缺口: {scenario_id}（请补充用例）" for scenario_id in new_gaps(coverage, baseline)]
    errors += [
        f"缺口基线过期: {scenario_id} 已不是缺口，请用 --write-gaps 移除" for scenario_id in stale_gaps(coverage, baseline)]
    if strict and (gaps := gap_ids(coverage)):
        errors.append(f"严格档存在 {len(gaps)} 个覆盖缺口")
    return errors


def shrink_baseline(path: Path, coverage: dict, baseline: set[str], blocking_errors: list[str]) -> set[str]:
    """从基线移除已补上的缺口并返回新基线。

    只有本轮门禁除“基线过期”外没有任何错误时才写入：输入缺失、证据失败或出现新缺口时，
    计算出的缺口不可信，写入会把问题固化为“已知”。
    """
    stale = set(stale_gaps(coverage, baseline))
    if blocking_errors or new_gaps(coverage, baseline) or not stale:
        return baseline
    remaining = baseline - stale
    write_baseline(path, remaining)
    return remaining


def report_lines(coverage: dict) -> list[str]:
    labels = (("syntax", "语法"), ("api", "API"), ("total", "合计"))
    lines = ["| 范围 | 适用 | 已覆盖 | 仅缺陷 | 待裁定 | 缺环境 | 缺口 | 不适用 | 覆盖率 |", "|---|---:|---:|---:|---:|---:|---:|---:|---:|"]
    for key, label in labels:
        s = coverage["summary"][key]
        lines.append(
            f"| {label} | {s['applicable']} | {s[COVERED]} | {s[DEFECT_ONLY]} | {s[UNDECIDED]} | {s[DEFERRED]} | {s[GAP]} "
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


def main() -> int:
    parser = argparse.ArgumentParser(description="维度台账维护")
    parser.add_argument("--register-dimensions", action="store_true", required=True, help="把清单中的新维度补入台账，不移除已有登记")
    parser.parse_args()
    catalog_dir = Path(__file__).resolve().parents[1] / "Catalog"
    syntax, api = (json.loads((catalog_dir / f"{kind}-catalog.json").read_text(encoding="utf-8")) for kind in ("syntax", "api"))
    path = catalog_dir / "scenario-dimensions.json"
    ledger = load_ledger(path)
    added = register_dimensions(ledger, catalog_dimensions(syntax, api))
    if added:
        atomic_write(path, dump_ledger(ledger))
    print(f"新登记维度 {len(added)} 项" + "".join(f"\n  {scenario_id}" for scenario_id in added))
    return 0


if __name__ == "__main__":
    sys.exit(main())
