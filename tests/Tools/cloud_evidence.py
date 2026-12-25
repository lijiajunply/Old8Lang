"""云端 strict 证据的独立核验：只读取数据与 git 对象，不执行候选代码。

summary.json 从不单独作为放行依据：计数由 TRX 重新统计，三端契约由 inventory 与逐条证据重新对账。
任何缺失、重复、错配、非通过或无法解析的内容都记为问题；问题非空即拒绝。
"""
from __future__ import annotations

import hashlib
import json
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from datetime import datetime, timedelta
from pathlib import Path, PurePosixPath

PROJECTS = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
REQUIRED_MODES = ("Interpreter", "Il", "Vm")
CONTRACT_STAGES = ["Compile", "Execute", "Parse"]
RUNNER_PLATFORM = "linux-x86_64"
REPORT_FILES = ("coverage.json", "conformance-report.md", "discrepancy.md", "unrun.md")
ARCHITECTURE = "tests/Old8Lang.Tests.Integration/Architecture"
HISTORY_TOOL = "tests/Tools/coverage_history.py"
TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
CASE_RE = re.compile(r'caseId: "([^"]+)"')
CLOCK_SLACK = timedelta(seconds=5)


class EvidenceError(Exception):
    pass


def check_upstream(env: dict[str, str]) -> list[str]:
    """上游必须真实成功；失败、取消、跳过或来自其他 attempt 都拒绝。"""
    problems = [f"上游 {job} 结论为 {env.get(name) or '缺失'}，不是 success"
                for job, name in (("validate", "O8_VALIDATE_RESULT"), ("strict", "O8_STRICT_RESULT"))
                if env.get(name) != "success"]
    attempt = env.get("GITHUB_RUN_ATTEMPT")
    problems += [f"{job} 属于 attempt {env.get(name) or '缺失'}，当前为 {attempt}；请重跑全部 job"
                 for job, name in (("validate", "O8_VALIDATE_ATTEMPT"), ("strict", "O8_STRICT_ATTEMPT"))
                 if not attempt or env.get(name) != attempt]
    if not re.fullmatch(r"[1-9][0-9]*", env.get("O8_ARTIFACT_ID", "")):
        problems.append("缺少上游 artifact ID")
    if not re.fullmatch(r"(sha256:)?[0-9a-f]{64}", env.get("O8_ARTIFACT_DIGEST", "")):
        problems.append("缺少上游 artifact 摘要")
    return problems


def unique_object(pairs: list[tuple[str, object]]) -> dict:
    result = dict(pairs)
    if len(result) != len(pairs):
        raise EvidenceError("JSON 含重复键")
    return result


def parse_json(data: bytes) -> dict:
    payload = json.loads(data.decode("utf-8-sig"), object_pairs_hook=unique_object)
    if not isinstance(payload, dict):
        raise EvidenceError("JSON 根节点不是对象")
    return payload


def same(actual: object, expected: object) -> bool:
    """区分 0/False、1/True，避免类型混淆的证据通过比较。"""
    return type(actual) is type(expected) and actual == expected


def git_bytes(repo: Path, *args: str) -> bytes:
    result = subprocess.run(["git", "--no-optional-locks", "-C", str(repo), *args], capture_output=True)
    if result.returncode != 0:
        raise EvidenceError(f"git {args[0]} 失败: {result.stderr.decode(errors='replace')}")
    return result.stdout


def tree_files(repo: Path, commit: str, directory: str) -> list[str]:
    raw = git_bytes(repo, "ls-tree", "-r", "-z", "--name-only", commit, "--", directory)
    return sorted(name for name in raw.decode("utf-8", "surrogateescape").split("\0") if name)


