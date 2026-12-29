#!/usr/bin/env python3
"""按改动找出受影响的特性，并运行它们的契约用例。由 tools/dev_check.py 调用。

  契约用例文件          该文件的测试类，以及文件中引用的特性
  语法 / API 清单       内容有变化的条目
  EBNF                  规则有变化的特性
  共享文件用例          引用了改动文件的入口
  API 实现文件          清单 implFile 指向该文件的条目
  命令行程序            命令行条目、规约导出和共享文件的真实 CLI 重放
  其他语言实现、测试框架  无法对应到具体特性，运行全部契约用例

最后一类耗时较长；开发新语法时可用 --features 指定特性，只运行指定的部分。
结论以本轮证据为准：计划内的用例没有执行、被阻断或失败，以及受影响特性出现新缺口，都会失败。
"""
from __future__ import annotations

import json
import os
import re
import subprocess
import sys
import uuid
from collections.abc import Iterable
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path

import conformance_report
import contract_rules
import coverage_history
import scenario_coverage

SUITE_NAMESPACE = "Old8Lang.Tests.Conformance"
FILE_SUITE = f"{SUITE_NAMESPACE}.FileBridge.FileConformanceBridgeTests"
EXPORT_SUITE = f"{SUITE_NAMESPACE}.Language.Functions.ContractExportCliTests"
# 逐条启动真实 CLI 重放共享文件，约 3 分钟；只在 App 或文件桥接改动时运行，其余由完整门禁覆盖。
CLI_REPLAY = f"{FILE_SUITE}.SharedFiles_PassCliAcceptance"
SHARED_FILES = "tests/TestFiles/Conformance/"
CATALOGS = tuple(coverage_history.FILES[kind] for kind in ("syntax", "api"))
KNOWN_DEFECTS = "tests/Catalog/known-defects.json"
EBNF = "Docs/Old8Lang.ebnf"
ENTRY_ID = re.compile(r"\b(?:SYN|API)-[A-Z]+-\d+")
CLASS_NAME = re.compile(r"\bclass\s+(\w+)")
EBNF_RULE = re.compile(r"^\s*([A-Za-z][A-Za-z0-9_]*)\s*=(?!=)", re.M)
# 影响语言行为的目录；IDE、语言服务器、基准等由各自的测试项目负责。
LANGUAGE_SOURCES = re.compile(
    r"Old8Lang\.(?:Core|Syntax|Runtime|Interpreter|Compiler|VirtualMachine|Hosting|Concurrency|Modules\.\w+)/"
    r"|libs/|tests/Old8Lang\.Tests\.Shared/|(?:tests/)?Directory\.[\w.]+$|tests/TestPackages\.props$")


@dataclass
class Impact:
    features: set[str] = field(default_factory=set)
    suites: set[str] = field(default_factory=set)
    cases: set[str] = field(default_factory=set)
    unmapped: list[str] = field(default_factory=list)

    def __bool__(self) -> bool:
        return bool(self.features or self.suites or self.cases or self.unmapped)


def default_base(repo: Path) -> str:
    """与主分支的合并基点：分支上已提交的改动同样算作受影响。"""
    for branch in ("master", "origin/master"):
        try:
            return coverage_history._text(repo, "merge-base", "HEAD", branch)
        except coverage_history.HistoryError:
            continue
    return "HEAD"


def changed_files(repo: Path, base: str) -> list[str]:
    tracked = coverage_history._git(repo, "diff", "--name-only", "--no-renames", "-z", base, "--")
    untracked = coverage_history._git(repo, "ls-files", "--others", "--exclude-standard", "-z")
    return sorted({name.decode("utf-8", "replace") for name in (tracked + untracked).split(b"\0") if name})


