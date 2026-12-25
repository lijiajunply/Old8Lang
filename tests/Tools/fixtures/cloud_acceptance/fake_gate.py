"""test_cloud_acceptance.py 专用的合成门禁：按 product/Scenario.cs 生成证据，不构建也不运行真实测试。

在临时仓库中同时充当 tests/Tools/run_tests.py 与 check_layout.py。
"""
import hashlib
import json
import os
import sys
import time
import uuid
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
PROJECTS = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
MODES = ["Interpreter", "Il", "Vm"]
CATALOGS = [REPO / "tests" / "Catalog" / name for name in ("syntax-catalog.json", "api-catalog.json")]
VERSION = hashlib.sha256(b"".join(path.name.encode() + path.read_bytes() for path in CATALOGS)).hexdigest()[:16]
SCENARIO = (REPO / "product" / "Scenario.cs").read_text(encoding="utf-8").strip()


def now() -> str:
    return datetime.now(timezone.utc).isoformat()


def write(path: Path, payload: object) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(payload if isinstance(payload, str) else json.dumps(payload), encoding="utf-8")


def trx(project: str, tests: list[tuple[str, str]]) -> str:
    started = now()
    rows, definitions = [], []
    for class_name, name in tests:
        test, execution = uuid.uuid4(), uuid.uuid4()
        rows.append(f'<UnitTestResult executionId="{execution}" testId="{test}" testName="{name}" outcome="Passed" />')
        definitions.append(f'<UnitTest name="{name}" storage="/w/old8lang.tests.{project.lower()}.dll" id="{test}">'
                           f'<Execution id="{execution}" /><TestMethod className="{class_name}" name="Case" /></UnitTest>')
    count = len(tests)
    return (f'<?xml version="1.0" encoding="utf-8"?><TestRun id="{uuid.uuid4()}" '
            'xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
            f'<Times start="{started}" finish="{now()}" /><Results>{"".join(rows)}</Results>'
            f'<TestDefinitions>{"".join(definitions)}</TestDefinitions><ResultSummary outcome="Completed">'
            f'<Counters total="{count}" executed="{count}" passed="{count}" failed="0" notExecuted="0" />'
            '</ResultSummary></TestRun>')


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
    root = REPO / "tests" / "artifacts" / run_id
    catalog = b"".join(path.read_bytes() for path in sorted((REPO / "tests" / "Catalog").glob("*.json")))
    head = (REPO / ".git" / "HEAD").read_text(encoding="utf-8").strip()
    write(root / "run-plan.json", {
        "runId": run_id, "projectId": "All", "profile": "default", "gate": "strict", "configuration": "Release",
        "platform": "linux-x86_64", "projects": PROJECTS, "environment": [],
        "runsettings": "tests/RunSettings/default.runsettings", "gitHead": head, "gitStatus": [],
        "catalogVersion": hashlib.sha256(catalog).hexdigest()[:16],
    })
    if SCENARIO == "hangs":
        time.sleep(60)
        return 1
    projects = {}
    for project in PROJECTS:
        area = "Architecture" if project == "Integration" else "Area"
        class_name = f"Old8Lang.Tests.{project}.{area}.BoundaryTests"
        tests = [(class_name, f"{class_name}.First"), (class_name, f"{class_name}.Second(caseId: &quot;SYN-A&quot;)")]
        write(root / project / "results.trx", trx(project, tests))
        write(root / project / "console.log", "ok\n")
        projects[project] = {"status": "Completed", "exitCode": 0, "total": 2, "passed": 2, "failed": 0,
                             "skipped": 0, "knownFailure": 0, "unregisteredFailure": 0}
    write(root / "summary.json", {
        "runId": run_id, "profile": "default", "gate": "strict", "platform": "linux-x86_64", "projects": projects,
        "knownFailures": [], "failures": [], "knownDefectRecovered": [], "emptyProjects": [],
        "infrastructureErrors": [], "skippedFailures": [],
    })
    write(root / "inventory.json", {"runId": run_id, "catalogVersion": VERSION, "cases": [
        {"caseId": "SYN-A", "modes": MODES, "assertionIdsByMode": {mode: ["status", "stdout"] for mode in MODES}}]})
    write(root / "evidence" / f"{run_id}.jsonl", "".join(json.dumps({
        "runId": run_id, "catalogVersion": VERSION, "caseId": "SYN-A", "mode": mode, "modeOutcome": "Passed",
        "caseOutcome": "Passed", "modePassed": True, "postconditionsPassed": True, "failureReasons": [],
        "crossModeDiscrepancies": [], "assertions": [
            {"assertionId": "status", "status": "Passed"}, {"assertionId": "stdout", "status": "Passed"}],
    }) + "\n" for mode in MODES))
    report = REPO / "conformance-artifacts"
    write(report / "coverage.json", {
        "runId": run_id, "strict": True, "errors": [], "catalogVersion": VERSION,
        "trx": {"total": 2, "passed": 2, "failed": 0, "skipped": 0}, "inventory": {"cases": 1, "caseModes": 3},
        "evidence": {"executed": 3, "missing": 0}, "environmentDeferred": {"count": 0},
        "stageContract": {"stages": ["Compile", "Execute", "Parse"]},
    })
    for name in ("conformance-report.md", "discrepancy.md", "unrun.md"):
        write(report / name, "ok\n")
    if SCENARIO == "edits-source":
        write(REPO / "product" / "Scenario.cs", "good\n")
    if SCENARIO == "symlink":
        (root / "link").symlink_to("/etc/hosts")
    # green-but-fails：证据全绿而进程失败，验证不会仅凭 summary 放行。
    return 1 if SCENARIO == "green-but-fails" else 0


if __name__ == "__main__":
    sys.exit(main())
