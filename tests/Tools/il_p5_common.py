"""IL P5 验收工具的公共部分：候选身份、共享锁、负载准入、带摘要的命令记录与 TRX 读取。

只使用标准库；不创建锁、不结束任何进程、不访问网络。协议见
changes/2026-12-23-IL强类型特化达到原生性能/acceptance.md。
"""
from __future__ import annotations

import contextlib
import fcntl
import hashlib
import json
import os
import platform
import re
import subprocess
import time
import xml.etree.ElementTree as ET
from collections import Counter
from collections.abc import Iterator, Mapping
from pathlib import Path

PROJECTS = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
TRX = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
SHA1 = re.compile(r"[0-9a-f]{40}")
# 与 P4 验收相同：全机进程 CPU 合计低于 125% 才开始一次测量，每 15 秒重查，最多 40 次。
MAX_BUSY_PERCENT = 125.0
ADMISSION_ATTEMPTS = 40
ADMISSION_INTERVAL = 15

PASS, FAIL, PENDING, NEEDS_DECISION, INVALID = "PASS", "FAIL", "PENDING", "NEEDS_DECISION", "INVALID"


class EvidenceError(Exception):
    """证据缺失、错配或无法解析；一律按不可用处理。"""


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    try:
        return sha256_bytes(path.read_bytes())
    except OSError as exc:
        raise EvidenceError(f"无法读取 {path}: {exc}") from exc


def _unique(pairs: list[tuple[str, object]]) -> dict:
    result = dict(pairs)
    if len(result) != len(pairs):
        raise EvidenceError("JSON 含重复键")
    return result


def parse_json(text: str | bytes, label: str) -> dict:
    try:
        value = json.loads(text, object_pairs_hook=_unique)
    except (ValueError, UnicodeDecodeError) as exc:
        raise EvidenceError(f"{label} 不是有效 JSON: {exc}") from exc
    if not isinstance(value, dict):
        raise EvidenceError(f"{label} 不是 JSON 对象")
    return value


def load_json(path: Path) -> dict:
    try:
        return parse_json(path.read_bytes(), path.name)
    except OSError as exc:
        raise EvidenceError(f"缺少 {path}") from exc


def write_json(path: Path, value: object) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def git(root: Path, *args: str) -> bytes:
    completed = subprocess.run(["git", "-C", str(root), *args], capture_output=True)
    if completed.returncode != 0:
        raise EvidenceError(f"git {' '.join(args)} 失败: {completed.stderr.decode('utf-8', 'replace').strip()}")
    return completed.stdout


def require_candidate(root: Path, sha: str, tree: str) -> None:
    """正式证据只接受已提交且干净的精确候选。"""
    if not SHA1.fullmatch(sha) or not SHA1.fullmatch(tree):
        raise EvidenceError("候选 SHA 与 tree 必须是 40 位十六进制")
    actual = git(root, "rev-parse", "HEAD").decode().strip(), git(root, "rev-parse", "HEAD^{tree}").decode().strip()
    if actual != (sha, tree):
        raise EvidenceError(f"候选身份不符：期望 {(sha, tree)}，实际 {actual}")
    if git(root, "status", "--porcelain", "--untracked-files=all"):
        raise EvidenceError("候选工作区不干净")


def tree_entries(repository: Path, commit: str) -> dict[str, tuple[str, str]]:
    """提交中的全部文件：路径 -> (模式, blob)。路径必须留在目录内，不接受子模块。"""
    entries: dict[str, tuple[str, str]] = {}
    for entry in git(repository, "ls-tree", "-r", "-z", "--full-tree", commit).split(b"\0"):
        if entry:
            meta, name = entry.split(b"\t", 1)
            mode, kind, blob = meta.decode().split()
            path = name.decode()
            if kind != "blob" or mode not in {"100644", "100755", "120000"} or not is_inside(path):
                raise EvidenceError(f"提交含不支持的条目: {mode} {path}")
            entries[path] = mode, blob
    return entries


def is_inside(relative: str) -> bool:
    parts = relative.split("/")
    return not relative.startswith("/") and not any(part in {"", ".", "..", ".git"} for part in parts)


def link_stays_inside(name: str, target: str) -> bool:
    resolved = os.path.normpath(os.path.join(os.path.dirname(name), target))
    return not os.path.isabs(target) and resolved != ".." and not resolved.startswith("../")


