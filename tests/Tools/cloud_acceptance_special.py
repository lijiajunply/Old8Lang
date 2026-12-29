#!/usr/bin/env python3
"""从 workflow SHA 执行的 Linux 性能/长稳编排及独立证据核验。"""
from __future__ import annotations

import argparse
import json
import os
import re
import signal
import sys
import time
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from datetime import datetime, timedelta
from dataclasses import replace
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:
    sys.path.append(str(TOOLS))

import cloud_acceptance as cloud  # noqa: E402
import cloud_evidence as base  # noqa: E402
import cloud_samples as samples  # noqa: E402

DLL = "Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll"
LIFECYCLE = ("VMThreadLifecycleAndReclamationTests", "VmLifecycleRetentionTests")
BUILD = ["dotnet", "build", "Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj", "-c", "Release", "-warnaserror"]


def artifact_name(request, stage):
    return f"cloud-acceptance-{request.profile}-{stage}-{request.candidate}-{request.run_id}-{request.attempt}"


def identity(request, stage):
    return {**request.identity(), "specialStage": stage}


def read(path):
    return base.parse_json(path.read_bytes())


def plan(stage, evidence, candidate, a, aa, run_id):
    if stage == "performance":
        steps = [("performance-gate", candidate, ["python", "tests/Tools/run_tests.py", "--profile", "performance",
                  "--configuration", "Release", "--gate", "strict", "--run-id", run_id + "-performance"]),
                 ("build-a", a, BUILD), ("build-aa", aa, BUILD), ("build-b", candidate, BUILD)]
        for group in ("aa", "ab"):
            for index, side in enumerate(samples.ORDER):
                checkout = a if side == "A" else aa if group == "aa" else candidate
                output = evidence / group / str(index)
                command = ["dotnet", DLL, "--cross-mode-report", "--warmup", str(samples.WARMUP),
                           "--rounds", str(samples.ROUNDS), "--label", f"{group}-{index}-{side}",
                           "--out", str(output)]
                steps.append((f"{group}-{index}-{side}", checkout, command))
        return steps
    if stage != "soak":
        raise ValueError("专项必须是 performance 或 soak")
    output = evidence / "soak"
    return [
        ("build-b", candidate, BUILD),
        ("build-lifecycle", candidate, ["dotnet", "build", "tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj",
                                        "-c", "Release", "-warnaserror"]),
        ("lifecycle", candidate, ["dotnet", "test", "tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj",
                                  "-c", "Release", "--no-build", "--settings", "tests/RunSettings/extended.runsettings",
                                  "--filter", "|".join(f"FullyQualifiedName~{name}" for name in LIFECYCLE),
                                  "--logger", "trx;LogFileName=lifecycle.trx", "--results-directory", str(output)]),
        ("concurrency", candidate, ["dotnet", DLL, "--phase5-suite", "--concurrency", "--out", str(output)]),
        ("soak", candidate, ["dotnet", DLL, "--phase5-suite", "--soak", "--minutes", "30",
                             "--interval-sec", "60", "--out", str(output)]),
    ]


def seal(evidence, problems=None):
    files = [{"path": item.relative_to(evidence).as_posix(), "size": item.stat().st_size,
              "sha256": cloud.sha256_file(item)} for item in sorted(evidence.rglob("*"))
             if item.is_file() and not item.is_symlink() and item.name != "manifest.json"]
    cloud.write_json(evidence / "manifest.json", {"schemaVersion": 1, "status": "complete", "problems": problems or [], "files": files})
    cloud.append_github_file("GITHUB_OUTPUT", f"manifest_sha256={cloud.sha256_file(evidence / 'manifest.json')}")


def step_window(evidence, name):
    execution = read(evidence / "execution.json")
    steps = [step for step in execution["steps"] if step["name"] == name]
    if len(steps) != 1:
        raise ValueError(f"缺少唯一的 {name} 时间窗")
    return tuple(datetime.fromisoformat(steps[0][key]) for key in ("startedAt", "finishedAt"))


def fresh(value, window, label):
    stamp = datetime.fromisoformat(value)
    if stamp.tzinfo is None or not window[0] - timedelta(seconds=5) <= stamp <= window[1] + timedelta(seconds=5):
        raise ValueError(f"{label} 不在实际执行时间窗内")


def fresh_trx(payload, window, label):
    if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
        raise ValueError(f"{label} TRX 含 DTD/实体")
    root = ET.fromstring(payload)
    times = root.find(f"{base.TRX}Times")
    if times is None:
        raise ValueError(f"{label} TRX 缺少时间")
    for key in ("creation", "queuing", "start", "finish"):
        fresh(times.attrib[key], window, label)
    return root


