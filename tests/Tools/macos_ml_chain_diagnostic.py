#!/usr/bin/env python3
"""macOS ML 训练链独立诊断：只对一个固定的已授权候选运行原 ML001–005 × 三模式用例。

始终从受信任工作流 SHA 的检出目录以 `python -I` 运行，不得从候选检出中运行。

  preflight  校验触发来源、固定候选/基线/门禁摘要与历史关系，不执行候选代码
  run        在 macOS worker 上还原、构建、测试各一次，保留原始证据并写出 diagnostic.json

结论只是诊断，不是平台验收，不授权合并。退出码：0 十五个模式全部通过；1 证据完整但用例真实失败；
2 身份、环境或证据不满足前提；124 外层超时；130 中断。
"""
from __future__ import annotations

import argparse
import json
import os
import platform
import re
import resource
import signal
import subprocess
import sys
import threading
import time
import xml.etree.ElementTree as ET
from contextlib import contextmanager
from datetime import datetime
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:  # python -I 去掉脚本目录；只加入受信任脚本所在目录。
    sys.path.append(str(TOOLS))

import cloud_acceptance as core  # noqa: E402
from cloud_acceptance_process import child_environment, run_step, spawn_owned_process  # noqa: E402
from macos_sdca_diagnostic import NAMESPACE, STATE, require  # noqa: E402

WORKFLOW = ".github/workflows/macos-ml-chain-diagnostic.yml"

# 唯一授权的候选。更换候选必须经评审修改本文件与工作流，不接受触发参数。
CANDIDATE_BRANCH = "acceptance/windows-compat-retry/a41bf50cfcf9"
CANDIDATE_SHA = "a41bf50cfcf977679dbfa26bb69e8753e852f6ad"
CANDIDATE_TREE = "77bbe2917f680c9708543e50d1510bc5f30fd974"
BASELINE_SHA = "88c6280fab6d753a764b7badbd9f769cbc7a4b83"
GATE_DIGEST = "7874c47a54c39c7414afce18ce3fe1ceb797a3f8b6db02ab9f9c8837d2e42aac"
GATE_FILES = 118
CATALOG_VERSION = "cde83e4290b26aa6"

REQUIRED_SDK = "11.0.101"
# 原完整 macOS 运行的已知事实，只用于标注差异；runner 镜像与 CPU 由 GitHub 决定，无法复现承诺。
REFERENCE_RUN = {
    "runId": "52031454277", "imageVersion": "20261215.0569.1", "cpuCount": 3, "runnerArch": "ARM64",
    "sdk": REQUIRED_SDK, "case": "API-MOD-ML004-N1",
    "modes": {"Interpreter": {"status": "Timeout", "durationMs": 60004},
              "Il": {"status": "Succeeded", "durationMs": 31228}, "Vm": {"status": "Succeeded", "durationMs": 26197}},
}

PROJECT = "tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj"
OUTPUT = "tests/Old8Lang.Tests.Conformance/bin/Release/net10.0"
ASSEMBLY = "Old8Lang.Tests.Conformance.dll"
CLASS = "Old8Lang.Tests.Conformance.Api.ApiMachineLearningModuleConformanceTests"
METHOD = "MachineLearningModuleContract_PassesThreeModes"
TEST_NAME_RE = re.compile(re.escape(f"{CLASS}.{METHOD}") + r'\(caseId: "([^"]+)", ')
MODES = ("Interpreter", "Il", "Vm")

_LOAD, _CHAIN = (263, 264, 267), (260, 261, 262, 265, 266, 268, 269, 270, 271, 272)
_CHAIN_STDOUT = ("parts=2", "eval-binary-ok", "load-eval-ok", "fasttree-cls-ok", "sdca-reg-ok",
                 "fasttree-reg-ok", "kmeans-ok")


def _case(numbers: tuple[int, ...], dimension: str, timeout_ms: int, *lines: str) -> dict:
    ids = [f"API-MOD-{number}" for number in numbers]
    return {"apiIds": ids, "scenarioIds": [f"{item}:{dimension}" for item in ids], "timeoutMs": timeout_ms,
            "stdout": "".join(line + "\\n" for line in lines)}  # 证据中的换行以字面 \n 记录


