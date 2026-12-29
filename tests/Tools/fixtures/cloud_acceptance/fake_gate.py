"""test_cloud_acceptance*.py 专用的合成门禁：按 product/Scenario.cs 生成证据，不构建也不运行真实测试。

在临时仓库中同时充当 tests/Tools/run_tests.py 与 check_layout.py，覆盖 strict 与 platform/default/PR 合成场景。
"""
import hashlib
import json
import os
import sys
import time
import uuid
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path
from xml.sax.saxutils import escape


def attr(value: object) -> str:
    return escape(str(value), {'"': "&quot;"})


REPO = Path(__file__).resolve().parents[2]
PROJECTS = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
MODES = ["Interpreter", "Il", "Vm"]
CATALOG_DIR = REPO / "tests" / "Catalog"
CATALOGS = [CATALOG_DIR / "syntax-catalog.json", CATALOG_DIR / "api-catalog.json"]
SCENARIO = (REPO / "product" / "Scenario.cs").read_text(encoding="utf-8").strip()

try:
    import scenario_coverage as _coverage_module
except ImportError:
    _coverage_module = None


def load_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def compact_version() -> str:
    digest = hashlib.sha256()
    for path in CATALOGS:
        if path.exists():
            digest.update(path.name.encode("utf-8"))
            digest.update(path.read_bytes())
    return digest.hexdigest()[:16]


def plan_catalog_version() -> str:
    return hashlib.sha256(b"".join(path.read_bytes() for path in sorted(CATALOG_DIR.glob("*.json")))).hexdigest()[:16]


def now() -> str:
    return datetime.now(timezone.utc).isoformat()


def write(path: Path, payload: object) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(payload if isinstance(payload, str) else json.dumps(payload, ensure_ascii=False), encoding="utf-8")


def platform_id() -> str:
    runner_os, runner_arch = os.environ.get("RUNNER_OS", "Linux"), os.environ.get("RUNNER_ARCH", "X64")
    if runner_os == "Linux":
        return "linux-x86_64"
    if runner_os == "Windows":
        return "win32-amd64"
    if runner_os == "macOS":
        return {"ARM64": "darwin-arm64", "X64": "darwin-x86_64"}.get(runner_arch, "darwin-" + runner_arch.lower())
    return "linux-x86_64"


def trx(project: str, tests: list[tuple[str, str, str, str]], *, allow_failed_summary: bool = False) -> str:
    started = now()
    rows, definitions = [], []
    for class_name, name, outcome, message in tests:
        test, execution = uuid.uuid4(), uuid.uuid4()
        output = ""
        if message:
            output = (f"<Output><ErrorInfo><Message>{escape(message)}</Message></ErrorInfo></Output>")
        rows.append(
            f'<UnitTestResult executionId="{execution}" testId="{test}" testName="{attr(name)}" '
            f'outcome="{attr(outcome)}">{output}</UnitTestResult>')
        definitions.append(
            f'<UnitTest name="{attr(name)}" storage="/w/old8lang.tests.{project.lower()}.dll" id="{test}">'
            f'<Execution id="{execution}" /><TestMethod className="{attr(class_name)}" name="Case" /></UnitTest>')
    count = len(tests)
    passed = sum(1 for test in tests if test[2] == "Passed")
    failed = sum(1 for test in tests if test[2] == "Failed")
    summary_outcome = "Failed" if allow_failed_summary and failed > 0 else "Completed"
    return (f'<?xml version="1.0" encoding="utf-8"?><TestRun id="{uuid.uuid4()}" '
            'xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
            f'<Times start="{started}" finish="{now()}" /><Results>{"".join(rows)}</Results>'
            f'<TestDefinitions>{"".join(definitions)}</TestDefinitions><ResultSummary outcome="{summary_outcome}">'
            f'<Counters total="{count}" executed="{count}" passed="{passed}" failed="{failed}" notExecuted="0" />'
            '</ResultSummary></TestRun>')


