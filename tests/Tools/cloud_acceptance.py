#!/usr/bin/env python3
"""GitHub 云端专项验收的受信任编排脚本，兼容原 Linux strict / 三平台 default+PR。

始终从受信任工作流 SHA 的检出目录以 `python -I` 运行，不得从候选检出中运行。

  gate-diff       列出基线到候选的门禁相关改动及审核摘要（本地审核者与云端使用同一算法）
  preflight       校验触发来源、输入、分支头与历史关系；门禁有改动时要求审核摘要，不执行候选代码
  worker-context  校验固定 worker 角色与真实 runner，输出平台、架构与环境探测（platform 档）
  run             在隔离环境变量后执行候选门禁，记录真实退出码并收集证据
  collect         兜底收集：run 被强制中断时保留现场，结果标为 salvaged，核验必然拒绝
  verify          在全新 runner 上独立复核证据，写出 verdict.json

退出码：0 通过；1 核验拒绝；2 输入、身份或基础设施错误；124 超时；130 中断；run 透传候选门禁退出码。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import platform
import re
import shutil
import sys
import time
from dataclasses import dataclass, replace
from datetime import datetime, timezone
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:  # python -I 去掉脚本目录；只加入受信任脚本所在目录。
    sys.path.append(str(TOOLS))

import cloud_acceptance_platform as platform_rules  # noqa: E402
from cloud_acceptance_process import (  # noqa: E402
    CHILD_ENV_NAMES, CHILD_ENV_PREFIXES, SENSITIVE_RE, child_environment, environment_probe,
    find_python_library, run_step,
)
from cloud_acceptance_windows import WindowsProcessTree  # noqa: E402,F401  兼容既有受信任导入面

for _stream in (sys.stdout, sys.stderr):
    if hasattr(_stream, "reconfigure"):
        _stream.reconfigure(encoding="utf-8", errors="replace")

TRUSTED = TOOLS.parents[1]
WORKFLOW = ".github/workflows/cloud-acceptance.yml"
TRUSTED_REF = "refs/heads/master"
PROFILE = "strict"
PLATFORM = "linux-x64"
SHA_RE = re.compile(r"[0-9a-f]{40}")
DIGEST_RE = re.compile(r"[0-9a-f]{64}")
REPOSITORY_RE = re.compile(r"[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_][A-Za-z0-9._-]*")
# acceptance/<任务>/<短SHA>：短 SHA 须与候选一致，避免分支名与内容脱节。
BRANCH_RE = re.compile(r"acceptance/[A-Za-z0-9](?:[A-Za-z0-9_-]|\.(?=[A-Za-z0-9_-])){0,63}/([0-9a-f]{7,40})")
# 默认都算门禁改动，只豁免下列目录之外的普通源码与文档。MSBuild 会自动加载 Directory.Build.rsp、
# *.csproj.user 等多种文件，按名称列举门禁文件必有遗漏，且遗漏即放行。
GATE_PREFIXES = (".github/", "tests/", "tools/", ".config/", "old8lang.benchmarks/")
EXEMPT_SUFFIXES = (".cs", ".axaml", ".md")
REGULAR_MODES = {"000000", "100644", "100755"}  # 000000 表示新增或删除的一侧


class AcceptanceError(Exception):
    """输入、身份或基础设施不满足验收前提。"""


@dataclass(frozen=True)
class Request:
    repository: str
    run_id: str
    attempt: str
    workflow_sha: str
    branch: str
    candidate: str
    baseline: str
    profile: str
    review_digest: str
    role: str = ""
    platform: str = PLATFORM
    runner_os: str = "Linux"
    runner_arch: str = "X64"
    timeout_probe: bool = False

    @property
    def test_run_id(self) -> str:
        return platform_rules.test_run_id(self.profile, self.run_id, self.attempt, self.platform)

    def identity(self) -> dict:
        data = {
            "repository": self.repository, "workflow": WORKFLOW, "workflowRef": TRUSTED_REF,
            "workflowSha": self.workflow_sha, "runId": self.run_id, "runAttempt": self.attempt,
            "candidateBranch": self.branch, "candidateSha": self.candidate, "baselineSha": self.baseline,
            "profile": self.profile, "platform": self.platform, "testRunId": self.test_run_id,
        }
        if self.profile in platform_rules.PLATFORM_PROFILES:
            data.update(platformRole=self.role, runnerOs=self.runner_os, runnerArch=self.runner_arch)
        if self.timeout_probe:
            data["timeoutProbe"] = True
        return data

    def for_worker(self, role: str, runner_os: str, runner_arch: str) -> "Request":
        platform_id = platform_rules.resolve_worker_platform(role, runner_os, runner_arch)
        return replace(self, role=role, platform=platform_id, runner_os=runner_os, runner_arch=runner_arch)


# ---------------------------------------------------------------- 公共工具


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat()


def clean(value: object, limit: int = 400) -> str:
    """去除控制字符，避免候选产生的文本形成工作流命令或破坏报告。"""
    return re.sub(r"[\x00-\x1f\x7f\u0085\u2028\u2029]+", " ", str(value))[:limit]


def git(repo: Path, *args: str, check: bool = True):
    import subprocess

    env = {**os.environ, "GIT_TERMINAL_PROMPT": "0", "GIT_NO_REPLACE_OBJECTS": "1"}
    result = subprocess.run(["git", "--no-optional-locks", "-C", str(repo), *args], capture_output=True, env=env)
    if check and result.returncode != 0:
        raise AcceptanceError(f"git {args[0]} 失败: {clean(result.stderr.decode(errors='replace'))}")
    return result


def git_text(repo: Path, *args: str) -> str:
    return git(repo, *args).stdout.decode("utf-8", "replace").strip()


def is_ancestor(repo: Path, ancestor: str, descendant: str) -> bool:
    result = git(repo, "merge-base", "--is-ancestor", ancestor, descendant, check=False)
    if result.returncode not in (0, 1):
        raise AcceptanceError(f"无法比较提交关系: {clean(result.stderr.decode(errors='replace'))}")
    return result.returncode == 0


def write_json(path: Path, payload: object) -> None:
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    temporary.replace(path)


def sha256_file(path: Path) -> str:
    with open(path, "rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


def append_github_file(variable: str, text: str) -> None:
    path = os.environ.get(variable)
    if path:
        with open(path, "a", encoding="utf-8") as handle:
            handle.write(text + "\n")


# ---------------------------------------------------------------- 输入与身份


def load_request(env: dict[str, str], *, context: str = "worker") -> Request:
    """只接受 master 上本工作流的手动触发，逐项校验原始输入。"""
    repository = env.get("GITHUB_REPOSITORY", "")
    run_id, attempt = env.get("GITHUB_RUN_ID", ""), env.get("GITHUB_RUN_ATTEMPT", "")
    workflow_sha = env.get("O8_WORKFLOW_SHA", "")
    branch, candidate = env.get("O8_CANDIDATE_BRANCH", ""), env.get("O8_CANDIDATE_SHA", "")
    baseline, profile = env.get("O8_BASELINE_SHA", ""), env.get("O8_PROFILE", "")
    review = env.get("O8_GATE_REVIEW_DIGEST", "")
    timeout_probe = env.get("O8_TIMEOUT_PROBE", "false")
    branch_match = BRANCH_RE.fullmatch(branch)
    checks = [
        (env.get("GITHUB_SERVER_URL") == "https://github.com", "只支持 github.com"),
        (bool(REPOSITORY_RE.fullmatch(repository)), "仓库标识无效"),
        (env.get("GITHUB_EVENT_NAME") == "workflow_dispatch", "只允许 workflow_dispatch 触发"),
        (env.get("GITHUB_REF") == TRUSTED_REF, "工作流必须从 master 触发"),
        (env.get("GITHUB_WORKFLOW_REF") == f"{repository}/{WORKFLOW}@{TRUSTED_REF}", "工作流来源不是 master 上的专用工作流"),
        (bool(SHA_RE.fullmatch(workflow_sha)) and workflow_sha == env.get("GITHUB_SHA"), "工作流 SHA 与触发提交不一致"),
        (env.get("RUNNER_ENVIRONMENT") == "github-hosted", "只允许 GitHub 标准 hosted runner"),
        (bool(re.fullmatch(r"[1-9][0-9]{0,19}", run_id)), "run id 无效"),
        (bool(re.fullmatch(r"[1-9][0-9]{0,5}", attempt)), "run attempt 无效"),
        (profile in {"default", "strict", "platform", "platform-strict", "performance", "soak", "full"}, "不支持的云端验收档位"),
        (timeout_probe in {"true", "false"}, "timeout_probe 必须是 true/false"),
        (timeout_probe != "true" or profile == "default", "timeout_probe 仅允许 default 原生超时负例"),
        (branch_match is not None and not any(part.endswith(".lock") for part in branch.split("/")),
         "候选分支必须形如 acceptance/<任务>/<短SHA>"),
        (bool(SHA_RE.fullmatch(candidate)), "candidate_sha 必须是 40 位小写完整 SHA"),
        (bool(SHA_RE.fullmatch(baseline)), "baseline_sha 必须是 40 位小写完整 SHA"),
        (candidate != baseline, "候选与基线不能相同"),
        (branch_match is None or candidate.startswith(branch_match.group(1)), "分支名中的短 SHA 与 candidate_sha 不一致"),
        (review == "" or bool(DIGEST_RE.fullmatch(review)), "gate_review_digest 必须为空或 64 位小写 SHA-256"),
    ]
    role = env.get("O8_WORKER_ROLE", "")
    platform_id, runner_os, runner_arch = PLATFORM, "Linux", "X64"
    if profile in {"strict", "performance", "soak"} or context == "special":
        checks.append((role == "", "strict 档不接受 worker 角色"))
        checks.append((env.get("RUNNER_OS") == "Linux" and env.get("RUNNER_ARCH") == "X64",
                       "首版只支持 Linux x64 runner"))
    elif profile in platform_rules.PLATFORM_PROFILES:
        if context == "worker":
            if role not in platform_rules.profile_roles(profile):
                checks.append((False, "platform 档必须由固定 worker 角色触发"))
            else:
                try:
                    platform_id = platform_rules.resolve_worker_platform(
                        role, env.get("RUNNER_OS", ""), env.get("RUNNER_ARCH", ""))
                    runner_os, runner_arch = env.get("RUNNER_OS", ""), env.get("RUNNER_ARCH", "")
                except platform_rules.PlatformError as exc:
                    checks.append((False, str(exc)))
                else:
                    checks.append((True, ""))
        else:
            checks.append((role == "", "校验 job 不使用 worker 角色"))
            checks.append((env.get("RUNNER_OS") == "Linux" and env.get("RUNNER_ARCH") == "X64",
                           "校验 job 只支持 Linux x64 runner"))
            platform_id = ""
    problems = [message for passed, message in checks if not passed]
    if problems:
        raise AcceptanceError("；".join(problems))
    return Request(repository, run_id, attempt, workflow_sha, branch, candidate, baseline, profile,
                   review, role if profile in platform_rules.PLATFORM_PROFILES else "", platform_id, runner_os, runner_arch,
                   timeout_probe=timeout_probe == "true")


def check_branch_head(request: Request) -> None:
    """匿名读取公开仓库的精确分支头；分支移动、删除或同名歧义都使结果失效。"""
    ref = f"refs/heads/{request.branch}"
    url = f"https://github.com/{request.repository}.git"
    lines = git_text(TRUSTED, "-c", "credential.helper=", "ls-remote", url, ref).splitlines()
    if [line.split("\t") for line in lines] != [[request.candidate, ref]]:
        raise AcceptanceError(f"候选分支头已漂移或不存在，期望 {request.candidate}，实际 {clean(lines) if lines else '无'}")


def check_history(request: Request) -> None:
    if git_text(TRUSTED, "rev-parse", "HEAD") != request.workflow_sha:
        raise AcceptanceError("受信任检出的 HEAD 与工作流 SHA 不一致")
    if git_text(TRUSTED, "rev-parse", "--is-shallow-repository") != "false":
        raise AcceptanceError("受信任检出是浅克隆，无法核对历史")
    for label, sha in (("候选", request.candidate), ("基线", request.baseline)):
        kind = git(TRUSTED, "cat-file", "-t", sha, check=False).stdout.decode().strip()
        if kind != "commit":
            raise AcceptanceError(f"{label} {sha} 不是仓库中的提交")
    master = "refs/remotes/origin/master"
    if not is_ancestor(TRUSTED, request.workflow_sha, master):
        raise AcceptanceError("工作流 SHA 不在 master 历史中")
    if not is_ancestor(TRUSTED, request.baseline, master):
        raise AcceptanceError("基线不在 master 历史中")
    if not is_ancestor(TRUSTED, request.baseline, request.candidate):
        raise AcceptanceError("基线不是候选的祖先，请先更新候选再验收")


def is_gate_change(path: str, *modes: str) -> bool:
    """除普通产品源码与文档外一律需要审核；符号链接和子模块不因后缀豁免。"""
    return (path.lower().startswith(GATE_PREFIXES) or not path.endswith(EXEMPT_SUFFIXES)
            or not REGULAR_MODES.issuperset(modes))


def gate_changes(repo: Path, baseline: str, candidate: str) -> dict:
    """由 git 对象计算门禁改动；摘要绑定基线、候选以及每个文件的前后内容。"""
    raw = git(repo, "diff", "--raw", "-z", "--no-abbrev", "--no-renames", "--no-ext-diff",
              "--ignore-submodules=none", baseline, candidate).stdout
    fields = raw.decode("utf-8", "surrogateescape").split("\0")[:-1]
    files = []
    for header, path in zip(fields[::2], fields[1::2], strict=True):
        old_mode, new_mode, old_blob, new_blob, status = header.lstrip(":").split(" ")
        if is_gate_change(path, old_mode, new_mode):
            files.append({"path": path.encode("utf-8", "surrogateescape").decode("utf-8", "backslashreplace"),
                          "status": status, "old": f"{old_mode}:{old_blob}", "new": f"{new_mode}:{new_blob}"})
    files.sort(key=lambda item: item["path"])
    payload = json.dumps({"baseline": baseline, "candidate": candidate, "files": files},
                         sort_keys=True, ensure_ascii=True).encode()
    return {"required": bool(files), "digest": hashlib.sha256(payload).hexdigest() if files else "", "files": files}


def baseline_lag(request: Request) -> dict:
    """基线落后 master 时，候选可能沿用旧门禁；不阻断，但必须在结论中标出。"""
    newer = gate_changes(TRUSTED, request.baseline, request.workflow_sha)
    return {"commits": int(git_text(TRUSTED, "rev-list", "--count", f"{request.baseline}..{request.workflow_sha}")),
            "gateFiles": [item["path"] for item in newer["files"]]}


def describe_lag(lag: dict) -> str:
    return f"基线落后 master {lag['commits']} 个提交，其中 {len(lag['gateFiles'])} 个门禁相关文件有差异"


def check_gate_review(request: Request) -> dict:
    changes = gate_changes(TRUSTED, request.baseline, request.candidate)
    if request.review_digest != changes["digest"]:
        for item in changes["files"]:
            print(f"  - {item['status']} {clean(item['path'])}")
        if changes["required"]:
            raise AcceptanceError(
                f"候选改动了 {len(changes['files'])} 个门禁相关文件，须独立审核后以 gate_review_digest={changes['digest']} 重新触发")
        raise AcceptanceError("候选没有门禁改动，不应提供 gate_review_digest")
    return changes


def resolve(env: dict[str, str], *, context: str = "worker") -> tuple[Request, dict]:
    request = load_request(env, context=context)
    check_branch_head(request)
    check_history(request)
    return request, check_gate_review(request)


# ---------------------------------------------------------------- 执行


def python_library() -> str:
    """与发布 strict 门禁一致：提供 libpython，使 python_runtime 契约真实执行而非延期。"""
    found = find_python_library()
    if not found:
        raise AcceptanceError("未找到 libpython 动态库，无法执行 python_runtime 必跑契约")
    return found


def plan_steps(candidate: Path, request: Request) -> list[tuple[str, list[str]]]:
    if request.profile in platform_rules.PLATFORM_PROFILES:
        return platform_rules.platform_plan_steps(candidate, request.test_run_id,
            "strict" if request.profile in platform_rules.STRICT_PROFILES else "pr")
    tools = "tests/Tools"
    steps = [("layout", [f"{tools}/check_layout.py"]), ("gate-self-test", [f"{tools}/run_tests.py", "--self-test"])]
    if (candidate / tools / "coverage_history.py").is_file():
        steps.append(("coverage-history", [f"{tools}/coverage_history.py"]))
    steps.append(("strict-gate", [f"{tools}/run_tests.py", "--profile", "default", "--configuration", "Release",
                                  "--gate", "strict", "--run-id", request.test_run_id]))
    return steps


def tool_version(command: list[str]) -> str:
    import subprocess

    try:
        result = subprocess.run(
            command, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60
        )
        if result.returncode != 0 or result.stdout is None:
            return "unavailable"
        return clean(result.stdout.strip())
    except (OSError, subprocess.TimeoutExpired):
        return "unavailable"


def describe_environment(env: dict[str, str], request: Request | None = None) -> dict:
    def image_value(name: str) -> str | None:
        # Windows Python 的 os.environ 键会规范化为大写；仅读取实际 runner 值，缺失仍由核验器拒绝。
        value = env.get(name)
        if value is None and env.get("RUNNER_OS") == "Windows":
            return env.get(name.upper())
        return value

    return {
        "runnerOs": env.get("RUNNER_OS"), "runnerArch": env.get("RUNNER_ARCH"),
        "runnerEnvironment": env.get("RUNNER_ENVIRONMENT"), "imageOs": image_value("ImageOS"),
        "imageVersion": image_value("ImageVersion"), "kernel": platform.platform(), "machine": platform.machine(),
        "platformId": request.platform if request else "", "cpuCount": os.cpu_count(),
        "python": platform.python_version(), "dotnet": tool_version(["dotnet", "--version"]),
        "git": tool_version(["git", "--version"]),
    }


def checkout_state(candidate: Path) -> dict:
    return {
        "head": git_text(candidate, "rev-parse", "HEAD"),
        "shallow": git_text(candidate, "rev-parse", "--is-shallow-repository") != "false",
        "trackedChanges": git_text(candidate, "status", "--porcelain", "--untracked-files=no").splitlines(),
    }


def copy_tree(source: Path, target: Path, problems: list[str]) -> None:
    if source.is_symlink() or not source.is_dir():
        problems.append(f"缺少产物目录: {target.name}")
        return
    for root, directories, names in os.walk(source):
        base = Path(root)
        for name in [*directories, *names]:
            path = base / name
            relative = path.relative_to(source)
            if path.is_symlink() or not (path.is_dir() or path.is_file()):
                problems.append(f"拒绝收集非常规文件: {target.name}/{clean(relative)}")
            elif path.is_file():
                (target / relative).parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(path, target / relative)


def collect(candidate: Path, evidence: Path, test_run_id: str, status: str) -> str:
    """复制原始产物并写入逐文件哈希清单；返回清单自身的 SHA-256。"""
    problems: list[str] = []
    copy_tree(candidate / "tests" / "artifacts" / test_run_id, evidence / "run", problems)
    copy_tree(candidate / "conformance-artifacts", evidence / "conformance", problems)
    files = [{"path": path.relative_to(evidence).as_posix(), "size": path.stat().st_size, "sha256": sha256_file(path)}
             for path in sorted(evidence.rglob("*")) if path.is_file() and not path.is_symlink()]
    write_json(evidence / "manifest.json", {"schemaVersion": 1, "status": status, "problems": problems, "files": files})
    digest = sha256_file(evidence / "manifest.json")
    append_github_file("GITHUB_OUTPUT", f"manifest_sha256={digest}")
    print(f"证据清单: {len(files)} 个文件，sha256={digest}")
    return digest


class Interrupted(Exception):
    pass


def command_run(args: argparse.Namespace) -> int:
    candidate, evidence = Path(args.candidate).resolve(), Path(args.evidence).resolve()
    request, review = resolve(dict(os.environ))
    if evidence.exists():
        raise AcceptanceError("证据目录已存在，拒绝混入旧产物")
    for stale in (candidate / "tests" / "artifacts" / request.test_run_id, candidate / "conformance-artifacts"):
        if stale.exists() or stale.is_symlink():
            raise AcceptanceError(f"候选检出已包含运行产物: {stale.name}")
    before = checkout_state(candidate)
    if before != {"head": request.candidate, "shallow": False, "trackedChanges": []}:
        raise AcceptanceError(f"候选检出与请求不符: {clean(before)}")
    source_env = dict(os.environ)
    try:
        if request.profile == "strict":
            env = child_environment(source_env, role="linux", profile="strict", python_library_path=python_library())
        else:
            env = child_environment(source_env, role=request.role, profile="platform")
        if request.profile in platform_rules.STRICT_PROFILES:
            env["PYTHONNET_PYDLL"] = python_library()
    except ValueError as exc:
        raise AcceptanceError(str(exc)) from exc
    probe = environment_probe(env)
    (evidence / "logs").mkdir(parents=True)
    write_json(evidence / "context.json", {
        "schemaVersion": 1, "identity": request.identity(), "gateReview": review,
        "environment": describe_environment(source_env, request), "environmentProbe": probe,
        "childEnvironment": sorted(env), "createdAt": utc_now(),
    })
    execution = {"schemaVersion": 1, "status": "running", "checkoutBefore": before, "checkoutAfter": None,
                 "planned": [name for name, _ in plan_steps(candidate, request)], "steps": []}
    write_json(evidence / "execution.json", execution)

    def interrupt(*_: object) -> None:
        raise Interrupted

    import signal

    signal.signal(signal.SIGTERM, interrupt)
    signal.signal(signal.SIGINT, interrupt)
    deadline = time.monotonic() + args.timeout_minutes * 60
    code = 0
    try:
        for name, arguments in plan_steps(candidate, request):
            step = {"name": name, "command": ["python", *arguments], "log": f"logs/{name}.log",
                    "startedAt": utc_now(), "finishedAt": None, "exitCode": None}
            execution["steps"].append(step)
            write_json(evidence / "execution.json", execution)
            print(f"==> {name}: python {' '.join(arguments)}", flush=True)
            code = run_step([sys.executable, *arguments], candidate, env, evidence / step["log"], deadline)
            step.update(finishedAt=utc_now(), exitCode=code)
            write_json(evidence / "execution.json", execution)
            if code != 0:
                print(f"{name} 失败（退出码 {code}），后续步骤不再执行。", file=sys.stderr)
                break
        execution["status"] = "timeout" if code == 124 else "finished"
        execution["checkoutAfter"] = checkout_state(candidate)
        if code == 0 and execution["checkoutAfter"] != before:
            print("运行后候选检出发生变化，证据不可信。", file=sys.stderr)
            code = 2
    except Interrupted:
        execution["status"], code = "interrupted", 130
    finally:
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
        signal.signal(signal.SIGINT, signal.SIG_IGN)
        execution["exitCode"] = code
        write_json(evidence / "execution.json", execution)
        collect(candidate, evidence, request.test_run_id, "complete")
    return code if code >= 0 else 128 - code


def command_collect(args: argparse.Namespace) -> int:
    evidence = Path(args.evidence).resolve()
    if (evidence / "manifest.json").is_file():
        print("证据已由 run 收集。")
        return 0
    request = load_request(dict(os.environ))
    evidence.mkdir(parents=True, exist_ok=True)
    collect(Path(args.candidate).resolve(), evidence, request.test_run_id, "salvaged")
    print("run 未完成收集，仅保留现场；此证据不能用于放行。", file=sys.stderr)
    return 0


def command_worker_context(_: argparse.Namespace) -> int:
    request = load_request(dict(os.environ))
    if request.profile not in platform_rules.PLATFORM_PROFILES:
        raise AcceptanceError("worker-context 仅用于 platform 档")
    source_env = dict(os.environ)
    try:
        env = child_environment(source_env, role=request.role, profile="platform")
        if request.profile in platform_rules.STRICT_PROFILES:
            env["PYTHONNET_PYDLL"] = python_library()
    except ValueError as exc:
        raise AcceptanceError(str(exc)) from exc
    probe = environment_probe(env)
    append_github_file("GITHUB_OUTPUT", "\n".join([
        f"runner_os={request.runner_os}", f"runner_arch={request.runner_arch}",
        f"platform={request.platform}", f"attempt={request.attempt}",
        f"python_runtime={1 if probe['python_runtime'] else 0}",
        f"artifact_name={platform_rules.artifact_name(request.profile, request.candidate, request.run_id, request.attempt, request.role)}",
    ]))
    print(json.dumps({"role": request.role, "runnerOs": request.runner_os, "runnerArch": request.runner_arch,
                      "platform": request.platform, "environmentProbe": probe}, ensure_ascii=True, indent=2))
    return 0


# ---------------------------------------------------------------- 入口


def command_gate_diff(args: argparse.Namespace) -> int:
    for sha in (args.baseline, args.candidate):
        if not SHA_RE.fullmatch(sha):
            raise AcceptanceError("gate-diff 需要 40 位小写完整 SHA")
    print(json.dumps(gate_changes(Path(args.repo).resolve(), args.baseline, args.candidate), ensure_ascii=False, indent=2))
    return 0


def command_preflight(_: argparse.Namespace) -> int:
    request, review = resolve(dict(os.environ), context="preflight")
    lag = baseline_lag(request)
    if request.profile in platform_rules.PLATFORM_PROFILES:
        names = {role: platform_rules.artifact_name(
            request.profile, request.candidate, request.run_id, request.attempt, role)
            for role in platform_rules.profile_roles(request.profile)}
        append_github_file("GITHUB_OUTPUT", "\n".join([
            f"candidate_sha={request.candidate}", f"attempt={request.attempt}",
            *(f"artifact_name_platform_{role}={names[role]}" for role in platform_rules.profile_roles(request.profile)),
        ]))
        summary = {
            "identity": {"repository": request.repository, "workflow": WORKFLOW, "workflowRef": TRUSTED_REF,
                         "workflowSha": request.workflow_sha, "runId": request.run_id, "runAttempt": request.attempt,
                         "candidateBranch": request.branch, "candidateSha": request.candidate,
                         "baselineSha": request.baseline, "profile": request.profile},
            "platformRoles": list(platform_rules.profile_roles(request.profile)), "artifactNames": names,
            "gateReview": review, "baselineLag": lag,
        }
        if request.timeout_probe:
            summary["timeoutProbe"] = True
        print(json.dumps(summary, ensure_ascii=True, indent=2))
    elif request.profile in {"performance", "soak"}:
        append_github_file("GITHUB_OUTPUT", f"candidate_sha={request.candidate}\nattempt={request.attempt}")
    else:
        append_github_file("GITHUB_OUTPUT", "\n".join([
            f"candidate_sha={request.candidate}", f"attempt={request.attempt}",
            f"artifact_name={platform_rules.artifact_name('strict', request.candidate, request.run_id, request.attempt)}"]))
        print(json.dumps({"identity": request.identity(), "gateReview": review, "baselineLag": lag},
                         ensure_ascii=True, indent=2))
    if lag["commits"]:
        print(f"注意: {describe_lag(lag)}")
    return 0


def command_verify(args: argparse.Namespace) -> int:
    sys.path.append(str(TOOLS))  # -I 不含脚本目录；此处只可能是受信任检出。
    import cloud_evidence

    env = dict(os.environ)
    verdict: dict = {"schemaVersion": 1, "decision": "rejected", "verifiedAt": utc_now(), "problems": []}
    problems: list[str] = verdict["problems"]
    profile_hint = env.get("O8_PROFILE", "strict")
    if profile_hint in {"performance", "soak"}:
        import cloud_acceptance_special
        return cloud_acceptance_special.command_verify(args)
    if profile_hint in platform_rules.PLATFORM_PROFILES:
        import cloud_evidence_platform
        problems.extend(cloud_evidence_platform.check_upstream_platform(env))
    else:
        cloud_evidence_platform = None
        problems.extend(cloud_evidence.check_upstream(env))
    request = None
    try:
        request = load_request(env, context="verify")
        if request.profile in platform_rules.PLATFORM_PROFILES:
            verdict["identity"] = {
                "repository": request.repository, "workflow": WORKFLOW, "workflowRef": TRUSTED_REF,
                "workflowSha": request.workflow_sha, "runId": request.run_id, "runAttempt": request.attempt,
                "candidateBranch": request.branch, "candidateSha": request.candidate,
                "baselineSha": request.baseline, "profile": request.profile,
                "platforms": list(platform_rules.profile_roles(request.profile))}
        else:
            verdict["identity"] = request.identity()
        # 核验时重新读取分支头：运行期间候选更新则旧结果失效。
        check_branch_head(request)
        check_history(request)
        verdict["baselineLag"] = baseline_lag(request)
        verdict["gateReview"] = check_gate_review(request)
    except (AcceptanceError, platform_rules.PlatformError) as exc:
        problems.append(str(exc))
    if request is not None and "gateReview" in verdict:
        if request.profile in platform_rules.PLATFORM_PROFILES:
            if cloud_evidence_platform is None:
                import cloud_evidence_platform
            found, facts = cloud_evidence_platform.verify_platform_evidence(
                Path(args.evidence).resolve(), request, verdict["gateReview"], env, TRUSTED)
            verdict["facts"] = facts
            verdict["platforms"] = facts.get("platforms", {})
            verdict["artifacts"] = facts.get("artifacts", {})
        else:
            found, facts = cloud_evidence.verify_evidence(
                Path(args.evidence).resolve(), request, verdict["gateReview"],
                env.get("O8_MANIFEST_SHA256", ""), TRUSTED)
            verdict["facts"] = facts
        problems.extend(found)
    if request is not None and request.profile == "full" and "gateReview" in verdict:
        import cloud_acceptance_special
        found, facts = cloud_acceptance_special.verify_stages(
            Path(args.special_evidence).resolve(), request, verdict["gateReview"], env)
        problems.extend(found)
        verdict["specials"] = facts
    verdict["artifact"] = {key: clean(env.get(name, "")) for key, name in (
        ("id", "O8_ARTIFACT_ID"), ("name", "O8_ARTIFACT_NAME"), ("digest", "O8_ARTIFACT_DIGEST"))}
    if profile_hint in platform_rules.PLATFORM_PROFILES or (request is not None and request.profile in platform_rules.PLATFORM_PROFILES):
        verdict["scope"] = {
            "covers": f"指定候选 SHA 的 {request.profile if request else profile_hint} 七项目门禁（平台见 identity）",
            "notCovered": (["性能", "长稳"] if profile_hint == "platform-strict" else
                           [] if profile_hint == "full" else ["strict 门禁", "性能", "长稳"]) + ["本机精确性能裁决", "原方案专用验收", "合并后的提交"], "authorizesMerge": False,
        }
    else:
        verdict["scope"] = {
            "covers": "指定候选 SHA 的 Linux x64 strict 门禁",
            "notCovered": ["Windows/macOS", "性能", "长稳", "合并后的提交"], "authorizesMerge": False,
        }
    if request is not None and request.timeout_probe:
        verdict["identity"]["timeoutProbe"] = True
        problems.append("原生超时探针仅核验拒绝路径，不参与验收放行")
        verdict["scope"] = {"covers": "default 原生硬超时负例", "notCovered": ["完整验收", "性能", "长稳"],
                            "authorizesMerge": False}
    verdict["problems"] = [clean(item) for item in problems]
    verdict["decision"] = "rejected" if problems else "accepted"
    write_json(Path(args.verdict), verdict)
    label = request.profile if request is not None else profile_hint
    platform_label = request.platform if request is not None else (PLATFORM if label == PROFILE else "")
    target_label = f"{label}/{platform_label}" if platform_label else label
    lines = [f"Cloud acceptance {target_label}: {verdict['decision']}"]
    lines += [f"{key}: {value}" for key, value in verdict.get("identity", {}).items()]
    if verdict.get("baselineLag", {}).get("commits"):
        lines.append(f"注意: {describe_lag(verdict['baselineLag'])}")
    lines += [f"- {item}" for item in verdict["problems"][:50]]
    print("\n".join(lines))
    append_github_file("GITHUB_STEP_SUMMARY", "\n".join(["````text", *(line.replace("`", "'") for line in lines), "````"]))
    return 1 if problems else 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    gate = commands.add_parser("gate-diff")
    gate.add_argument("--repo", default=".")
    gate.add_argument("--baseline", required=True)
    gate.add_argument("--candidate", required=True)
    commands.add_parser("preflight")
    commands.add_parser("worker-context")
    run = commands.add_parser("run")
    run.add_argument("--timeout-minutes", type=float, default=90)
    salvage = commands.add_parser("collect")
    for item in (run, salvage):
        item.add_argument("--candidate", required=True)
        item.add_argument("--evidence", required=True)
    verify = commands.add_parser("verify")
    verify.add_argument("--evidence", required=True)
    verify.add_argument("--verdict", required=True)
    verify.add_argument("--special-evidence", default="special-evidence")
    args = parser.parse_args(argv)
    handler = {"gate-diff": command_gate_diff, "preflight": command_preflight,
               "worker-context": command_worker_context, "run": command_run,
               "collect": command_collect, "verify": command_verify}[args.command]
    try:
        return handler(args)
    except (AcceptanceError, platform_rules.PlatformError) as exc:
        print(f"云端验收拒绝: {clean(exc, 2000)}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