def source_mismatches(root: Path, repository: Path, commit: str, ignore_outputs: bool = True) -> list[str]:
    """逐文件比对导出目录与提交的 blob，包含符号链接的目标和可执行位；用于没有 .git 的 P0 目录。

    ignore_outputs 只在构建之后使用；构建之前任何 bin/obj 都算多出的文件。
    """
    expected, problems = tree_entries(repository, commit), []
    skipped = {"bin", "obj"} if ignore_outputs else set()
    actual: dict[str, Path] = {}
    for directory, names, files in os.walk(root):
        links = [name for name in names if (Path(directory) / name).is_symlink()]
        names[:] = [name for name in names if name not in skipped and name not in links]
        for name in [*files, *links]:
            path = Path(directory) / name
            actual[path.relative_to(root).as_posix()] = path
    problems += [f"缺少 {name}" for name in expected.keys() - actual.keys()]
    problems += [f"多出 {name}" for name in actual.keys() - expected.keys()]
    for name in expected.keys() & actual.keys():
        (mode, blob), path = expected[name], actual[name]
        if path.is_symlink() != (mode == "120000"):
            problems.append(f"类型不同 {name}")
            continue
        if mode == "120000":
            target = os.readlink(path)
            data = os.fsencode(target)
            if not link_stays_inside(name, target):
                problems.append(f"链接越界 {name}")
        else:
            data = path.read_bytes()
            if bool(path.stat().st_mode & 0o100) != (mode == "100755"):
                problems.append(f"可执行位不同 {name}")
        if hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest() != blob:
            problems.append(f"内容不同 {name}")
    return sorted(problems)


@contextlib.contextmanager
def shared_lock(path: Path) -> Iterator[None]:
    """非阻塞取得既有共享锁；锁文件不存在或被占用都直接失败，绝不新建。"""
    if not path.is_file():
        raise EvidenceError(f"共享锁不存在: {path}")
    with path.open("r+") as handle:
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError as exc:
            raise EvidenceError("BLOCKED_LOCK：共享锁被占用") from exc
        try:
            yield
        finally:
            fcntl.flock(handle, fcntl.LOCK_UN)


def busy_sample() -> dict:
    rows = subprocess.check_output(["ps", "-A", "-o", "pid,pcpu,comm"], text=True, errors="replace").splitlines()[1:]
    parsed = [(float(cells[1]), cells[2]) for cells in (row.split(None, 2) for row in rows) if len(cells) == 3]
    return {"time": time.time(), "loadavg": list(os.getloadavg()), "busyPercent": round(sum(cpu for cpu, _ in parsed), 1),
            "top": [[cpu, Path(name).name] for cpu, name in sorted(parsed, reverse=True)[:5]]}


def admit(sample=busy_sample, sleep=time.sleep) -> dict:
    """等到低负载再开始；始终达不到即失败，不降低门槛。"""
    for attempt in range(ADMISSION_ATTEMPTS):
        state = sample()
        if state["busyPercent"] < MAX_BUSY_PERCENT:
            return state | {"attempts": attempt + 1}
        sleep(ADMISSION_INTERVAL)
    raise EvidenceError("BLOCKED_LOAD：机器始终繁忙")


# 子进程只继承这些变量；其余一律不传，凭据和会影响编译、运行时或差分的外部设置都进不来。
INHERITED = ("PATH", "HOME", "USER", "LOGNAME", "SHELL", "TMPDIR", "LANG", "LC_ALL", "LC_CTYPE", "TZ", "DOTNET_ROOT",
             "NUGET_PACKAGES", "PYTHONNET_PYDLL", "RestoreConfigFile")
RECORDED = ("LANG", "LC_ALL", "LC_CTYPE", "TZ", "DOTNET_ROOT", "NUGET_PACKAGES", "PYTHONNET_PYDLL", "RestoreConfigFile")
CONTROLLED = ("DOTNET_", "COMPLUS_", "O8_", "OLD8", "CORECLR_", "MSBUILD", "VSTEST_")
FIXED = {"CI": "true", "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_CLI_UI_LANGUAGE": "en", "DOTNET_NOLOGO": "1",
         "GIT_TERMINAL_PROMPT": "0", "PYTHONDONTWRITEBYTECODE": "1"}
STEP_VARIABLES = {"O8_TEST_IL_DIFF", "O8_TEST_IL_DIFF_LINES", "O8_TEST_IL_DIFF_AUDIT"}


