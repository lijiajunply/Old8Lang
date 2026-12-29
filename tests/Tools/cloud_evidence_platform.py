"""三平台 default/PR 证据的独立核验：只在受信任检出中读取数据与 git 对象，不执行候选代码。

严格档仍走 cloud_evidence.verify_evidence；本模块仅服务 platform 档：
- 普通档只接受真实精确登记的 KnownFailure / AwaitingBaseline / Undecided / 受控环境延期；
- 拒绝新增、变化、已恢复、伪造、遗漏、跳过、TRX 或报告不一致；
- 不读取 verify runner 本机环境推断 Windows/macOS 可用性，环境延期只看 trusted worker 输出与记录。
"""
from __future__ import annotations

import os
import re
import subprocess
import sys
import tempfile
from collections import Counter
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path, PurePosixPath

TOOLS = Path(__file__).resolve().parent
if str(TOOLS) not in sys.path:
    sys.path.append(str(TOOLS))

import conformance_report  # noqa: E402
import coverage_history  # noqa: E402
import scenario_coverage  # noqa: E402
import cloud_acceptance_platform as rules  # noqa: E402
import cloud_evidence as base  # noqa: E402

PROJECTS = base.PROJECTS
check_upstream_platform = rules.check_upstream_platform
REQUIRED_MODES = base.REQUIRED_MODES
REPORT_FILES = base.REPORT_FILES
CONTRACT_STAGES = ["Compile", "Execute", "Parse"]
TRX = base.TRX
CLOCK_SLACK = base.CLOCK_SLACK
DEFECT_ID_RE = re.compile(r"[A-Z]+-\d+")
DEFAULT_RUNSETTINGS_POSIX = "tests/RunSettings/default.runsettings"
DEFAULT_RUNSETTINGS_WINDOWS = r"tests\RunSettings\default.runsettings"
WINDOWS_REQUIRED_CHILD = ("SystemRoot", "ComSpec", "TEMP", "TMP", "USERPROFILE", "PYTHONUTF8")
ALWAYS_DEPENDENCIES = {
    "temp_filesystem", "loopback_network", "sqlite_memory", "js_runtime", "env_var",
    "interactive_console", "os_shell",
}