def fallback_scenarios(syntax: dict, api: dict, inventory: dict, rows: list[dict], deferred: set[str],
                       run_id: str) -> dict:
    cases = inventory.get("cases", [])
    observed: dict[str, dict[str, str]] = defaultdict(dict)
    for row in rows:
        if row.get("runId") == run_id and row.get("caseId") and row.get("mode"):
            observed[row["caseId"]][row["mode"]] = row.get("modeOutcome")
    outcomes = {}
    for case in cases:
        modes = case.get("modes") or []
        values = {observed.get(case["caseId"], {}).get(mode) for mode in modes}
        if not modes or None in values:
            outcomes[case["caseId"]] = "missing"
        elif values == {"Passed"}:
            outcomes[case["caseId"]] = "passed"
        elif values <= {"Passed", "KnownFailure", "KnownDefectRecovered"}:
            outcomes[case["caseId"]] = "known_failure"
        elif values <= {"Passed", "KnownFailure", "KnownDefectRecovered", "Undecided", "AwaitingBaseline"}:
            outcomes[case["caseId"]] = "awaiting" if "AwaitingBaseline" in values else "undecided"
        else:
            outcomes[case["caseId"]] = "failed"
    by_scenario: dict[str, list[str]] = defaultdict(list)
    for case in cases:
        for scenario_id in case.get("scenarioIds") or []:
            by_scenario[scenario_id].append(case["caseId"])

    def resolve(case_ids: list[str]) -> tuple[str, str | None]:
        if not case_ids:
            return "gap", "没有关联用例"
        results = {case_id: outcomes.get(case_id, "missing") for case_id in case_ids}
        if "passed" in results.values():
            return "covered", None
        if "known_failure" in results.values():
            return "defect_only", "只有已知缺陷用例"
        if "undecided" in results.values():
            return "undecided", "正确行为待裁定"
        if all(case_id in deferred for case_id in case_ids):
            return "deferred", "本机缺少环境依赖"
        if "awaiting" in results.values():
            return "gap", "用例等待 VM 清洁基线登记"
        return "gap", "关联用例没有在全部计划模式下通过"

    totals = {"syntax": Counter(), "api": Counter()}
    for kind, catalog in (("syntax", syntax), ("api", api)):
        for raw in catalog.get("entries", []):
            excluded = raw.get("excludedDimensions") or {}
            for dimension in raw.get("applicableDimensions") or []:
                scenario_id = f"{raw['id']}:{dimension}"
                status, _ = resolve(sorted(by_scenario.get(scenario_id, [])))
                if dimension in excluded and status != "covered":
                    status = "excluded"
                totals[kind][status] += 1

    def summarize(counter: Counter) -> dict:
        applicable = sum(count for status, count in counter.items() if status != "excluded")
        return {
            "applicable": applicable,
            **{status: counter[status] for status in
               ("covered", "defect_only", "undecided", "deferred", "gap", "excluded")},
            "coverageRate": round(counter["covered"] / applicable, 4) if applicable else 0.0,
        }

    return {"syntax": summarize(totals["syntax"]), "api": summarize(totals["api"]),
            "total": summarize(totals["syntax"] + totals["api"])}


def compute_scenarios(syntax: dict, api: dict, inventory: dict, rows: list[dict], deferred: set[str],
                      run_id: str) -> dict:
    if _coverage_module is not None:
        return _coverage_module.compute(syntax, api, inventory, rows, deferred, run_id)["summary"]
    return fallback_scenarios(syntax, api, inventory, rows, deferred, run_id)


