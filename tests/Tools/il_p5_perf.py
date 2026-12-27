#!/usr/bin/env python3
"""A1~A7 正式性能证据：计划、受控执行与按原始标准核验。

  plan      打印精确步骤；不执行任何命令，全部为 PENDING
  run       取得既有共享锁后，使用验收 build 步骤的候选产物，完整构建 P0，并逐次准入执行；须显式 --execute
  evaluate  只读取日志与 manifest，按 spec.md §3 的原始上限判定

整个测量是验收证据目录中的一个阶段：执行前写意图，成功、失败都写收据，只能执行一次，结果固定在 <证据目录>/perf。
没有正式配置、已有意图或换目录都会阻断；未授权的重测不能替换先前的失败。

A1~A5 只用同一次运行内的对照；A6、A7 与 P0 在同一台机器上交替执行。跨机器的数据不能合并。
返回码：0 全部达标；1 未达标；2 证据无效或被阻断；3 尚未执行或需要裁定。
"""
from __future__ import annotations

import argparse
import json
import math
import os
import re
import sys
import time
from pathlib import Path
from statistics import median

sys.dont_write_bytecode = True
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_config as formal  # noqa: E402
import il_p5_receipt as receipt  # noqa: E402
from il_p5_common import FAIL, INVALID, NEEDS_DECISION, PASS, PENDING, EvidenceError  # noqa: E402

SCHEMA = "o8.il-p5.perf/1"
P0_COMMIT = build.P0_COMMIT
P0_BUILD_LABEL = "build-p0"
RECEIPT = "perf-receipt.json"
PHASE = "perf-measure"
DIRECTORY = "perf"
TREES = {"evidence": [DIRECTORY]}
APP = "apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll"
BENCH = "Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll"
BINARIES = [f"{directory}/{name}.dll" for directory, names in (
    (str(Path(APP).parent), ("Old8Lang.App", "Old8Lang.Compiler", "Old8Lang.Runtime")),
    (str(Path(BENCH).parent), ("Old8Lang.Benchmarks", "Old8Lang.Compiler", "Old8Lang.Runtime")))
    for name in names]
COLD_SOURCE = "tests/TestFiles/Conformance/stage_2/b4_named_tuple_spread.old8"
COLD_MARKER = "B4_OK"
COLD_TIME = re.compile(r"^IL Compile Time : ([0-9.]+)ms$", re.M)
STEADY_RUNS, PAIRED_RUNS, COLD_RUNS = 3, 3, 5
HEADER = ["场景", "C# (ms)", "IL 特化 (ms)", "IL/C#", "IL 分配 (B)", "IL 动态 (ms)", "动态分配 (B)", "VM (ms)",
          "C# object 列表 (ms)", "C# object 分配 (B)"]
KB4 = 4096
# 场景 -> (标准, 耗时对照列, 倍数上限, 分配上限)。A6 两项在完整运行中只要求出现，判定用与 P0 的成对数据。
SCENARIOS = {
    "ArithmeticLoop_50k": ("A1", "csharp", 2.0, KB4),
    "FunctionCall_8Args_30k": ("A1", "csharp", 2.0, KB4),
    "ObjectFieldAndMethod_20k": ("A1", "csharp", 2.0, KB4),
    "PolymorphicDispatch_10k": ("A1", "csharp", 2.0, KB4),
    "ObjectCreateAndField_10k": ("A2", "csharp", 2.5, 40 * 10_000),
    "CollectionList_10k": ("A3", "csharp_object", 2.0, None),
    "ClosureCall_8Captures_50k": ("A4", "csharp", 3.0, KB4),
    "ClosureCapturedDelegate_50k": ("A4", "csharp", 3.0, KB4),
    "ClosureCreateAndCall_10k": ("A5", "vm", 1.0, 200 * 10_000),
    "StringConcat_2k": ("A6", None, None, None),
    "ExceptionTryCatch_10k": ("A6", None, None, None),
}
PAIRED = ("StringConcat_2k", "ExceptionTryCatch_10k")
REGRESSION_LIMIT = 1.10