CASES = {
    "API-MOD-ML001-N1": _case(_LOAD, "normal", 10_000, "parts=2", "ml-load-ok"),
    "API-MOD-ML002-N1": _case(_LOAD, "import_alias_and_selective", 10_000, "parts=2", "ml-alias-ok"),
    "API-MOD-ML003-N1": _case(_LOAD, "boundary", 10_000, "parts=2", "ml-bnd-done"),
    "API-MOD-ML004-N1": _case(_CHAIN, "normal", 60_000, *_CHAIN_STDOUT, "ml-chain-done"),
    "API-MOD-ML005-N1": _case(_CHAIN, "import_alias_and_selective", 60_000, *_CHAIN_STDOUT, "ml-alias-chain-done"),
}

UNAVAILABLE = {
    "mlTrainerStepTiming": "原证据只有整个模式的耗时，没有各训练器分步计时；未推算",
    "timedOutPartialStdout": "模式超时后原证据把 stdout 断言记为 Blocked，不含已输出内容",
    "modeStartTimestamps": "原证据在整条用例结束后一次写出，没有各模式起止时刻",
    "timedOutWorkerState": "原适配器超时即返回，不等待也不取消工作线程；它对后续模式的影响无法由证据区分",
}
# 会改变 CPU、线程池、GC 或 JIT 默认行为的变量。
FORBIDDEN_RUNTIME_RE = re.compile(
    r"^(?:COMPlus_|CORECLR_|DOTNET_(?:ThreadPool|PROCESSOR_COUNT|GC|Tiered|TC_|ReadyToRun|JIT))", re.I)


class OuterTimeout(Exception):
    """某阶段超过外层时限，其进程组已被终止。"""


# ---------------------------------------------------------------- 身份


@contextmanager
def bound_workflow():
    """仅在本进程解析请求期间，让原校验使用本入口的真实工作流路径。"""
    original = core.WORKFLOW
    core.WORKFLOW = WORKFLOW
    try:
        yield
    finally:
        core.WORKFLOW = original


def check_pinned(env: dict[str, str]) -> None:
    for name, expected in (
        ("O8_CANDIDATE_BRANCH", CANDIDATE_BRANCH), ("O8_CANDIDATE_SHA", CANDIDATE_SHA),
        ("O8_BASELINE_SHA", BASELINE_SHA), ("O8_GATE_REVIEW_DIGEST", GATE_DIGEST), ("O8_PROFILE", "platform"),
    ):
        require(env.get(name) == expected, f"{name} 不是固定的授权值")
    require(env.get("GITHUB_RUN_ATTEMPT") == "1", "诊断只执行一次，不接受 re-run")


def resolve_pinned(env: dict[str, str], *, context: str) -> tuple[core.Request, dict]:
    """完整复用平台验收的来源、分支头、历史与门禁摘要校验，再核对固定值。返回请求与报告用身份。"""
    check_pinned(env)
    with bound_workflow():
        request, review = core.resolve(env, context=context)
    require(review["digest"] == GATE_DIGEST and len(review["files"]) == GATE_FILES, "门禁改动与授权记录不符")
    require(core.git_text(core.TRUSTED, "rev-parse", f"{CANDIDATE_SHA}^{{tree}}") == CANDIDATE_TREE, "候选 tree 不符")
    require(core.checkout_state(core.TRUSTED) == {"head": request.workflow_sha, "shallow": False, "trackedChanges": []},
            "受信任检出不干净")
    return request, {
        "repository": request.repository, "workflow": WORKFLOW, "trustedRef": core.TRUSTED_REF,
        "trustedSha": request.workflow_sha, "runId": request.run_id, "runAttempt": request.attempt,
        "candidateBranch": request.branch, "candidateSha": request.candidate, "candidateTree": CANDIDATE_TREE,
        "baselineSha": request.baseline, "gateDigest": GATE_DIGEST, "gateFileCount": GATE_FILES,
    }