def child_environment(source: Mapping[str, str], extra: dict[str, str] | None = None) -> tuple[dict[str, str], dict]:
    """返回子进程环境与可留存的记录。被清除的变量只记名称，不记值。"""
    extra = extra or {}
    if unknown := extra.keys() - STEP_VARIABLES:
        raise EvidenceError(f"步骤环境变量不在白名单: {sorted(unknown)}")
    inherited = {name: source[name] for name in INHERITED if name in source}
    # 产品的 HintPath 直接拼接 $(NuGetPackageRoot)；没有末尾斜杠时必然指向错误路径。
    if "NUGET_PACKAGES" in inherited and not inherited["NUGET_PACKAGES"].endswith("/"):
        raise EvidenceError("NUGET_PACKAGES 必须不设置或以斜杠结尾")
    environment = inherited | FIXED | extra
    removed = sorted(name for name in source if name.upper().startswith(CONTROLLED) and source[name] != environment.get(name))
    recorded = {name: inherited[name] for name in RECORDED if name in inherited}
    return environment, {"set": dict(sorted((recorded | FIXED | extra).items())), "removed": removed,
                         "pathSha256": sha256_bytes(inherited.get("PATH", "").encode())}


def environment_problems(record: object, extra: dict[str, str]) -> list[str]:
    """核对记录中的变量恰好是固定值、白名单继承值和本步骤声明的值。"""
    if not isinstance(record, dict) or not isinstance(record.get("set"), dict) or not isinstance(record.get("removed"), list):
        return ["缺少环境变量记录"]
    actual, wanted = record["set"], FIXED | extra
    problems = [f"环境变量 {name}={actual.get(name)!r}，期望 {value!r}" for name, value in wanted.items() if actual.get(name) != value]
    problems += [f"环境变量不在白名单: {name}" for name in actual.keys() - wanted.keys() - set(RECORDED)]
    return problems


def host_identity() -> dict:
    """只记录硬件与系统；主机标识取摘要，不写出机器名。SDK 取决于构建目录，由 il_p5_config.toolchain 在该目录查询。"""
    def output(*command: str) -> str:
        try:
            return subprocess.check_output(command, text=True, stderr=subprocess.DEVNULL).strip()
        except (OSError, subprocess.CalledProcessError):
            return ""
    return {
        "hostDigest": sha256_bytes(platform.node().encode())[:16],
        "platform": f"{platform.system()}-{platform.machine()}", "release": platform.release(),
        "model": output("sysctl", "-n", "hw.model"), "cpus": os.cpu_count(),
    }


def run_logged(label: str, command: list[str], cwd: Path, out: Path, env: dict[str, str] | None = None, *,
               source: Mapping[str, str] | None = None, argv: list[str] | None = None) -> dict:
    """执行一条命令。日志首行为命令 JSON、末行为 exit=N，格式与 P4 证据一致；已有日志绝不覆盖。

    正式执行由 source 给出完整环境、由 argv 给出工具的绝对路径；command 保留逻辑命令，实际参数记入 executed。
    """
    out.mkdir(parents=True, exist_ok=True)
    log = out / f"{label}.log"
    environment, effective = child_environment(os.environ if source is None else source, env)
    argv = command if argv is None else argv
    start = time.time()
    with log.open("xb") as handle:
        handle.write((json.dumps(command, ensure_ascii=False) + "\n").encode())
        handle.flush()
        code = subprocess.call(argv, cwd=cwd, env=environment, stdin=subprocess.DEVNULL,
                               stdout=handle, stderr=subprocess.STDOUT)
        handle.write(f"\nexit={code}\n".encode())
    return {"label": label, "command": command, "executed": argv, "environment": env or {}, "effectiveEnvironment": effective,
            "cwd": str(cwd), "log": log.name, "sha256": sha256_file(log), "exitCode": code, "start": start, "end": time.time()}


def read_log(out: Path, step: dict) -> str:
    """读取日志并核对摘要、命令与退出码；三者任一不符即拒绝。"""
    path = out / Path(step["log"]).name
    if sha256_file(path) != step["sha256"]:
        raise EvidenceError(f"日志摘要不符: {step['label']}")
    text = path.read_text(encoding="utf-8", errors="replace")
    if json.loads(text.splitlines()[0]) != step["command"]:
        raise EvidenceError(f"日志命令不符: {step['label']}")
    if step["exitCode"] != 0 or not text.rstrip().endswith("exit=0"):
        raise EvidenceError(f"命令未成功: {step['label']} exit={step['exitCode']}")
    return text