class Verifier:
    def __init__(self, evidence: Path, request, review: dict, manifest_sha256: str, trusted: Path):
        self.evidence = evidence
        self.request = request
        self.review = review
        self.manifest_sha256 = manifest_sha256
        self.trusted = trusted
        self.problems: list[str] = []
        self.facts: dict = {}
        self.window: tuple[datetime, datetime] | None = None
        self.passed_case_ids: set[str] = set()
        self.conformance_total = -1

    def expect(self, condition: bool, message: str) -> None:
        if not condition:
            self.problems.append(message)

    def match(self, label: str, actual: object, expected: object) -> None:
        self.expect(same(actual, expected), f"{label} 不符：期望 {expected!r}，实际 {actual!r}")

    def load(self, relative: str) -> dict:
        path = self.evidence / relative
        if not path.is_file():
            raise EvidenceError(f"缺少必需证据 {relative}")
        return parse_json(path.read_bytes())

    def run(self) -> tuple[list[str], dict]:
        sections = [("证据清单", self.check_manifest), ("运行身份", self.check_context),
                    ("执行记录", self.check_execution), ("运行计划", self.check_plan),
                    ("测试结果", self.check_results), ("三端契约", self.check_contract),
                    ("契约报告", self.check_report), ("结果对账", self.check_reconcile)]
        for title, section in sections:
            try:
                section()
            except EvidenceError as exc:
                self.problems.append(f"{title}: {exc}")
            except Exception as exc:  # noqa: BLE001 - 证据不可信，任何解析异常都只能拒绝。
                self.problems.append(f"{title}: 证据格式无效（{type(exc).__name__}: {exc}）")
        return self.problems, self.facts

    # ------------------------------------------------------------ 完整性与身份

    def check_manifest(self) -> None:
        path = self.evidence / "manifest.json"
        manifest = self.load("manifest.json")
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        self.match("清单 SHA-256", digest, self.manifest_sha256)
        self.match("清单状态", manifest["status"], "complete")
        self.match("收集问题", manifest["problems"], [])
        listed: dict[str, dict] = {}
        for item in manifest["files"]:
            name = item["path"]
            pure = PurePosixPath(name)
            if pure.is_absolute() or ".." in pure.parts or name != pure.as_posix() or name in listed:
                raise EvidenceError(f"清单路径非法或重复: {name}")
            listed[name] = item
        actual = set()
        for entry in self.evidence.rglob("*"):
            if entry.is_symlink():
                raise EvidenceError(f"证据含符号链接: {entry.name}")
            if entry.is_file() and entry != path:
                actual.add(entry.relative_to(self.evidence).as_posix())
        for name in sorted(actual ^ set(listed))[:20]:
            self.problems.append(f"清单与实际文件不一致: {name}")
        for name in sorted(actual & set(listed)):
            data = (self.evidence / name).read_bytes()
            self.expect(same(listed[name]["size"], len(data))
                        and listed[name]["sha256"] == hashlib.sha256(data).hexdigest(), f"文件摘要不符: {name}")
        self.facts["manifestSha256"] = digest
        self.facts["fileCount"] = len(actual)

    def check_context(self) -> None:
        context = self.load("context.json")
        expected = self.request.identity()
        self.match("身份字段集合", sorted(context["identity"]), sorted(expected))
        for key, value in expected.items():
            self.match(f"身份 {key}", context["identity"].get(key), value)
        self.match("门禁审核记录", context["gateReview"], self.review)
        environment = context["environment"]
        for key, value in (("runnerOs", "Linux"), ("runnerArch", "X64"), ("runnerEnvironment", "github-hosted")):
            self.match(f"环境 {key}", environment.get(key), value)
        for key in ("imageOs", "imageVersion", "python", "dotnet", "kernel"):
            self.expect(environment.get(key) not in (None, "", "unavailable"), f"环境缺少 {key}")
        self.facts["environment"] = environment

    def check_execution(self) -> None:
        execution = self.load("execution.json")
        self.match("执行状态", execution["status"], "finished")
        self.match("门禁退出码", execution["exitCode"], 0)
        clean_checkout = {"head": self.request.candidate, "shallow": False, "trackedChanges": []}
        self.match("执行前检出", execution["checkoutBefore"], clean_checkout)
        self.match("执行后检出", execution["checkoutAfter"], clean_checkout)
        runner = "tests/Tools/run_tests.py"
        commands = {
            "layout": ["python", "tests/Tools/check_layout.py"],
            "gate-self-test": ["python", runner, "--self-test"],
            "strict-gate": ["python", runner, "--profile", "default", "--configuration", "Release",
                            "--gate", "strict", "--run-id", self.request.test_run_id],
        }
        required = ["layout", "gate-self-test", "strict-gate"]
        in_candidate = bool(tree_files(self.trusted, self.request.candidate, HISTORY_TOOL))
        if tree_files(self.trusted, self.request.baseline, HISTORY_TOOL) and not in_candidate:
            self.problems.append("候选移除了基线已有的覆盖历史门禁")
        if in_candidate:
            commands["coverage-history"] = ["python", HISTORY_TOOL]
            required.insert(2, "coverage-history")
        steps = execution["steps"]
        self.match("计划步骤", execution["planned"], required)
        self.match("实际步骤", [step["name"] for step in steps], required)
        previous = None
        for step in steps:
            name = step["name"]
            self.match(f"{name} 命令", step["command"], commands.get(name))
            self.match(f"{name} 退出码", step["exitCode"], 0)
            self.match(f"{name} 日志路径", step["log"], f"logs/{name}.log")
            log = self.evidence / "logs" / f"{name}.log"
            self.expect(log.is_file() and log.stat().st_size > 0, f"{name} 日志缺失或为空")
            started, finished = datetime.fromisoformat(step["startedAt"]), datetime.fromisoformat(step["finishedAt"])
            self.expect(started <= finished and (previous is None or previous <= started), f"{name} 时间顺序无效")
            previous = finished
            if name == "strict-gate":
                self.window = (started - CLOCK_SLACK, finished + CLOCK_SLACK)
        self.facts["commands"] = [{key: step[key] for key in ("name", "command", "exitCode")} for step in steps]

    def check_plan(self) -> None:
        plan = self.load("run/run-plan.json")
        catalog = [name for name in tree_files(self.trusted, self.request.candidate, "tests/Catalog")
                   if name.count("/") == 2 and name.endswith(".json")]
        payload = b"".join(git_bytes(self.trusted, "cat-file", "blob", f"{self.request.candidate}:{name}")
                           for name in catalog)
        for key, value in {
            "runId": self.request.test_run_id, "projectId": "All", "profile": "default", "gate": "strict",
            "configuration": "Release", "platform": RUNNER_PLATFORM, "projects": PROJECTS, "environment": [],
            "runsettings": "tests/RunSettings/default.runsettings", "gitHead": self.request.candidate,
            "gitStatus": [], "catalogVersion": hashlib.sha256(payload).hexdigest()[:16],
        }.items():
            self.match(f"计划 {key}", plan.get(key), value)

    # ------------------------------------------------------------ TRX 与 summary

    def read_trx(self, project: str) -> tuple[ET.Element, list[tuple[ET.Element, str]]]:
        path = self.evidence / "run" / project / "results.trx"
        if not path.is_file():
            raise EvidenceError(f"{project} 缺少 TRX")
        payload = path.read_bytes()
        # 先解码再查 DTD，避免以 UTF-16 等编码绕过字节匹配。
        text = payload.decode("utf-8-sig")
        if "<!DOCTYPE" in text or "<!ENTITY" in text:
            raise EvidenceError(f"{project} TRX 含 DTD/实体声明")
        root = ET.fromstring(text.encode("utf-8"))
        if root.tag != f"{TRX}TestRun":
            raise EvidenceError(f"{project} TRX 根节点无效")
        classes = {}
        for unit in root.iter(f"{TRX}UnitTest"):
            method = unit.find(f"{TRX}TestMethod")
            storage = (unit.get("storage") or "").replace("\\", "/").rsplit("/", 1)[-1].lower()
            if storage != f"old8lang.tests.{project}.dll".lower():
                raise EvidenceError(f"{project} TRX 来自其他程序集: {storage}")
            classes[unit.get("id")] = method.get("className") or ""
        rows = []
        for row in root.iter(f"{TRX}UnitTestResult"):
            class_name = classes.get(row.get("testId"))
            if class_name is None or not class_name.startswith(f"Old8Lang.Tests.{project}."):
                raise EvidenceError(f"{project} 结果没有对应的测试定义: {row.get('testName')}")
            rows.append((row, class_name))
        return root, rows

    def check_results(self) -> None:
        summary = self.load("run/summary.json")
        for key, value in {"runId": self.request.test_run_id, "profile": "default", "gate": "strict",
                           "platform": RUNNER_PLATFORM, "knownFailures": [], "failures": [],
                           "knownDefectRecovered": [], "emptyProjects": [], "infrastructureErrors": [],
                           "skippedFailures": []}.items():
            self.match(f"summary {key}", summary.get(key), value)
        self.match("summary 项目", sorted(summary["projects"]), sorted(PROJECTS))
        counts, run_ids, execution_ids = {}, set(), set()
        for project in PROJECTS:
            root, rows = self.read_trx(project)
            outcomes = Counter(row.get("outcome") for row, _ in rows)
            total = len(rows)
            counts[project] = {"total": total, "passed": outcomes["Passed"]}
            self.expect(total > 0, f"{project} 零发现")
            self.expect(set(outcomes) <= {"Passed"}, f"{project} 含非通过结果: {dict(outcomes)}")
            result = root.find(f"{TRX}ResultSummary")
            self.match(f"{project} TRX 结论", result.get("outcome"), "Completed")
            counters = {key: int(value) for key, value in result.find(f"{TRX}Counters").attrib.items()}
            expected = {key: total if key in ("total", "executed", "passed") else 0 for key in counters}
            self.expect({"total", "executed", "passed", "failed", "notExecuted"} <= set(counters)
                        and counters == expected, f"{project} TRX Counters 与 {total} 条结果不一致")
            entry = summary["projects"].get(project) or {}
            for key, value in {"status": "Completed", "exitCode": 0, "total": total, "passed": total, "failed": 0,
                               "skipped": 0, "knownFailure": 0, "unregisteredFailure": 0}.items():
                self.match(f"{project} summary {key}", entry.get(key), value)
            self.expect(bool(root.get("id")) and root.get("id") not in run_ids, f"{project} TRX 运行 ID 缺失或重复")
            run_ids.add(root.get("id"))
            for row, _ in rows:
                execution_id = row.get("executionId")
                if not execution_id or execution_id in execution_ids:
                    raise EvidenceError(f"{project} executionId 缺失或重复: {row.get('testName')}")
                execution_ids.add(execution_id)
            self.check_times(project, root.find(f"{TRX}Times"))
            log = self.evidence / "run" / project / "console.log"
            self.expect(log.is_file() and log.stat().st_size > 0, f"{project} 缺少控制台日志")
            if project == "Integration":
                self.check_architecture({name for _, name in rows})
            if project == "Conformance":
                self.conformance_total = total
                for row, _ in rows:
                    if row.get("outcome") == "Passed":
                        self.passed_case_ids.update(CASE_RE.findall(row.get("testName") or ""))
        self.facts["projects"] = counts
        self.facts["total"] = sum(item["total"] for item in counts.values())

    def check_times(self, project: str, times: ET.Element) -> None:
        if self.window is None:
            raise EvidenceError("缺少 strict 执行时间窗，无法排除旧 TRX")
        start, finish = (datetime.fromisoformat(times.get(key)) for key in ("start", "finish"))
        self.expect(self.window[0] <= start <= finish <= self.window[1], f"{project} TRX 不在本次执行时间窗内")

    def check_architecture(self, executed: set[str]) -> None:
        required = set()
        for name in tree_files(self.trusted, self.request.candidate, ARCHITECTURE):
            source = git_bytes(self.trusted, "cat-file", "blob", f"{self.request.candidate}:{name}").decode("utf-8", "replace")
            if name.endswith(".cs") and re.search(r"\[(?:Fact|Theory)\b", source):
                required.add("Old8Lang.Tests.Integration.Architecture." + PurePosixPath(name).name.split(".")[0])
        self.expect(bool(required), "候选没有 Architecture 边界测试")
        for name in sorted(required - executed):
            self.problems.append(f"Architecture 必跑测试未执行: {name}")
        self.facts["architectureClasses"] = len(required)

    # ------------------------------------------------------------ 三端契约与报告

    def contract_catalog_version(self) -> str:
        """与 EvidenceRecorder 同一算法，但直接取候选提交中的内容；已移除的清单跳过。"""
        digest = hashlib.sha256()
        found = tree_files(self.trusted, self.request.candidate, "tests/Catalog")
        for name in ("syntax-catalog.json", "api-catalog.json", "scenario-catalog.json"):
            path = f"tests/Catalog/{name}"
            if path in found:
                digest.update(name.encode() + git_bytes(self.trusted, "cat-file", "blob", f"{self.request.candidate}:{path}"))
        return digest.hexdigest()[:16]

    def check_contract(self) -> None:
        inventory = self.load("run/inventory.json")
        self.match("inventory runId", inventory["runId"], self.request.test_run_id)
        version = inventory["catalogVersion"]
        self.match("inventory catalogVersion", version, self.contract_catalog_version())
        planned: dict[tuple[str, str], list[str]] = {}
        for case in inventory["cases"]:
            modes = case["modes"]
            if not modes or len(set(modes)) != len(modes):
                raise EvidenceError(f"{case['caseId']} 执行模式为空或重复")
            for mode in modes:
                key = (case["caseId"], mode)
                assertions = case["assertionIdsByMode"][mode]
                if key in planned or not assertions or len(set(assertions)) != len(assertions):
                    raise EvidenceError(f"{key} 计划重复或没有断言")
                planned[key] = assertions
        directory = self.evidence / "run" / "evidence"
        name = f"{self.request.test_run_id}.jsonl"
        self.match("契约证据文件", sorted(item.name for item in directory.glob("*")), [name])
        seen: dict[tuple[str, str], list[str]] = {}
        for number, line in enumerate((directory / name).read_bytes().splitlines(), 1):
            if not line.strip():
                continue
            row = parse_json(line)
            key = (row["caseId"], row["mode"])
            if key in seen:
                raise EvidenceError(f"重复证据 {key}")
            assertions = row["assertions"]
            seen[key] = [item["assertionId"] for item in assertions]
            self.expect(row["runId"] == self.request.test_run_id and row["catalogVersion"] == version,
                        f"第 {number} 行证据来自其他运行或清单: {key}")
            self.expect(row["modeOutcome"] == "Passed" and row["caseOutcome"] == "Passed" and row["modePassed"] is True
                        and row["postconditionsPassed"] is True and not row.get("knownDefectLink")
                        and row["crossModeDiscrepancies"] == [] and row["failureReasons"] == []
                        and bool(assertions) and all(item["status"] == "Passed" for item in assertions),
                        f"契约未完整通过: {key}")
        for key, assertions in planned.items():
            if key not in seen:
                self.problems.append(f"缺少契约执行记录: {key}")
            elif sorted(seen[key]) != sorted(assertions):
                self.problems.append(f"契约断言与计划不符: {key}")
        cases = {case for case, _ in planned}
        for case in sorted(cases - self.passed_case_ids)[:20]:
            self.problems.append(f"计划用例没有 TRX 通过行: {case}")
        modes = Counter(mode for _, mode in planned)
        for mode in REQUIRED_MODES:
            self.expect(modes[mode] > 0, f"三端契约缺少 {mode}")
        self.catalog_version = version
        self.facts["contract"] = {"cases": len(cases), "planned": len(planned), "records": len(seen), "modes": dict(modes)}

    def check_report(self) -> None:
        for name in REPORT_FILES:
            path = self.evidence / "conformance" / name
            self.expect(path.is_file() and path.stat().st_size > 0, f"契约报告缺失或为空: {name}")
        coverage = self.load("conformance/coverage.json")
        contract = self.facts["contract"]
        for label, actual, expected in (
            ("runId", coverage["runId"], self.request.test_run_id), ("strict", coverage["strict"], True),
            ("errors", coverage["errors"], []), ("catalogVersion", coverage["catalogVersion"], self.catalog_version),
            ("TRX 总数", coverage["trx"]["total"], self.conformance_total),
            ("TRX 通过数", coverage["trx"]["passed"], self.conformance_total),
            ("TRX 失败数", coverage["trx"]["failed"], 0), ("TRX 跳过数", coverage["trx"]["skipped"], 0),
            ("计划用例数", coverage["inventory"]["cases"], contract["cases"]),
            ("计划执行数", coverage["inventory"]["caseModes"], contract["planned"]),
            ("证据执行数", coverage["evidence"]["executed"], contract["planned"]),
            ("证据缺失数", coverage["evidence"]["missing"], 0),
            ("环境延期数", coverage["environmentDeferred"]["count"], 0),
            ("契约阶段", coverage["stageContract"]["stages"], CONTRACT_STAGES),
        ):
            self.match(f"契约报告 {label}", actual, expected)

    def check_reconcile(self) -> None:
        """复用受信任版本的对账脚本与缺陷登记，不采用候选自带版本。"""
        result = subprocess.run(
            [sys.executable, "-I", str(self.trusted / "tests" / "Tools" / "reconcile_results.py"),
             "--run-dir", str(self.evidence / "run"),
             "--known-defects", str(self.trusted / "tests" / "Catalog" / "known-defects.json")],
            capture_output=True, timeout=300)
        if result.returncode != 0:
            detail = (result.stdout + result.stderr).decode("utf-8", "replace")
            raise EvidenceError(f"受信任对账未通过（exit={result.returncode}）: {detail[-300:]}")


def verify_evidence(evidence: Path, request, review: dict, manifest_sha256: str, trusted: Path) -> tuple[list[str], dict]:
    return Verifier(evidence, request, review, manifest_sha256, trusted).run()