def case_entry(case_id: str, deps: list[str] | None = None, *, known_defect: str | None = None,
               open_question: str | None = None) -> dict:
    entry = {
        "caseId": case_id, "suite": "Old8Lang.Tests.Conformance.Area.FixtureTests",
        "featureIds": [case_id], "apiIds": [], "scenarioIds": [f"{case_id}:normal"],
        "hasExplicitScenarioIds": True, "modes": MODES,
        "assertionIdsByMode": {mode: ["status", "stdout"] for mode in MODES},
        "knownDefectLink": known_defect, "defectIds": [known_defect] if known_defect else [],
        "openQuestion": open_question, "policy": "FullRegression",
        "environmentDependencies": deps or [],
    }
    return entry


def evidence_row(case_id: str, mode: str, outcome: str, *,
                 known_link: str | None = None, awaiting: str | None = None,
                 open_question: str | None = None, detail: str | None = None) -> dict:
    failed = outcome in {"KnownFailure", "Failed"} or detail is not None
    assertions = [
        {"assertionId": "status", "status": "Passed" if not failed else "Passed"},
        {"assertionId": "stdout", "status": "Failed" if failed else "Passed"},
    ]
    row = {
        "runId": "", "timestampUtc": now(), "caseId": case_id, "scenarioIds": [f"{case_id}:normal"],
        "featureIds": [case_id], "apiIds": [], "mode": mode, "modeOutcome": outcome,
        "postconditionsPassed": True, "modePassed": outcome in {"Passed", "Undecided", "AwaitingBaseline"},
        "caseOutcome": outcome, "executionStatus": "Succeeded",
        "actualStage": "Observe" if outcome in {"KnownFailure", "KnownDefectRecovered", "Failed"} else "Execute",
        "failureReasons": [detail] if detail else [], "assertions": assertions,
        "crossModeDiscrepancies": [], "catalogVersion": "",
    }
    if known_link:
        row["knownDefectLink"] = known_link
    if awaiting:
        row["awaitingDefect"] = awaiting
    if open_question:
        row["openQuestion"] = open_question
    return row


