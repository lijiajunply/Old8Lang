#!/usr/bin/env python3
"""GitHub 云端 Windows-only 专项验收（Windows x64 default/PR 七项目）的受信任入口。

始终从受信任工作流 SHA 的检出目录以 `python -I` 运行，不得从候选检出中运行。

  preflight / worker-context / run / collect
                  完整复用 cloud_acceptance.py 的同名命令，仅绑定本入口的固定工作流路径与 windows 角色
  verify          在全新 runner 上以原 PlatformVerifier 独立复核唯一的 Windows 证据，写出 windows-only 结论

结论只覆盖 Windows x64；放行值为 windows-only-accepted，与三平台验收的 accepted 不通用。
退出码与 cloud_acceptance.py 相同。门禁审核摘要仍用 `cloud_acceptance.py gate-diff` 计算。
"""
from __future__ import annotations

import argparse
import os
import re
import sys
from contextlib import contextmanager
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:  # python -I 去掉脚本目录；只加入受信任脚本所在目录。
    sys.path.append(str(TOOLS))

import cloud_acceptance as core  # noqa: E402
import cloud_acceptance_platform as rules  # noqa: E402

WORKFLOW = ".github/workflows/cloud-acceptance-windows.yml"
SCOPE = "windows-only"
ROLE = "windows"
PROFILE = "platform"  # worker 内部沿用的证据规则，不代表三平台结论。
ACCEPTED, REJECTED = "windows-only-accepted", "rejected"
WORKER_COMMANDS = ("worker-context", "run", "collect")
FOREIGN_PREFIXES = ("O8_STRICT_", "O8_PLATFORM_LINUX_", "O8_PLATFORM_MACOS_")


@contextmanager
def bound_workflow():
    """仅在本进程执行命令期间，让原请求校验与身份记录使用本入口的真实工作流路径。"""
    original = core.WORKFLOW
    core.WORKFLOW = WORKFLOW
    try:
        yield
    finally:
        core.WORKFLOW = original


def require_entry(env: dict[str, str], command: str) -> None:
    if env.get("O8_PROFILE") != PROFILE:
        raise core.AcceptanceError(f"Windows-only 入口固定使用 {PROFILE} worker 规则")
    if command in WORKER_COMMANDS and env.get("O8_WORKER_ROLE") != ROLE:
        raise core.AcceptanceError("Windows-only 入口只接受固定 windows worker 角色")


def check_upstream(env: dict[str, str]) -> list[str]:
    """校验 validate 与唯一 Windows worker 的结论、attempt、runner 记录、artifact 与清单摘要。"""
    problems: list[str] = []
    attempt = env.get("GITHUB_RUN_ATTEMPT", "")
    if not re.fullmatch(r"[1-9][0-9]{0,5}", attempt):
        problems.append(f"当前 run attempt 无效: {attempt or '缺失'}")
    for job, result, worker_attempt in (
        ("validate", env.get("O8_VALIDATE_RESULT"), env.get("O8_VALIDATE_ATTEMPT")),
        ("platform-windows", rules.platform_env(env, ROLE, "RESULT"), rules.platform_env(env, ROLE, "ATTEMPT")),
    ):
        if result != "success":
            problems.append(f"上游 {job} 结论为 {result or '缺失'}，不是 success")
        if not worker_attempt or worker_attempt != attempt:
            problems.append(
                f"{job} 属于 attempt {worker_attempt or '缺失'}，当前为 {attempt or '缺失'}；请重跑全部 job")
    spec = rules.role_spec(ROLE)
    for field, expected in (("RUNNER_OS", spec["runner_os"]), ("RUNNER_ARCH", spec["runner_arch"]),
                            ("PLATFORM", spec["platform"])):
        actual = rules.platform_env(env, ROLE, field)
        if actual != expected:
            problems.append(f"platform-windows {field} 不符：期望 {expected}，实际 {actual or '缺失'}")
    for field, pattern, label in (
        ("PYTHON_RUNTIME", r"[01]", "python_runtime 探测记录"),
        ("ARTIFACT_ID", r"[1-9][0-9]*", "上游 artifact ID"),
        ("ARTIFACT_DIGEST", r"(?:sha256:)?[0-9a-f]{64}", "上游 artifact 摘要"),
        ("MANIFEST_SHA256", r"[0-9a-f]{64}", "证据清单 SHA-256"),
    ):
        if not re.fullmatch(pattern, rules.platform_env(env, ROLE, field)):
            problems.append(f"platform-windows 缺少有效的{label}")
    foreign = sorted(name for name, value in env.items() if value and name.startswith(FOREIGN_PREFIXES))
    if foreign:
        problems.append(f"Windows-only 核验不接受其他档位或平台的上游记录: {foreign}")
    return problems