def _git_bytes_no_replace(repo: Path, *args: str) -> bytes:
    env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
    try:
        result = subprocess.run(
            ["git", "--no-replace-objects", "--no-optional-locks", "-C", str(repo), *args],
            capture_output=True, env=env, timeout=120,
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise base.EvidenceError(f"无法运行 git {args[0]}: {exc}") from exc
    if result.returncode != 0:
        raise base.EvidenceError(
            f"git {args[0]} 失败: {result.stderr.decode('utf-8', 'replace').strip()[:200]}")
    return result.stdout


def candidate_entries(trusted: Path, commit: str, directory: str) -> list[tuple[str, str, str]]:
    raw = _git_bytes_no_replace(trusted, "ls-tree", "-r", "-z", "--full-tree", commit, "--", directory)
    entries = []
    for record in raw.split(b"\0"):
        if not record:
            continue
        meta, separator, name = record.partition(b"\t")
        if separator != b"\t":
            raise base.EvidenceError(f"候选目录树格式无效: {directory}")
        parts = meta.decode("ascii", "replace").split(" ")
        if len(parts) != 3 or not rules.SHA_RE.fullmatch(parts[2]):
            raise base.EvidenceError(f"候选目录树条目不完整: {directory}")
        entries.append((parts[0], parts[1], name.decode("utf-8", "surrogateescape")))
    return entries


def safe_candidate_blob(trusted: Path, commit: str, path: str) -> bytes:
    raw = _git_bytes_no_replace(trusted, "ls-tree", "-z", "--full-tree", commit, "--", path)
    records = [record for record in raw.split(b"\0") if record]
    if len(records) != 1:
        raise base.EvidenceError(f"候选缺少或歧义的文件: {path}")
    meta, separator, name = records[0].partition(b"\t")
    if separator != b"\t" or name.decode("utf-8", "surrogateescape") != path:
        raise base.EvidenceError(f"候选文件路径不符: {path}")
    fields = meta.decode("ascii", "replace").split(" ")
    if len(fields) != 3:
        raise base.EvidenceError(f"候选文件条目无效: {path}")
    mode, kind, oid = fields
    if mode not in {"100644", "100755"} or kind != "blob" or not rules.SHA_RE.fullmatch(oid):
        raise base.EvidenceError(f"候选文件类型不安全（拒绝符号链接/子模块/目录）: {path} ({mode} {kind})")
    return _git_bytes_no_replace(trusted, "cat-file", "blob", oid)


def load_candidate_ebnf_rules(trusted: Path, commit: str) -> set[str]:
    payload = safe_candidate_blob(trusted, commit, "Docs/Old8Lang.ebnf")
    try:
        text = payload.decode("utf-8")
    except UnicodeDecodeError as exc:
        raise base.EvidenceError(f"候选 Docs/Old8Lang.ebnf 编码无效: {exc}") from exc
    return scenario_coverage.ebnf_rules(text)


def verify_fixed_commit_ancestry(trusted: Path, baseline: str, candidate: str) -> None:
    for label, commit in (("baseline", baseline), ("candidate", candidate)):
        if not isinstance(commit, str) or not rules.SHA_RE.fullmatch(commit):
            raise base.EvidenceError(f"{label} 不是固定 40 位提交 SHA: {commit!r}")
    shallow = _git_bytes_no_replace(
        trusted, "rev-parse", "--is-shallow-repository").decode("utf-8", "replace").strip()
    if shallow != "false":
        raise base.EvidenceError("受信任仓库为浅克隆，无法核对覆盖历史")
    for label, commit in (("baseline", baseline), ("candidate", candidate), ("anchor", coverage_history.ANCHOR)):
        try:
            _git_bytes_no_replace(trusted, "cat-file", "-e", f"{commit}^{{commit}}")
        except base.EvidenceError as exc:
            raise base.EvidenceError(f"受信任仓库缺少 {label} 提交 {commit[:9]}") from exc
    try:
        _git_bytes_no_replace(trusted, "merge-base", "--is-ancestor", coverage_history.ANCHOR, baseline)
    except base.EvidenceError as exc:
        raise base.EvidenceError(
            f"baseline {baseline[:9]} 不包含固定锚点 {coverage_history.ANCHOR[:9]}") from exc
    try:
        _git_bytes_no_replace(trusted, "merge-base", "--is-ancestor", baseline, candidate)
    except base.EvidenceError as exc:
        raise base.EvidenceError(
            f"baseline {baseline[:9]} 不是 candidate {candidate[:9]} 的祖先") from exc


def parse_json_blob(trusted: Path, commit: str, path: str) -> tuple[dict, bytes]:
    payload = safe_candidate_blob(trusted, commit, path)
    try:
        return base.parse_json(payload), payload
    except Exception as exc:  # noqa: BLE001 - 候选内容不可信，任何解析失败都拒绝。
        raise base.EvidenceError(f"候选 JSON 无效 {path}: {exc}") from exc


def candidate_catalog_files(trusted: Path, commit: str) -> dict[str, bytes]:
    files = {}
    for mode, kind, name in candidate_entries(trusted, commit, "tests/Catalog"):
        if not name.endswith(".json") or name.count("/") != 2:
            continue
        if mode not in {"100644", "100755"} or kind != "blob":
            raise base.EvidenceError(f"候选 Catalog 含非常规文件: {name} ({mode} {kind})")
        files[name] = safe_candidate_blob(trusted, commit, name)
    return files


def catalog_version_all(files: dict[str, bytes]) -> str:
    payload = b"".join(data for _, data in sorted(files.items()))
    return __import__("hashlib").sha256(payload).hexdigest()[:16]


def catalog_version_conformance(trusted: Path, commit: str) -> str:
    import hashlib

    digest = hashlib.sha256()
    for name in ("syntax-catalog.json", "api-catalog.json"):
        path = f"tests/Catalog/{name}"
        try:
            payload = safe_candidate_blob(trusted, commit, path)
        except base.EvidenceError:
            continue
        digest.update(name.encode("utf-8"))
        digest.update(payload)
    return digest.hexdigest()[:16]


def load_known_defects(trusted: Path, commit: str) -> tuple[dict, bytes]:
    document, payload = parse_json_blob(trusted, commit, "tests/Catalog/known-defects.json")
    entries = document.get("entries", [])
    conformance = document.get("conformanceEntries", [])
    skipped = document.get("skippedEntries", [])
    if not isinstance(entries, list) or not isinstance(conformance, list) or not isinstance(skipped, list):
        raise base.EvidenceError("known-defects.json 集合字段必须是数组")
    for index, entry in enumerate(entries):
        label = f"known-defects.entries[{index}]"
        if not isinstance(entry, dict) or not isinstance(entry.get("defectId"), str) or not entry["defectId"]:
            raise base.EvidenceError(f"{label} 缺少 defectId")
        if not isinstance(entry.get("testId"), str) or not entry["testId"]:
            raise base.EvidenceError(f"{label} 缺少 testId")
        platforms = entry.get("platforms")
        if platforms is not None and (not isinstance(platforms, list)
                                      or not platforms or not all(isinstance(item, str) and item for item in platforms)):
            raise base.EvidenceError(f"{label} platforms 格式无效")
        if entry.get("assertionId") not in (None, "", "test"):
            raise base.EvidenceError(f"{label} assertionId 不是支持值: {entry.get('assertionId')!r}")
        pattern = entry.get("failurePattern")
        if pattern is not None:
            if not isinstance(pattern, str):
                raise base.EvidenceError(f"{label} failurePattern 不是字符串")
            try:
                re.compile(pattern)
            except re.error as exc:
                raise base.EvidenceError(f"{label} failurePattern 无效: {exc}") from exc
    for index, entry in enumerate(conformance):
        label = f"known-defects.conformanceEntries[{index}]"
        if not isinstance(entry, dict):
            raise base.EvidenceError(f"{label} 不是对象")
        for field in ("defectId", "caseId", "mode", "stage"):
            if not isinstance(entry.get(field), str) or not entry[field]:
                raise base.EvidenceError(f"{label} 缺少 {field}")
        reasons = entry.get("failureContains")
        if (not isinstance(reasons, list) or not reasons
                or not all(isinstance(item, str) and item for item in reasons)):
            raise base.EvidenceError(f"{label} failureContains 格式无效")
    for index, entry in enumerate(skipped):
        if not isinstance(entry, dict):
            raise base.EvidenceError(f"known-defects.skippedEntries[{index}] 不是对象")
    return document, payload


def load_catalogs(trusted: Path, commit: str) -> tuple[dict, dict, set[str], dict]:
    syntax, _ = parse_json_blob(trusted, commit, "tests/Catalog/syntax-catalog.json")
    api, _ = parse_json_blob(trusted, commit, "tests/Catalog/api-catalog.json")
    for label, catalog in (("syntax-catalog.json", syntax), ("api-catalog.json", api)):
        entries = catalog.get("entries")
        if not isinstance(entries, list):
            raise base.EvidenceError(f"{label} entries 不是数组")
        for entry in entries:
            if not isinstance(entry, dict) or not isinstance(entry.get("id"), str) or not entry["id"]:
                raise base.EvidenceError(f"{label} 存在无效条目")
            dimensions = entry.get("applicableDimensions")
            if not isinstance(dimensions, list) or not all(isinstance(item, str) and item for item in dimensions):
                raise base.EvidenceError(f"{label} {entry['id']} applicableDimensions 无效")
            excluded = entry.get("excludedDimensions", {})
            if (not isinstance(excluded, dict)
                    or not all(isinstance(key, str) and isinstance(value, str) for key, value in excluded.items())):
                raise base.EvidenceError(f"{label} {entry['id']} excludedDimensions 无效")
    gaps_document, _ = parse_json_blob(trusted, commit, "tests/Catalog/coverage-gaps.json")
    gaps = gaps_document.get("gaps")
    if not isinstance(gaps, list) or not all(isinstance(item, str) for item in gaps):
        raise base.EvidenceError("coverage-gaps.json gaps 必须是字符串数组")
    if len(gaps) != len(set(gaps)):
        raise base.EvidenceError("coverage-gaps.json gaps 含重复条目")
    ledger_document, _ = parse_json_blob(trusted, commit, "tests/Catalog/scenario-dimensions.json")
    for key in ("registered", "supplementary", "retired"):
        mapping = ledger_document.get(key)
        if not isinstance(mapping, dict):
            raise base.EvidenceError(f"scenario-dimensions.json 缺少对象字段 {key}")
        for entry_id, value in mapping.items():
            if not isinstance(entry_id, str) or not entry_id:
                raise base.EvidenceError(f"scenario-dimensions.json {key} 含无效入口")
            if key == "retired":
                problem = scenario_coverage.retirement_problem(value)
                if problem is not None:
                    raise base.EvidenceError(f"scenario-dimensions.json retired[{entry_id}] 无效: {problem}")
                continue
            if (not isinstance(value, list)
                    or not all(isinstance(item, str) and item for item in value)):
                raise base.EvidenceError(f"scenario-dimensions.json {key}[{entry_id}] 必须是字符串数组")
            if len(value) != len(set(value)):
                raise base.EvidenceError(f"scenario-dimensions.json {key}[{entry_id}] 含重复维度")
    return syntax, api, set(gaps), ledger_document


def candidate_source_case_ids(trusted: Path, commit: str) -> set[str]:
    result: set[str] = set()
    for mode, kind, name in candidate_entries(trusted, commit, "tests/Old8Lang.Tests.Conformance"):
        if not name.endswith(".cs"):
            continue
        if mode not in {"100644", "100755"} or kind != "blob":
            raise base.EvidenceError(f"候选 Conformance 源文件类型不安全: {name} ({mode} {kind})")
        source = safe_candidate_blob(trusted, commit, name).decode("utf-8", "ignore")
        result.update(re.findall(r'CaseId\s*=\s*"([^"]+)"', source))
    return result


def candidate_architecture_required(trusted: Path, commit: str) -> set[str]:
    required: set[str] = set()
    for mode, kind, name in candidate_entries(trusted, commit, "tests/Old8Lang.Tests.Integration/Architecture"):
        if not name.endswith(".cs"):
            continue
        if mode not in {"100644", "100755"} or kind != "blob":
            raise base.EvidenceError(f"候选 Architecture 源文件类型不安全: {name} ({mode} {kind})")
        source = safe_candidate_blob(trusted, commit, name).decode("utf-8", "ignore")
        if re.search(r"\[(?:Fact|Theory)\b", source):
            required.add("Old8Lang.Tests.Integration.Architecture." + PurePosixPath(name).name.split(".")[0])
    return required


def defect_key(test_name: str) -> str:
    return test_name.split("(", 1)[0]


def _runtime_defect_entry_matches(row: dict, entry: dict, platform_id: str) -> bool:
    key = defect_key(row["testName"])
    if entry.get("testId") not in {row["testName"], key}:
        return False
    platforms = entry.get("platforms")
    if platforms and platform_id not in platforms:
        return False
    if entry.get("assertionId") not in (None, "", "test"):
        return False
    pattern = entry.get("failurePattern")
    if pattern and not re.search(pattern, row.get("message", "")):
        return False
    return True


def runtime_defect_matches(row: dict, entries: list[dict], platform_id: str) -> list[dict]:
    return [entry for entry in entries if _runtime_defect_entry_matches(row, entry, platform_id)]


@dataclass
class SharedCandidateData:
    loaded: bool = False
    error: str = ""
    catalog_files: dict[str, bytes] = field(default_factory=dict)
    syntax_catalog: dict = field(default_factory=lambda: {"entries": []})
    api_catalog: dict = field(default_factory=lambda: {"entries": []})
    gap_baseline: set[str] = field(default_factory=set)
    dimension_ledger: dict = field(default_factory=dict)
    ebnf_rules: set[str] = field(default_factory=set)
    history_states: list = field(default_factory=list)
    known_document: dict = field(default_factory=lambda: {"entries": [], "conformanceEntries": [], "skippedEntries": []})
    known_bytes: bytes = b""
    entries: list[dict] = field(default_factory=list)
    conformance_entries: list[dict] = field(default_factory=list)
    catalog_entry_ids: set[str] = field(default_factory=set)
    source_case_ids: set[str] = field(default_factory=set)
    architecture_required: set[str] = field(default_factory=set)
    all_catalog_version: str = ""
    contract_catalog_version: str = ""


def load_shared_candidate_data(trusted: Path, baseline: str, candidate: str) -> SharedCandidateData:
    data = SharedCandidateData()
    try:
        verify_fixed_commit_ancestry(trusted, baseline, candidate)
        # 基线与候选的 4 份 Catalog 均按安全普通 blob 固定读取，拒绝符号链接/子模块或畸形 JSON。
        load_catalogs(trusted, baseline)
        data.catalog_files = candidate_catalog_files(trusted, candidate)
        (data.syntax_catalog, data.api_catalog,
         data.gap_baseline, data.dimension_ledger) = load_catalogs(trusted, candidate)
        data.ebnf_rules = load_candidate_ebnf_rules(trusted, candidate)
        try:
            data.history_states = coverage_history.load_history(trusted, head=candidate)
        except coverage_history.HistoryError as exc:
            raise base.EvidenceError(f"覆盖历史不可用: {exc}") from exc
        data.known_document, data.known_bytes = load_known_defects(trusted, candidate)
        data.entries = data.known_document.get("entries", [])
        data.conformance_entries = data.known_document.get("conformanceEntries", [])
        data.catalog_entry_ids = {
            entry["id"] for catalog in (data.syntax_catalog, data.api_catalog)
            for entry in catalog.get("entries", [])
        }
        data.source_case_ids = candidate_source_case_ids(trusted, candidate)
        data.architecture_required = candidate_architecture_required(trusted, candidate)
        data.all_catalog_version = catalog_version_all(data.catalog_files)
        data.contract_catalog_version = catalog_version_conformance(trusted, candidate)
        data.loaded = True
    except base.EvidenceError as exc:
        data.error = str(exc)
    return data


class PlatformVerifier(base.Verifier):
    def __init__(self, evidence: Path, request, review: dict, manifest_sha256: str, trusted: Path,
                 *, env: dict[str, str], role: str, python_runtime_available: bool,
                 shared_data: SharedCandidateData | None = None):
        super().__init__(evidence, request, review, manifest_sha256, trusted)
        self.strict = request.profile in rules.STRICT_PROFILES
        self.gate = "strict" if self.strict else "pr"
        self.env = env
        self.role = role
        self.python_runtime_available = python_runtime_available
        self.shared_data = shared_data
        self.candidate_loaded = False
        self.candidate_error = ""
        self.catalog_files: dict[str, bytes] = {}
        self.syntax_catalog: dict = {"entries": []}
        self.api_catalog: dict = {"entries": []}
        self.gap_baseline: set[str] = set()
        self.dimension_ledger: dict = {}
        self.ebnf_rules: set[str] = set()
        self.history_states: list = []
        self.known_document: dict = {"entries": [], "conformanceEntries": [], "skippedEntries": []}
        self.known_bytes = b""
        self.entries: list[dict] = []
        self.conformance_entries: list[dict] = []
        self.catalog_entry_ids: set[str] = set()
        self.source_case_ids: set[str] = set()
        self.architecture_required: set[str] = set()
        self.all_catalog_version = ""
        self.contract_catalog_version = ""
        self.plan: dict = {}
        self.deferred: set[str] = set()
        self.environment_report: dict = {}
        self.inventory: dict = {}
        self.inventory_cases: dict[str, dict] = {}
        self.evidence_rows: list[dict] = []
        self.contract_stats: dict = {}
        self.trx_counts: dict[str, dict] = {}
        self.known_failures: list[str] = []

    def load_candidate_data(self) -> None:
        data = self.shared_data
        if data is None:
            data = load_shared_candidate_data(self.trusted, self.request.baseline, self.request.candidate)
        if not data.loaded:
            self.candidate_error = data.error
            self.problems.append(f"候选可信数据: {data.error}")
            return
        self.catalog_files = data.catalog_files
        self.syntax_catalog = data.syntax_catalog
        self.api_catalog = data.api_catalog
        self.gap_baseline = data.gap_baseline
        self.dimension_ledger = data.dimension_ledger
        self.ebnf_rules = data.ebnf_rules
        self.history_states = data.history_states
        self.known_document = data.known_document
        self.known_bytes = data.known_bytes
        self.entries = data.entries
        self.conformance_entries = data.conformance_entries
        self.catalog_entry_ids = data.catalog_entry_ids
        self.source_case_ids = data.source_case_ids
        self.architecture_required = data.architecture_required
        self.all_catalog_version = data.all_catalog_version
        self.contract_catalog_version = data.contract_catalog_version
        self.candidate_loaded = True

    def run(self) -> tuple[list[str], dict]:
        self.load_candidate_data()
        sections = [("证据清单", self.check_manifest), ("运行身份", self.check_context),
                    ("执行记录", self.check_execution), ("运行计划", self.check_plan),
                    ("测试结果", self.check_results), ("三端契约", self.check_contract),
                    ("契约报告", self.check_report), ("结果对账", self.check_reconcile)]
        for title, section in sections:
            try:
                section()
            except base.EvidenceError as exc:
                self.problems.append(f"{title}: {exc}")
            except Exception as exc:  # noqa: BLE001 - 证据不可信，任何解析异常都只能拒绝。
                self.problems.append(f"{title}: 证据格式无效（{type(exc).__name__}: {exc}）")
        return self.problems, self.facts

    def check_context(self) -> None:
        context = self.load("context.json")
        expected = self.request.identity()
        self.match("身份字段集合", sorted(context["identity"]), sorted(expected))
        for key, value in expected.items():
            self.match(f"身份 {key}", context["identity"].get(key), value)
        self.match("门禁审核记录", context["gateReview"], self.review)
        environment = context["environment"]
        for key, value in (("runnerOs", self.request.runner_os), ("runnerArch", self.request.runner_arch),
                           ("runnerEnvironment", "github-hosted"), ("platformId", self.request.platform)):
            self.match(f"环境 {key}", environment.get(key), value)
        for key in ("imageOs", "imageVersion", "python", "dotnet", "git", "kernel", "machine"):
            self.expect(environment.get(key) not in (None, "", "unavailable"), f"环境缺少 {key}")
        self.match("环境探测", context.get("environmentProbe"),
                   {"python_runtime": self.python_runtime_available})
        child = context.get("childEnvironment")
        if not isinstance(child, list) or not all(isinstance(item, str) for item in child):
            raise base.EvidenceError("childEnvironment 格式无效")
        for name in child:
            if (name.upper().startswith(("GITHUB_", "ACTIONS_"))
                    or re.search(r"TOKEN|SECRET|PASSWORD|CREDENTIAL|API_?KEY", name, re.I)):
                self.problems.append(f"子进程环境泄漏受限通道: {name}")
        if self.role == "windows":
            lowered = {name.lower() for name in child}
            for name in WINDOWS_REQUIRED_CHILD:
                self.expect(name.lower() in lowered, f"Windows 子进程环境缺少 {name}")
        self.facts["environment"] = environment
        self.facts["environmentProbe"] = context.get("environmentProbe")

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
            "platform-gate": ["python", runner, "--profile", "default", "--configuration", "Release",
                              "--gate", self.gate, "--run-id", self.request.test_run_id],
        }
        required = ["layout", "gate-self-test", "platform-gate"]
        history_tool = "tests/Tools/coverage_history.py"
        in_candidate = any(
            name == history_tool
            for _, _, name in candidate_entries(self.trusted, self.request.candidate, history_tool)
        )
        in_baseline = any(
            name == history_tool
            for _, _, name in candidate_entries(self.trusted, self.request.baseline, history_tool)
        )
        if in_baseline and not in_candidate:
            self.problems.append("候选移除了基线已有的覆盖历史门禁")
        if in_candidate:
            commands["coverage-history"] = ["python", history_tool]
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
            started = datetime.fromisoformat(step["startedAt"])
            finished = datetime.fromisoformat(step["finishedAt"])
            self.expect(started <= finished and (previous is None or previous <= started), f"{name} 时间顺序无效")
            previous = finished
            if name == "platform-gate":
                self.window = (started - CLOCK_SLACK, finished + CLOCK_SLACK)
        self.facts["commands"] = [
            {key: step[key] for key in ("name", "command", "exitCode")} for step in steps]

    def check_plan(self) -> None:
        plan = self.load("run/run-plan.json")
        for key, value in {
            "runId": self.request.test_run_id, "projectId": "All", "profile": "default", "gate": self.gate,
            "configuration": "Release", "platform": self.request.platform, "projects": PROJECTS,
            "environment": [],
            "gitHead": self.request.candidate, "gitStatus": [], "catalogVersion": self.all_catalog_version,
        }.items():
            self.match(f"计划 {key}", plan.get(key), value)
        runsettings = plan.get("runsettings")
        if self.role == "windows":
            allowed = (DEFAULT_RUNSETTINGS_POSIX, DEFAULT_RUNSETTINGS_WINDOWS)
            self.expect(
                type(runsettings) is str and runsettings in allowed,
                f"计划 runsettings 不符：期望 {DEFAULT_RUNSETTINGS_POSIX!r} 或 {DEFAULT_RUNSETTINGS_WINDOWS!r}，"
                f"实际 {runsettings!r}",
            )
        else:
            self.match("计划 runsettings", runsettings, DEFAULT_RUNSETTINGS_POSIX)

    def check_architecture(self, executed: set[str]) -> None:
        required = self.architecture_required or candidate_architecture_required(
            self.trusted, self.request.candidate)
        self.expect(bool(required), "候选没有 Architecture 边界测试")
        for name in sorted(required - executed):
            self.problems.append(f"Architecture 必跑测试未执行: {name}")
        self.facts["architectureClasses"] = len(required)

    def read_trx(self, project: str) -> tuple[object, list[tuple[object, str, str]]]:
        path = self.evidence / "run" / project / "results.trx"
        if not path.is_file() or path.is_symlink():
            raise base.EvidenceError(f"{project} 缺少 TRX")
        payload = path.read_bytes()
        text = payload.decode("utf-8-sig")
        if "<!DOCTYPE" in text or "<!ENTITY" in text:
            raise base.EvidenceError(f"{project} TRX 含 DTD/实体声明")
        root = __import__("xml.etree.ElementTree", fromlist=["ElementTree"]).fromstring(text.encode("utf-8"))
        if root.tag != f"{TRX}TestRun":
            raise base.EvidenceError(f"{project} TRX 根节点无效")
        classes: dict[str, str] = {}
        for unit in root.iter(f"{TRX}UnitTest"):
            unit_id = unit.get("id")
            if not unit_id or unit_id in classes:
                raise base.EvidenceError(f"{project} TRX 定义 ID 缺失或重复")
            method = unit.find(f"{TRX}TestMethod")
            if method is None:
                raise base.EvidenceError(f"{project} TRX 定义缺少 TestMethod")
            storage = (unit.get("storage") or "").replace("\\", "/").rsplit("/", 1)[-1].lower()
            if storage != f"old8lang.tests.{project}.dll".lower():
                raise base.EvidenceError(f"{project} TRX 来自其他程序集: {storage}")
            class_name = method.get("className") or ""
            if not class_name.startswith(f"Old8Lang.Tests.{project}."):
                raise base.EvidenceError(f"{project} TRX 测试定义命名空间不符: {class_name}")
            classes[unit_id] = class_name
        rows = []
        for row in root.iter(f"{TRX}UnitTestResult"):
            class_name = classes.get(row.get("testId"))
            if class_name is None:
                raise base.EvidenceError(f"{project} 结果没有对应的测试定义: {row.get('testName')}")
            message = row.find(f"{TRX}Output/{TRX}ErrorInfo/{TRX}Message")
            rows.append((row, class_name, (message.text or "") if message is not None else ""))
        return root, rows

    def check_results(self) -> None:
        summary = self.load("run/summary.json")
        for key, value in {
            "runId": self.request.test_run_id, "profile": "default", "gate": self.gate,
            "platform": self.request.platform, "failures": [], "knownDefectRecovered": [],
            "emptyProjects": [], "infrastructureErrors": [], "skippedFailures": [],
        }.items():
            self.match(f"summary {key}", summary.get(key), value)
        self.match("summary 项目", sorted(summary["projects"]), sorted(PROJECTS))
        known_listing = summary.get("knownFailures")
        if not isinstance(known_listing, list) or not all(isinstance(item, str) for item in known_listing):
            raise base.EvidenceError("summary knownFailures 格式无效")
        expected_known: list[str] = []
        matched_entry_indexes: set[int] = set()
        recovered_indexes: set[int] = set()
        run_ids: set[str] = set()
        execution_ids: set[str] = set()
        counts: dict = {}
        applicable_entries = [
            (index, entry) for index, entry in enumerate(self.entries)
            if not entry.get("platforms") or self.request.platform in entry["platforms"]
        ]
        for project in PROJECTS:
            root, rows = self.read_trx(project)
            outcomes = Counter(row.get("outcome") for row, _, _ in rows)
            total = len(rows)
            failed = outcomes.get("Failed", 0)
            passed = outcomes.get("Passed", 0)
            other = total - failed - passed
            self.expect(total > 0, f"{project} 零发现")
            self.expect(other == 0, f"{project} 含非终态/跳过结果: {dict(outcomes)}")
            self.facts.setdefault("projects", {})[project] = {
                "total": total, "passed": passed, "failed": failed, "skipped": other}
            counts[project] = {"total": total, "passed": passed, "failed": failed, "skipped": other}
            result = root.find(f"{TRX}ResultSummary")
            if result is None:
                raise base.EvidenceError(f"{project} TRX 缺少 ResultSummary")
            counters_element = result.find(f"{TRX}Counters")
            if counters_element is None:
                raise base.EvidenceError(f"{project} TRX 缺少 Counters")
            counters = {key: int(value) for key, value in counters_element.attrib.items()}
            required = {"total", "executed", "passed", "failed", "notExecuted"}
            expected_counters = {
                key: {"total": total, "executed": total, "passed": passed, "failed": failed,
                      "notExecuted": 0}.get(key, 0)
                for key in counters
            }
            counters_valid = required <= set(counters) and counters == expected_counters
            self.expect(counters_valid, f"{project} TRX Counters 与 {total} 条结果不一致")
            project_known = 0
            for row, class_name, message in rows:
                test_name = row.get("testName") or ""
                outcome = row.get("outcome")
                if not test_name:
                    raise base.EvidenceError(f"{project} 结果缺少 testName")
                execution_id = row.get("executionId")
                if not execution_id or execution_id in execution_ids:
                    raise base.EvidenceError(f"{project} executionId 缺失或重复: {test_name}")
                execution_ids.add(execution_id)
                if outcome == "Failed":
                    if self.strict:
                        self.problems.append(f"strict 不接受失败: {project}/{test_name}")
                    if project == "Conformance":
                        self.problems.append(f"Conformance TRX 含失败行: {test_name}")
                        continue
                    if not message.strip():
                        self.problems.append(f"{project} 失败数据行缺少失败信息: {test_name}")
                        continue
                    row_info = {"testName": test_name, "message": message}
                    matched_pairs = [
                        (index, entry) for index, entry in applicable_entries
                        if _runtime_defect_entry_matches(row_info, entry, self.request.platform)
                    ]
                    defect_ids = sorted({entry["defectId"] for _, entry in matched_pairs})
                    if len(defect_ids) != 1:
                        self.problems.append(
                            f"{project} 失败未精确登记或登记歧义: {test_name} -> {defect_ids or '未登记'}")
                        continue
                    project_known += 1
                    expected_known.append(f"{project}: {test_name} [{defect_ids[0]}]")
                    for index, _ in matched_pairs:
                        matched_entry_indexes.add(index)
                elif outcome == "Passed":
                    keys = {test_name, defect_key(test_name)}
                    for index, entry in applicable_entries:
                        if entry["testId"] in keys:
                            recovered_indexes.add(index)
            entry = summary["projects"].get(project) or {}
            expected_project_summary = {
                "status": "Completed", "exitCode": 1 if failed else 0, "total": total, "passed": passed,
                "failed": failed, "skipped": 0, "knownFailure": project_known if project != "Conformance" else 0,
                "unregisteredFailure": 0,
            }
            summary_consistent = True
            for key, value in expected_project_summary.items():
                if not base.same(entry.get(key), value):
                    summary_consistent = False
                self.match(f"{project} summary {key}", entry.get(key), value)
            allow_failed_summary = (
                project != "Conformance"
                and failed > 0
                and other == 0
                and project_known == failed
                and counters_valid
                and summary_consistent
            )
            self.match(f"{project} TRX 结论", result.get("outcome"),
                       "Failed" if allow_failed_summary else "Completed")
            self.expect(bool(root.get("id")) and root.get("id") not in run_ids, f"{project} TRX 运行 ID 缺失或重复")
            run_ids.add(root.get("id"))
            log = self.evidence / "run" / project / "console.log"
            self.expect(log.is_file() and log.stat().st_size > 0, f"{project} 缺少控制台日志")
            if project == "Integration":
                self.check_architecture({name for _, name, _ in rows})
            times = root.find(f"{TRX}Times")
            if self.window is None:
                raise base.EvidenceError("缺少 platform-gate 执行时间窗，无法排除旧 TRX")
            if times is None:
                raise base.EvidenceError(f"{project} TRX 缺少 Times")
            started = datetime.fromisoformat(times.get("start"))
            finished = datetime.fromisoformat(times.get("finish"))
            self.expect(self.window[0] <= started <= finished <= self.window[1],
                        f"{project} TRX 不在本次执行时间窗内")
        self.trx_counts = counts
        self.facts["projects"] = counts
        self.facts["total"] = sum(item["total"] for item in counts.values())
        if Counter(expected_known) != Counter(known_listing):
            self.problems.append(f"summary knownFailures 与 TRX 失败集合不一致: {known_listing}")
        for index, entry in applicable_entries:
            label = f"{entry['defectId']} ({entry['testId']})"
            if index in matched_entry_indexes:
                continue
            if index in recovered_indexes:
                self.problems.append(f"KnownDefectRecovered：登记缺陷已通过，必须清理基线: {label}")
            else:
                self.problems.append(f"登记已知缺陷未出现或失败表现未匹配: {label}")
        self.known_failures = expected_known
        self.facts["knownFailures"] = expected_known

    def check_contract(self) -> None:
        if not self.candidate_loaded:
            raise base.EvidenceError(f"候选 Catalog 不可用: {self.candidate_error}")
        inventory = self.load("run/inventory.json")
        self.inventory = inventory
        self.match("inventory runId", inventory["runId"], self.request.test_run_id)
        version = self.contract_catalog_version
        self.match("inventory catalogVersion", inventory["catalogVersion"], version)
        self.inventory_cases = {case.get("caseId"): case for case in inventory.get("cases", [])}
        original = conformance_report.environment_available

        def availability(tag: str) -> bool | None:
            return rules.platform_environment_available(tag, self.request.platform, self.python_runtime_available)

        conformance_report.environment_available = availability
        try:
            plan, case_ids, deferred, environment_report, plan_errors = conformance_report.build_plan(
                inventory, self.strict, self.request.test_run_id, version)
        finally:
            conformance_report.environment_available = original
        self.plan, self.deferred, self.environment_report = plan, deferred, environment_report
        if self.strict:
            self.expect(not deferred, "strict 不接受环境延期")
            self.expect(self.python_runtime_available, "strict 必须提供 python_runtime")
        self.problems.extend(plan_errors)
        for case_id, tags in environment_report.items():
            self.expect(set(tags) <= {"python_runtime"} and not self.python_runtime_available,
                        f"{case_id} 的环境延期不在受控规则内: {tags}")
        modes = Counter(mode for _, mode in plan)
        for mode in REQUIRED_MODES:
            self.expect(modes[mode] > 0, f"三端契约缺少 {mode}")
        directory = self.evidence / "run" / "evidence"
        name = f"{self.request.test_run_id}.jsonl"
        if not directory.is_dir() or directory.is_symlink():
            raise base.EvidenceError(f"缺少证据目录: run/evidence")
        files = sorted(item.name for item in directory.glob("*"))
        self.match("契约证据文件", files, [name])
        rows: list[dict] = []
        for number, line in enumerate((directory / name).read_bytes().splitlines(), 1):
            if not line.strip():
                continue
            try:
                row = base.parse_json(line)
            except Exception as exc:
                raise base.EvidenceError(f"契约证据第 {number} 行无效: {exc}") from exc
            rows.append(row)
        for row in rows:
            if row.get("caseId") in self.deferred:
                self.problems.append(
                    f"环境延期用例不应有执行证据: {row.get('caseId')} [{row.get('mode')}]")
        errors, stats = conformance_report.reconcile_evidence(
            rows, plan, self.request.test_run_id, version, self.strict, deferred,
            self.catalog_entry_ids, self.conformance_entries)
        self.problems.extend(errors)
        trx_summary, trx_errors = conformance_report.parse_trx(
            [self.evidence / "run" / "Conformance" / "results.trx"])
        self.problems.extend(f"Conformance {item}" for item in trx_errors)
        self.problems.extend(conformance_report.reconcile_trx(
            trx_summary, case_ids, self.source_case_ids, deferred,
            conformance_report.validated_evidence_case_ids(rows, self.request.test_run_id, version)))
        self.evidence_rows, self.contract_stats = rows, stats
        for row in rows:
            outcome = row.get("modeOutcome")
            label = f"{row.get('caseId')} [{row.get('mode')}]"
            if outcome == "KnownDefectRecovered":
                self.problems.append(f"PR 不接受已修复缺陷记录: {label}")
            elif outcome == "KnownFailure":
                matched = conformance_report.match_conformance_defect(row, self.conformance_entries)
                if matched is not None and row.get("knownDefectLink") != matched.get("defectId"):
                    self.problems.append(f"KnownFailure 缺陷编号与登记不符: {label}")
            elif outcome == "Undecided":
                question = row.get("openQuestion")
                case = self.inventory_cases.get(row.get("caseId")) or {}
                if (not isinstance(question, str) or len(question.strip()) < 12
                        or case.get("openQuestion") != question):
                    self.problems.append(f"Undecided 未精确登记待裁定问题: {label}")
            elif outcome == "AwaitingBaseline":
                defect = row.get("awaitingDefect")
                case = self.inventory_cases.get(row.get("caseId")) or {}
                if not isinstance(defect, str) or not DEFECT_ID_RE.fullmatch(defect):
                    self.problems.append(f"AwaitingBaseline 缺少有效缺陷编号: {label}")
                elif defect not in (case.get("defectIds") or []):
                    self.problems.append(f"AwaitingBaseline 缺陷未在计划登记: {label} ({defect})")
                if row.get("mode") not in {"Vm", "VmRoundTrip"}:
                    self.problems.append(f"只有 VM 与字节码往返可以等待清洁基线: {label}")
        self.match("契约证据 missing", stats.get("missing"), 0)
        self.facts["contract"] = {
            "cases": len(self.inventory_cases), "planned": len(plan), "records": len(rows),
            "deferred": len(deferred), "knownFailures": len(stats.get("knownFailures", [])),
            "awaiting": len(stats.get("awaiting", [])) + len(stats.get("awaitingPassed", [])),
            "undecided": len(stats.get("undecided", [])),
        }

    def check_report(self) -> None:
        if not self.candidate_loaded:
            raise base.EvidenceError(f"候选 Catalog 不可用: {self.candidate_error}")
        for name in REPORT_FILES:
            path = self.evidence / "conformance" / name
            self.expect(path.is_file() and path.stat().st_size > 0, f"契约报告缺失或为空: {name}")
        coverage = self.load("conformance/coverage.json")
        contract = self.facts["contract"]
        conformance_counts = self.trx_counts.get("Conformance", {})
        recomputed = scenario_coverage.compute(
            self.syntax_catalog, self.api_catalog, self.inventory, self.evidence_rows,
            self.deferred, self.request.test_run_id)
        for label, actual, expected in (
            ("runId", coverage["runId"], self.request.test_run_id),
            ("strict", coverage["strict"], self.strict),
            ("errors", coverage["errors"], []),
            ("catalogVersion", coverage["catalogVersion"], self.contract_catalog_version),
            ("TRX 总数", coverage["trx"]["total"], conformance_counts.get("total")),
            ("TRX 通过数", coverage["trx"]["passed"], conformance_counts.get("passed")),
            ("TRX 失败数", coverage["trx"]["failed"], conformance_counts.get("failed")),
            ("TRX 跳过数", coverage["trx"]["skipped"], conformance_counts.get("skipped")),
            ("计划用例数", coverage["inventory"]["cases"], contract["cases"]),
            ("计划执行数", coverage["inventory"]["caseModes"], len(self.plan)),
            ("证据执行数", coverage["evidence"]["executed"], self.contract_stats.get("executed")),
            ("证据缺失数", coverage["evidence"]["missing"], self.contract_stats.get("missing")),
            ("环境延期", coverage["environmentDeferred"],
             {"count": len(self.deferred), "cases": self.environment_report}),
            ("契约阶段", coverage["stageContract"]["stages"], CONTRACT_STAGES),
            ("场景覆盖汇总", coverage.get("scenarios"), recomputed["summary"]),
        ):
            self.match(f"契约报告 {label}", actual, expected)
        statuses = {
            scenario["id"]: scenario["status"]
            for entry in recomputed["entries"]
            for scenario in entry["scenarios"]
        }
        try:
            history_errors = coverage_history.validate(
                self.history_states, self.gap_baseline, self.syntax_catalog, self.api_catalog,
                self.dimension_ledger, self.ebnf_rules, self.trusted, statuses,
                head=self.request.candidate,
            )
        except (coverage_history.HistoryError, OSError, ValueError, KeyError, AttributeError) as exc:
            history_errors = [f"覆盖历史校验无法完成: {exc}"]
        for error in (
            scenario_coverage.validate_catalogs(self.syntax_catalog, self.api_catalog, self.inventory)
            + scenario_coverage.validate_ebnf(self.syntax_catalog, self.ebnf_rules)
            + scenario_coverage.validate_dimensions(
                self.syntax_catalog, self.api_catalog, self.inventory, self.dimension_ledger)
            + scenario_coverage.check_gaps(recomputed, self.gap_baseline, self.strict)
            + scenario_coverage.disproved_exemptions(recomputed, self.syntax_catalog, self.api_catalog)
        ):
            self.problems.append(f"场景覆盖门禁: {error}")
        for error in history_errors:
            self.problems.append(f"覆盖历史门禁: {error}")
        self.facts["report"] = {"environmentDeferred": coverage["environmentDeferred"],
                                "scenarios": recomputed["summary"]}

    def check_reconcile(self) -> None:
        if not self.known_bytes:
            raise base.EvidenceError("缺少候选已知缺陷清单，无法对账")
        with tempfile.TemporaryDirectory(prefix="o8-platform-reconcile-") as temp:
            known_path = Path(temp) / "known-defects.json"
            known_path.write_bytes(self.known_bytes)
            result = subprocess.run(
                [sys.executable, "-I", str(self.trusted / "tests" / "Tools" / "reconcile_results.py"),
                 "--run-dir", str(self.evidence / "run"), "--known-defects", str(known_path)],
                capture_output=True, timeout=300)
        if result.returncode != 0:
            detail = (result.stdout + result.stderr).decode("utf-8", "replace")
            raise base.EvidenceError(f"受信任对账未通过（exit={result.returncode}）: {detail[-300:]}")