def candidate_state(candidate: Path) -> dict:
    return {
        "head": core.git_text(candidate, "rev-parse", "HEAD"),
        "tree": core.git_text(candidate, "rev-parse", "HEAD^{tree}"),
        "changes": core.git_text(candidate, "status", "--porcelain", "--untracked-files=all").splitlines(),
    }


CLEAN_STATE = {"head": CANDIDATE_SHA, "tree": CANDIDATE_TREE, "changes": []}


def bind_worker(candidate: Path) -> dict:
    """核对固定 worker、候选检出与实际工具链；任何一项不符都不启动候选代码。"""
    env = dict(os.environ)
    request, identity = resolve_pinned(env, context="worker")
    require(platform.system() == "Darwin" and request.role == "macos" and request.platform == "darwin-arm64",
            "必须是 macOS ARM64 worker")
    altered = sorted(name for name in env if FORBIDDEN_RUNTIME_RE.match(name))
    require(not altered, f"存在改变运行时默认行为的变量: {altered}")
    require(core.git_text(candidate, "status", "--porcelain", "--ignored") == "", "候选检出已有产物或改动")
    child = child_environment(env, role="macos", profile="platform")

    def dotnet(argument: str) -> str:
        return subprocess.run(["dotnet", argument], cwd=candidate, env=child, check=True, capture_output=True,
                              text=True, encoding="utf-8", timeout=60).stdout.strip()

    environment = core.describe_environment(env, request)
    environment.update(
        dotnet=dotnet("--version"), dotnetSdks=dotnet("--list-sdks").splitlines(),
        dotnetRuntimes=dotnet("--list-runtimes").splitlines(),
        memoryBytes=core.tool_version(["sysctl", "-n", "hw.memsize"]),
        cpuModel=core.tool_version(["sysctl", "-n", "machdep.cpu.brand_string"]), loadAverage=os.getloadavg())
    return {"identity": identity, "environment": environment, "childEnv": child}


def check_environment(environment: dict) -> dict:
    """实际 SDK 必须与原运行一致；镜像与 CPU 只如实比较，不作为前提。"""
    require(bool(environment.get("imageOs")) and bool(environment.get("imageVersion")), "缺少 runner 镜像记录")
    require(environment.get("dotnet") == REQUIRED_SDK,
            f"实际 SDK 为 {environment.get('dotnet')}，不是原运行的 {REQUIRED_SDK}")
    return {key: environment.get(key) == REFERENCE_RUN[key] for key in ("imageVersion", "cpuCount", "runnerArch")}


# ---------------------------------------------------------------- 执行


def parse_cpu_seconds(text: str) -> float:
    """ps 的 time 字段：[DD-][HH:]MM:SS[.cc]。"""
    days, _, clock = text.rpartition("-")
    seconds = 0.0
    for part in clock.split(":"):
        seconds = seconds * 60 + float(part)
    return seconds + int(days or 0) * 86400


def parse_ps(text: str, group: int) -> list[dict]:
    processes = []
    for line in text.splitlines():
        fields = line.split(None, 4)
        if len(fields) == 5 and int(fields[1]) == group:
            processes.append({"pid": int(fields[0]), "name": fields[4].rsplit("/", 1)[-1], "rssKiB": int(fields[2]),
                              "cpuSeconds": parse_cpu_seconds(fields[3])})
    return processes