def steps() -> list[dict]:
    """全部测量步骤，顺序固定：偶数轮先 P0，奇数轮先候选。"""
    result = [{"label": f"steady-{i}", "side": "candidate", "command": ["dotnet", BENCH, "--il-steady"]}
              for i in range(STEADY_RUNS)]
    for i in range(COLD_RUNS):
        for side in ("p0", "candidate")[::1 if i % 2 == 0 else -1]:
            result.append({"label": f"cold-{i}-{side}", "side": side,
                           "command": ["dotnet", APP, "-il", COLD_SOURCE, "--no-cache"]})
    for scenario in PAIRED:
        for i in range(PAIRED_RUNS):
            for side in ("p0", "candidate")[::1 if i % 2 == 0 else -1]:
                result.append({"label": f"{scenario}-{i}-{side}", "side": side,
                               "command": ["dotnet", BENCH, "--il-steady", scenario]})
    return result


def pick(files: dict[str, dict]) -> dict[str, str]:
    return {name: files[name]["sha256"] for name in BINARIES}


def prepare(args: argparse.Namespace, acceptance: Path, out: Path, roots: dict[str, Path], candidate: dict,
            config: formal.FormalConfig) -> tuple[dict, dict]:
    """写意图之前的全部前置条件；返回候选构建收据与写入意图的状态。"""
    if (current := receipt.state(acceptance, PHASE)) != "NEW":
        raise EvidenceError(f"{current}：本次验收已开始过性能测量，不能重测；原始样本与结果保留在 {out}")
    if os.path.lexists(out):
        raise EvidenceError(f"输出目录已存在，不覆盖既有证据: {out}")
    common.require_candidate(roots["candidate"], candidate["sha"], candidate["tree"])
    built = build.load_build(acceptance, candidate, args.run_id, config)
    if built["host"] != common.host_identity():
        raise EvidenceError("候选不是在本机构建的，不能与 P0 比较")
    if build.snapshot(roots["candidate"]) != built["binaries"]:
        raise EvidenceError("候选产物与构建收据不符")
    build.require_clean_outputs(roots["p0"])
    if problems := common.source_mismatches(roots["p0"], roots["candidate"], P0_COMMIT, ignore_outputs=False):
        raise EvidenceError(f"P0 目录与 {P0_COMMIT} 不一致: {problems[:5]}")
    if (roots["p0"] / COLD_SOURCE).read_bytes() != (roots["candidate"] / COLD_SOURCE).read_bytes():
        raise EvidenceError("两侧冷编译源码不同")
    # 分别在两个构建目录中实际查询；父目录 global.json 不同会在这里暴露。
    toolchains = {side: formal.require_toolchain(config, root) for side, root in roots.items()}
    if toolchains["candidate"] != built["toolchainBefore"] or not formal.same_toolchain(toolchains["candidate"], toolchains["p0"]):
        raise EvidenceError("候选与 P0 的实际工具链不同")
    return built, {"runId": args.run_id, "candidate": candidate, "formalConfigSha256": config.sha256, "host": built["host"],
                   "candidateBuildSha256": common.sha256_file(receipt.receipt_path(acceptance, "build")),
                   "p0Root": str(roots["p0"]), "toolchainBefore": toolchains}