def performance_tests(evidence, request):
    directory = evidence / "performance-tests"
    run_plan, summary = read(directory / "run-plan.json"), read(directory / "summary.json")
    for document in (run_plan, summary):
        for key, expected in (("runId", request.test_run_id + "-performance"), ("profile", "performance"),
                              ("gate", "strict"), ("platform", "linux-x86_64")):
            if document.get(key) != expected:
                raise ValueError(f"性能用例 {key} 不符")
    for key, expected in (("projects", base.PROJECTS), ("projectId", "All"), ("configuration", "Release"),
                          ("gitHead", request.candidate), ("gitStatus", []),
                          ("runsettings", "tests/RunSettings/performance.runsettings")):
        if run_plan.get(key) != expected:
            raise ValueError(f"性能用例计划 {key} 不符")
    for key in ("failures", "knownFailures", "knownDefectRecovered", "skippedFailures", "infrastructureErrors"):
        if summary.get(key) != []:
            raise ValueError(f"性能用例 {key} 非空或缺失")
    counts = {}
    for project in base.PROJECTS:
        path = directory / project / "results.trx"
        payload = path.read_bytes()
        if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
            raise ValueError("性能 TRX 含 DTD/实体")
        root = fresh_trx(payload, step_window(evidence, "performance-gate"), project)
        rows = root.findall(f"{base.TRX}Results/{base.TRX}UnitTestResult")
        if any(row.get("outcome") != "Passed" for row in rows):
            raise ValueError(f"性能用例 {project} 含失败或跳过")
        state = summary.get("projects", {}).get(project, {})
        if state.get("exitCode") != 0:
            raise ValueError(f"性能项目 {project} 子进程非零退出")
        result_summary = root.find(f"{base.TRX}ResultSummary")
        counters = root.find(f"{base.TRX}ResultSummary/{base.TRX}Counters")
        if result_summary is None or result_summary.get("outcome") != "Completed" or counters is None:
            raise ValueError(f"性能项目 {project} TRX 总结非 Completed 或缺少计数")
        expected = {"total": len(rows), "executed": len(rows), "passed": len(rows), "failed": 0, "notExecuted": 0}
        if not set(expected) <= set(counters.attrib) or any(
            int(value) != expected.get(key, 0) for key, value in counters.attrib.items()):
            raise ValueError(f"性能项目 {project} TRX Counters 与原始行不符")
        counts[project] = len(rows)
    if sum(counts.values()) == 0:
        raise ValueError("性能用例整轮零发现")
    with tempfile.TemporaryDirectory(prefix="o8-cloud-performance-") as temporary:
        known = Path(temporary) / "known.json"
        cloud.write_json(known, {"skippedEntries": []})
        process = subprocess.run([sys.executable, "-I", str(TOOLS / "reconcile_results.py"),
                                  "--run-dir", str(directory), "--known-defects", str(known)],
                                 capture_output=True, timeout=120)
        if process.returncode:
            raise ValueError("受信任性能用例对账失败: " + (process.stdout + process.stderr).decode("utf-8", "replace")[-500:])
    return counts


def performance_result(evidence, request):
    groups = {}
    for group in ("aa", "ab"):
        reports = []
        for index, side in enumerate(samples.ORDER):
            paths = list((evidence / group / str(index)).glob("*.json"))
            if len(paths) != 1:
                raise ValueError(f"{group}/{index} 必须有一份原始性能报告")
            document = read(paths[0])
            fresh(document["Environment"]["GeneratedAtUtc"], step_window(evidence, f"{group}-{index}-{side}"),
                  f"{group}/{index} 原始性能报告")
            reports.append((side, document))
        if group == "aa":
            groups[group] = samples.compare(reports, request.baseline, request.baseline)
        else:
            groups[group] = samples.compare(reports, request.baseline, request.candidate, groups["aa"])
    decision = "accepted"
    if any(item["decision"] == "rejected" for item in groups.values()):
        decision = "rejected"
    elif any(item["decision"] == "local-review" for item in groups.values()):
        decision = "local-review"
    return {"decision": decision, "comparisons": groups,
            "performanceTests": performance_tests(evidence, request)}


def check_soak_report(evidence, path):
    text = path.read_text(encoding="utf-8-sig")
    stamps = re.findall(r"启动时间 \(UTC\): `([^`]+)`", text)
    if len(stamps) != 1 or "- 结论: **PASS**" not in text or re.search(r"\bFAIL\b", text):
        raise ValueError("长稳报告缺少唯一启动时间或明确 PASS 结论")
    fresh(stamps[0], step_window(evidence, "soak"), "长稳原始报告")


