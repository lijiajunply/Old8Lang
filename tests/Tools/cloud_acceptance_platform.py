"""云端验收的档位、固定三方平台映射与平台档公共规则。"""
from __future__ import annotations

import re
from pathlib import Path

PLATFORM_PROFILES = frozenset({"default", "platform", "platform-strict", "full"})
STRICT_PROFILES = frozenset({"strict", "platform-strict", "full"})

ROLE_ORDER = ("linux", "windows", "macos")
ROLE_SPECS = {
    "linux": {"runner_os": "Linux", "runner_arch": "X64", "platform": "linux-x86_64"},
    "windows": {"runner_os": "Windows", "runner_arch": "X64", "platform": "win32-amd64"},
    "macos": {"runner_os": "macOS", "runner_arch": None,
              "platform_by_arch": {"ARM64": "darwin-arm64", "X64": "darwin-x86_64"}},
}
ENV_FIELDS = (
    "RESULT", "ATTEMPT", "RUNNER_OS", "RUNNER_ARCH", "PLATFORM", "PYTHON_RUNTIME",
    "MANIFEST_SHA256", "ARTIFACT_ID", "ARTIFACT_NAME", "ARTIFACT_DIGEST",
)
SHA_RE = re.compile(r"[0-9a-f]{40}")
DIGEST_RE = re.compile(r"[0-9a-f]{64}")


class PlatformError(Exception):
    """平台角色、runner 或上游绑定不满足固定映射。"""


def profile_roles(profile: str) -> tuple[str, ...]:
    return ("linux",) if profile == "default" else ROLE_ORDER


def role_spec(role: str) -> dict:
    if role not in ROLE_SPECS:
        raise PlatformError(f"未知的平台 worker 角色: {role!r}")
    return ROLE_SPECS[role]


def resolve_worker_platform(role: str, runner_os: str, runner_arch: str) -> str:
    """由固定角色与实际 GitHub runner OS/arch 共同决定平台标识。"""
    spec = role_spec(role)
    if runner_os != spec["runner_os"]:
        raise PlatformError(f"{role} 必须运行在 {spec['runner_os']} runner，实际 {runner_os!r}")
    arch = spec["runner_arch"]
    if arch is not None:
        if runner_arch != arch:
            raise PlatformError(f"{role} 必须运行在 {runner_os} {arch} runner，实际 {runner_arch!r}")
        return spec["platform"]
    mapping = spec["platform_by_arch"]
    if runner_arch not in mapping:
        raise PlatformError(f"{role} 的 runner 架构必须是 {'/'.join(mapping)}，实际 {runner_arch!r}")
    return mapping[runner_arch]


def artifact_name(profile: str, candidate: str, run_id: str, attempt: str, role: str | None = None) -> str:
    if profile == "strict":
        return f"cloud-acceptance-strict-linux-x64-{candidate}-{run_id}-{attempt}"
    if profile in PLATFORM_PROFILES and role in ROLE_ORDER:
        return f"cloud-acceptance-{profile}-{role}-{candidate}-{run_id}-{attempt}"
    raise PlatformError(f"无法生成 artifact 名称: {profile}/{role}")


def test_run_id(profile: str, run_id: str, attempt: str, platform: str) -> str:
    if profile == "strict":
        return f"cloud-{run_id}-{attempt}-strict-linux-x64"
    if profile in PLATFORM_PROFILES:
        return f"cloud-{run_id}-{attempt}-{profile}-{platform}"
    if profile in {"performance", "soak"}:
        return f"cloud-{run_id}-{attempt}-{profile}-linux-x64"
    raise PlatformError(f"未知档位: {profile}")


def platform_env_key(role: str, field: str) -> str:
    role_spec(role)
    if field not in ENV_FIELDS:
        raise PlatformError(f"未知上游字段: {field}")
    return f"O8_PLATFORM_{role.upper()}_{field}"


def platform_env(env: dict[str, str], role: str, field: str) -> str:
    return env.get(platform_env_key(role, field), "")


def platform_plan_steps(candidate: Path, test_run_id_value: str, gate: str = "pr") -> list[tuple[str, list[str]]]:
    tools = "tests/Tools"
    steps = [("layout", [f"{tools}/check_layout.py"]), ("gate-self-test", [f"{tools}/run_tests.py", "--self-test"])]
    if (candidate / tools / "coverage_history.py").is_file():
        steps.append(("coverage-history", [f"{tools}/coverage_history.py"]))
    steps.append(("platform-gate", [f"{tools}/run_tests.py", "--profile", "default", "--configuration", "Release",
                                   "--gate", gate, "--run-id", test_run_id_value]))
    return steps