def run(args: argparse.Namespace) -> int:
    acceptance: Path = args.acceptance_out.resolve()
    out = acceptance / DIRECTORY
    roots = {"candidate": args.candidate_root.resolve(), "p0": args.p0_root.resolve()}
    if not args.execute:
        raise EvidenceError("未指定 --execute：正式性能只在获准的低负载窗口执行")
    identity = {"sha": args.candidate_sha, "tree": args.candidate_tree}
    config = formal.load(getattr(args, "formal_config", None))
    config.bind(identity, args.run_id, acceptance, args.lock.resolve())
    if args.acceptance_out.is_symlink() or any(acceptance == root or root in acceptance.parents for root in roots.values()):
        raise EvidenceError("证据目录不能是符号链接，也不能位于被测源码内")
    if args.p0_root.is_symlink() or any((parent / ".git").exists() for parent in (roots["p0"], *roots["p0"].parents)):
        raise EvidenceError("P0 目录须由 il_p5_build.py export-p0 导出到 git 仓库之外")
    with common.shared_lock(args.lock):
        built, state = prepare(args, acceptance, out, roots, identity, config)
        intent = receipt.begin(acceptance, PHASE, state)
        manifest = {"schema": SCHEMA, "status": "RUNNING", "p0Commit": P0_COMMIT, "candidate": identity, "runId": args.run_id,
                    "formalConfigSha256": config.sha256, "candidateBuildSha256": state["candidateBuildSha256"],
                    "host": built["host"], "coldSourceSha256": common.sha256_file(roots["candidate"] / COLD_SOURCE),
                    "p0OutputsBefore": [], "builds": [], "steps": []}
        start = time.time()
        out.mkdir()
        try:
            measure(out, roots, built, config, manifest, state["toolchainBefore"])
            common.require_candidate(roots["candidate"], args.candidate_sha, args.candidate_tree)
            manifest["hostAfter"] = common.host_identity()
            manifest["status"] = "MEASURED"
        except (EvidenceError, OSError, KeyError, TypeError, ValueError) as exc:
            manifest.update(status="BLOCKED", error=f"{type(exc).__name__}: {exc}")
        finally:
            manifest["finishedAt"] = time.time()
            common.write_json(out / "manifest.json", manifest)
            # 仍持锁时冻结全部日志与 manifest；失败的样本同样保留，此后任何增减或改动都会被发现。
            names = sorted(path.name for path in out.iterdir())
            receipt.create(out / RECEIPT, {"schema": SCHEMA, "candidate": identity, "runId": args.run_id,
                                           "files": {name: common.sha256_file(out / name) for name in names}})
            digest = receipt.create(receipt.receipt_path(acceptance, PHASE), intent | {
                "schema": SCHEMA, "state": "FINISHED", "outcome": manifest["status"], "start": start, "end": time.time(),
                "frozen": receipt.freeze({"evidence": acceptance}, TREES, start),
                "intentSha256": common.sha256_file(receipt.intent_path(acceptance, PHASE))})
    print(json.dumps({"phase": PHASE, "outcome": manifest["status"], "error": manifest.get("error"), "receiptSha256": digest},
                     ensure_ascii=False))
    return report(evaluate_formal(acceptance, config, identity, args.run_id, built), acceptance / "perf-report.json")


def measure(out: Path, roots: dict[str, Path], built: dict, config: formal.FormalConfig, manifest: dict, before: dict) -> None:
    """构建 P0 并按固定顺序测量；任何一步失败都抛出，由调用者写入失败收据。"""
    step = config.run(P0_BUILD_LABEL, build.BUILD_COMMAND, roots["p0"], out)
    manifest["builds"].append(step | {"side": "p0"})
    if problems := build.log_problems(step["command"], common.read_log(out, step)):
        raise EvidenceError(f"P0 构建不可用: {problems}")
    manifest["p0Restore"] = formal.restore_identity(roots["p0"])
    if problems := formal.restore_problems(config, manifest["p0Restore"]):
        raise EvidenceError(f"P0 还原配置不符: {problems}")
    files = {"candidate": built["binaries"], "p0": build.snapshot(roots["p0"])}
    manifest["identities"] = files
    manifest["binariesBefore"] = {side: pick(items) for side, items in files.items()}
    for planned in steps():
        admission = common.admit()
        step = config.run(planned["label"], planned["command"], roots[planned["side"]], out)
        manifest["steps"].append(step | {"side": planned["side"], "admission": admission, "loadAfter": common.busy_sample()})
        common.write_json(out / "manifest.json", manifest)
        if step["exitCode"] != 0:
            raise EvidenceError(f"测量失败: {planned['label']}")
    after = {side: build.snapshot(root) for side, root in roots.items()}
    if after != files:
        raise EvidenceError("测量期间产物发生变化")
    manifest["binariesAfter"] = {side: pick(items) for side, items in after.items()}
    if problems := common.source_mismatches(roots["p0"], roots["candidate"], P0_COMMIT):
        raise EvidenceError(f"测量后 P0 源码发生变化: {problems[:5]}")
    manifest["toolchains"] = {"before": before, "after": {side: formal.observe(config, root) for side, root in roots.items()}}
    if manifest["toolchains"]["after"] != before:
        raise EvidenceError("测量期间实际工具链发生变化")