def soak_result(evidence):
    directory = evidence / "soak"
    csvs = list(directory.glob("phase5_soak_30min_*.csv"))
    reports = list(directory.glob("phase5_soak_30min_*.md"))
    concurrency = list(directory.glob("*concurrency*.md"))
    if len(csvs) != 1 or len(reports) != 1 or len(concurrency) != 1:
        raise ValueError("长稳或并发报告缺失/重复")
    text = concurrency[0].read_text(encoding="utf-8-sig")
    if not text.strip() or re.search(r"\b(?:FAIL|ERROR|Exception)\b", text, re.I):
        raise ValueError("并发报告为空或含失败")
    concurrency_result = samples.evaluate_concurrency(text)
    generated = re.search(r"生成时间 \(UTC\): `([^`]+)`", text)
    if generated is None:
        raise ValueError("并发报告缺少生成时间")
    fresh(generated.group(1), step_window(evidence, "concurrency"), "并发报告")
    root = fresh_trx((directory / "lifecycle.trx").read_bytes(), step_window(evidence, "lifecycle"), "生命周期")
    rows = root.findall(f"{base.TRX}Results/{base.TRX}UnitTestResult")
    if not rows or any(row.get("outcome") != "Passed" for row in rows):
        raise ValueError("生命周期零发现、失败或跳过")
    for name in LIFECYCLE:
        if not any(name in row.get("testName", "") for row in rows):
            raise ValueError(f"生命周期必跑类缺失: {name}")
    counters = root.find(f"{base.TRX}ResultSummary/{base.TRX}Counters")
    if counters is None or any(int(counters.get(key, "-1")) != value for key, value in
                               (("total", len(rows)), ("executed", len(rows)), ("passed", len(rows)),
                                ("failed", 0), ("notExecuted", 0))):
        raise ValueError("生命周期 TRX 计数与原始行不符")
    check_soak_report(evidence, reports[0])
    result = samples.evaluate_soak(csvs[0])
    result["lifecycleTests"] = len(rows)
    result["concurrency"] = concurrency_result
    return result


def run(args):
    request, review = cloud.resolve(dict(os.environ), context="special")
    stage = args.stage
    if request.profile != stage and request.profile != "full":
        raise ValueError("专项与请求档位不一致")
    candidate, a, aa, evidence = (Path(value).resolve() for value in
                                 (args.candidate, args.baseline_a, args.baseline_aa, args.evidence))
    checkouts = {"candidate": candidate}
    if stage == "performance":
        checkouts.update(a=a, aa=aa)
    before = {key: cloud.checkout_state(path) for key, path in checkouts.items()}
    for key, state in before.items():
        sha = request.candidate if key == "candidate" else request.baseline
        if state != {"head": sha, "shallow": False, "trackedChanges": []}:
            raise ValueError(f"{key} 检出不是固定且干净的完整提交")
    if evidence.exists():
        raise ValueError("专项证据目录已存在")
    (evidence / "logs").mkdir(parents=True)
    env = cloud.child_environment(dict(os.environ), role="linux", profile="strict",
                                  python_library_path=cloud.python_library())
    environment = cloud.describe_environment(dict(os.environ), request)
    cpuinfo = Path("/proc/cpuinfo").read_text(encoding="utf-8")
    environment["cpuModel"] = next((line.split(":", 1)[1].strip() for line in cpuinfo.splitlines()
                                    if line.startswith("model name")), "unavailable")
    cloud.write_json(evidence / "context.json", {"identity": identity(request, stage), "gateReview": review,
                     "environment": environment,
                     "childEnvironment": sorted(env), "createdAt": cloud.utc_now()})
    execution = {"status": "running", "steps": [], "checkoutBefore": before, "checkoutAfter": None,
                 "exitCode": None}
    cloud.write_json(evidence / "execution.json", execution)
    cloud.append_github_file("GITHUB_OUTPUT", f"attempt={request.attempt}\nartifact_name={artifact_name(request, stage)}")
    code = 2

    def interrupt(*_):
        raise cloud.Interrupted

    signal.signal(signal.SIGINT, interrupt)
    signal.signal(signal.SIGTERM, interrupt)
    deadline = time.monotonic() + args.timeout_minutes * 60
    try:
        for name, checkout, command in plan(stage, evidence, candidate, a, aa, request.test_run_id):
            # A/A 噪声大时仍采完 A/B 留证，不把 noisy 结果冒充可靠性能结论。
            step = {"name": name, "checkout": next(key for key, path in checkouts.items() if path == checkout),
                    "command": command, "startedAt": cloud.utc_now(), "finishedAt": None, "exitCode": None}
            execution["steps"].append(step)
            cloud.write_json(evidence / "execution.json", execution)
            print(f"==> {name}", flush=True)
            code = cloud.run_step(command, checkout, env, evidence / "logs" / f"{name}.log", deadline)
            step.update(finishedAt=cloud.utc_now(), exitCode=code)
            cloud.write_json(evidence / "execution.json", execution)
            if code:
                break
        if stage == "performance" and code == 0:
            problems = []
            cloud.copy_tree(candidate / "tests" / "artifacts" / (request.test_run_id + "-performance"),
                            evidence / "performance-tests", problems)
            if problems:
                raise ValueError("; ".join(problems))
        if code == 0:
            result = performance_result(evidence, request) if stage == "performance" else soak_result(evidence)
            cloud.write_json(evidence / "analysis.json", result)
            code = 0 if result["decision"] == "accepted" else 1
        execution["status"] = "finished" if code != 124 else "timeout"
    except cloud.Interrupted:
        execution["status"], code = "interrupted", 130
    except Exception as exc:  # 保留分析/格式错误的真实失败终态，不能沿用最后一个子进程的 0。
        execution["status"], code = "error", 2
        execution["error"] = cloud.clean(f"{type(exc).__name__}: {exc}", 2000)
        print(f"专项失败: {execution['error']}", file=sys.stderr)
    finally:
        signal.signal(signal.SIGINT, signal.SIG_IGN)
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
        execution["checkoutAfter"] = {key: cloud.checkout_state(path) for key, path in checkouts.items()}
        if execution["checkoutAfter"] != before:
            code = 2
        execution["exitCode"] = code
        cloud.write_json(evidence / "execution.json", execution)
        problems = []
        if stage == "performance":
            source = candidate / "tests" / "artifacts" / (request.test_run_id + "-performance")
            if source.is_dir() and not (evidence / "performance-tests").exists():
                cloud.copy_tree(source, evidence / "performance-tests", problems)
        seal(evidence, problems)
    return code


