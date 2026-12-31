#!/usr/bin/env python3
"""统一测试入口：构建、按项目独立执行、收集 TRX、按精确已知缺陷基线判定门禁。

返回码：0 门禁接受；1 未登记失败/缺陷表现变化/strict 失败；2 计划、发现或结果基础设施错误；3 必需环境缺失。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import platform
import re
import subprocess
import sys
import tempfile
import uuid
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path

import affected_contracts

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
TESTS = REPO / "tests"
PROJECTS = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
PROFILES = {
    "default": "RunSettings/default.runsettings",
    "environment": "RunSettings/environment.runsettings",
    "performance": "RunSettings/performance.runsettings",
    "extended": "RunSettings/extended.runsettings",
}
TRX_NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


def project_path(project: str) -> Path:
    return TESTS / f"Old8Lang.Tests.{project}" / f"Old8Lang.Tests.{project}.csproj"


def codegen_check_command(configuration: str) -> list[str]:
    return [
        "dotnet",
        f"Old8Lang.CodeGen/bin/{configuration}/net10.0/Old8Lang.CodeGen.dll",
        "--check",
        "--config",
        "Old8Lang.CodeGen/visitor-codegen.json",
    ]


def run_codegen_check(configuration: str, repo: Path = REPO) -> int:
    dll = repo / "Old8Lang.CodeGen" / "bin" / configuration / "net10.0" / "Old8Lang.CodeGen.dll"
    if not dll.exists():
        print(f"未找到 Old8Lang.CodeGen 构建产物: {dll}；请先构建 Old8Lang.slnx。", file=sys.stderr)
        return 2
    completed = subprocess.run(codegen_check_command(configuration), cwd=repo)
    if completed.returncode != 0:
        print("CodeGen 生成物漂移检查未通过，请运行代码生成器刷新 Generated/。", file=sys.stderr)
        return 1
    return 0


def git(*args: str) -> str:
    try:
        return subprocess.check_output(["git", *args], cwd=REPO, text=True, stderr=subprocess.DEVNULL).strip()
    except (subprocess.CalledProcessError, FileNotFoundError):
        return ""


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat()


def source_digest() -> str:
    digest = hashlib.sha256()
    paths = [REPO / "Old8Lang.slnx"]
    paths.extend(project_path(p) for p in PROJECTS)
    paths.append(REPO / "tests" / "Directory.Build.props")
    paths.extend(TESTS.glob("RunSettings/*.runsettings"))
    paths.extend(TESTS.glob("Catalog/*.json"))
    for path in sorted(set(paths)):
        if not path.exists():
            continue
        digest.update(str(path.relative_to(REPO)).encode())
        digest.update(path.read_bytes())
    digest.update(git("rev-parse", "HEAD").encode())
    digest.update(git("status", "--porcelain").encode())
    return "sha256:" + digest.hexdigest()


def load_json(path: Path) -> dict:
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def parse_trx(path: Path) -> tuple[list[dict], list[str]]:
    errors: list[str] = []
    try:
        payload = path.read_bytes()
        if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
            return [], [f"TRX 包含不允许的 DTD/实体声明: {path}"]
        root = ET.fromstring(payload)
    except (ET.ParseError, OSError) as exc:
        return [], [f"TRX 无法解析: {path}: {exc}"]
    results = []
    for element in root.iter(f"{TRX_NS}UnitTestResult"):
        name = element.get("testName") or ""
        outcome = element.get("outcome") or "Unknown"
        message = element.find(f"{TRX_NS}Output/{TRX_NS}ErrorInfo/{TRX_NS}Message")
        results.append(
            {
                "testName": name,
                "outcome": outcome,
                "duration": element.get("duration"),
                "resultId": element.get("testId") or element.get("executionId"),
                "message": (message.text or "") if message is not None else "",
            }
        )
    counters = root.find(f".//{TRX_NS}Counters")
    if counters is None:
        errors.append(f"TRX 缺少 Counters: {path}")
    return results, errors


def defect_key(test_name: str) -> str:
    # 稳定键优先使用 FQN；参数化数据行保留完整显示名。
    return test_name.split("(", 1)[0]


def match_known_defect(result: dict, defects: list[dict], platform_id: str) -> dict | None:
    key = defect_key(result["testName"])
    for defect in defects:
        if defect.get("testId") not in {result["testName"], key}:
            continue
        platforms = defect.get("platforms")
        if platforms and platform_id not in platforms:
            continue
        if defect.get("assertionId") not in (None, "", "test"):
            continue
        pattern = defect.get("failurePattern")
        if pattern and not re.search(pattern, result.get("message", "")):
            continue
        return defect
    return None


def should_fail_on_skips(profile: str, gate: str) -> bool:
    """默认档或严格档下任何 Skipped 都必须判定失败。"""
    return profile == "default" or gate == "strict"


def unexplained_test_exit(exit_code: int, results: list[dict]) -> bool:
    """A test failure exit must be supported by a failed result in the TRX."""
    return exit_code == 1 and not any(result["outcome"] == "Failed" for result in results)


def run_self_test() -> int:
    """门禁反向注入自测（不运行真实测试，不污染工作树）。"""
    problems: list[str] = []
    layout = subprocess.run(
        [sys.executable, str(TESTS / "Tools" / "check_layout.py"), "--self-test"],
        capture_output=True, text=True,
    )
    if layout.returncode != 0:
        problems.append(f"check_layout --self-test 失败: {layout.stdout}{layout.stderr}")
    if not should_fail_on_skips("default", "pr"):
        problems.append("默认档未启用 Skip 拒绝")
    if not should_fail_on_skips("performance", "strict"):
        problems.append("严格档未启用 Skip 拒绝")
    trx = """<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
    <UnitTestResult testName="Fake.Tests.SkippedCase" outcome="NotExecuted" testId="1" executionId="1">
      <Output><ErrorInfo><Message>Skipped by mutation self-test</Message></ErrorInfo></Output>
    </UnitTestResult>
  </Results>
  <ResultSummary><Counters total="1" executed="0" passed="0" failed="0" notExecuted="1" /></ResultSummary>