class GroupSampler:
    """从进程外周期读取本阶段进程组的累计 CPU 与内存；只读，不附加到被测进程。"""

    def __init__(self, path: Path, interval: float = 2.0) -> None:
        self.path, self.interval = path, interval
        self.group: int | None = None
        self.samples, self.peak_rss, self.errors = 0, 0, []
        self.cpu: dict[int, float] = {}
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None

    def spawn(self, command: list[str], cwd: Path, env: dict[str, str]):
        process = spawn_owned_process(command, cwd, env)
        self.group = process.pid  # start_new_session：进程组号即首进程号
        try:
            thread = threading.Thread(target=self._loop, daemon=True)
            thread.start()
            self._thread = thread
        except RuntimeError as exc:  # 采样失败不得丢失进程所有权
            self.errors.append(core.clean(exc))
        return process

    def _loop(self) -> None:
        started = time.monotonic()
        try:
            with open(self.path, "w", encoding="utf-8") as output:
                while True:
                    try:
                        self._sample(output, started)
                    except (ValueError, subprocess.SubprocessError) as exc:  # 高负载下单次失败不终止后续采样
                        self.errors.append(core.clean(exc))
                    if self._stop.wait(self.interval):
                        return
        except OSError as exc:
            self.errors.append(core.clean(exc))

    def _sample(self, output, started: float) -> None:
        listing = subprocess.run(["ps", "-axo", "pid=,pgid=,rss=,time=,comm="], capture_output=True,
                                 text=True, errors="replace", timeout=10, check=True).stdout
        processes = parse_ps(listing, self.group)
        output.write(json.dumps({"timestampUtc": core.utc_now(), "elapsedSeconds": round(time.monotonic() - started, 3),
                                 "loadAverage": os.getloadavg(), "processes": processes}) + "\n")
        output.flush()
        self.samples += 1
        self.peak_rss = max(self.peak_rss, sum(item["rssKiB"] for item in processes))
        for item in processes:
            self.cpu[item["pid"]] = max(self.cpu.get(item["pid"], 0.0), item["cpuSeconds"])

    def finish(self) -> dict:
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=15)
            if self._thread.is_alive():
                self.errors.append("采样线程未结束")
        return {"file": self.path.name, "intervalSeconds": self.interval, "samples": self.samples,
                "sampledCpuSeconds": round(sum(self.cpu.values()), 3), "peakGroupRssKiB": self.peak_rss,
                "errors": list(self.errors)}


def group_gone(group: int | None, wait_seconds: float = 5.0) -> bool:
    """run_step 已终止该进程组；这里只用信号 0 确认，不再发送任何终止信号。"""
    if group is None:
        return True
    deadline = time.monotonic() + wait_seconds
    while True:
        try:
            os.killpg(group, 0)
        except ProcessLookupError:
            return True
        except PermissionError:  # macOS 对只剩僵尸进程的组返回 EPERM，等待回收
            pass
        if time.monotonic() >= deadline:
            return False
        time.sleep(0.1)


def run_phase(record: dict, candidate: Path, env: dict[str, str], evidence: Path, interval: float = 2.0) -> None:
    """执行一个阶段一次并就地填写记录；中断时记录仍保留已知信息。"""
    sampler = GroupSampler(evidence / f"{record['name']}-samples.jsonl", interval)
    log = evidence / f"{record['name']}.log"
    before, clock = resource.getrusage(resource.RUSAGE_CHILDREN), time.monotonic()
    record.update(startedAt=core.utc_now(), loadBefore=os.getloadavg())
    try:
        record["exitCode"] = run_step(record["command"], candidate, env, log, clock + record["limitSeconds"],
                                      process_factory=sampler.spawn)
    finally:
        wall = time.monotonic() - clock
        record.update(finishedAt=core.utc_now(), wallSeconds=round(wall, 3), sampling=sampler.finish(),
                      processGroupGone=group_gone(sampler.group), loadAfter=os.getloadavg(),
                      outerTimeout=record["exitCode"] == 124 and wall >= record["limitSeconds"])
        after = resource.getrusage(resource.RUSAGE_CHILDREN)
        # 仅含已被逐级 wait 的子孙进程，另含少量 ps 采样开销；被强制终止者以采样值为准。
        record["waitedChildrenCpuSeconds"] = {"user": round(after.ru_utime - before.ru_utime, 3),
                                              "system": round(after.ru_stime - before.ru_stime, 3)}
        record["logSha256"] = core.sha256_file(log) if log.is_file() else None