def verify_stage(evidence, request, review, stage, env):
    prefix = f"O8_SPECIAL_{stage.upper()}_"
    problems = []
    for key, value in (("RESULT", "success"), ("ATTEMPT", request.attempt),
                       ("ARTIFACT_NAME", artifact_name(request, stage))):
        if env.get(prefix + key) != value:
            problems.append(f"{stage} 上游 {key} 缺失或不符")
    if not re.fullmatch(r"[1-9][0-9]*", env.get(prefix + "ARTIFACT_ID", "")):
        problems.append(f"{stage} 缺少 artifact ID")
    if not re.fullmatch(r"(?:sha256:)?[0-9a-f]{64}", env.get(prefix + "ARTIFACT_DIGEST", "")):
        problems.append(f"{stage} 缺少 artifact 摘要")
    verifier = base.Verifier(evidence, request, review, env.get(prefix + "MANIFEST_SHA256", ""), cloud.TRUSTED)
    facts = {"artifact": {key.lower(): env.get(prefix + key, "") for key in
                         ("ARTIFACT_ID", "ARTIFACT_NAME", "ARTIFACT_DIGEST", "MANIFEST_SHA256")}}
    try:
        verifier.check_manifest()
        context = read(evidence / "context.json")
        verifier.match("专项身份", context["identity"], identity(request, stage))
        verifier.match("专项审核", context["gateReview"], review)
        environment = context["environment"]
        for key, value in (("runnerOs", "Linux"), ("runnerArch", "X64"), ("runnerEnvironment", "github-hosted")):
            verifier.match(key, environment.get(key), value)
        for key in ("imageOs", "imageVersion", "machine", "python", "dotnet", "git", "kernel", "cpuModel"):
            verifier.expect(environment.get(key) not in (None, "", "unavailable"), f"专项环境缺少 {key}")
        for name in context["childEnvironment"]:
            verifier.expect(cloud.SENSITIVE_RE.search(name) is None and not name.startswith(("GITHUB_", "ACTIONS_")),
                            f"专项子进程环境泄露: {name}")
        execution = read(evidence / "execution.json")
        verifier.match("专项状态", execution["status"], "finished")
        verifier.match("专项退出码", execution["exitCode"], 0)
        expected_before = {"candidate": {"head": request.candidate, "shallow": False, "trackedChanges": []}}
        if stage == "performance":
            expected_before.update({key: {"head": request.baseline, "shallow": False, "trackedChanges": []}
                                    for key in ("a", "aa")})
        verifier.match("专项检出前", execution["checkoutBefore"], expected_before)
        verifier.match("专项检出后", execution["checkoutAfter"], expected_before)
        expected = plan(stage, evidence, Path("candidate"), Path("a"), Path("aa"), request.test_run_id)
        verifier.match("专项步骤", [step["name"] for step in execution["steps"]], [name for name, _, _ in expected])
        previous = datetime.fromisoformat(context["createdAt"])
        for step, (name, checkout, command) in zip(execution["steps"], expected, strict=True):
            verifier.match(f"{name} 检出", step["checkout"], str(checkout))
            # 输出目录绝对路径属于 worker，使用记录路径的同层后缀核对。
            recorded = list(step["command"])
            for flag in ("--out", "--results-directory"):
                if flag in command:
                    index = command.index(flag) + 1
                    suffix = Path(command[index]).relative_to(evidence).as_posix()
                    verifier.expect(recorded[index].endswith("/" + suffix), f"{name} 输出路径不符")
                    recorded[index] = command[index]
            verifier.match(f"{name} 命令", recorded, command)
            verifier.match(f"{name} 退出码", step["exitCode"], 0)
            started, finished = (datetime.fromisoformat(step[key]) for key in ("startedAt", "finishedAt"))
            verifier.expect(previous <= started <= finished, f"{name} 时间窗无效")
            previous = finished
            log = evidence / "logs" / f"{name}.log"
            verifier.expect(log.is_file() and log.stat().st_size > 0, f"{name} 缺少日志")
            if name == "soak":
                verifier.expect((finished - started).total_seconds() >= samples.SOAK_SECONDS, "长稳真实执行不足 30 分钟")
        result = performance_result(evidence, request) if stage == "performance" else soak_result(evidence)
        verifier.match("专项复算", read(evidence / "analysis.json"), result)
        verifier.match("专项结论", result["decision"], "accepted")
        facts.update(environment=environment, analysis=result)
    except Exception as exc:  # 不可信证据解析失败必须拒绝。
        problems.append(f"{stage} 核验失败: {type(exc).__name__}: {exc}")
    return problems + verifier.problems, facts


