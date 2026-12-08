#!/usr/bin/env python3
"""P5 conformance gate: TRX + catalog + shared file manifest checks and artifacts.

Gates (non-zero exit on failure):
  1. TRX exists, discovered > 0, failed == 0, skipped == 0 (environment gating must be declared, not skipped).
  2. Catalogs: entry counts match summary, every entry has mappedCases/status, references resolve to
     CaseId literals or declared Fact methods (no dangling mapping).
  3. TestFiles/Conformance/manifest.json: every registered file exists, every .old8 is registered
     exactly once, entry resources are declared, success/error expectations are structurally complete.
Artifacts (written to --output):
  coverage.json, conformance-report.md, unrun.md
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

KNOWN_STATUSES = {"Mapped", "MappedUnexecuted", "MappedKnownDefect", "MappedSpecialized", "MappedEnvironmentGated"}
UNRUN_STATUSES = {"MappedUnexecuted", "MappedEnvironmentGated", "MappedKnownDefect", "MappedSpecialized"}
CASE_ID_RE = re.compile(r"^(?:API|SYN|P\d)-[A-Z0-9]+(?:-[A-Z0-9]+)+$")
FACT_REF_RE = re.compile(r"^([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*)$")


def fail(errors: list[str], message: str) -> None:
    errors.append(message)


def parse_trx(paths: list[Path]) -> tuple[dict, list[str], list[str]]:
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
        counters = None
        for element in root.iter():
            if element.tag.endswith("Counters"):
                counters = element
                break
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
    return totals, passed_names, errors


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


def validate_catalog_references(
    catalog: dict,
    catalog_name: str,
    case_ids: set[str],
    class_methods: dict[str, set[str]],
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


def validate_manifest(manifest_path: Path, suite_root: Path, errors: list[str]) -> dict:
    if not manifest_path.exists():
        fail(errors, f"共享文件清单不存在: {manifest_path}")
        return {"entries": 0, "resources": 0}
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
        if not modes or any(mode not in {"Interpreter", "Il", "Vm"} for mode in modes):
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
    return {"entries": len(entries), "resources": len(resources)}


def build_coverage(catalog: dict, status_key: str = "status") -> dict:
    statuses = Counter(entry.get(status_key) for entry in catalog.get("entries", []))
    modes = Counter()
    scenarios = 0
    for entry in catalog.get("entries", []):
        for mode, support in (entry.get("modeExpectation") or {}).items():
            if support == "supported":
                modes[mode] += 1
        scenarios += len(entry.get("applicableDimensions") or [])
    return {"statuses": dict(statuses), "supportedModes": dict(modes), "scenarioDimensions": scenarios}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo-root", default=".")
    parser.add_argument("--trx", action="append", required=True, help="可重复传入多个 TRX")
    parser.add_argument("--output", default="conformance-artifacts")
    args = parser.parse_args()

    repo = Path(args.repo_root).resolve()
    output = Path(args.output).resolve()
    output.mkdir(parents=True, exist_ok=True)
    errors: list[str] = []

    trx_paths = [Path(path).resolve() for path in args.trx]
    trx, passed_names, trx_errors = parse_trx(trx_paths)
    errors.extend(trx_errors)
    if trx["total"] <= 0:
        fail(errors, "TRX 发现的用例数为 0：必需套件未执行")
    if trx["failed"] > 0:
        fail(errors, f"TRX 存在失败用例: {trx['failed']}")
    if trx["skipped"] > 0:
        fail(errors, f"TRX 存在未执行用例: {trx['skipped']}（环境项必须声明为契约，不能 Skip）")

    source_root = repo / "Old8Lang.Tests" / "Conformance"
    case_ids, class_methods = scan_sources(source_root)

    api_catalog = load_catalog(repo / "Old8Lang.Tests/Conformance/Catalog/api-catalog.json", "totalEntries", errors)
    syntax_catalog = load_catalog(repo / "Old8Lang.Tests/Conformance/Catalog/syntax-catalog.json", "totalFeatures", errors)
    for name, catalog in (("api-catalog.json", api_catalog), ("syntax-catalog.json", syntax_catalog)):
        validate_catalog_references(catalog, name, case_ids, class_methods, errors)

    manifest_summary = validate_manifest(
        repo / "TestFiles/Conformance/manifest.json", repo / "TestFiles/Conformance", errors
    )

    api_coverage = build_coverage(api_catalog)
    syntax_coverage = build_coverage(syntax_catalog)

    anchor_count = 0
    for path in source_root.rglob("*.cs"):
        anchor_count += path.read_text(encoding="utf-8", errors="ignore").count("differenceDocAnchor:")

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
                    }
                )

    coverage = {
        "trx": trx,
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
        "errors": errors,
    }
    (output / "coverage.json").write_text(json.dumps(coverage, ensure_ascii=False, indent=2), encoding="utf-8")

    report = [
        "# Conformance 覆盖与门禁报告",
        "",
        f"- TRX: {', '.join(str(p) for p in trx_paths)}",
        f"- 逻辑测试: total={trx['total']} passed={trx['passed']} failed={trx['failed']} skipped={trx['skipped']}",
        f"- 语法特性: {len(syntax_catalog.get('entries', []))}/{syntax_catalog.get('summary', {}).get('totalFeatures')} 已映射"
        f"（按模式支持计：{syntax_coverage['supportedModes']}，场景维度 {syntax_coverage['scenarioDimensions']}）",
        f"- API 入口: {len(api_catalog.get('entries', []))}/{api_catalog.get('summary', {}).get('totalEntries')} 已映射"
        f"（按模式支持计：{api_coverage['supportedModes']}，场景维度 {api_coverage['scenarioDimensions']}）",
        f"- 状态分布（API）: {api_coverage['statuses']}",
        f"- 状态分布（语法）: {syntax_coverage['statuses']}",
        f"- 共享文件清单: entries={manifest_summary['entries']} resources={manifest_summary['resources']}",
        f"- 已声明差异: 模式覆写锚点 {anchor_count} 处；API knownDifferences "
        f"{coverage['declaredDifferences']['apiKnownDifferences']} 项；语法 knownDifferences "
        f"{coverage['declaredDifferences']['syntaxKnownDifferences']} 项；文档冲突 "
        f"{coverage['declaredDifferences']['syntaxDocConflicts']} 项",
        "- 未预期跨模式差异由 ConformanceRunner 的 RawPassed/差分比较直接判失败，本报告不重复计算。",
        "",
        "## 门禁结果",
        "",
    ]
    if errors:
        report.extend(f"- FAIL: {error}" for error in errors)
    else:
        report.append("- PASS: 全部门禁通过")
    (output / "conformance-report.md").write_text("\n".join(report) + "\n", encoding="utf-8")

    unrun_lines = ["# 未执行 / 特殊覆盖清单", ""]
    for item in unrun:
        unrun_lines.append(
            f"- [{item['status']}] {item['id']} {item['name']} — 声明: {', '.join(item['mappedCases'])}"
        )
    (output / "unrun.md").write_text("\n".join(unrun_lines) + "\n", encoding="utf-8")

    if errors:
        print("conformance gate FAILED:", file=sys.stderr)
        for error in errors:
            print(f"  - {error}", file=sys.stderr)
        return 1
    print(f"conformance gate passed: {trx['passed']} tests, {len(unrun)} declared unrun entries")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