def analyze(repo: Path, base: str, files: Iterable[str]) -> Impact:
    def before(relative: str) -> str:
        if not coverage_history._git(repo, "ls-tree", "-z", base, "--", relative):
            return ""
        return coverage_history._git(repo, "cat-file", "blob", f"{base}:{relative}").decode("utf-8", "replace")

    def after(relative: str) -> str:
        path = repo / relative
        return path.read_text(encoding="utf-8", errors="replace") if path.is_file() else ""

    def entries(text: str, key: str = "entries") -> dict[str, dict]:
        return {e.get("id") or e.get("caseId"): e for e in (json.loads(text) if text else {}).get(key, [])}

    catalog = {i: e for relative in CATALOGS for i, e in entries(after(relative)).items()}
    impact = Impact()
    for relative in files:
        if relative.startswith(contract_rules.SUITE + "/"):
            inside = Path(relative).relative_to(contract_rules.SUITE)
            if inside.parts[0] == "Infrastructure" or len(inside.parts) == 1:
                if inside.suffix != ".md":
                    impact.unmapped.append(relative)
                continue
            if inside.suffix != ".cs":
                continue
            text = after(relative)
            namespace = ".".join((SUITE_NAMESPACE, *inside.parts[:-1]))
            impact.suites |= {f"{namespace}.{name}" for name in CLASS_NAME.findall(contract_rules.mask_csharp(text))}
            impact.features |= set(ENTRY_ID.findall(text + before(relative))) & catalog.keys()
        elif relative in CATALOGS:
            old, new = entries(before(relative)), entries(after(relative))
            impact.features |= {i for i, entry in new.items() if old.get(i) != entry}
        elif relative == KNOWN_DEFECTS:
            old, new = (entries(text, "conformanceEntries") for text in (before(relative), after(relative)))
            impact.cases |= {i for i in old.keys() | new.keys() if old.get(i) != new.get(i)}
        elif relative == EBNF:
            old, new = _ebnf_bodies(before(relative)), _ebnf_bodies(after(relative))
            changed = {name for name in old.keys() | new.keys() if old.get(name) != new.get(name)}
            impact.features |= {i for i, e in catalog.items() if changed & set(e.get("ebnfRules") or [])}
        elif relative.startswith(SHARED_FILES):
            name = relative.removeprefix(SHARED_FILES)
            manifest = entries(after(contract_rules.MANIFEST))
            if relative == contract_rules.MANIFEST:
                old = entries(before(relative))
                impact.cases |= {i for i, entry in manifest.items() if old.get(i) != entry}
            else:
                impact.cases |= {i for i, e in manifest.items() if name in (e.get("file"), *(e.get("resources") or []))}
        elif LANGUAGE_SOURCES.match(relative) and not relative.endswith(".md"):
            owned = {i for i, entry in catalog.items() if entry.get("implFile") == relative}
            impact.features |= owned
            if not owned:
                impact.unmapped.append(relative)
        elif relative.startswith("apps/Old8Lang.App/"):
            impact.suites |= {FILE_SUITE, EXPORT_SUITE}
            impact.features |= {i for i, entry in catalog.items() if entry.get("callForm") == "CliIntegration"}
    return impact


def matrix_features(repo: Path, base: str) -> set[str]:
    """语法本身有变化的条目：语境矩阵对它们运行全部组合，其余按固定抽样。只改说明文字或测试不算。"""
    relevant = [name for name in changed_files(repo, base) if name == EBNF or name in CATALOGS]
    features = analyze(repo, base, relevant).features
    text = coverage_history._git(repo, "cat-file", "blob", f"{base}:{CATALOGS[0]}").decode("utf-8")
    old = {entry["id"]: entry for entry in json.loads(text)["entries"]}
    new = {entry["id"]: entry for entry in json.loads((repo / CATALOGS[0]).read_text(encoding="utf-8"))["entries"]}
    by_grammar = analyze(repo, base, [name for name in relevant if name == EBNF]).features
    return {
        i for i in features & new.keys()
        if i in by_grammar or i not in old or any(old[i].get(k) != new[i].get(k) for k in ("ebnfRules", "applicableDimensions"))
    }


def _ebnf_bodies(text: str) -> dict[str, str]:
    text = re.sub(r"\(\*.*?\*\)", "", text, flags=re.S)
    starts = list(EBNF_RULE.finditer(text))
    return {
        match[1]: " ".join(text[match.end():following].split())
        for match, following in zip(starts, [m.start() for m in starts[1:]] + [len(text)])
    }


def select(inventory: dict, impact: Impact) -> list[dict]:
    return [
        case for case in inventory.get("cases", [])
        if impact.unmapped or case["caseId"] in impact.cases or case["suite"] in impact.suites
        or impact.features & {*case.get("featureIds", []), *case.get("apiIds", [])}
    ]


def uncovered(features: set[str], inventory: dict, catalogs: Iterable[dict], gaps: set[str]) -> list[str]:
    """受影响特性中没有任何用例、也不在缺口基线中的维度。"""
    covered = {scenario for case in inventory.get("cases", []) for scenario in case.get("scenarioIds") or []}
    return [
        scenario for catalog in catalogs for entry in catalog["entries"] if entry["id"] in features
        for dimension in entry.get("applicableDimensions") or []
        if dimension not in (entry.get("excludedDimensions") or {})
        and (scenario := f"{entry['id']}:{dimension}") not in covered | gaps
    ]


ACCEPTED = {
    "known_failure": "已知缺陷", "awaiting": "等待 VM 清洁基线", "undecided": "待裁定", "deferred": "缺少环境，未执行"}


def judge(cases: list[dict], evidence: list[dict], run_id: str) -> tuple[list[str], dict[str, list[str]]]:
    """返回问题，以及没有完整通过、但默认档接受的用例（按类别列出）。"""
    outcomes = scenario_coverage.case_outcomes(evidence, {c["caseId"]: set(c.get("modes") or []) for c in cases}, run_id)
    problems: list[str] = []
    accepted: dict[str, list[str]] = {label: [] for label in ACCEPTED.values()}
    for case in cases:
        outcome = outcomes[case["caseId"]]
        tags = case.get("environmentDependencies") or []
        if outcome == "missing" and any(conformance_report.environment_available(tag) is False for tag in tags):
            accepted[ACCEPTED["deferred"]].append(case["caseId"])
        elif outcome in ACCEPTED:
            accepted[ACCEPTED[outcome]].append(case["caseId"])
        elif outcome != "passed":
            problems.append(f"{case['caseId']}: " + ("没有执行证据" if outcome == "missing" else "未通过"))
    return problems, accepted