</TestRun>
"""
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp) / "skip.trx"
        path.write_text(trx, encoding="utf-8")
        results, errors = parse_trx(path)
        if errors:
            problems.append(f"合成 TRX 解析失败: {errors}")
        skipped = [r for r in results if r["outcome"] in {"NotExecuted", "Skipped", "Inconclusive"}]
        if len(skipped) != 1:
            problems.append("合成 TRX 的 Skipped 用例未被识别")
        passed_trx = trx.replace('outcome="NotExecuted"', 'outcome="Passed"').replace(
            'executed="0" passed="0" failed="0" notExecuted="1"',
            'executed="1" passed="1" failed="0" notExecuted="0"',
        )
        path.write_text(passed_trx, encoding="utf-8")
        passed_results, errors = parse_trx(path)
        if errors or not unexplained_test_exit(1, passed_results):
            problems.append("全 Passed 的 TRX 未拒绝退出码 1")
        if unexplained_test_exit(0, passed_results) or unexplained_test_exit(1, [{"outcome": "Failed"}]):
            problems.append("测试退出码判定错误")
    known_path = TESTS / "Catalog" / "known-defects.json"
    if known_path.exists():
        for entry in load_json(known_path).get("entries", []):
            if not entry.get("defectId") or not entry.get("testId"):
                problems.append(f"已知缺陷条目缺少稳定标识: {entry}")
    if problems:
        print("run_tests.py 自测失败：", file=sys.stderr)
        for problem in problems:
            print(f"- {problem}", file=sys.stderr)
        return 2
    print("run_tests.py 反向注入自测通过：Skip 拒绝、TRX 解析、布局门禁与缺陷登记校验。")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--profile", choices=sorted(PROFILES), default="default")
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--gate", choices=["pr", "strict"], default="pr")
    parser.add_argument("--project", action="append", dest="projects")
    parser.add_argument("--environment", default="")
    parser.add_argument("--run-id")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--skip-conformance-report", action="store_true", help="跳过契约报告（仅建议单项目诊断时使用）")
    args = parser.parse_args()

    if args.self_test:
        return run_self_test()

    selected = args.projects or PROJECTS
    unknown = [p for p in selected if p not in PROJECTS]
    if unknown:
        print(f"未知项目: {', '.join(unknown)}", file=sys.stderr)
        return 2
    if not args.projects and set(selected) != set(PROJECTS):
        print("默认执行必须精确包含七个项目。", file=sys.stderr)
        return 2
    for project in selected:
        if not project_path(project).exists():
            print(f"项目缺失: {project_path(project)}", file=sys.stderr)
            return 2

    # 前置布局与规范门禁：失败直接退出，省去无效构建。
    layout_check = subprocess.run(
        [sys.executable, str(TESTS / "Tools" / "check_layout.py")],
        cwd=REPO,
    )
    if layout_check.returncode != 0:
        print("布局门禁未通过，终止测试运行。", file=sys.stderr)
        return 2

    # 覆盖登记的历史校验，以及门禁工具的单元测试：秒级，构建前就能发现绕过，也不受 --skip-conformance-report 影响。
    if args.profile == "default" and not args.projects:
        for script in ("coverage_history.py", "test_coverage_history.py", "test_contract_rules.py", "test_affected_contracts.py",
                       "test_dev_workflow.py", "test_known_defects.py", "test_mode_support.py", "test_pending_outcomes.py", "mode_support.py",
                       # 云端工具依赖 POSIX 进程组。
                       *(("test_cloud_acceptance.py",) if os.name == "posix" else ())):
            if subprocess.run([sys.executable, str(TESTS / "Tools" / script)], cwd=REPO).returncode != 0:
                print(f"{script} 未通过，终止测试运行。", file=sys.stderr)
                return 2

    run_id = args.run_id or datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + uuid.uuid4().hex[:8]
    platform_id = f"{sys.platform}-{platform.machine()}".lower().replace("/", "-")
    run_root = TESTS / "artifacts" / run_id
    run_root.mkdir(parents=True, exist_ok=True)

    known_path = TESTS / "Catalog" / "known-defects.json"
    known_entries = load_json(known_path).get("entries", []) if known_path.exists() else []
    applicable_defects = [
        defect for defect in known_entries
        if not defect.get("platforms") or platform_id in defect["platforms"]
    ]
    known_keys = {
        defect_key(defect.get("testId", "")): defect
        for defect in applicable_defects if defect.get("testId")
    }
    matched_defect_ids: set[str] = set()
    observed_known: dict[str, str] = {}
    settings = TESTS / PROFILES[args.profile]
    if not settings.exists():
        print(f"缺少 runsettings: {settings}", file=sys.stderr)
        return 2

    env_plan = None
    env_plan_path = None
    services = [s.strip() for s in args.environment.split(",") if s.strip()]
    if args.profile == "environment" and not services:
        print("environment 档必须显式 --environment。", file=sys.stderr)
        return 3
    if services:
        prepare = TESTS / "Environment" / "prepare.py"
        if not prepare.exists():
            print("缺少 tests/Environment/prepare.py，无法准备必需环境。", file=sys.stderr)
            return 3
        completed = subprocess.run(
            [sys.executable, str(prepare), "--services", ",".join(services), "--run-id", run_id],
            cwd=REPO,
        )
        if completed.returncode != 0:
            print("环境准备失败。", file=sys.stderr)
            return 3
        env_plan_path = TESTS / "artifacts" / "environment" / run_id / "env.json"
        env_plan = load_json(env_plan_path)

    plan = {
        "schemaVersion": 1,
        "runId": run_id,
        "sourceDigest": source_digest(),
        "catalogVersion": hashlib.sha256(
            b"".join(p.read_bytes() for p in sorted((TESTS / "Catalog").glob("*.json")))
        ).hexdigest()[:16],
        "projectId": "All" if not args.projects else selected[0],
        "profile": args.profile,
        "platform": platform_id,
        "configuration": args.configuration,
        "gate": args.gate,
        "projects": selected,
        "runsettings": str(settings.relative_to(REPO)),
        "environment": services,
        "environmentPlan": env_plan,
        "createdAt": utc_now(),
        "gitHead": git("rev-parse", "HEAD"),
        "gitStatus": git("status", "--porcelain").splitlines(),
    }
    (run_root / "run-plan.json").write_text(json.dumps(plan, ensure_ascii=False, indent=2), encoding="utf-8")

    if not args.no_build:
        build = subprocess.run(
            ["dotnet", "build", str(REPO / "Old8Lang.slnx"), "--configuration", args.configuration, "--nologo"],
            cwd=REPO,
        )
        if build.returncode != 0:
            print("构建失败。", file=sys.stderr)
            return 2

    if args.profile == "default" and not args.projects:
        codegen_rc = run_codegen_check(args.configuration)
        if codegen_rc != 0:
            return codegen_rc

    summary = {
        "runId": run_id,
        "profile": args.profile,
        "gate": args.gate,
        "platform": platform_id,
        "projects": {},
        "knownFailures": [],
        "failures": [],
        "knownDefectRecovered": [],
        "emptyProjects": [],
        "infrastructureErrors": [],
        "skippedFailures": [],
    }

    # 语境矩阵默认只跑固定抽样；语法有变化的特性跑全部语境。历史不可用时前面的历史校验已经失败。
    try:
        matrix_features = affected_contracts.matrix_features(REPO, affected_contracts.default_base(REPO))
    except (affected_contracts.coverage_history.HistoryError, ValueError) as exc:
        print(f"无法确定有变化的语法: {exc}", file=sys.stderr)
        return 2

    for project in selected:
        project_dir = run_root / project
        project_dir.mkdir(parents=True, exist_ok=True)
        command = [
            "dotnet", "test", str(project_path(project)),
            "--configuration", args.configuration,
            "--settings", str(settings),
            "--logger", "trx;LogFileName=results.trx",
            "--results-directory", str(project_dir),
            "--nologo",
        ]
        if args.no_build:
            command.insert(3, "--no-build")
        if args.profile == "environment" and services:
            service_filter = "|".join(f"Service={service}" for service in ["plan", *services])
            command.extend(["--filter", f"({service_filter})"])
        test_environment = {
            **os.environ,
            "O8_TEST_RUN_ID": run_id,
            "O8_CONFORMANCE_RUN_ID": run_id,
            "O8_CONFORMANCE_EVIDENCE_FILE": str(run_root / "evidence"),
            "O8_CONFORMANCE_INVENTORY_FILE": str(run_root / "inventory.json"),
            "O8_MATRIX_FEATURES": ",".join(sorted(matrix_features)),
        }
        if env_plan is not None:
            pydll = (env_plan.get("resources") or {}).get("pythonPydll")
            if pydll and not test_environment.get("PYTHONNET_PYDLL"):
                test_environment["PYTHONNET_PYDLL"] = pydll
        if env_plan_path is not None:
            test_environment["O8_ENVIRONMENT_PLAN"] = str(env_plan_path.relative_to(REPO))
        log_path = project_dir / "console.log"
        with open(log_path, "w", encoding="utf-8") as log:
            completed = subprocess.run(command, cwd=REPO, env=test_environment, stdout=log, stderr=subprocess.STDOUT)
        trx_path = project_dir / "results.trx"
        if completed.returncode not in (0, 1) or not trx_path.exists():
            summary["projects"][project] = {"status": "InfrastructureError", "exitCode": completed.returncode}
            summary["infrastructureErrors"].append(
                f"{project}: exit={completed.returncode}, trx={'present' if trx_path.exists() else 'missing'}"
            )
            continue

        results, trx_errors = parse_trx(trx_path)
        if trx_errors:
            summary["infrastructureErrors"].extend(f"{project}: {e}" for e in trx_errors)
        if unexplained_test_exit(completed.returncode, results):
            summary["projects"][project] = {"status": "InfrastructureError", "exitCode": completed.returncode}
            summary["infrastructureErrors"].append(f"{project}: exit=1, TRX 中没有 Failed 结果")
            continue
        if not results:
            summary["emptyProjects"].append(project)
        for result in results:
            key = defect_key(result["testName"])
            if key in known_keys:
                observed_known[key] = result["outcome"]
        failed = [r for r in results if r["outcome"] == "Failed"]
        passed = [r for r in results if r["outcome"] == "Passed"]
        skipped = [r for r in results if r["outcome"] in {"NotExecuted", "Skipped", "Inconclusive"}]
        project_known, project_new = [], []
        for result in failed:
            defect = match_known_defect(result, known_entries, platform_id)
            if defect is None:
                project_new.append(result)
            else:
                matched_defect_ids.add(defect["defectId"])
                project_known.append({"testName": result["testName"], "defectId": defect.get("defectId")})
        for result in project_known:
            summary["knownFailures"].append(f"{project}: {result['testName']} [{result['defectId']}]")
        for result in project_new:
            summary["failures"].append(f"{project}: {result['testName']}")
        summary["projects"][project] = {
            "status": "Completed",
            "exitCode": completed.returncode,
            "total": len(results),
            "passed": len(passed),
            "failed": len(failed),
            "skipped": len(skipped),
            "knownFailure": len(project_known),
            "unregisteredFailure": len(project_new),
        }
        if skipped and should_fail_on_skips(args.profile, args.gate):
            for result in skipped:
                summary["skippedFailures"].append(f"{project}: {result['testName']}")

    for defect in applicable_defects:
        if defect["defectId"] in matched_defect_ids:
            continue
        key = defect_key(defect.get("testId", ""))
        if observed_known.get(key) == "Passed":
            summary["knownDefectRecovered"].append(
                f"{defect['defectId']}: {defect['testId']} 已通过，基线未清理"
            )

    empty = summary["emptyProjects"]
    if empty and (args.profile == "default" or args.projects or len(empty) == len(selected)):
        summary["infrastructureErrors"].extend(f"{project}: 零发现" for project in empty)

    summary["finishedAt"] = utc_now()
    (run_root / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False, indent=2))

    exit_code = 0
    if summary["infrastructureErrors"]:
        exit_code = 2
    elif summary["skippedFailures"]:
        exit_code = 1
    elif summary["failures"] or summary["knownDefectRecovered"]:
        exit_code = 1
    elif args.gate == "strict" and summary["knownFailures"]:
        exit_code = 1

    if args.projects:
        print("提示：单项目诊断不算完整门禁通过。", file=sys.stderr)
    elif exit_code == 0 and args.profile in {"default", "extended"}:
        reconcile = subprocess.run(
            [sys.executable, str(TESTS / "Tools" / "reconcile_results.py"), "--run-dir", str(run_root)],
            cwd=REPO,
        )
        if reconcile.returncode != 0:
            print("reconcile_results 对账失败。", file=sys.stderr)
            exit_code = 2
        if args.profile == "default":
            if args.skip_conformance_report:
                print("提示：已跳过 conformance_report，因此不算完整门禁通过。", file=sys.stderr)
            elif exit_code == 0:
                app_dll = REPO / "apps" / "Old8Lang.App" / "bin" / args.configuration / "net10.0" / "Old8Lang.App.dll"
                report_cmd = [
                    sys.executable, str(TESTS / "Tools" / "conformance_report.py"),
                    "--trx", str(run_root / "Conformance" / "results.trx"),
                    "--app", str(app_dll),
                    "--output", str(REPO / "conformance-artifacts"),
                    "--inventory", str(run_root / "inventory.json"),
                    "--evidence", str(run_root / "evidence"),
                    "--run-id", run_id,
                    "--self-test",
                ]
                if args.gate == "strict":
                    report_cmd.append("--strict")
                report = subprocess.run(report_cmd, cwd=REPO)
                if report.returncode != 0:
                    print("conformance_report 契约门禁失败。", file=sys.stderr)
                    exit_code = 1
    return exit_code


if __name__ == "__main__":
    sys.exit(main())