def verify_evidence(evidence: Path, request, review: dict, env: dict[str, str],
                    trusted: Path) -> tuple[list[str], dict]:
    """核对唯一证据目录与 artifact 绑定后，把内容核验完整交给原 PlatformVerifier。"""
    import cloud_evidence_platform

    if evidence.is_symlink() or not evidence.is_dir():
        return ["缺少平台证据根目录"], {}
    problems: list[str] = []
    unexpected = sorted(entry.name for entry in evidence.iterdir() if entry.name != ROLE)
    if unexpected:
        problems.append(f"平台证据根目录含未绑定条目: {unexpected}")
    artifact = {key: rules.platform_env(env, ROLE, field) for key, field in (
        ("id", "ARTIFACT_ID"), ("name", "ARTIFACT_NAME"), ("digest", "ARTIFACT_DIGEST"))}
    if artifact["name"] != rules.artifact_name(PROFILE, request.candidate, request.run_id, request.attempt, ROLE):
        problems.append("platform-windows: artifact 名称不符")
    try:
        worker = request.for_worker(
            ROLE, rules.platform_env(env, ROLE, "RUNNER_OS"), rules.platform_env(env, ROLE, "RUNNER_ARCH"))
    except rules.PlatformError as exc:
        return [*problems, f"platform-windows: {exc}"], {}
    python_flag = rules.platform_env(env, ROLE, "PYTHON_RUNTIME")
    if python_flag not in {"0", "1"}:
        return [*problems, "platform-windows: python_runtime 探测记录无效"], {}
    directory = evidence / ROLE
    if directory.is_symlink() or not directory.is_dir():
        return [*problems, "platform-windows: 缺少平台证据目录"], {}
    manifest = rules.platform_env(env, ROLE, "MANIFEST_SHA256")
    try:
        shared = cloud_evidence_platform.load_shared_candidate_data(trusted, request.baseline, request.candidate)
        found, facts = cloud_evidence_platform.PlatformVerifier(
            directory, worker, review, manifest, trusted, env=env, role=ROLE,
            python_runtime_available=python_flag == "1", shared_data=shared).run()
    except Exception as exc:  # noqa: BLE001 - 证据不可信一律拒绝。
        found, facts = [f"核验异常: {type(exc).__name__}: {exc}"], {}
    problems.extend(f"platform-windows: {item}" for item in found)
    return problems, {
        "identity": worker.identity(), "facts": facts, "artifact": artifact, "manifestSha256": manifest,
        "pythonRuntimeAvailable": python_flag == "1",
    }


def command_verify(args: argparse.Namespace) -> int:
    env = dict(os.environ)
    problems = check_upstream(env)
    verdict: dict = {"schemaVersion": 1, "acceptance": SCOPE, "decision": REJECTED, "verifiedAt": core.utc_now()}
    try:
        require_entry(env, "verify")
        request = core.load_request(env, context="verify")
        verdict["identity"] = {
            "repository": request.repository, "workflow": WORKFLOW, "workflowRef": core.TRUSTED_REF,
            "workflowSha": request.workflow_sha, "runId": request.run_id, "runAttempt": request.attempt,
            "candidateBranch": request.branch, "candidateSha": request.candidate, "baselineSha": request.baseline,
            "acceptance": SCOPE, "workerProfile": PROFILE, "platforms": [ROLE],
        }
        # 核验时重新读取分支头：运行期间候选更新则旧结果失效。
        core.check_branch_head(request)
        core.check_history(request)
        verdict["baselineLag"] = core.baseline_lag(request)
        verdict["gateReview"] = core.check_gate_review(request)
        # 不解析符号链接，由 verify_evidence 直接拒绝。
        found, verdict["windows"] = verify_evidence(
            Path(args.evidence).absolute(), request, verdict["gateReview"], env, core.TRUSTED)
        problems.extend(found)
    except (core.AcceptanceError, rules.PlatformError) as exc:
        problems.append(str(exc))
    except Exception as exc:  # noqa: BLE001 - 任何意外都必须留下拒绝结论。
        problems.append(f"核验异常: {type(exc).__name__}: {exc}")
    verdict["scope"] = {
        "covers": "指定候选 SHA 在 Windows x64（win32-amd64）的 default/PR 七项目门禁",
        "notCovered": ["Linux", "macOS", "strict 门禁", "性能", "长稳", "合并后的提交"], "authorizesMerge": False,
    }
    verdict["problems"] = [core.clean(item) for item in problems]
    verdict["decision"] = REJECTED if problems else ACCEPTED
    core.write_json(Path(args.verdict), verdict)
    lines = [f"Cloud acceptance {SCOPE}: {verdict['decision']}"]
    lines += [f"{key}: {value}" for key, value in verdict.get("identity", {}).items()]
    lines.append(f"未覆盖: {'、'.join(verdict['scope']['notCovered'])}；不授权合并")
    if verdict.get("baselineLag", {}).get("commits"):
        lines.append(f"注意: {core.describe_lag(verdict['baselineLag'])}")
    lines += [f"- {item}" for item in verdict["problems"][:50]]
    print("\n".join(lines))
    core.append_github_file(
        "GITHUB_STEP_SUMMARY", "\n".join(["````text", *(line.replace("`", "'") for line in lines), "````"]))
    return 1 if problems else 0


def main(argv: list[str] | None = None) -> int:
    argv = list(sys.argv[1:] if argv is None else argv)
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=("preflight", *WORKER_COMMANDS, "verify"))
    command = parser.parse_args(argv[:1]).command
    with bound_workflow():
        if command == "verify":
            options = argparse.ArgumentParser()
            options.add_argument("--evidence", required=True)
            options.add_argument("--verdict", required=True)
            return command_verify(options.parse_args(argv[1:]))
        try:
            require_entry(dict(os.environ), command)
        except core.AcceptanceError as exc:
            print(f"云端验收拒绝: {core.clean(exc, 2000)}", file=sys.stderr)
            return 2
        code = core.main(argv)
        if command == "preflight" and code == 0:
            print("本入口仅启动并核验 windows 角色；上方其他平台角色与 artifact 名称不会使用，也不构成结论。")
        return code


if __name__ == "__main__":
    sys.exit(main())