def provenance_problems(out: Path, manifest: dict) -> list[str]:
    """核对测量的来源：冻结清单、P0 完整构建、两侧产物身份、环境变量与负载记录。"""
    frozen = common.load_json(out / RECEIPT)
    actual = {path.name: common.sha256_file(path) for path in out.iterdir() if path.name not in {RECEIPT, "perf-report.json"}}
    problems = [f"测量目录的文件与收据不符: {name}" for name in sorted(actual.keys() | frozen["files"].keys())
                if actual.get(name) != frozen["files"].get(name)]
    if (frozen["candidate"], frozen["runId"]) != (manifest["candidate"], manifest["runId"]):
        problems.append("收据与 manifest 的身份不符")
    expected_files = {"manifest.json", f"{P0_BUILD_LABEL}.log", *(f"{step['label']}.log" for step in steps())}
    if set(actual) != expected_files:
        problems.append(f"测量目录的文件集合不符: {sorted(set(actual) ^ expected_files)}")
    builds, measured = manifest["builds"], manifest["steps"]
    if [(b["label"], b["side"]) for b in builds] != [(P0_BUILD_LABEL, "p0")] or manifest["p0OutputsBefore"] != []:
        return [*problems, "P0 不是从无 bin/obj 的目录恰好构建一次"]
    problems += build.log_problems(builds[0]["command"], common.read_log(out, builds[0]))
    if builds[0]["end"] > measured[0]["start"] or builds[0]["cwd"] != next(s["cwd"] for s in measured if s["side"] == "p0"):
        problems.append("P0 构建晚于测量，或不在测量使用的目录")
    files = manifest["identities"]
    for side in ("p0", "candidate"):
        problems += [f"{side}: {problem}" for problem in build.snapshot_problems(files[side])]
        if not problems and pick(files[side]) != manifest["binariesBefore"][side]:
            problems.append(f"{side}: 可执行文件与产物清单不符")
    if not problems:
        problems += [f"两侧 {name} 的 MVID 相同，P0 来源可疑" for name in BINARIES
                     if name.endswith(("Old8Lang.Compiler.dll", "Old8Lang.Runtime.dll"))
                     and files["p0"][name]["mvid"] == files["candidate"][name]["mvid"]]
    environments = [step.get("effectiveEnvironment") for step in [*builds, *measured]]
    problems += common.environment_problems(environments[0], {})
    if any(environment != environments[0] for environment in environments):
        problems.append("各步骤的环境变量不同")
    problems += [f"缺少结束时的负载记录: {step['label']}" for step in measured
                 if not isinstance((step.get("loadAfter") or {}).get("busyPercent"), (int, float))]
    return problems


def evaluate_frozen(out: Path, sha: str, tree: str) -> dict:
    """核对测量目录自身的来源与冻结清单，再按原始标准判定。目录存在却不完整时为 INVALID，不是 PENDING。

    只检查目录内部；正式结论必须来自 evaluate_formal，它另外核对阶段收据、正式配置与候选构建。
    """
    result = evaluate(out, sha, tree)
    if not out.exists():
        return result
    try:
        problems = provenance_problems(out, common.load_json(out / "manifest.json"))
    except (EvidenceError, OSError, KeyError, TypeError, ValueError, IndexError, AttributeError, StopIteration) as exc:
        problems = [f"{type(exc).__name__}: {exc}"]
    if problems:
        result["gates"] = dict.fromkeys(result["gates"], INVALID)
        result["problems"] += problems
    return result