def verify_stages(evidence, request, review, env):
    request = replace(request, platform=cloud.PLATFORM, role="", runner_os="Linux", runner_arch="X64")
    stages = ("performance", "soak") if request.profile == "full" else (request.profile,)
    problems, facts = [], {}
    seen = {key: set() for key in ("ARTIFACT_ID", "ARTIFACT_DIGEST", "MANIFEST_SHA256")}
    for stage in stages:
        for key, values in seen.items():
            value = env.get(f"O8_SPECIAL_{stage.upper()}_{key}", "")
            if value and value in values:
                problems.append(f"{stage} 复用了其他专项的 {key}")
            values.add(value)
        found, result = verify_stage(evidence / stage, request, review, stage, env)
        problems.extend(found)
        facts[stage] = result
    return problems, facts


def command_verify(args):
    env = dict(os.environ)
    verdict = {"decision": "rejected", "verifiedAt": cloud.utc_now(), "problems": [],
               "scope": {"authorizesMerge": False, "notCovered": ["语义 strict", "本机精确性能裁决"]}}
    problems = verdict["problems"]
    try:
        request, review = cloud.resolve(env, context="verify")
        verdict.update(identity=request.identity(), gateReview=review)
        for key, value in (("O8_VALIDATE_RESULT", "success"), ("O8_VALIDATE_ATTEMPT", request.attempt)):
            if env.get(key) != value:
                problems.append(f"{key} 缺失或不符")
        found, facts = verify_stages(Path(args.special_evidence).resolve(), request, review, env)
        problems.extend(found)
        verdict["specials"] = facts
    except Exception as exc:
        problems.append(f"专项身份核验失败: {type(exc).__name__}: {exc}")
    verdict["decision"] = "rejected" if problems else "accepted"
    cloud.write_json(Path(args.verdict), verdict)
    print(json.dumps(verdict, ensure_ascii=False, indent=2))
    return 1 if problems else 0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--stage", choices=("performance", "soak"), required=True)
    parser.add_argument("--candidate", default="candidate")
    parser.add_argument("--baseline-a", default="baseline-a")
    parser.add_argument("--baseline-aa", default="baseline-aa")
    parser.add_argument("--evidence", required=True)
    parser.add_argument("--timeout-minutes", type=float, default=170)
    args = parser.parse_args()
    try:
        return run(args)
    except Exception as exc:
        print(f"专项拒绝: {type(exc).__name__}: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