def plan_phases(evidence: Path) -> list[dict]:
    phases = (
        ("restore", 600, ["dotnet", "restore", PROJECT]),
        ("build", 1200, ["dotnet", "build", PROJECT, "--configuration", "Release", "--no-restore", "-warnaserror",
                         "--nologo"]),
        # 方法名在全仓唯一；实际执行集合由 TRX 与 JSONL 严格核对，不依赖过滤器的匹配方式。
        ("test", 900, ["dotnet", "test", PROJECT, "--configuration", "Release", "--no-build", "--no-restore",
                       "--settings", "tests/RunSettings/default.runsettings",
                       "--filter", f"FullyQualifiedName~{CLASS}.{METHOD}",
                       "--logger", "trx;LogFileName=results.trx", "--results-directory", str(evidence), "--nologo"]),
    )
    return [{"name": name, "command": command, "limitSeconds": limit, "exitCode": None}
            for name, limit, command in phases]


def release_dlls(candidate: Path) -> dict[str, str]:
    directory = candidate / OUTPUT
    hashes = {path.name: core.sha256_file(path) for path in sorted(directory.glob("*.dll"))
              if path.is_file() and not path.is_symlink()}
    require(ASSEMBLY in hashes, "构建后缺少测试程序集")
    return hashes


# ---------------------------------------------------------------- 证据核对


def instant(value: str) -> datetime:
    parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    require(parsed.tzinfo is not None, "时间缺少时区")
    return parsed


def inspect_trx(path: Path, started: str, finished: str) -> dict:
    """要求本次执行窗口内恰好五条原 Theory 用例；失败是合法结果，跳过、重复与缺失不是。"""
    payload = path.read_bytes()
    require(not re.search(rb"<!\s*(?:DOCTYPE|ENTITY)\b", payload, re.I), "TRX 含 DTD/实体")
    root = ET.fromstring(payload)
    require(root.tag == NAMESPACE + "TestRun" and bool(root.get("id")), "TRX 根节点无效")
    times = root.find(NAMESPACE + "Times")
    require(times is not None, "TRX 缺少时间")
    require(instant(started) <= instant(times.get("start", "")) <= instant(times.get("finish", "")) <= instant(finished),
            "TRX 不属于本次执行")
    units = {}
    for unit in root.findall(".//" + NAMESPACE + "UnitTest"):
        method = unit.find(NAMESPACE + "TestMethod")
        require(method is not None and (method.get("className"), method.get("name")) == (CLASS, METHOD), "TRX 测试方法不符")
        storage = unit.get("storage", "").replace("\\", "/").lower()
        require(storage.endswith(f"/{OUTPUT}/{ASSEMBLY}".lower()), "TRX 测试程序集不符")
        units[unit.get("id")] = unit
    cases, executions = {}, set()
    for row in root.findall(".//" + NAMESPACE + "UnitTestResult"):
        match = TEST_NAME_RE.match(row.get("testName", ""))
        require(match is not None and match.group(1) in CASES, "TRX 含计划外用例")
        case_id = match.group(1)
        require(case_id not in cases, f"TRX 用例重复: {case_id}")
        require(row.get("testId") in units and bool(row.get("executionId")), "TRX 结果未关联测试定义")
        require(row.get("outcome") in ("Passed", "Failed"), f"{case_id} 未真实执行: {row.get('outcome')}")
        executions.add(row.get("executionId"))
        cases[case_id] = {key: row.get(key) for key in ("outcome", "duration", "startTime", "endTime")}
    require(set(cases) == set(CASES) and len(executions) == len(CASES), f"TRX 缺少用例: {sorted(set(CASES) - set(cases))}")
    failed = sum(case["outcome"] == "Failed" for case in cases.values())
    summary = root.find(NAMESPACE + "ResultSummary")
    counters = None if summary is None else summary.find(NAMESPACE + "Counters")
    require(counters is not None, "TRX 缺少计数")
    expected = {"total": len(CASES), "executed": len(CASES), "passed": len(CASES) - failed, "failed": failed}
    require(all(int(counters.get(key, "-1")) == value for key, value in expected.items()), "TRX 计数不符")
    require(all(int(value) == 0 for key, value in counters.attrib.items() if key not in expected), "TRX 含异常计数")
    require(summary.get("outcome") == ("Failed" if failed else "Completed"), "TRX 总结论不符")
    return {"id": root.get("id"), "sha256": core.sha256_file(path), "cases": dict(sorted(cases.items()))}