def formal_problems(acceptance: Path, config: formal.FormalConfig | None, candidate: dict, run_id: str, built: dict | None) -> list[str]:
    """阶段收据、正式配置、候选构建与两侧实际工具链的对账。"""
    phase = receipt.load(acceptance, PHASE)
    if phase is None:
        return ["存在性能目录，但没有执行意图与收据，来源不明"] if os.path.lexists(acceptance / DIRECTORY) else []
    if phase.get("outcome") != "MEASURED":
        return [f"性能测量以 {phase.get('outcome')} 结束；失败结果保留，不能重测替换"]
    if config is None or built is None:
        return ["没有与性能收据对应的正式配置或候选构建"]
    problems = receipt.frozen_problems(phase["frozen"], {"evidence": acceptance}, TREES)
    build_digest = common.sha256_file(receipt.receipt_path(acceptance, "build"))
    expected = {"candidate": candidate, "runId": run_id, "formalConfigSha256": config.sha256, "candidateBuildSha256": build_digest,
                "host": built["host"]}
    manifest = common.load_json(acceptance / DIRECTORY / "manifest.json")
    for name, record in (("收据", phase), ("manifest", manifest)):
        problems += [f"{name} 的 {key} 与本次验收不符" for key, value in expected.items() if record.get(key) != value]
    before, after = manifest["toolchains"]["before"], manifest["toolchains"]["after"]
    if before != after or before != phase["toolchainBefore"] or before["candidate"] != built["toolchainBefore"]:
        problems.append("测量前后或构建时的实际工具链不同")
    if not formal.same_toolchain(before["candidate"], before["p0"]):
        problems.append("候选与 P0 的实际工具链不同")
    problems += formal.toolchain_problems(config, before["p0"], Path(phase["p0Root"]))
    problems += formal.restore_problems(config, manifest["p0Restore"])
    if {k: v for k, v in manifest["p0Restore"].items() if k not in {"props", "assets"}} != \
            {k: v for k, v in built["restore"].items() if k not in {"props", "assets"}}:
        problems.append("候选与 P0 使用的 NuGet 缓存或来源不同")
    if manifest["identities"]["candidate"] != built["binaries"]:
        problems.append("性能测量使用的产物不是本次正式构建的产物")
    directories = {"candidate": before["candidate"]["cwd"], "p0": phase["p0Root"]}
    for step in [*manifest["builds"], *manifest["steps"]]:
        problems += [f"{step['label']}: {problem}" for problem in config.step_problems(step)]
        if step["cwd"] != directories[step["side"]]:
            problems.append(f"{step['label']}: 工作目录不是记录工具链的目录")
    if phase["start"] < built["end"] or manifest["builds"][0]["start"] < phase["start"]:
        problems.append("性能阶段早于候选构建，或 P0 构建早于本阶段")
    return problems


def evaluate_formal(acceptance: Path, config: formal.FormalConfig | None, candidate: dict, run_id: str, built: dict | None) -> dict:
    """正式性能结论的唯一来源。没有意图也没有目录时为 PENDING；其余任何缺口都是 INVALID。"""
    result = evaluate_frozen(acceptance / DIRECTORY, candidate["sha"], candidate["tree"])
    try:
        problems = formal_problems(acceptance, config, candidate, run_id, built)
    except (EvidenceError, OSError, KeyError, TypeError, ValueError, IndexError, AttributeError) as exc:
        problems = [f"{type(exc).__name__}: {exc}"]
    if problems:
        result["gates"] = dict.fromkeys(result["gates"], INVALID)
        result["problems"] += problems
    return result


def parse_table(text: str) -> dict[str, dict[str, float | None]]:
    rows: dict[str, dict[str, float | None]] = {}
    table = [[cell.strip() for cell in line.strip().strip("|").split("|")] for line in text.splitlines() if line.startswith("|")]
    if len(table) < 3 or table[0] != HEADER:
        raise EvidenceError("稳态报告表头不符或没有数据")
    for cells in table[2:]:
        if len(cells) != len(HEADER) or cells[0] in rows:
            raise EvidenceError(f"稳态报告行无效或重复: {cells[:1]}")
        try:
            numbers = [None if cell == "—" else float(cell.replace(",", "")) for cell in cells[1:]]
        except ValueError as exc:
            raise EvidenceError(f"稳态报告数值无效: {cells[0]}") from exc
        if any(n is not None and not (math.isfinite(n) and n > 0) for n in numbers) or None in numbers[:7]:
            raise EvidenceError(f"稳态报告数值缺失或非正: {cells[0]}")
        rows[cells[0]] = dict(zip(
            ("csharp", "typed", "ratio", "alloc", "dynamic", "dynamic_alloc", "vm", "csharp_object", "csharp_object_alloc"), numbers))
    return rows


def worst(statuses: list[str]) -> str:
    if unknown := set(statuses) - {INVALID, FAIL, PENDING, NEEDS_DECISION, PASS}:
        raise EvidenceError(f"未知状态不能参与汇总: {sorted(unknown)}")
    return next((s for s in (INVALID, FAIL, PENDING, NEEDS_DECISION) if s in statuses), PASS if statuses else PENDING)