def run(repo: Path, configuration: str, environment: dict[str, str], base: str | None = None,
        features: set[str] | None = None, *, skip_unmapped: bool = False) -> int:
    """运行受影响的契约用例；要求解决方案已构建。返回进程退出码。"""
    catalogs = [json.loads((repo / relative).read_text(encoding="utf-8")) for relative in CATALOGS]
    try:
        base = base or default_base(repo)
        impact = analyze(repo, base, changed_files(repo, base))
    except (coverage_history.HistoryError, ValueError) as exc:
        print(f"无法确定受影响的契约: {exc}", file=sys.stderr)
        return 1
    if features:
        if unknown := features - {entry["id"] for catalog in catalogs for entry in catalog["entries"]}:
            print(f"特性未登记: {', '.join(sorted(unknown))}", file=sys.stderr)
            return 1
        impact.features |= features
        if impact.unmapped:
            print(f"已指定特性；{len(impact.unmapped)} 个文件无法对应到特性，其影响须由完整门禁验证。")
            impact.unmapped = []
    elif skip_unmapped and impact.unmapped:
        print(
            f"小功能档：跳过 {len(impact.unmapped)} 个未映射文件的全量契约回退"
            "（建议配合 --features 或 --project/--filter 覆盖相关测试，合入大改动前再跑标准/完整档）。"
        )
        impact.unmapped = []
    if not impact:
        print(f"相对 {base[:9]} 没有影响契约的改动，不运行契约用例。")
        return 0

    run_id = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + uuid.uuid4().hex[:8]
    output = repo / "tests" / "artifacts" / "dev-contracts" / run_id
    output.mkdir(parents=True)
    environment = environment | {
        "O8_CONFORMANCE_RUN_ID": run_id,
        "O8_CONFORMANCE_INVENTORY_FILE": str(output / "inventory.json"),
        "O8_CONFORMANCE_EVIDENCE_FILE": str(output / "evidence"),
        "O8_MATRIX_FEATURES": ",".join(sorted(matrix_features(repo, base) | (features or set()))),
    }

    def test_filter(suites: Iterable[str]) -> str:
        names = "|".join(f"FullyQualifiedName~{suite}." for suite in sorted(suites))
        names = f"({names})&(Category!=Nightly)"
        return names if FILE_SUITE in impact.suites else f"{names}&(FullyQualifiedName!~{CLI_REPLAY})"

    def test(suites: Iterable[str]) -> bool:
        # 测试数量由证据核对；这里只防止过滤条件没有匹配到任何用例。
        completed = subprocess.run(
            ["dotnet", "test", f"{contract_rules.SUITE}/Old8Lang.Tests.Conformance.csproj",
             "--configuration", configuration, "--no-build", "--nologo",
             "--filter", test_filter(suites)],
            cwd=repo, env=environment, capture_output=True, text=True, encoding="utf-8", errors="replace")
        text = (completed.stdout or "") + (completed.stderr or "")
        passed = completed.returncode == 0 and "Passed!" in text
        print(text if not passed else next(line for line in text.splitlines() if "Passed!" in line))
        return passed

    if not test([f"{SUITE_NAMESPACE}.ScenarioInventoryTests"]):
        print("契约用例清单检查未通过。", file=sys.stderr)
        return 1
    inventory = json.loads((output / "inventory.json").read_text(encoding="utf-8"))
    cases = select(inventory, impact)
    suites = {case["suite"] for case in cases} | impact.suites
    if impact.unmapped:
        suites.add(f"{SUITE_NAMESPACE}.Infrastructure")
        print(f"无法对应到具体特性，运行全部契约用例：{', '.join(impact.unmapped[:5])}"
              + (f" 等 {len(impact.unmapped)} 个文件" if len(impact.unmapped) > 5 else ""))
    print(f"受影响特性 {len(impact.features)} 项，契约用例 {len(cases)} 条，测试类 {len(suites)} 个"
          + (f"：{', '.join(sorted(impact.features))}" if 0 < len(impact.features) <= 20 else ""))

    gaps = scenario_coverage.load_baseline(repo / coverage_history.FILES["gaps"])
    problems = [f"{scenario}: 没有契约用例" for scenario in uncovered(impact.features, inventory, catalogs, gaps)]
    if suites and not test(suites):
        problems.append("契约测试未通过或没有匹配到用例")
    evidence, load_errors = (
        conformance_report.load_evidence(output / "evidence") if (output / "evidence").exists() else ([], []))
    failed, accepted = judge(cases, evidence, run_id)
    problems += load_errors + failed
    for label, items in accepted.items():
        if items:
            print(f"{label} {len(items)} 条: {', '.join(items[:20])}")
    if problems:
        print(f"受影响的契约未通过（证据 {output}）：", file=sys.stderr)
        for problem in problems[:50]:
            print(f"- {problem}", file=sys.stderr)
        return 1
    print(f"受影响的契约通过：{len(cases) - sum(map(len, accepted.values()))} 条用例的证据完整。")
    return 0