def check_row(row: dict, run_id: str, started: str, finished: str) -> None:
    """核对单行身份与内部一致性。真实失败可以通过本检查，自相矛盾的记录不行。"""
    label, spec = f"{row['caseId']}/{row['mode']}", CASES[row["caseId"]]
    require(row["runId"] == run_id, f"{label}: runId 不符")
    require(row["apiIds"] == spec["apiIds"] and row["scenarioIds"] == spec["scenarioIds"] and row["featureIds"] == [],
            f"{label}: 场景不符")
    require(instant(started) <= instant(row["timestampUtc"]) <= instant(finished), f"{label}: 证据不属于本次执行")
    require(row["policy"] == "FullRegression" and not any(
        row.get(key) for key in ("knownDefectLink", "awaitingDefect", "openQuestion")), f"{label}: 含豁免或策略改动")
    require(row["catalogVersion"] == CATALOG_VERSION, f"{label}: 目录版本不符")
    duration, status = row["durationMs"], row["executionStatus"]
    require(type(duration) is int and duration >= 0, f"{label}: 耗时无效")
    require(status in ("Succeeded", "Timeout", "LanguageError", "HostException", "Crashed"), f"{label}: 未真实执行: {status}")
    assertions = {item["assertionId"]: item for item in row["assertions"]}
    require(len(row["assertions"]) == 3 and set(assertions) == {"cleanup", "status", "stdout"}, f"{label}: 断言集合不符")
    require(type(row["modePassed"]) is bool and type(row["postconditionsPassed"]) is bool, f"{label}: 结论类型无效")
    passed = all(item["status"] == "Passed" for item in assertions.values())
    require(row["modePassed"] == passed == (row["failureReasons"] == []), f"{label}: 模式结论与断言矛盾")
    require(row["modeOutcome"] == ("Passed" if passed and row["postconditionsPassed"] else "Failed"),
            f"{label}: 模式结果矛盾")
    require(assertions["status"].get("expected") == "Succeeded" and assertions["status"].get("actual") == status
            and (assertions["status"]["status"] == "Passed") == (status == "Succeeded"), f"{label}: 状态断言矛盾")
    if status == "Succeeded":
        output = assertions["stdout"]
        require(row["actualStage"] == "Observe" and output.get("expected") == spec["stdout"]
                and (output["status"] == "Passed") == (output.get("actual") == spec["stdout"]), f"{label}: 输出断言矛盾")
    if status == "Timeout":  # 计时与等待使用不同时钟，留 50ms 余量
        require(duration >= spec["timeoutMs"] - 50, f"{label}: 未到时限却记为超时")


def inspect_modes(path: Path, run_id: str, started: str, finished: str) -> list[dict]:
    """要求 5 用例 × 3 模式各恰好一行，且每条用例内按原顺序串行记录。"""
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
    by_case: dict[str, list[dict]] = {}
    for row in rows:
        by_case.setdefault(row["caseId"], []).append(row)
    require(set(by_case) == set(CASES), "JSONL 用例集合不符")
    for case_id, group in by_case.items():
        require([row["mode"] for row in group] == list(MODES), f"{case_id}: 模式缺失、重复或顺序不符")
        for row in group:
            check_row(row, run_id, started, finished)
        require(all(row["crossModeDiscrepancies"] == group[0]["crossModeDiscrepancies"] for row in group),
                f"{case_id}: 跨模式差异记录不一致")
        clean = all(row["modePassed"] for row in group) and not group[0]["crossModeDiscrepancies"]
        require({row["caseOutcome"] for row in group} == {"Passed" if clean else "Failed"}, f"{case_id}: 用例结论矛盾")
    return sorted(rows, key=lambda row: (row["caseId"], MODES.index(row["mode"])))