def judge_steady(runs: list[dict[str, dict]]) -> list[dict]:
    """三次运行逐次判定，任何一次超过上限即未达标；不取平均、不挑选最好的一次。"""
    results = []
    for name, (gate, column, limit, alloc_limit) in SCENARIOS.items():
        if column is None:
            continue
        rows = [run[name] for run in runs]
        if any(row[column] is None for row in rows):
            raise EvidenceError(f"{name} 缺少对照列 {column}")
        ratios = [row["typed"] / row[column] for row in rows]
        allocations = [row["alloc"] for row in rows]
        status, note = (PASS if all(r <= limit for r in ratios) else FAIL), ""
        if gate == "A3":
            relative = [row["alloc"] / row["csharp_object_alloc"] for row in rows]
            note = f"分配为对照的 {[round(r, 4) for r in relative]} 倍"
            if any(r > 1.1 for r in relative):
                status = FAIL
        elif any(a > alloc_limit for a in allocations):
            # A2 的“40 B/对象”未写明是否含整次执行的固定开销；P4 接受了约 2 KB。不替维护者放宽，也不隐藏。
            excess = max(allocations) - alloc_limit
            if gate == "A2" and excess <= KB4:
                status = worst([status, NEEDS_DECISION])
                note = f"超出 40 B × 10,000 共 {excess:.0f} B，须确认按每次执行的固定开销处理（P4 先例为 2,064 B）"
            else:
                status = FAIL
        results.append({"gate": gate, "scenario": name, "status": status, "ratios": [round(r, 4) for r in ratios],
                        "limit": limit, "comparator": column, "allocations": allocations,
                        "allocationLimit": "1.1 × csharp_object" if gate == "A3" else alloc_limit, "note": note})
    return results


def judge_paired(gate: str, name: str, p0: list[float], new: list[float], p0_alloc=None, new_alloc=None) -> dict:
    ratio = median(new) / median(p0)
    ok = ratio <= REGRESSION_LIMIT and (p0_alloc is None or median(new_alloc) <= median(p0_alloc))
    return {"gate": gate, "scenario": name, "status": PASS if ok else FAIL, "p0": p0, "candidate": new,
            "medianRatio": round(ratio, 5), "limit": REGRESSION_LIMIT, "p0Allocations": p0_alloc, "allocations": new_alloc}


def evaluate(out: Path, sha: str, tree: str) -> dict:
    result = {"schema": SCHEMA, "candidate": {"sha": sha, "tree": tree}, "gates": {f"A{i}": PENDING for i in range(1, 8)},
              "scenarios": [], "problems": []}
    if not (out / "manifest.json").is_file():
        result["problems"].append("没有 manifest.json：正式性能尚未执行")
        return result
    try:
        manifest = common.load_json(out / "manifest.json")
        result["manifestSha256"] = common.sha256_file(out / "manifest.json")
        check_manifest(manifest, sha, tree)
        logs = {step["label"]: common.read_log(out, step) for step in manifest["steps"]}
        steady = [parse_table(logs[f"steady-{i}"]) for i in range(STEADY_RUNS)]
        if any(set(run) != set(SCENARIOS) for run in steady):
            raise EvidenceError("稳态运行没有恰好覆盖 11 个场景")
        result["scenarios"] = judge_steady(steady)
        for name in PAIRED:
            sides = {side: [parse_table(logs[f"{name}-{i}-{side}"]) for i in range(PAIRED_RUNS)] for side in ("p0", "candidate")}
            if any(set(run) != {name} for runs in sides.values() for run in runs):
                raise EvidenceError(f"{name} 的成对日志包含其他场景")
            values = {side: ([run[name]["typed"] for run in runs], [run[name]["alloc"] for run in runs])
                      for side, runs in sides.items()}
            result["scenarios"].append(judge_paired("A6", name, values["p0"][0], values["candidate"][0],
                                                    values["p0"][1], values["candidate"][1]))
        cold = {side: [parse_cold(logs[f"cold-{i}-{side}"]) for i in range(COLD_RUNS)] for side in ("p0", "candidate")}
        if len({output for runs in cold.values() for output, _ in runs}) != 1:
            raise EvidenceError("冷编译程序输出在两侧不一致")
        result["scenarios"].append(judge_paired("A7", "cold-no-cache", *([time for _, time in cold[s]] for s in ("p0", "candidate"))))
    except (EvidenceError, KeyError, TypeError, ValueError, IndexError) as exc:
        result["gates"] = dict.fromkeys(result["gates"], INVALID)
        result["problems"].append(f"{type(exc).__name__}: {exc}")
        return result
    for gate in result["gates"]:
        result["gates"][gate] = worst([row["status"] for row in result["scenarios"] if row["gate"] == gate])
    return result


