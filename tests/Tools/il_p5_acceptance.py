#!/usr/bin/env python3
"""A9 与 P5-01 总核验：精确命令、受控执行、结构化证据清单。

  plan    打印每一步的精确命令与资源说明；不执行
  exec    取得既有共享锁并准入后执行一步；须显式 --execute，候选必须已提交且干净
  verify  只读取证据目录，逐项给出 A1~A9 的状态

执行前须有维护者决定的正式配置（--formal-config，格式见 il_p5_formal_config.json）；没有配置时任何命令都不会启动。
第一步固定为 build：在没有任何 bin/obj 的全新检出中完整构建，之后各步只使用这次的产物。每步结束时仍持锁冻结全部
原始输出并写入不可改写的收据；已有收据的步骤只重新核对、绝不重跑，只有意图没有收据的步骤为 UNKNOWN，须人工查明。

没有证据的项目一律为 PENDING。历史或普通门禁的结果只作为来源记录，不会使任何一项变为 PASS。
返回码：0 全部通过；1 有失败；2 证据无效或被阻断；3 有未执行或待裁定项。
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

sys.dont_write_bytecode = True
import check_layout  # noqa: E402
import il_p5_a8_audit as a8  # noqa: E402
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_config as formal  # noqa: E402
import il_p5_perf as perf  # noqa: E402
import il_p5_receipt as receipt  # noqa: E402
from il_p5_common import FAIL, INVALID, NEEDS_DECISION, PASS, PENDING, EvidenceError  # noqa: E402

SCHEMA = "o8.il-p5.acceptance/3"
BASE_COMMIT = common.EXPECTED_BASE
MAX_LINES = 600
# 2026-12-28 批准的严格档登记集合。来源是候选 ea06bca57 正式验收冻结的
# default-strict-coverage.json（对应 default-strict 收据
# 8000393b5ed3d8fa423bbe6d3d5523feda2a6867906cdebd0a17f5c05e823278）的 errors。
# 计算口径见 classify_strict：逐条登记错误去掉尾部 " (文件:行号)"，按字典序排序、
# 以换行连接后取 UTF-8 SHA-256；保留类别、用例、模式与缺口数，忽略证据行号和顺序。
APPROVED_STRICT_SHA256 = "f9392db5345c7e157f23558b5f81f497ea5077b5e11b1dcd70bd04e939e62342"
# 同一批准时点的 tests/Catalog/coverage-gaps.json 字节摘要（24 个缺口）。
APPROVED_GAPS_SHA256 = "25e4bd254c4acfb2d4addd58b8fae7b427ceb14f432d06fde179ff9319aa88f8"
REGISTERED_ONLY = "REGISTERED_ONLY"
RUNNER = ["python3", "tests/Tools/run_tests.py"]
# 每个方法必须全部通过；数量取自基线的真实 TRX。
REQUIRED_TESTS = {
    "Backends": {"PersistedIlTests": 1, "CliDllCompilationTests": 9},
    "Conformance": {"CollectionPerformanceSmokeTests": 6},
    "Integration": {"IlTypedAllocationSmokeTests": 6},
}
# P4 在 aeaf559de 上的性能档数量，只用于提示测试减少，不是本候选的结果。
P4_PERFORMANCE_COUNTS = {"Parser": 4, "Conformance": 75, "Runtime": 38, "Backends": 232, "Libraries": 10,
                         "LanguageServer": 33, "Integration": 59}
# 严格档拒绝的既有登记项；其余错误都算真实失败。
STRICT_KNOWN = {
    "已知缺陷": re.compile(r"严格档不允许 KnownFailure: "),
    "等待 VM 清洁基线": re.compile(r"严格档不接受等待清洁基线的模式: "),
    "待裁定": re.compile(r"严格档不接受待裁定用例: "),
    "既有覆盖缺口": re.compile(r"严格档存在 (\d+) 个覆盖缺口$"),
}
# 基线运行 51941683886 中的登记数量，只用来提示变化；数量相同也不算通过。
STRICT_BASELINE = {"已知缺陷": 434, "等待 VM 清洁基线": 396, "待裁定": 10, "既有覆盖缺口": 25}
REPOSITORY, EVIDENCE = "repository", "evidence"
# 没有位置变化时差分执行器不会创建该文件；其余产物缺失都使结果无效。
OPTIONAL_OUTPUTS = {f"{EVIDENCE}:a8-positions.txt"}


def steps(run_id: str, out: Path) -> dict[str, dict]:
    """固定步骤；default-pr-report 复用 default-strict 的原始证据重新判定，不再运行一遍测试。"""
    default, artifacts = f"{run_id}-default", "tests/artifacts"
    report = ["python3", "tests/Tools/conformance_report.py", "--trx", f"{artifacts}/{default}/Conformance/results.trx",
              "--app", "apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll", "--output", str(out / "default-pr-report"),
              "--inventory", f"{artifacts}/{default}/inventory.json", "--evidence", f"{artifacts}/{default}/evidence",
              "--run-id", default, "--self-test"]
    plan = {
        "build": {"command": build.BUILD_COMMAND, "exit": [0], "note": "必须最先执行；检出目录中不得有 bin/obj"},
        "dev-check": {"command": ["python3", "tools/dev_check.py"], "exit": [0], "trees": {REPOSITORY: [f"{artifacts}/dev-contracts"]},
                      "note": "测试框架有改动，会运行全部契约用例，资源占用接近一次 Conformance"},
        "default-strict": {"command": [*RUNNER, "--profile", "default", "--configuration", "Release", "--gate", "strict",
                                       "--no-build", "--run-id", default], "exit": [0, 1], "run": default,
                           "trees": {REPOSITORY: ["conformance-artifacts"], EVIDENCE: ["default-strict-coverage.json"]},
                           "note": "登记的已知缺陷会使严格档返回 1；verify 会与真实失败分开"},
        "default-pr-report": {"command": report, "exit": [0], "trees": {EVIDENCE: ["default-pr-report"]}},
        "performance-strict": {"command": [*RUNNER, "--profile", "performance", "--configuration", "Release", "--gate", "strict",
                                           "--no-build", "--run-id", f"{run_id}-performance"], "exit": [0], "run": f"{run_id}-performance",
                               "note": "含墙钟阈值，须独占机器"},
        "a8-differential": {"command": [*RUNNER, "--project", "Conformance", "--profile", "default", "--configuration", "Release",
                                        "--gate", "strict", "--no-build", "--run-id", f"{run_id}-a8"], "exit": [0], "run": f"{run_id}-a8",
                            "trees": {EVIDENCE: ["a8-audit.jsonl", "a8-positions.txt"]},
                            "environment": {"O8_TEST_IL_DIFF": "1", "O8_TEST_IL_DIFF_LINES": str(out / "a8-positions.txt"),
                                            "O8_TEST_IL_DIFF_AUDIT": str(out / "a8-audit.jsonl")}},
    }
    for step in plan.values():
        trees = step.setdefault("trees", {})
        if "run" in step:
            trees[REPOSITORY] = [f"{artifacts}/{step['run']}", *trees.get(REPOSITORY, [])]
    return plan


def debug_outputs(root: Path) -> list[str]:
    """dev_check.py 增量构建 Debug；只有此前没有任何 Debug 产物时才等同于完整构建。"""
    return [f"{directory}/Debug" for directory in build.outputs(root) if (root / directory / "Debug").exists()]


def prepare(args: argparse.Namespace, step: dict, out: Path, root: Path, candidate: dict, config: formal.FormalConfig) -> dict:
    """执行前的全部前置条件；任何一项不满足都不会启动命令。返回写入收据的执行前状态。"""
    receipt.require_absent([root / path for path in step["trees"].get(REPOSITORY, [])]
                           + [out / path for path in step["trees"].get(EVIDENCE, [])] + [out / f"{args.step}.log"])
    if args.step == "build":
        build.require_clean_outputs(root)
        if out.is_dir() and any(out.glob("step-*")):
            raise EvidenceError("build 必须是证据目录中的第一个步骤")
        return {"outputsBefore": [], "toolchainBefore": formal.require_toolchain(config, root)}
    built = build.load_build(out, candidate, args.run_id, config)
    if build.snapshot(root) != built["binaries"]:
        raise EvidenceError("当前产物不是正式构建的产物，不能执行 --no-build 步骤")
    if built["host"] != common.host_identity():
        raise EvidenceError("主机或运行时配置与构建时不同")
    toolchain = formal.require_toolchain(config, root)
    if toolchain != built["toolchainBefore"]:
        raise EvidenceError("实际工具链与构建时不同")
    state = {"binariesBefore": build.digest(built["binaries"]), "toolchainBefore": toolchain}
    if args.step == "default-pr-report":
        source = receipt.load(out, "default-strict")
        roots = {REPOSITORY: root, EVIDENCE: out}
        if source is None or receipt.frozen_problems(source["frozen"], roots, steps(args.run_id, out)["default-strict"]["trees"]):
            raise EvidenceError("default-strict 的冻结证据不存在或已改变，不能重新判定")
    if args.step == "dev-check":
        if found := debug_outputs(root):
            raise EvidenceError(f"存在 Debug 产物，增量构建会掩盖警告: {found[:5]}")
        state["debugOutputsBefore"] = []
    return state


def execute(args: argparse.Namespace) -> int:
    out: Path = args.out.resolve()
    step = steps(args.run_id, out)[args.step]
    if not args.execute:
        raise EvidenceError("未指定 --execute：只有获准的受控环境才能执行")
    root = args.root.resolve()
    if args.out.is_symlink() or out == root or root in out.parents:
        raise EvidenceError("证据目录不能是符号链接，也不能位于候选仓库内")
    candidate, roots = {"sha": args.candidate_sha, "tree": args.candidate_tree}, {REPOSITORY: root, EVIDENCE: out}
    config = formal.load(getattr(args, "formal_config", None))
    config.bind(candidate, args.run_id, out, args.lock.resolve())
    if receipt.state(out, args.step) != "NEW":
        return recorded(args, step, out, roots, candidate)
    with common.shared_lock(args.lock):
        common.require_candidate(root, args.candidate_sha, args.candidate_tree)
        state = prepare(args, step, out, root, candidate, config)
        admission = common.admit()
        out.mkdir(parents=True, exist_ok=True)
        intent = receipt.begin(out, args.step, {
            "runId": args.run_id, "candidate": candidate, "formalConfigSha256": config.sha256, "command": step["command"],
            "environment": step.get("environment", {}), "host": common.host_identity(), "admission": admission} | state)
        record = config.run(args.step, step["command"], root, out, step.get("environment"))
        after: dict = {"loadAfter": common.busy_sample(), "postProblems": []}
        # 命令已经执行，后续检查失败也必须留下收据；问题写入收据并使结果无效，不能改为重跑。
        try:
            common.require_candidate(root, args.candidate_sha, args.candidate_tree)
            if args.step != "build" or record["exitCode"] == 0:
                files = build.snapshot(root)
                after |= {"binaries": files} if args.step == "build" else {"binariesAfter": build.digest(files)}
            after["toolchainAfter"] = formal.observe(config, root)
            if after["toolchainAfter"] != state["toolchainBefore"]:
                after["postProblems"].append("执行期间实际工具链发生变化")
            if args.step == "build" and record["exitCode"] == 0:
                after["restore"] = formal.restore_identity(root)
                after["postProblems"] += formal.restore_problems(config, after["restore"])
        except (EvidenceError, OSError, KeyError, TypeError, ValueError) as exc:
            after["postProblems"].append(f"{type(exc).__name__}: {exc}")
        # run_tests.py 每次都会覆盖 conformance-artifacts，因此另存一份严格档报告。
        coverage = root / "conformance-artifacts" / "coverage.json"
        if args.step == "default-strict" and coverage.is_file():
            (out / "default-strict-coverage.json").write_bytes(coverage.read_bytes())
        frozen = receipt.freeze(roots, step["trees"], record["start"])
        digest = receipt.create(receipt.receipt_path(out, args.step), intent | record | after | {
            "schema": SCHEMA, "state": "FINISHED", "frozen": frozen,
            "intentSha256": common.sha256_file(receipt.intent_path(out, args.step))})
    print(json.dumps({"step": args.step, "executed": True, "exitCode": record["exitCode"], "receiptSha256": digest,
                      "problems": after["postProblems"]}, ensure_ascii=False))
    return 2 if after["postProblems"] else 0 if record["exitCode"] in step["exit"] else 1


def recorded(args: argparse.Namespace, step: dict, out: Path, roots: dict[str, Path], candidate: dict) -> int:
    """重入：只核对既有收据并报告原结果，不启动任何命令。"""
    record = receipt.load(out, args.step)
    if (record["candidate"], record["runId"], record["command"]) != (candidate, args.run_id, step["command"]) or \
            record["formalConfigSha256"] != formal.load(args.formal_config).sha256:
        raise EvidenceError(f"步骤 {args.step} 已由其他候选或运行标识执行，不重复执行")
    if problems := record["postProblems"] + receipt.frozen_problems(record["frozen"], roots, step["trees"]):
        raise EvidenceError(f"步骤 {args.step} 已执行，但证据无效，不重复执行: {problems[:5]}")
    print(json.dumps({"step": args.step, "executed": False, "exitCode": record["exitCode"],
                      "receiptSha256": common.sha256_file(receipt.receipt_path(out, args.step))}, ensure_ascii=False))
    return 0 if record["exitCode"] in step["exit"] else 1


class Verifier:
    def __init__(self, args: argparse.Namespace):
        self.args, self.out, self.root = args, args.out.resolve(), args.root.resolve()
        self.candidate = {"sha": args.candidate_sha, "tree": args.candidate_tree}
        self._size_base = getattr(args, "size_base", None)
        self.plan = steps(args.run_id, self.out)
        self.expected = common.load_json(args.expected)
        if self.expected.get("schema") != a8.EXPECTED_SCHEMA or self.expected.get("gitHead") != BASE_COMMIT:
            raise EvidenceError("预期清单不是由基线 artifact 生成")
        self.gates: dict[str, dict] = {}
        self.digests: dict[str, str] = {}
        self.build: dict | None = None
        self.config: formal.FormalConfig | None = None
        self.problems: list[str] = []

    def step(self, name: str) -> str | None:
        """返回步骤日志；没有执行返回 None，身份、命令或退出码不符时抛出。"""
        path = self.out / f"step-{name}.json"
        if not path.is_file():
            return None
        record, planned = common.load_json(path), self.plan[name]
        if record.get("candidate") != self.candidate or record.get("runId") != self.args.run_id or \
                record.get("command") != planned["command"] or record.get("environment") != planned.get("environment", {}):
            raise EvidenceError(f"{name}: 候选、运行标识、命令或环境不符")
        log = self.out / Path(record["log"]).name
        if common.sha256_file(log) != record.get("sha256"):
            raise EvidenceError(f"{name}: 日志摘要不符")
        self.digests |= {path.name: common.sha256_file(path), log.name: record["sha256"]}
        text = log.read_text(encoding="utf-8", errors="replace")
        if record["exitCode"] not in planned["exit"] or not text.rstrip().endswith(f"exit={record['exitCode']}"):
            raise GateFailure([f"{name}: 退出码 {record['exitCode']}"])
        return text

    def inspect(self) -> None:
        """所有步骤共用的检查：收据链、唯一构建、当前产物和证据目录中的多余文件。"""
        receipts: dict[str, dict] = {}
        for name in (*self.plan, perf.PHASE):
            try:
                if (record := receipt.load(self.out, name)) is not None:
                    receipts[name] = record
            except EvidenceError as exc:
                self.problems.append(str(exc))
        self.problems += receipt.chain_problems(self.out, receipts, "build") if receipts else []
        if receipts or self.problems:
            # 有任何执行记录时，配置与预期清单都必须是当时固定的那一份。
            self.problems += common.expected_problems(self.args.expected)
            try:
                self.config = formal.load(getattr(self.args, "formal_config", None))
                self.config.bind(self.candidate, self.args.run_id, self.out)
                self.problems += [f"{name}: 使用了其他正式配置" for name, record in receipts.items()
                                  if record.get("formalConfigSha256") != self.config.sha256]
                self.build = build.load_build(self.out, self.candidate, self.args.run_id, self.config)
                self.problems += formal.toolchain_problems(self.config, self.build["toolchainBefore"], self.root)
                self.problems += formal.restore_problems(self.config, self.build["restore"])
                if build.snapshot(self.root) != self.build["binaries"]:
                    self.problems.append("候选目录中的产物不是正式构建的产物")
            except EvidenceError as exc:
                self.problems.append(str(exc))
        allowed = {"acceptance.json", "a8-report.json", "perf-report.json", perf.DIRECTORY}
        for name in (*self.plan, perf.PHASE):
            allowed |= {f"{name}.log", f"step-{name}.json", f"step-{name}.intent.json"}
        allowed |= {path for step in self.plan.values() for path in step["trees"].get(EVIDENCE, [])}
        inputs = (self.args.expected, self.args.a8_accepted, getattr(self.args, "formal_config", None))
        allowed |= {path.name for path in inputs if path and path.resolve().parent == self.out}
        self.problems += [f"证据目录有来历不明的文件: {name}" for name in receipt.unexpected_files(self.out, allowed)]

    def frozen(self, name: str) -> str | None:
        """返回来源可信的步骤日志；收据、产物、环境或冻结文件任何一项不符都使结果无效。"""
        record = receipt.load(self.out, name)
        if self.problems:
            raise EvidenceError("; ".join(self.problems[:5]))
        if record is None:
            return None
        planned, problems = self.plan[name], list(record["postProblems"])
        problems += common.environment_problems(record["effectiveEnvironment"], planned.get("environment", {}))
        problems += receipt.frozen_problems(record["frozen"], {REPOSITORY: self.root, EVIDENCE: self.out}, planned["trees"])
        problems += [f"缺少产物: {item}" for item in record["frozen"]["missing"] if item not in OPTIONAL_OUTPUTS]
        problems += self.config.step_problems(record, planned.get("environment", {}))
        if not record.get("toolchainAfter") or not record["toolchainBefore"] == record["toolchainAfter"] == self.build["toolchainBefore"]:
            problems.append("执行前后的实际工具链与构建时不同")
        for key in ("admission", "loadAfter"):
            if not isinstance((record.get(key) or {}).get("busyPercent"), (int, float)):
                problems.append(f"缺少负载记录: {key}")
        if name != "build":
            digest = build.digest(self.build["binaries"])
            if (record.get("binariesBefore"), record.get("binariesAfter")) != (digest, digest):
                problems.append("执行前后的产物不是正式构建的产物")
            if record["start"] < self.build["end"] or record["host"] != self.build["host"]:
                problems.append("步骤早于构建，或在其他主机上执行")
        if problems:
            raise EvidenceError(f"{name}: {'; '.join(problems[:5])}")
        text = self.step(name)
        self.digests |= {key: item["sha256"] for key, item in record["frozen"]["files"].items()}
        return text

    def run_dir(self, name: str) -> Path:
        return self.root / "tests" / "artifacts" / self.plan[name]["run"]

    def checked_run(self, name: str, profile: str, projects: list[str], expected=None) -> tuple[dict, dict[str, list[dict]]] | None:
        """已冻结的一次 run_tests.py 运行；日志、summary 与 TRX 必须一致。"""
        if (log := self.frozen(name)) is None:
            return None
        directory = self.run_dir(name)
        plan, rows, problems = common.check_run(directory, self.candidate["sha"], profile, "strict", projects, expected)
        if plan.get("runId") != self.plan[name]["run"]:
            raise EvidenceError(f"{name}: 运行目录属于 {plan.get('runId')}")
        if mismatch := receipt.summary_problems(log, (directory / "summary.json").read_text(encoding="utf-8")):
            raise EvidenceError(f"{name}: {mismatch[0]}")
        if problems:
            raise GateFailure(problems)
        return plan, rows

    def gate(self, name: str, check) -> None:
        try:
            status, detail = check()
        except GateFailure as exc:
            status, detail = FAIL, exc.problems
        except (EvidenceError, OSError, KeyError, TypeError, ValueError, AttributeError) as exc:
            status, detail = INVALID, [f"{type(exc).__name__}: {exc}"]
        if name == "A9.default-strict" and status == REGISTERED_ONLY:
            self.gates[name] = {"status": FAIL, "detail": detail, "registeredOnly": True}
        else:
            self.gates[name] = {"status": status, "detail": detail}

    def default_rows(self) -> tuple[dict, dict[str, list[dict]]] | None:
        return self.checked_run("default-strict", "default", common.PROJECTS, self.expected["testMethods"])

    def default_pr(self):
        checked, report = self.default_rows(), self.frozen("default-pr-report")
        if checked is None or report is None:
            return PENDING, ["缺少 default-strict 或 default-pr-report"]
        coverage = common.load_json(self.out / "default-pr-report" / "coverage.json")
        if coverage["runId"] != checked[0]["runId"] or coverage["strict"] is not False or coverage["errors"] != []:
            raise GateFailure(["默认档契约报告身份不符或有错误"])
        detail = [f"测试 {sum(map(len, checked[1].values()))}，全部通过"]
        if missing := coverage["environmentDeferred"]["cases"]:
            return NEEDS_DECISION, [*detail, f"缺少环境未执行: {missing}"]
        return PASS, detail

    def default_strict(self):
        checked = self.default_rows()
        if checked is None:
            return PENDING, ["尚未执行"]
        path = self.out / "default-strict-coverage.json"
        coverage = common.load_json(path)
        if path.read_bytes() != (self.root / "conformance-artifacts" / "coverage.json").read_bytes():
            raise EvidenceError("严格档契约报告的两份副本不同")
        exit_code = common.load_json(self.out / "step-default-strict.json")["exitCode"]
        if coverage["runId"] != checked[0]["runId"] or coverage["strict"] is not True:
            raise EvidenceError("严格档契约报告不属于本轮")
        status, detail = classify_strict(coverage["errors"], exit_code)
        gaps = 0 if status == PASS else detail[0]["既有覆盖缺口"]
        if gaps != coverage["scenarios"]["total"]["gap"]:
            raise EvidenceError("严格档覆盖缺口数与场景统计不一致")
        if status == REGISTERED_ONLY and common.sha256_file(self.root / "tests/Catalog/coverage-gaps.json") != APPROVED_GAPS_SHA256:
            return FAIL, [*detail, "覆盖缺口清单与批准版本不同"]
        return status, detail

    def performance(self):
        checked = self.checked_run("performance-strict", "performance", common.PROJECTS)
        if checked is None:
            return PENDING, ["尚未执行"]
        rows = checked[1]
        problems = required_tests(rows, {p: REQUIRED_TESTS[p] for p in ("Conformance", "Integration")})
        if problems:
            raise GateFailure(problems)
        counts = {project: len(items) for project, items in rows.items()}
        fewer = {p: (counts[p], n) for p, n in P4_PERFORMANCE_COUNTS.items() if counts[p] < n}
        return (NEEDS_DECISION, [f"测试少于 P4，须说明原因: {fewer}"]) if fewer else (PASS, [f"测试 {counts}，全部通过"])

    def verify_dll(self):
        checked = self.default_rows()
        if checked is None:
            return PENDING, ["尚未执行"]
        if problems := required_tests(checked[1], {"Backends": REQUIRED_TESTS["Backends"]}):
            raise GateFailure(problems)
        return PASS, ["PersistedIlTests 与 CliDllCompilationTests 共 10 条通过；IL 契约用例执行时逐条 ILVerify"]

    def dev_check(self):
        built, dev = self.frozen("build"), self.frozen("dev-check")
        if built is None or dev is None:
            return PENDING, ["缺少 build 或 dev-check"]
        problems = build.log_problems(self.plan["build"]["command"], built)
        if common.load_json(self.out / "step-dev-check.json").get("debugOutputsBefore") != []:
            problems.append("dev_check 之前已有 Debug 产物，不能证明零警告")
        problems += [f"dev_check 日志缺少: {marker}" for marker in ("布局检查通过", "Architecture 程序集边界测试", "受影响的契约通过", "开发自检通过。")
                     if marker not in dev]
        if problems:
            raise GateFailure(problems)
        return PASS, ["Release 完整构建零警告；Debug 从无产物开始按 -warnaserror 构建通过"]

    def size_base(self) -> str | None:
        """存量大文件的检查起点；显式参数优先，否则取候选提交的第一父提交。"""
        if self._size_base is not None:
            return self._size_base
        output = common.git(self.root, "rev-list", "--parents", "-n", "1", self.candidate["sha"])
        parents = output.decode().split()
        return parents[1] if len(parents) > 1 else None

    def file_size(self):
        """检查布局基线，以及相对候选起点的存量大文件增量。"""
        if common.git(self.root, "rev-parse", "--is-inside-work-tree").strip() != b"true":
            raise EvidenceError("候选目录不是 git 检出")
        baseline_path = self.root / "tests" / "Catalog" / "legacy-large-files.json"
        baseline = {entry["path"]: int(entry["lines"])
                    for entry in common.load_json(baseline_path).get("entries", [])}
        sizes = {path.relative_to(self.root).as_posix(): len(path.read_text(encoding="utf-8", errors="replace").splitlines())
                 for path in check_layout.iter_cs_files(self.root)}
        if not sizes:
            raise EvidenceError("候选未扫描到任何 .cs 文件")
        # 只对相对起点修改过的存量大文件读取旧内容，避免把其他分支或更早的历史增长归到本次改动；
        # 只看 M 保证起点中确有该 blob，不读取新增或重命名文件。
        previous = {}
        if (base := self.size_base()) is not None:
            changed = common.git(self.root, "diff", "--name-only", "--no-renames", "--diff-filter=M", "-z",
                                 base, "--", "*.cs")
            for name in changed.decode().split("\0"):
                if sizes.get(name, 0) > MAX_LINES and name in baseline:
                    before = common.git(self.root, "show", f"{base}:{name}")
                    previous[name] = len(before.decode("utf-8", errors="replace").splitlines())
        problems = size_problems(sizes, baseline, previous)
        if problems:
            raise GateFailure(problems)
        return PASS, [f"扫描 {len(sizes)} 个 .cs 文件，新增 ≤ {MAX_LINES} 行，存量 ≥800 行只减不增"]

    def differential(self):
        if self.checked_run("a8-differential", "default", ["Conformance"], self.expected["testMethods"]) is None:
            return PENDING, ["尚未执行"]
        report = a8.verify(argparse.Namespace(
            run_dir=self.run_dir("a8-differential"), audit=self.out / "a8-audit.jsonl", expected=self.args.expected,
            candidate_sha=self.candidate["sha"], accepted=self.args.a8_accepted, root=self.root, binaries=self.build["binaries"]))
        common.write_json(self.out / "a8-report.json", report)
        # 只有逐条真实比较且没有任何排除的结论才是 PASS；被接受的排除项保持独立状态，等待维护者另行结案。
        status = {"PASS": PASS, "REJECTED": FAIL}.get(report["verdict"], NEEDS_DECISION)
        return status, [report["verdict"], report["statistics"], report["pending"], report["rejected"][:20]]

    def measured(self) -> dict:
        """性能阶段在同一证据目录中只能执行一次；失败或未完成的尝试同样计入，不能靠省略参数隐藏。"""
        result = perf.evaluate_formal(self.out, self.config, self.candidate, self.args.run_id, self.build)
        if self.args.perf_out and self.args.perf_out.resolve() != self.out / perf.DIRECTORY:
            result["problems"].append("性能证据必须位于本次验收目录的 perf 中，不接受其他目录的测量")
            result["gates"] = dict.fromkeys(result["gates"], INVALID)
        elif self.problems and receipt.state(self.out, perf.PHASE) != "NEW":
            result["problems"] += self.problems
            result["gates"] = dict.fromkeys(result["gates"], INVALID)
        return result

    def verify(self) -> dict:
        self.inspect()
        measured = self.measured()
        for name in (f"A{i}" for i in range(1, 8)):
            self.gates[name] = {"status": measured["gates"][name],
                                "detail": [row for row in measured["scenarios"] if row["gate"] == name] + measured["problems"]}
        for name, check in (("A8", self.differential), ("A9.default", self.default_pr), ("A9.default-strict", self.default_strict),
                            ("A9.performance", self.performance), ("A9.ilverify-build-dll", self.verify_dll),
                            ("A9.dev-check", self.dev_check), ("A9.file-size", self.file_size)):
            self.gate(name, check)
        # 九个主项与明细分开：A9 以 PR 档及工程子项的最差状态判定；严格档登记项如实记录，不阻断 A9。
        main_gates = {name: gate["status"] for name, gate in self.gates.items() if "." not in name}
        main_gates["A9"] = perf.worst([gate["status"] for name, gate in self.gates.items()
                                       if name.startswith("A9.") and not gate.get("registeredOnly")])
        overall = perf.worst(list(main_gates.values()))
        return {"schema": SCHEMA, "overall": overall, "mainGates": main_gates, "globalProblems": self.problems,
                "toolSelfTest": {"status": PENDING, "note": "由 test_il_p5_*.py 单独运行，不属于 A1~A9"},
                "formalConfig": {"sha256": self.config.sha256, "sdk": self.config.data["sdk"], "decision": self.config.data["decision"],
                                 "note": "决定人与依据由配置填写者提供，工具无法核实"} if self.config
                else {"status": NEEDS_DECISION, "note": "没有可用的正式配置，SDK 与 P0 策略未裁定"},
                "candidate": self.candidate, "runId": self.args.run_id, "gates": self.gates,
                "provenance": {"baseCommit": BASE_COMMIT, "ordinaryRun": self.expected["runId"],
                               "ordinaryArtifactSha256": self.expected["artifactSha256"],
                               "expectedManifestSha256": common.sha256_file(self.args.expected),
                               "expectedManifestTrusted": not common.expected_problems(self.args.expected),
                               "note": "普通门禁只证明基线提交，不计入本候选的任何一项"},
                "digests": dict(sorted(self.digests.items()))}


class GateFailure(Exception):
    def __init__(self, problems: list[str]):
        super().__init__("; ".join(problems[:5]))
        self.problems = problems[:50]


def size_problems(sizes: dict[str, int], baseline: dict[str, int],
                  previous: dict[str, int] | None = None) -> list[str]:
    """布局台账约束全部文件，分支起点的行数另用于检查存量 ≥800 行文件。"""
    if previous is None:
        previous = baseline
    problems = []
    for name, after in sorted(sizes.items()):
        if after <= MAX_LINES:
            continue
        before = previous.get(name, 0)
        if name not in baseline:
            problems.append(f"新 .cs 文件超过 {MAX_LINES} 行: {name} {after}")
        elif before >= 800 and after > before:
            problems.append(f"存量 ≥800 行文件增长: {name} {before} -> {after}")
        elif after > int(baseline[name] * 1.05):
            problems.append(f"超过布局台账上限: {name} {baseline[name]} -> {after}")
    return problems


def required_tests(rows: dict[str, list[dict]], required: dict[str, dict[str, int]]) -> list[str]:
    problems = []
    for project, classes in required.items():
        for name, count in classes.items():
            passed = sum(row["outcome"] == "Passed" and f".{name}." in row["name"] for row in rows.get(project, []))
            if passed < count:
                problems.append(f"{project}: {name} 通过 {passed}，应不少于 {count}")
    return problems


def classify_strict(errors: list[str], exit_code: int) -> tuple[str, list]:
    """只豁免已批准集合，保留严格档 FAIL 明细。"""
    if not isinstance(errors, list) or not all(isinstance(error, str) for error in errors):
        raise EvidenceError("严格档错误列表格式无效")
    if type(exit_code) is not int or exit_code != int(bool(errors)):
        raise EvidenceError(f"严格档退出码 {exit_code} 与 {len(errors)} 条错误不一致")
    if not errors:
        return PASS, ["严格档零错误"]
    counts = dict.fromkeys(STRICT_BASELINE, 0)
    identities = []
    for error in errors:
        for label, pattern in STRICT_KNOWN.items():
            if match := pattern.match(error):
                counts[label] += int(match[1]) if label == "既有覆盖缺口" else 1
                identities.append(re.sub(r" \([^()\n]+:\d+\)$", "", error))
                break
        else:
            raise GateFailure([error])
    changed = {label: (STRICT_BASELINE[label], n) for label, n in counts.items() if n != STRICT_BASELINE[label]}
    detail = [counts, f"与基线数量不同（基线, 本次）: {changed}" if changed else "数量与基线相同"]
    if common.sha256_bytes("\n".join(sorted(identities)).encode()) == APPROVED_STRICT_SHA256:
        return REGISTERED_ONLY, detail
    return FAIL, [*detail, "登记集合与维护者批准项不同"]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="action", required=True)
    for name in ("plan", "exec", "verify"):
        command = commands.add_parser(name)
        command.add_argument("--run-id", required=True)
        command.add_argument("--out", type=Path, required=True, help="仓库外的证据目录")
        if name == "plan":
            continue
        command.add_argument("--root", type=Path, required=True)
        command.add_argument("--candidate-sha", required=True)
        command.add_argument("--candidate-tree", required=True)
        if name == "exec":
            command.add_argument("--step", choices=list(steps("x", Path("."))), required=True)
            command.add_argument("--lock", type=Path, required=True)
            command.add_argument("--formal-config", type=Path, help="维护者决定的正式配置；缺少时阻断")
            command.add_argument("--execute", action="store_true")
        else:
            command.add_argument("--expected", type=Path, required=True)
            command.add_argument("--formal-config", type=Path, help="已有执行记录时必须提供")
            command.add_argument("--perf-out", type=Path, help="只能是 <out>/perf；省略时同样检查该目录")
            command.add_argument("--a8-accepted", type=Path)
            command.add_argument("--size-base", help="存量 ≥800 行文件只减不增的检查基线；默认候选提交的第一父提交")
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,80}", args.run_id):
        parser.error("--run-id 只能包含字母、数字、点、下划线和连字符")
    if args.action == "plan":
        print(json.dumps({"schema": SCHEMA, "status": PENDING, "steps": steps(args.run_id, args.out.resolve())},
                         ensure_ascii=False, indent=2))
        return 0
    try:
        if args.action == "exec":
            return execute(args)
        common.require_candidate(args.root, args.candidate_sha, args.candidate_tree)
        result = Verifier(args).verify()
    except (EvidenceError, OSError, KeyError, TypeError, ValueError) as exc:
        print(f"阻断: {exc}", file=sys.stderr)
        return 2
    common.write_json(args.out / "acceptance.json", result)
    print(json.dumps(result | {"digests": len(result["digests"])}, ensure_ascii=False, indent=2))
    return {PASS: 0, FAIL: 1, INVALID: 2}.get(result["overall"], 3)


if __name__ == "__main__":
    sys.exit(main())