def verify_platform_evidence(
    evidence: Path, request, review: dict, env: dict[str, str], trusted: Path,
) -> tuple[list[str], dict]:
    problems: list[str] = []
    facts: dict = {"platforms": {}, "artifacts": {}}
    if not evidence.is_dir() or evidence.is_symlink():
        return ["缺少平台证据根目录"], facts
    expected_names = set(rules.profile_roles(request.profile))
    unexpected = sorted(entry.name for entry in evidence.iterdir() if entry.name not in expected_names)
    if unexpected:
        problems.append(f"平台证据根目录含未绑定条目: {unexpected}")
    attempt = env.get("GITHUB_RUN_ATTEMPT", "")
    shared_data = load_shared_candidate_data(trusted, request.baseline, request.candidate)
    for role in rules.profile_roles(request.profile):
        runner_os = rules.platform_env(env, role, "RUNNER_OS")
        runner_arch = rules.platform_env(env, role, "RUNNER_ARCH")
        platform_output = rules.platform_env(env, role, "PLATFORM")
        manifest = rules.platform_env(env, role, "MANIFEST_SHA256")
        artifact = {
            "id": rules.platform_env(env, role, "ARTIFACT_ID"),
            "name": rules.platform_env(env, role, "ARTIFACT_NAME"),
            "digest": rules.platform_env(env, role, "ARTIFACT_DIGEST"),
        }
        facts["artifacts"][role] = artifact
        if rules.platform_env(env, role, "ATTEMPT") != attempt:
            problems.append(f"platform-{role}: attempt 与当前 run 不一致")
        expected_name = rules.artifact_name(
            request.profile, request.candidate, request.run_id, request.attempt, role)
        if artifact["name"] != expected_name:
            problems.append(f"platform-{role}: artifact 名称不符")
        try:
            worker_request = request.for_worker(role, runner_os, runner_arch)
        except rules.PlatformError as exc:
            problems.append(f"platform-{role}: {exc}")
            continue
        if platform_output != worker_request.platform:
            problems.append(f"platform-{role}: 平台不符（期望 {worker_request.platform}，实际 {platform_output or '缺失'}）")
        python_flag = rules.platform_env(env, role, "PYTHON_RUNTIME")
        if python_flag not in {"0", "1"}:
            problems.append(f"platform-{role}: python_runtime 探测记录无效")
            continue
        directory = evidence / role
        if directory.is_symlink() or not directory.is_dir():
            problems.append(f"platform-{role}: 缺少平台证据目录")
            continue
        try:
            verifier = PlatformVerifier(
                directory, worker_request, review, manifest, trusted, env=env, role=role,
                python_runtime_available=python_flag == "1", shared_data=shared_data)
            found, platform_facts = verifier.run()
        except Exception as exc:  # noqa: BLE001 - 证据不可信一律拒绝。
            found, platform_facts = [f"核验异常: {type(exc).__name__}: {exc}"], {}
        problems.extend(f"platform-{role}: {item}" for item in found)
        facts["platforms"][role] = {
            "identity": worker_request.identity(), "facts": platform_facts,
            "artifact": artifact, "manifestSha256": manifest,
            "pythonRuntimeAvailable": python_flag == "1",
        }
    return problems, facts