def parse_cold(text: str) -> tuple[str, float]:
    body = text.split("\n", 1)[1]
    times = COLD_TIME.findall(body)
    if COLD_MARKER not in body or len(times) != 1 or float(times[0]) <= 0:
        raise EvidenceError("冷编译日志缺少完成标记或编译耗时")
    return body.split(COLD_MARKER)[0], float(times[0])


def check_manifest(manifest: dict, sha: str, tree: str) -> None:
    if manifest["schema"] != SCHEMA or manifest["status"] != "MEASURED":
        raise EvidenceError(f"manifest 未完成: {manifest.get('status')} {manifest.get('error', '')}")
    if manifest["candidate"] != {"sha": sha, "tree": tree} or manifest["p0Commit"] != P0_COMMIT:
        raise EvidenceError("manifest 的候选或 P0 身份不符")
    if manifest["host"] != manifest["hostAfter"]:
        raise EvidenceError("测量期间主机或运行时配置发生变化")
    before = manifest["binariesBefore"]
    if before != manifest["binariesAfter"] or any(set(before[side]) != set(BINARIES) for side in ("p0", "candidate")):
        raise EvidenceError("测量期间可执行文件发生变化或清单不完整")
    if any(before["p0"][name] == before["candidate"][name] for name in BINARIES if name.endswith("Old8Lang.Compiler.dll")):
        raise EvidenceError("两侧编译器程序集相同，来源可疑")
    actual, planned = manifest["steps"], steps()
    if [(s["label"], s["side"], s["command"]) for s in actual] != [(s["label"], s["side"], s["command"]) for s in planned]:
        raise EvidenceError("步骤缺失、多余或没有按规定交替")
    if len({step["cwd"] for step in actual}) != 2 or any(
            len({step["cwd"] for step in actual if step["side"] == side}) != 1 for side in ("p0", "candidate")):
        raise EvidenceError("两侧工作目录混用")
    for previous, current in zip(actual, actual[1:]):
        if current["start"] < previous["end"]:
            raise EvidenceError("步骤时间重叠")
    if any(not 0 <= step["admission"]["busyPercent"] < common.MAX_BUSY_PERCENT for step in actual):
        raise EvidenceError("存在未经低负载准入的步骤")


def report(result: dict, path: Path | None) -> int:
    if path is not None:
        common.write_json(path, result)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return {PASS: 0, FAIL: 1, INVALID: 2}.get(worst(list(result["gates"].values())), 3)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="action", required=True)
    commands.add_parser("plan")
    for name in ("run", "evaluate"):
        command = commands.add_parser(name)
        command.add_argument("--candidate-sha", required=True)
        command.add_argument("--candidate-tree", required=True)
        command.add_argument("--acceptance-out", type=Path, required=True, help="含 step-build.json 的证据目录；结果固定写入其中的 perf")
        command.add_argument("--run-id", required=True)
        command.add_argument("--formal-config", type=Path, help="维护者决定的正式配置；缺少时阻断")
        if name == "run":
            command.add_argument("--candidate-root", type=Path, required=True)
            command.add_argument("--p0-root", type=Path, required=True, help="由 il_p5_build.py export-p0 导出的全新目录")
            command.add_argument("--lock", type=Path, required=True)
            command.add_argument("--execute", action="store_true")
    args = parser.parse_args()
    if args.action == "plan":
        print(json.dumps({"schema": SCHEMA, "status": PENDING, "p0Commit": P0_COMMIT, "p0Build": build.BUILD_COMMAND,
                          "formalConfig": NEEDS_DECISION,
                          "steps": steps()}, ensure_ascii=False, indent=2))
        return 0
    try:
        if args.action == "run":
            return run(args)
        acceptance, candidate = args.acceptance_out.resolve(), {"sha": args.candidate_sha, "tree": args.candidate_tree}
        config = formal.load(args.formal_config)
        config.bind(candidate, args.run_id, acceptance)
        built = build.load_build(acceptance, candidate, args.run_id, config)
        return report(evaluate_formal(acceptance, config, candidate, args.run_id, built), None)
    except (EvidenceError, OSError, KeyError) as exc:
        print(f"阻断: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