def platform_environment_available(tag: str, platform_id: str, python_runtime: bool) -> bool | None:
    """与原 conformance_report.environment_available 相同的控管规则，按 worker 记录判定。"""
    if tag == "python_runtime":
        return python_runtime
    if tag in {"temp_filesystem", "loopback_network", "sqlite_memory", "js_runtime", "env_var",
               "interactive_console", "os_shell"}:
        return True
    if tag == "native_c_abi":
        return platform_id in {"linux-x86_64", "win32-amd64", "darwin-arm64", "darwin-x86_64"}
    return None


def check_upstream_platform(env: dict[str, str]) -> list[str]:
    """校验三个平台 worker 的 job 结论、attempt、runner 记录、artifact 与清单摘要。"""
    problems: list[str] = []
    if env.get("O8_VALIDATE_RESULT") != "success":
        problems.append(f"上游 validate 结论为 {env.get('O8_VALIDATE_RESULT') or '缺失'}，不是 success")
    attempt = env.get("GITHUB_RUN_ATTEMPT", "")
    if not re.fullmatch(r"[1-9][0-9]{0,5}", attempt):
        problems.append(f"当前 run attempt 无效: {attempt or '缺失'}")
    if env.get("O8_VALIDATE_ATTEMPT") != attempt:
        problems.append(
            f"validate 属于 attempt {env.get('O8_VALIDATE_ATTEMPT') or '缺失'}，当前为 {attempt or '缺失'}；请重跑全部 job")
    seen: dict[str, dict[str, str]] = {"ARTIFACT_ID": {}, "ARTIFACT_DIGEST": {}, "MANIFEST_SHA256": {}}
    for role in profile_roles(env.get("O8_PROFILE", "platform")):
        result = platform_env(env, role, "RESULT")
        if result != "success":
            problems.append(f"上游 platform-{role} 结论为 {result or '缺失'}，不是 success")
        worker_attempt = platform_env(env, role, "ATTEMPT")
        if not worker_attempt or worker_attempt != attempt:
            problems.append(
                f"platform-{role} 属于 attempt {worker_attempt or '缺失'}，当前为 {attempt or '缺失'}；请重跑全部 job")
        for field in ("RUNNER_OS", "RUNNER_ARCH", "PLATFORM"):
            if not platform_env(env, role, field):
                problems.append(f"platform-{role} 缺少 runner 记录 {field}")
        if platform_env(env, role, "PYTHON_RUNTIME") not in {"0", "1"}:
            problems.append(f"platform-{role} 缺少 python_runtime 探测记录")
        artifact_id = platform_env(env, role, "ARTIFACT_ID")
        if not re.fullmatch(r"[1-9][0-9]*", artifact_id):
            problems.append(f"platform-{role} 缺少上游 artifact ID")
        else:
            owner = seen["ARTIFACT_ID"].setdefault(artifact_id, role)
            if owner != role:
                problems.append(f"platform-{role} 与 platform-{owner} 复用 artifact ID {artifact_id}")
        digest = platform_env(env, role, "ARTIFACT_DIGEST")
        if not re.fullmatch(r"(?:sha256:)?[0-9a-f]{64}", digest):
            problems.append(f"platform-{role} 缺少上游 artifact 摘要")
        else:
            owner = seen["ARTIFACT_DIGEST"].setdefault(digest, role)
            if owner != role:
                problems.append(f"platform-{role} 与 platform-{owner} 复用 artifact 摘要")
        manifest = platform_env(env, role, "MANIFEST_SHA256")
        if not re.fullmatch(r"[0-9a-f]{64}", manifest):
            problems.append(f"platform-{role} 缺少证据清单 SHA-256")
        else:
            owner = seen["MANIFEST_SHA256"].setdefault(manifest, role)
            if owner != role:
                problems.append(f"platform-{role} 与 platform-{owner} 复用证据清单 SHA-256")
        if not platform_env(env, role, "ARTIFACT_NAME"):
            problems.append(f"platform-{role} 缺少 artifact 名称")
    return problems