def evaluate(evidence: Path, run_id: str, phase: dict) -> dict:
    """分别核对 TRX 与 JSONL 后再互相对照；证据不可信时抛出，真实失败返回 problems。"""
    trx = inspect_trx(evidence / "results.trx", phase["startedAt"], phase["finishedAt"])
    rows = inspect_modes(evidence / "modes.jsonl", run_id, phase["startedAt"], phase["finishedAt"])
    problems, failed_cases = [], set()
    for row in rows:
        limit = CASES[row["caseId"]]["timeoutMs"]
        if row["modeOutcome"] != "Passed" or row["caseOutcome"] != "Passed":
            failed_cases.add(row["caseId"])
        if row["modeOutcome"] != "Passed" or row["durationMs"] >= limit:
            problems.append(f"{row['caseId']}/{row['mode']}: {row['executionStatus']} {row['durationMs']}ms（时限 {limit}ms）")
        problems.extend(f"{row['caseId']}: {core.clean(item)}" for item in row["crossModeDiscrepancies"]
                        if row["mode"] == MODES[0])
    for case_id, case in trx["cases"].items():
        require(case["outcome"] == "Failed" or case_id not in failed_cases, f"{case_id}: TRX 通过但 JSONL 失败")
        if case["outcome"] == "Failed":
            problems.append(f"{case_id}: TRX Failed")
    any_failed = any(case["outcome"] == "Failed" for case in trx["cases"].values())
    require(phase["exitCode"] == (1 if any_failed else 0), f"测试退出码 {phase['exitCode']} 与 TRX 矛盾")
    return {"trx": trx, "diagnosticProblems": problems, "modes": [
        {"timeoutMs": CASES[row["caseId"]]["timeoutMs"], **{key: row[key] for key in (
            "caseId", "mode", "durationMs", "executionStatus", "actualStage", "modePassed", "postconditionsPassed",
            "failureReasons", "timestampUtc")}} for row in rows]}


def describe_partial(evidence: Path) -> dict:
    """证据不完整时只如实列出已写出的内容，不参与任何通过判定。"""
    seen, unreadable = [], 0
    path = evidence / "modes.jsonl"
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines() if path.is_file() else []:
        try:
            row = json.loads(line)
            seen.append({key: row.get(key) for key in ("caseId", "mode", "executionStatus", "durationMs", "modeOutcome")})
        except (ValueError, AttributeError):
            unreadable += 1
    recorded = {(row["caseId"], row["mode"]) for row in seen if isinstance(row["caseId"], str) and isinstance(row["mode"], str)}
    return {"trxPresent": (evidence / "results.trx").is_file(), "modes": seen, "unreadableLines": unreadable,
            "missing": [f"{case}/{mode}" for case in CASES for mode in MODES if (case, mode) not in recorded]}


# ---------------------------------------------------------------- 入口


def write_manifest(evidence: Path) -> str:
    files = [{"path": path.relative_to(evidence).as_posix(), "size": path.stat().st_size, "sha256": core.sha256_file(path)}
             for path in sorted(evidence.rglob("*")) if path.is_file() and not path.is_symlink()]
    core.write_json(evidence / "manifest.json", {"schemaVersion": 1, "scope": STATE, "files": files})
    return core.sha256_file(evidence / "manifest.json")