def parse_trx(payload: bytes, label: str) -> list[dict]:
    if b"<!DOCTYPE" in payload or b"<!ENTITY" in payload:
        raise EvidenceError(f"TRX 含 DTD/实体: {label}")
    try:
        root = ET.fromstring(payload)
    except ET.ParseError as exc:
        raise EvidenceError(f"TRX 无法解析: {label}: {exc}") from exc
    rows = [{"name": row.get("testName") or "", "outcome": row.get("outcome") or "Unknown",
             "executionId": row.get("executionId") or ""} for row in root.iter(f"{TRX}UnitTestResult")]
    counters = root.find(f".//{TRX}Counters")
    if counters is None or not rows:
        raise EvidenceError(f"TRX 零发现或缺少 Counters: {label}")
    if counters.get("total") != str(len(rows)):
        raise EvidenceError(f"TRX 计数与数据行不一致: {label}")
    return rows


def read_trx(path: Path) -> list[dict]:
    try:
        return parse_trx(path.read_bytes(), str(path))
    except OSError as exc:
        raise EvidenceError(f"缺少 TRX: {path}") from exc


# 测试数量下限的唯一来源：由基线 artifact 生成的预期清单。摘要写死在这里，缩减或伪造任何一项都会不符。
EXPECTED_SHA256 = "41849490cf48136d627aefc44d093aa954ec62dc6e565447d55025b7a48fe5cc"
EXPECTED_ARTIFACT = "8c92d6230aacec642ac53cf9f953286a2f3824db80191d155ebc976e24b0db35"
EXPECTED_BASE = "6e1cd69250e64f50aeb82e53096ac2b70ef0cbc6"


def expected_problems(path: Path) -> list[str]:
    if (digest := sha256_file(path)) != EXPECTED_SHA256:
        return [f"预期清单不是固定的原始证据: {digest}"]
    value = load_json(path)
    actual = value.get("artifactSha256"), value.get("gitHead")
    return [] if actual == (EXPECTED_ARTIFACT, EXPECTED_BASE) else [f"预期清单的 artifact 或基线不符: {actual}"]


def load_expected(path: Path) -> dict:
    if problems := expected_problems(path):
        raise EvidenceError(problems[0])
    return load_json(path)


def method_counts(rows: list[dict]) -> dict[str, int]:
    return dict(sorted(Counter(row["name"].split("(", 1)[0] for row in rows).items()))


def check_run(run_dir: Path, sha: str, profile: str, gate: str, projects: list[str],
              expected: dict[str, dict[str, int]] | None = None) -> tuple[dict, dict[str, list[dict]], list[str]]:
    """核对 run_tests.py 的一次运行：身份、配置、项目、逐条终态；expected 中的每个测试方法不得减少。"""
    plan, summary, problems = load_json(run_dir / "run-plan.json"), load_json(run_dir / "summary.json"), []
    wanted = {"gitHead": sha, "gitStatus": [], "profile": profile, "gate": gate, "configuration": "Release",
              "projects": projects, "runsettings": f"tests/RunSettings/{profile}.runsettings"}
    problems += [f"run-plan {key}={plan.get(key)!r}，期望 {value!r}" for key, value in wanted.items() if plan.get(key) != value]
    if summary.get("runId") != plan.get("runId") or not plan.get("runId"):
        problems.append("summary 与 run-plan 的 runId 不一致")
    for key in ("failures", "knownFailures", "knownDefectRecovered", "skippedFailures", "infrastructureErrors", "emptyProjects"):
        if summary.get(key) != []:
            problems.append(f"summary.{key} 非空或缺失: {str(summary.get(key))[:200]}")
    tests: dict[str, list[dict]] = {}
    seen: set[str] = set()
    for project in projects:
        try:
            rows = tests[project] = read_trx(run_dir / project / "results.trx")
        except EvidenceError as exc:
            problems.append(str(exc))
            continue
        problems += [f"{project}: {row['outcome']} {row['name'][:120]}" for row in rows if row["outcome"] != "Passed"]
        ids = [row["executionId"] for row in rows]
        if "" in ids or len(set(ids)) != len(ids) or seen & set(ids):
            problems.append(f"{project}: executionId 缺失或重复")
        seen |= set(ids)
        actual = method_counts(rows)
        problems += [f"{project}: 测试减少 {name} {count} -> {actual.get(name, 0)}"
                     for name, count in (expected or {}).get(project, {}).items() if actual.get(name, 0) < count]
    return plan, tests, problems