def main() -> int:
    if Path(__file__).name == "check_layout.py":
        print("layout")
        return 2 if SCENARIO == "layout-fails" else 0
    if "--self-test" in sys.argv:
        print("self-test")
        return 0
    print("::error::candidate output must not become a workflow command")
    print("ENV " + " ".join(sorted(os.environ)), flush=True)
    run_id = sys.argv[sys.argv.index("--run-id") + 1]
    gate = sys.argv[sys.argv.index("--gate") + 1] if "--gate" in sys.argv else "strict"
    platform = platform_id()
    version = compact_version()
    known_document = load_json(CATALOG_DIR / "known-defects.json") if (CATALOG_DIR / "known-defects.json").exists() else {}
    entries = known_document.get("entries", [])
    root = REPO / "tests" / "artifacts" / run_id
    head = (REPO / ".git" / "HEAD").read_text(encoding="utf-8").strip()
    runsettings = (
        r"tests\RunSettings\default.runsettings"
        if gate == "pr" and platform == "win32-amd64"
        else "tests/RunSettings/default.runsettings"
    )
    write(root / "run-plan.json", {
        "runId": run_id, "projectId": "All", "profile": "default", "gate": gate, "configuration": "Release",
        "platform": platform, "projects": PROJECTS, "environment": [],
        "runsettings": runsettings, "gitHead": head, "gitStatus": [],
        "catalogVersion": plan_catalog_version(),
    })
    if SCENARIO == "hangs":
        time.sleep(60)
        return 1

    inventory_cases = [case_entry("SYN-A")]
    if SCENARIO == "strict-complete":
        inventory_cases = [case_entry("SYN-A"), case_entry("SYN-B"), case_entry("API-A")]
    deferred = set()
    environment_report: dict[str, list[str]] = {}
    rows: list[dict] = []
    conformance_tests: list[tuple[str, str, str, str]] = []
    runtime_fail: list[tuple[str, str, str, str]] = []
    if SCENARIO == "known-failure":
        inventory_cases = [case_entry("SYN-A", known_defect="CMD-900")]
    elif SCENARIO == "awaiting":
        inventory_cases = [case_entry("SYN-A", known_defect="CMD-900")]
    elif SCENARIO == "undecided":
        question = "Fixture open question for undecided case"
        inventory_cases = [case_entry("SYN-A", open_question=question)]
    elif SCENARIO == "deferred":
        inventory_cases = [case_entry("SYN-A"), case_entry("SYN-B", ["python_runtime"])]
        deferred = {"SYN-B"}
        environment_report = {"SYN-B": ["python_runtime"]}
    elif SCENARIO in {"runtime-known-failure", "runtime-known-failure-changed"}:
        runtime_fail.append((
            "Old8Lang.Tests.Backends.Area.KnownFailureFixture",
            "Old8Lang.Tests.Backends.Area.KnownFailureFixture.Test",
            "Failed",
            "fixture known failure detail" if SCENARIO == "runtime-known-failure" else "different failure detail",
        ))
    elif SCENARIO == "runtime-known-failure-parameterized":
        runtime_fail.extend([
            (
                "Old8Lang.Tests.Backends.Area.KnownFailureFixture",
                'Old8Lang.Tests.Backends.Area.KnownFailureFixture.TheoryCase(mode: "good")',
                "Passed", "",
            ),
            (
                "Old8Lang.Tests.Backends.Area.KnownFailureFixture",
                'Old8Lang.Tests.Backends.Area.KnownFailureFixture.TheoryCase(mode: "bad")',
                "Failed",
                "fixture parameterized failure detail",
            ),
        ])
    elif SCENARIO == "runtime-known-recovered":
        runtime_fail.append((
            "Old8Lang.Tests.Backends.Area.RecoveredFixture",
            "Old8Lang.Tests.Backends.Area.RecoveredFixture.Test",
            "Passed", "",
        ))
    for mode in MODES:
        if SCENARIO == "known-failure" and mode == "Il":
            rows.append(evidence_row("SYN-A", mode, "KnownFailure", known_link="CMD-900", detail="stdout mismatch fixture"))
        elif SCENARIO == "awaiting" and mode == "Vm":
            rows.append(evidence_row("SYN-A", mode, "AwaitingBaseline", awaiting="CMD-900"))
            rows[-1]["modePassed"] = False
        elif SCENARIO == "undecided":
            rows.append(evidence_row("SYN-A", mode, "Undecided", open_question=inventory_cases[0]["openQuestion"]))
        elif SCENARIO == "unknown-known-failure" and mode == "Il":
            rows.append(evidence_row("SYN-A", mode, "KnownFailure", known_link="CMD-900", detail="unregistered mutation"))
        elif SCENARIO == "forged-recovered" and mode == "Il":
            rows.append(evidence_row("SYN-A", mode, "KnownDefectRecovered", known_link="CMD-900"))
        elif SCENARIO == "forged-undecided" and mode == "Il":
            rows.append(evidence_row("SYN-A", mode, "Undecided", open_question=None))
        else:
            rows.append(evidence_row("SYN-A", mode, "Passed"))
    if SCENARIO == "strict-complete":
        rows.extend(evidence_row(case_id, mode, "Passed") for case_id in ("SYN-B", "API-A") for mode in MODES)
    for row in rows:
        row["runId"], row["catalogVersion"] = run_id, version

    catalog_syntax, catalog_api = (load_json(path) for path in CATALOGS)
    inventory = {"runId": run_id, "catalogVersion": version, "cases": inventory_cases}
    planned_keys = {(case["caseId"], mode) for case in inventory_cases if case["caseId"] not in deferred
                    for mode in case["modes"]}
    conformance_tests = [
        ("Old8Lang.Tests.Conformance.Area.BoundaryTests", "Old8Lang.Tests.Conformance.Area.BoundaryTests.First",
         "Passed", ""),
        ("Old8Lang.Tests.Conformance.Area.BoundaryTests",
         'Old8Lang.Tests.Conformance.Area.BoundaryTests.Second(caseId: "SYN-A")', "Passed", ""),
    ]
    if SCENARIO == "strict-complete":
        conformance_tests.extend(
            ("Old8Lang.Tests.Conformance.Area.BoundaryTests",
             f'Old8Lang.Tests.Conformance.Area.BoundaryTests.Complete(caseId: "{case_id}")', "Passed", "")
            for case_id in ("SYN-B", "API-A"))
    projects: dict[str, dict] = {}
    for project in PROJECTS:
        class_name = f"Old8Lang.Tests.{project}.{'Architecture' if project == 'Integration' else 'Area'}.BoundaryTests"
        tests = [
            (class_name, f"{class_name}.First", "Passed", ""),
            (class_name, f'{class_name}.Second(caseId: "SYN-A")', "Passed", ""),
        ]
        if project == "Backends":
            tests.extend(runtime_fail)
        if project == "Conformance":
            tests = conformance_tests
        write(root / project / "results.trx", trx(project, tests, allow_failed_summary=(gate == "pr")))
        write(root / project / "console.log", "ok\n")
        passed = sum(1 for test in tests if test[2] == "Passed")
        failed = sum(1 for test in tests if test[2] == "Failed")
        known_failure = failed if project == "Backends" else 0
        projects[project] = {
            "status": "Completed", "exitCode": 1 if failed else 0, "total": len(tests), "passed": passed,
            "failed": failed, "skipped": 0, "knownFailure": known_failure, "unregisteredFailure": 0,
        }
    known_failures_summary = []
    if SCENARIO in {"runtime-known-failure", "runtime-known-failure-changed", "runtime-known-failure-parameterized"}:
        for _, name, outcome, _ in runtime_fail:
            if outcome == "Failed":
                known_failures_summary.append(f"Backends: {name} [CMD-900]")
    write(root / "summary.json", {
        "runId": run_id, "profile": "default", "gate": gate, "platform": platform, "projects": projects,
        "knownFailures": known_failures_summary, "failures": [], "knownDefectRecovered": [],
        "emptyProjects": [], "infrastructureErrors": [], "skippedFailures": [],
    })
    write(root / "inventory.json", inventory)
    write(root / "evidence" / f"{run_id}.jsonl", "".join(json.dumps(row) + "\n" for row in rows))
    scenarios = compute_scenarios(catalog_syntax, catalog_api, inventory, rows, deferred, run_id)
    conformance_failed = sum(1 for test in conformance_tests if test[2] == "Failed")
    conformance_passed = sum(1 for test in conformance_tests if test[2] == "Passed")
    executed = sum(1 for row in rows if (row["caseId"], row["mode"]) in planned_keys)
    report = REPO / "conformance-artifacts"
    write(report / "coverage.json", {
        "runId": run_id, "catalogVersion": version, "strict": gate == "strict", "errors": [],
        "trx": {"total": len(conformance_tests), "passed": conformance_passed,
                "failed": conformance_failed, "skipped": 0},
        "inventory": {"cases": len(inventory_cases), "caseModes": len(planned_keys)},
        "evidence": {"records": len(rows), "executed": executed, "missing": 0,
                     "knownFailures": [f"{r['caseId']} [{r['mode']}]" for r in rows
                                       if r["modeOutcome"] == "KnownFailure"]},
        "environmentDeferred": {"count": len(deferred), "cases": environment_report},
        "stageContract": {"stages": ["Compile", "Execute", "Parse"], "vectors": 3},
        "scenarios": scenarios,
    })
    write(report / "scenarios.json", scenarios)
    for name in ("conformance-report.md", "discrepancy.md", "unrun.md"):
        write(report / name, "ok\n")
    if SCENARIO == "edits-source":
        write(REPO / "product" / "Scenario.cs", "good\n")
    if SCENARIO == "symlink":
        (root / "link").symlink_to("/etc/hosts")
    return 1 if SCENARIO == "green-but-fails" else 0


if __name__ == "__main__":
    sys.exit(main())