def execute(candidate: Path, evidence: Path) -> int:
    require(not evidence.exists(), "证据目录已存在，拒绝重复执行或混入旧产物")
    require(candidate != evidence and candidate not in evidence.parents, "证据目录不得位于候选检出内")
    evidence.mkdir(parents=True)
    result = {"schemaVersion": 1, "scope": STATE, "status": "RUNNING", "authorizesMerge": False,
              "platformAcceptance": False, "startedAt": core.utc_now(), "requiredSdk": REQUIRED_SDK,
              "referenceRun": REFERENCE_RUN, "unavailable": UNAVAILABLE, "phases": []}
    report, code = evidence / "diagnostic.json", 2
    core.write_json(report, result)

    def interrupt(*_: object) -> None:
        raise core.Interrupted

    previous = {number: signal.signal(number, interrupt) for number in (signal.SIGTERM, signal.SIGINT)}
    try:
        worker = bind_worker(candidate)
        result.update(identity=worker["identity"], environment=worker["environment"],
                      childEnvironment=sorted(worker["childEnv"]))
        result["matchesReference"] = check_environment(worker["environment"])
        result["checkoutBefore"] = candidate_state(candidate)
        require(result["checkoutBefore"] == CLEAN_STATE, "候选检出与固定身份不符")
        run_id = f"ml-chain-{worker['identity']['runId']}-{worker['identity']['runAttempt']}"
        result["diagnosticRunId"] = run_id
        # 构建服务器不跨阶段驻留，便于按进程组回收；测试阶段不带这些变量。
        build_env = {**worker["childEnv"], "MSBUILDDISABLENODEREUSE": "1", "UseSharedCompilation": "false"}
        test_env = {**worker["childEnv"], "O8_TEST_RUN_ID": run_id, "O8_CONFORMANCE_RUN_ID": run_id,
                    "O8_CONFORMANCE_EVIDENCE_FILE": str(evidence / "modes.jsonl")}
        for phase in plan_phases(evidence):
            testing = phase["name"] == "test"
            if testing:
                result["releaseDlls"] = release_dlls(candidate)
            result["phases"].append(phase)
            core.write_json(report, result)
            run_phase(phase, candidate, test_env if testing else build_env, evidence)
            core.write_json(report, result)
            if phase["outerTimeout"]:
                raise OuterTimeout(f"{phase['name']} 超过外层时限 {phase['limitSeconds']}s")
            require(phase["processGroupGone"], f"{phase['name']} 的进程组未完全退出")
            require(testing or phase["exitCode"] == 0, f"{phase['name']} 失败，退出码 {phase['exitCode']}")
        require(release_dlls(candidate) == result["releaseDlls"], "测试期间构建产物发生变化")
        result["checkoutAfter"] = candidate_state(candidate)
        require(result["checkoutAfter"] == CLEAN_STATE, "运行后候选检出发生变化")
        verdict = evaluate(evidence, run_id, result["phases"][-1])
        result.update(verdict)
        code = 1 if verdict["diagnosticProblems"] else 0
        result["status"] = "DIAGNOSTIC_FAILED" if code else "DIAGNOSTIC_PASS"
    except core.Interrupted:
        code = 130
        result.update(status="DIAGNOSTIC_INTERRUPTED", reason="运行被中断")
    except OuterTimeout as exc:
        code = 124
        result.update(status="DIAGNOSTIC_TIMEOUT", reason=str(exc))
    except Exception as exc:  # 任何未预期错误都不得成为通过
        code = 2
        result.update(status="DIAGNOSTIC_BLOCKED", reason=core.clean(f"{type(exc).__name__}: {exc}"))
    finally:
        for number in previous:
            signal.signal(number, signal.SIG_IGN)
        try:
            if code not in (0, 1):
                result["partialEvidence"] = describe_partial(evidence)
                if "checkoutBefore" in result and "checkoutAfter" not in result:
                    try:
                        result["checkoutAfter"] = candidate_state(candidate)
                    except (core.AcceptanceError, OSError) as exc:
                        result["checkoutAfter"] = {"error": core.clean(exc)}
            result.update(finishedAt=core.utc_now(), exitCode=code)
            core.write_json(report, result)
            digest = write_manifest(evidence)
        finally:
            for number, handler in previous.items():
                signal.signal(number, handler)
    line = f"{result['status']}（{STATE}，authorizesMerge=false）；manifest sha256={digest}"
    print(line, flush=True)
    for problem in result.get("diagnosticProblems") or [result.get("reason")]:
        if problem:
            print(f"  - {core.clean(problem)}", flush=True)
    core.append_github_file("GITHUB_STEP_SUMMARY", line)
    return code


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("preflight")
    run = commands.add_parser("run")
    run.add_argument("--candidate", required=True)
    run.add_argument("--evidence", required=True)
    args = parser.parse_args(argv)
    try:
        if args.command == "run":
            return execute(Path(args.candidate).resolve(), Path(args.evidence).resolve())
        _, identity = resolve_pinned(dict(os.environ), context="preflight")
        print(json.dumps({"scope": STATE, "authorizesMerge": False, "identity": identity}, ensure_ascii=True, indent=2))
        return 0
    except (core.AcceptanceError, ValueError, OSError) as exc:
        print(f"诊断未执行: {core.clean(exc)}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
