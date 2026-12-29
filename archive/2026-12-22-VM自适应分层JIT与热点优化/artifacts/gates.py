#!/usr/bin/env python3
"""G1–G7 判定。逐项输出 通过 / 不通过 / 证据不足 / 数据无效，任何缺口都不会得到退出码 0。

退出码：0 全部通过；1 有不通过；2 仅有证据不足；3 缺项、重复、数值非法、结果错误或样本不足；
4 提交、摘要、DLL、参数或环境不一致。优先级 4、3、1、2、0。超时由外层返回 124。

用法：gates.py --gates G1[,G2...] [--run <M1–M3 目录>] [--m4 <M4 目录>] [--soak <M5 目录>]...
               [--root <仓库>] [--out verdict.json] [--g4-arm adaptive|shared-osr]
      gates.py --compare 新:参照[,新:参照] --run <目录>     归因对照，与 G1 同一规则（5%），不构成门禁结论
只列入 --gates 的门禁参与总结，其余标为未执行。--root 要求候选的实现与测量摘要等于该工作树。
--g4-arm 默认 adaptive，旧调用不变；显式 shared-osr 时 G4/M4 改用 shared-osr 真实 arm 与显式 SharedOsr
构建，G3 另按原规则验证 shared-osr，G7 另要求 shared-osr 固定与轮换长测。
"""
from __future__ import annotations

import argparse
import csv
import json
import math
import re
import statistics
import sys
from pathlib import Path

from gate_identity import (
    APP_DLL_NAME, VM_DLL_NAME, read_actual_policy, same_build_identity, sha256, source_identity, verify_build,
)
from gate_rules import (
    COLD_SCENARIOS, DEFAULT_MINIMUM_PROCESSES, EXIT_INVALID, EXTERNAL_CPU_LIMIT, FAIL, G4_ARMS, G4_M4_ARMS, GATES,
    INSUFFICIENT, INVALID, M4_FORMATS, M4_LOADS, M4_MINIMUM_RUNS, METRICS, MINIMUM_PROCESSES, PASS, ROUNDS, SCENARIOS,
    SEQUENCE_LENGTH, SOAK_ALLOCATION_NOISE, SOAK_MODES, SOAK_POLICY_MARKERS, SOAK_REQUIRED, SOAK_SAMPLES, SOAK_SECONDS,
    SOAK_TRACKED_LIMIT, compare, comparisons, exit_code, required_arms, soak_required)
from gate_sampling import run_id

COUNTERS = ("M1Jit", "M3Jit", "M3ConstructJit")
# M5 证据格式，与 VmTieringSoakRunner 写出的表头逐列一致；旧格式没有宿主与逐次分配证据，一律按数据无效处理。
SOAK_COLUMNS = ("seconds", "iterations", "allocated", "natural_heap", "surviving", "working_set", "alive_vms",
                "max_tracked", "hosts_created", "hosts_checked", "alive_hosts", "alive_catalogs", "alive_dsl")
SOAK_SEGMENT_COLUMNS = ("sample", "scenario", "spec", "jit_mode", "vms", "hot_compiles", "hot_delegates")
# 逐次分配：某采样段内，各虚拟机第 call 次调用中分配恰为 bytes 的有 count 次。不含任何汇总，不丢失单次调用。
SOAK_CALL_COLUMNS = ("sample", "scenario", "call", "bytes", "count")
SOAK_REFERENCE = "eager"
SOAK_SCENARIOS = ("ArithmeticLoop_10", "SmallCalls_10", "ExceptionDense_1k", "ReceiverPhases_9k")
# 每个虚拟机调用 40 次：前 20 次预热，后 20 次为热调用。
SOAK_WARM_CALLS, SOAK_CALLS = 20, 40
REQUIRED_FIELDS = ("RunId", "ExternalCpu", "ExitCode", "Expected", "Result", "M2JitBefore", "M2JitAfter", *COUNTERS)


def finite(value: object, positive: bool = True) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value) and \
        (value > 0 if positive else value >= 0)


class Verdict:
    """累积判定项、无效原因与身份不符原因。"""

    def __init__(self) -> None:
        self.items: list[dict] = []
        self.invalid: list[str] = []
        self.mismatches: list[str] = []
        self.runs: list[dict] = []

    def add(self, gate: str, name: str, status: str, detail: str, **extra: object) -> None:
        self.items.append({"gate": gate, "name": name, "status": status, "detail": detail, **extra})

    def check(self, gate: str, name: str, passed: bool, detail: str) -> None:
        self.add(gate, name, PASS if passed else FAIL, detail)


def read_json(path: Path, verdict: Verdict) -> object | None:
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        verdict.invalid.append(f"{path} 无法读取：{error}")
        return None


def check_run(folder: Path, verdict: Verdict, current: dict | None) -> dict | None:
    """核对一次采样的登记：摘要自洽、磁盘 DLL 未变、候选源码等于当前工作树、负载上限未放宽。"""
    run = read_json(folder / "run.json", verdict)
    if not isinstance(run, dict):
        return None
    missing = {"id", "kind", "builds", "arms", "scenarios", "processes", "parameters", "environment"} - run.keys()
    if missing:
        verdict.invalid.append(f"{folder}/run.json 缺少 {'、'.join(sorted(missing))}")
        return None
    if run_id(run) != run["id"]:
        verdict.mismatches.append(f"{folder}/run.json 的内容与登记摘要不符")
    for label, build in run["builds"].items():
        verdict.mismatches += verify_build(label, build)
        if current and label != "baseline":
            for group in ("implementation", "measurement"):
                if build["digests"][group] != current["digests"][group]:
                    verdict.mismatches.append(f"{label} 的 {group} 摘要与当前工作树不符")
            if build["commit"] != current["commit"]:
                verdict.mismatches.append(f"{label} 的提交 {build['commit']} 与当前 {current['commit']} 不符")
        if label == "baseline" and current is not None:
            baseline_source = Path(build.get("source", "")).resolve()
            current_source = Path(current.get("root", "")).resolve()
            if current.get("root") and baseline_source == current_source:
                verdict.mismatches.append(f"{folder} 的 baseline 来自候选工作树，不能同候选自比")
            candidate = run["builds"].get("candidate")
            if isinstance(candidate, dict) and baseline_source == Path(candidate.get("source", "")).resolve():
                verdict.mismatches.append(f"{folder} 的 baseline 与 candidate 使用同一源码目录")
    if run["parameters"].get("externalCpuLimit", 0) > EXTERNAL_CPU_LIMIT:
        verdict.mismatches.append(f"{folder} 采样时放宽了外部负载上限")
    verdict.runs.append({"folder": str(folder), "id": run["id"], "kind": run["kind"], "processes": run["processes"]})
    return run


def check_environments(verdict: Verdict, environments: list[tuple[Path, dict]]) -> None:
    for folder, value in environments[1:]:
        changed = [k for k in value if value[k] != environments[0][1].get(k)]
        if changed:
            verdict.mismatches.append(f"{folder} 与 {environments[0][0]} 的环境不同：{'、'.join(changed)}")


def sample_problems(sample: dict, run: dict | None) -> tuple[list[str], list[str]]:
    """返回 (数据无效原因, 身份不符原因)。"""
    missing = [field for field in REQUIRED_FIELDS if field not in sample]
    problems = [f"缺少字段 {'、'.join(missing)}"] if missing else []
    rounds = run["parameters"].get("rounds", ROUNDS) if run else ROUNDS
    for field in (*METRICS.values(), "M1AllocatedBytes", "M2AllocatedBytes", "M2SequenceMs"):
        values = sample.get(field)
        expected = SEQUENCE_LENGTH if field == "M2SequenceMs" else rounds
        if not isinstance(values, list) or len(values) != expected:
            problems.append(f"{field} 样本数不是 {expected}")
        elif not all(finite(v, positive=field.endswith("Ms")) for v in values):
            problems.append(f"{field} 含非法数值")
    if missing:
        return problems, []
    if rounds < ROUNDS:
        problems.append(f"每进程只有 {rounds} 轮，少于 {ROUNDS}")
    if sample["ExitCode"] != 0:
        problems.append(f"子进程退出码 {sample['ExitCode']}")
    if sample["Result"] != sample["Expected"]:
        problems.append(f"结果错误：期望 {sample['Expected']}，实际 {sample['Result']}")
    if not finite(sample["ExternalCpu"], positive=False) or sample["ExternalCpu"] > EXTERNAL_CPU_LIMIT:
        problems.append(f"外部负载 {sample['ExternalCpu']} 超限或缺失")
    mismatches = []
    if run:
        if sample["RunId"] != run["id"]:
            mismatches.append("样本属于另一次采样")
        arm = run["arms"].get(sample["Policy"], {})
        # 改动前的程序没有计数器，必须是“不适用”而不是 0。
        if arm.get("build") == "baseline":
            if any(sample[field] is not None for field in (*COUNTERS, "M2JitBefore", "M2JitAfter")):
                problems.append("基线没有计数器，编译次数应为不适用")
        elif any(not isinstance(sample[f], list) or len(sample[f]) != rounds for f in COUNTERS) or \
                not sample["M2JitBefore"] or not sample["M2JitAfter"]:
            problems.append("缺少逐轮编译次数")
        else:
            if arm.get("policy") in ("eager", "eager-host") and sample["M2JitAfter"]["Mode"] != "Eager":
                mismatches.append(f"策略应为 Eager，实际 {sample['M2JitAfter']['Mode']}")
            if sample["Policy"] == "shared-osr" or arm.get("policy") == "shared-osr":
                if arm.get("build") != "candidate" or sample["Policy"] != "shared-osr" or \
                        arm.get("policy") != "shared-osr":
                    mismatches.append(
                        f"shared-osr 登记必须为 candidate/shared-osr，实际 {arm.get('build')}/{arm.get('policy')}"
                        f"（样本 arm {sample['Policy']}）")
                elif sample["M2JitAfter"].get("Mode") != "Adaptive":
                    mismatches.append(f"shared-osr 实际模式应为 Adaptive，实际 {sample['M2JitAfter'].get('Mode')}")
                elif any(counter.get("Mode") != "Adaptive"
                         for field in COUNTERS for counter in sample[field]):
                    mismatches.append("shared-osr 的逐轮编译计数实际模式不是 Adaptive")
                diagnostics = sample.get("Diagnostics")
                if not isinstance(diagnostics, str) or not diagnostics.startswith("Adaptive ") or \
                        "policy=shared-osr" not in diagnostics or \
                        "adopted=" not in diagnostics or "osr=" not in diagnostics:
                    mismatches.append("shared-osr 样本缺少实际标记 policy=shared-osr 或 adopted=/osr=")
                elif sample["Scenario"] == "SingleLongLoop_1M":
                    osr = re.search(r"\bosr=(\d+)\b", diagnostics)
                    if osr is None or int(osr.group(1)) < 1:
                        mismatches.append("SingleLongLoop_1M 的 shared-osr 样本没有实际循环入口替换标记")
    return problems, mismatches


class Samples:
    """一次 M1–M3 采样：核对覆盖与数据后按 (负载, 组) 索引。"""

    def __init__(self, folder: Path, verdict: Verdict, current: dict | None, arms: set[str], names: list[str]) -> None:
        self.by_key: dict[tuple[str, str], dict[int, dict]] = {}
        self.bad: dict[tuple[str, str], str] = {}
        self.run = check_run(folder, verdict, current)
        rows = read_json(folder / "samples.json", verdict)
        if not isinstance(rows, list):
            rows = []
        processes = self.run["processes"] if self.run else 0
        if self.run and self.run["kind"] != "m1-m3":
            verdict.invalid.append(f"{folder} 不是 M1–M3 采样")
        seen = set()
        for row in rows:
            key = (row.get("Scenario"), row.get("Policy"))
            identity = (*key, row.get("ProcessIndex"))
            label = "/".join(map(str, identity))
            problems, mismatches = sample_problems(row, self.run)
            if identity in seen:
                problems.append("重复样本")
            if self.run and (key[0] not in self.run["scenarios"] or key[1] not in self.run["arms"] or
                             identity[2] not in range(processes)):
                problems.append("不在登记的采样计划内")
            seen.add(identity)
            verdict.mismatches += [f"{label}：{m}" for m in mismatches]
            if problems:
                verdict.invalid.append(f"{label}：{'；'.join(problems)}")
                self.bad.setdefault(key, problems[0])
            self.by_key.setdefault(key, {})[identity[2]] = row
        for name in names:
            for arm in sorted(arms):
                found = self.by_key.get((name, arm), {})
                if self.run and set(found) != set(range(processes)):
                    self.bad.setdefault((name, arm), f"{arm} 有 {len(found)}/{processes} 个进程")
                elif not found:
                    self.bad.setdefault((name, arm), f"{arm} 没有样本")
        for name in names:
            results = {row.get("Result") for arm in arms for row in self.by_key.get((name, arm), {}).values()}
            if len(results) > 1:
                verdict.add("语义", name, FAIL, f"各组结果不一致：{results}")

    def medians(self, name: str, arm: str, field: str) -> dict[int, float] | None:
        """每个进程的进程内中位数；数据损坏到无法计算时返回 None。"""
        try:
            values = {i: statistics.median(row[field]) for i, row in self.by_key[name, arm].items()}
        except (KeyError, TypeError, statistics.StatisticsError):
            return None
        return values if values and all(finite(v, field.endswith("Ms")) for v in values.values()) else None


def judge_ratio(verdict: Verdict, samples: Samples, gate: str, rule: tuple, minimum: int) -> None:
    name, metric, new, old, limit = rule
    title = f"{name} {metric} {new}/{old}"
    left, right = (samples.medians(name, arm, METRICS[metric]) for arm in (new, old))
    if not left or not right or not left.keys() & right.keys():
        verdict.add(gate, title, INVALID, samples.bad.get((name, new)) or samples.bad.get((name, old)) or "缺少样本",
                    scenario=name, metric=metric)
        return
    result = compare(left, right, limit)
    detail = (f"{result['new']:.4f}/{result['reference']:.4f} ms，{result['ratio'] - 1:+.1%}（门槛 "
              f"{result['allowed'] - 1:+.1%}），配对区间 {result['interval'][0] - 1:+.1%}～{result['interval'][1] - 1:+.1%}，"
              f"离散 {result['spread'][0]:.0%}/{result['spread'][1]:.0%}，n={result['n']}")
    status = result.pop("status")
    if result["exceeded"] and not result["stable"]:
        detail += "，区间跨越门槛"
    reason = samples.bad.get((name, new)) or samples.bad.get((name, old))
    if not reason and result["n"] < minimum:
        reason = f"只有 {result['n']} 对进程，至少需要 {minimum}"
    if reason:
        status, detail = INVALID, f"{detail}；{reason}"
    verdict.add(gate, title, status, detail, scenario=name, metric=metric, **result)


def judge_counters(verdict: Verdict, samples: Samples, gate: str, g4_arm: str = "adaptive") -> None:
    """不依赖时钟的判据：观察模式的分配、冷脚本零编译、降级后不反复编译。"""
    def rows(name: str, arm: str) -> list[dict] | None:
        if (name, arm) in samples.bad:
            verdict.add(gate, f"{name} {arm} 计数", INVALID, samples.bad[name, arm])
            return None
        return list(samples.by_key[name, arm].values())

    if gate == "G2":
        for name in SCENARIOS:
            pair = [samples.medians(name, arm, "M2AllocatedBytes") for arm in ("observe", "off")]
            if not all(pair) or rows(name, "observe") is None or rows(name, "off") is None:
                continue
            new, old = (statistics.median(p.values()) for p in pair)
            verdict.check(gate, f"{name} 每次执行分配", new <= old, f"observe {new:.0f} B，off {old:.0f} B")
    elif gate == "G3":
        arms = ("adaptive", "shared-osr") if g4_arm == "shared-osr" else ("adaptive",)
        for name in COLD_SCENARIOS:
            for arm in arms:
                if (found := rows(name, arm)) is not None:
                    worst = max(c["Attempts"] + c["Delegates"] for row in found for c in row["M1Jit"])
                    title = f"{name} 首次执行零编译" if arm == "adaptive" else f"{name} {arm} 首次执行零编译"
                    detail = f"编译与委托执行次数最大 {worst}" if arm == "adaptive" else \
                        f"{arm} 编译与委托执行次数最大 {worst}"
                    verdict.check(gate, title, worst == 0, detail)
    elif gate == "G6":
        for name in SCENARIOS:
            if (found := rows(name, "tier2")) is not None:
                worst = max(row["M2JitAfter"]["Attempts"] - row["M2JitBefore"]["Attempts"] for row in found)
                verdict.check(gate, f"{name} 稳定段不再编译", worst == 0, f"稳定段内编译次数最大 {worst}")


def compile_counts(samples: Samples) -> dict:
    """逐负载、逐组报告每个虚拟机的编译与委托执行次数（中位数）；基线为不适用。"""
    table: dict = {}
    for (name, arm), found in samples.by_key.items():
        for field in COUNTERS:
            counters = [c for row in found.values() for c in row.get(field) or []]
            table.setdefault(name, {}).setdefault(arm, {})[field] = {
                key: statistics.median(c[key] for c in counters) for key in ("Attempts", "Successes", "Delegates")
            } if counters else "不适用"
    return table


def judge_m4(verdict: Verdict, folder: Path | None, current: dict | None,
             g4_arm: str = "adaptive") -> dict | None:
    candidate = G4_M4_ARMS[g4_arm]
    run = check_run(folder, verdict, current) if folder else None
    rows = read_json(folder / "m4-samples.json", verdict) if folder else None
    if folder is None:
        verdict.invalid.append("G4 缺少 M4 采样")
    if run and run["kind"] != "m4":
        verdict.invalid.append(f"{folder} 不是 M4 采样")
    if run:
        actual_hashes: dict[str, str | None] = {}
        for arm in run["arms"]:
            build = run["builds"].get(arm)
            if not isinstance(build, dict):
                verdict.mismatches.append(f"M4 缺少 {arm} 构建登记")
                continue
            dll = Path(build.get("dll", ""))
            if dll.name != APP_DLL_NAME:
                verdict.mismatches.append(f"M4 {arm} 构建不是 {APP_DLL_NAME} 命令行程（实际 {dll.name}）")
            vm_dll = dll.parent / VM_DLL_NAME
            try:
                marker = read_actual_policy(vm_dll)
            except (OSError, ValueError) as error:
                verdict.mismatches.append(f"M4 {arm} 无法读取实际 {VM_DLL_NAME} 默认策略：{error}")
                marker = None
            if marker is not None and marker != arm:
                verdict.mismatches.append(f"M4 {arm} 的 {VM_DLL_NAME} 实际默认策略是 {marker}，不是 {arm}")
            if marker is not None and build.get("vmDefaultPolicy") != marker:
                verdict.mismatches.append(f"M4 {arm} 登记的 vmDefaultPolicy 与实际 DLL {marker} 不符")
            if build.get("defaultPolicy") != arm:
                verdict.mismatches.append(
                    f"M4 {arm} 构建未登记与实物一致的默认策略 {arm}：{build.get('defaultPolicy')}")
            actual_hashes[arm] = build.get("dlls", {}).get(VM_DLL_NAME)
        if any(hash_value is None for hash_value in actual_hashes.values()) or \
                len(set(actual_hashes.values())) != len(actual_hashes):
            verdict.mismatches.append("M4 各策略必须对应各自不同的 Old8Lang.VirtualMachine.dll 摘要")
    if run and g4_arm == "shared-osr":
        expected_arms = {
            candidate: {"build": "SharedOsr", "policy": "SharedOsr"},
            "Eager": {"build": "Eager", "policy": "Eager"},
        }
        for arm, wanted in expected_arms.items():
            if run["arms"].get(arm) != wanted:
                verdict.mismatches.append(f"M4 {arm} 的登记不是 {wanted}")
        for label in ("SharedOsr", "Eager"):
            if not isinstance(run["builds"].get(label), dict):
                verdict.mismatches.append(f"M4 缺少 {label} 构建登记")
        shared = run["builds"].get("SharedOsr")
        if isinstance(shared, dict):
            for other_label in ("Eager", "Adaptive"):
                other = run["builds"].get(other_label)
                if isinstance(other, dict) and same_build_identity(shared, other):
                    verdict.mismatches.append(f"M4 SharedOsr 构建与 {other_label} 不是不同的 DLL 身份")
    table: dict[tuple, dict[int, float]] = {}
    bad: dict[tuple, str] = {}
    inputs: dict[tuple, set] = {}
    for row in rows if isinstance(rows, list) else []:
        key = (row.get("Load"), row.get("Format"), row.get("Policy"))
        index = row.get("ProcessIndex")
        problem = None
        if not finite(row.get("Ms")):
            problem = "耗时非法"
        elif row.get("ExitCode") != 0 or row.get("ResultOk") is not True:
            problem = "结果错误"
        elif not finite(row.get("ExternalCpu"), positive=False) or row["ExternalCpu"] > EXTERNAL_CPU_LIMIT:
            problem = "外部负载超限或缺失"
        elif index in table.get(key, {}):
            problem = "重复样本"
        if run and row.get("RunId") != run["id"]:
            verdict.mismatches.append(f"M4 {'/'.join(map(str, key))}/{index}：样本属于另一次采样")
        if problem:
            bad.setdefault(key, problem)
        if finite(row.get("Ms")):
            table.setdefault(key, {})[index] = row["Ms"]
        inputs.setdefault(key[:2], set()).add(row.get("InputSha256"))
    for load in M4_LOADS:
        for suffix in M4_FORMATS:
            title = f"M4 {load} {suffix} {candidate}/Eager"
            keys = [(load, suffix, arm) for arm in (candidate, "Eager")]
            left, right = (table.get(key, {}) for key in keys)
            expected = set(range(max(run["processes"] if run else 0, M4_MINIMUM_RUNS)))
            reason = next((bad[key] for key in keys if key in bad), None)
            if not reason and (set(left) != expected or set(right) != expected):
                reason = f"进程数 {len(left)}/{len(right)}，需要 {len(expected)}"
            if not reason and len(inputs[load, suffix]) != 1:
                reason = "输入文件不一致"
            if not left.keys() & right.keys():
                verdict.add("G4", title, INVALID, reason, metric="M4")
                continue
            # 数据无效时仍列出比值供查阅，但状态不会因此变成通过。
            result = compare(left, right, 0.10)
            status = result.pop("status")
            detail = (f"{result['new']:.1f}/{result['reference']:.1f} ms，{result['ratio'] - 1:+.1%}，配对区间 "
                      f"{result['interval'][0] - 1:+.1%}～{result['interval'][1] - 1:+.1%}，n={result['n']}")
            verdict.add("G4", title, INVALID if reason else status, f"{detail}；{reason}" if reason else detail,
                        metric="M4", **result)
    return run


def judge_soak(verdict: Verdict, folders: list[Path], current: dict | None,
               required: tuple[str, ...] = SOAK_REQUIRED) -> list[tuple[Path, dict]]:
    environments = []
    # 只有登记、清单与数据都有效的长测才进入 usable，可作候选或对照。
    found: set[tuple[str, str]] = set()
    usable: dict[tuple[str, str], tuple[Path, dict, dict]] = {}
    for folder in folders:
        run = check_run(folder, verdict, current)
        receipt = read_json(folder / "receipt.json", verdict)
        if not run or not isinstance(receipt, dict):
            continue
        environments.append((folder, run["environment"]))
        key = (receipt.get("Policy"), receipt.get("Mode"))
        if receipt.get("RunId") != run["id"]:
            verdict.mismatches.append(f"{folder} 的回执属于另一次采样")
        if key in found:
            verdict.invalid.append(f"M5 {key} 重复")
        found.add(key)
        problem = soak_problem(folder, key, receipt, run)
        # Eager 自身的生命周期结论只作参考，不计入 G7；它的逐次分配是候选的对照，缺失或无效会使候选无效。
        gate = "G7" if key[0] in required else "参考"
        manifest = None if problem else read_json(folder / f"soak-{key[0]}-{key[1]}-manifest.json", verdict)
        if not problem and not isinstance(manifest, dict):
            problem = "没有完成清单"
        if problem:
            verdict.add(gate, f"M5 {key[0]}/{key[1]}", INVALID, problem)
            continue
        if mismatches := soak_identity(folder, key, run, manifest):
            verdict.mismatches += [f"M5 {key[0]}/{key[1]}：{m}" for m in mismatches]
            continue
        judge_soak_rows(verdict, gate, key, folder)
        usable[key] = folder, run, manifest
    for policy in required:
        for mode in SOAK_MODES:
            if (policy, mode) not in found:
                verdict.add("G7", f"M5 {policy}/{mode}", INVALID, "没有长测结果")
            judge_soak_calls(verdict, (policy, mode), usable.get((policy, mode)), usable.get((SOAK_REFERENCE, mode)))
    return environments


def soak_identity(folder: Path, key: tuple[str, str], run: dict, manifest: dict) -> list[str]:
    """登记、清单、实际执行的策略与磁盘证据必须互相对应；返回不符项。"""
    policy, mode = key
    build = run["builds"].get("candidate", {})
    marker = SOAK_POLICY_MARKERS.get(policy)
    expected = {
        "登记的类型": (run["kind"], "m5"), "登记的策略": (run["arms"], {policy: {"build": "candidate", "policy": policy}}),
        "登记的模式": (run["scenarios"], [mode]), "登记的进程数": (run["processes"], 1),
        "清单的采样标识": (manifest.get("RunId"), run["id"]), "清单的策略": (manifest.get("Policy"), policy),
        "清单的模式": (manifest.get("Mode"), mode),
        "清单的实际策略标识": (manifest.get("PolicyMarker"), marker),
        "实际执行的程序集": (manifest.get("Assemblies"),
                      {n: h for n, h in build.get("dlls", {}).items() if n.endswith(".dll")}),
        "证据文件摘要": (manifest.get("Files"),
                   {p.name: sha256(p) for p in (folder / f"soak-{policy}-{mode}{s}.csv" for s in ("", "-segments", "-calls"))}),
        "虚拟机的实际策略标识": ({s["jit_mode"] for s in soak_segments(folder, key)}, {marker}),
    }
    problems = [f"{name}不符" for name, (actual, wanted) in expected.items() if actual != wanted]
    return problems + [f"清单缺少{title}" for name, title in (("Machine", "机器标识"), ("Runtime", "运行时版本"))
                       if not isinstance(manifest.get(name), str) or not manifest[name]]


def soak_pair_mismatches(key: tuple[str, str], candidate: tuple[Path, dict, dict], reference: tuple[Path, dict, dict]) -> list[str]:
    """候选与 Eager 对照必须来自同一构建、参数、机器与运行时，且负载和调用规格逐项相同。"""
    (folder, run, manifest), (other, other_run, other_manifest) = candidate, reference
    specs = [{(s["scenario"], s["spec"]) for s in soak_segments(f, k)}
             for f, k in ((folder, key), (other, (SOAK_REFERENCE, key[1])))]
    pairs = {"构建": [{k: r["builds"]["candidate"].get(k) for k in ("commit", "digests", "dlls")} for r in (run, other_run)],
             "采样参数": [run["parameters"], other_run["parameters"]], "环境": [run["environment"], other_run["environment"]],
             "机器": [manifest["Machine"], other_manifest["Machine"]],
             "运行时": [manifest["Runtime"], other_manifest["Runtime"]], "负载或调用规格": specs}
    return [f"M5 {key[0]}/{key[1]} 与 Eager 对照的{name}不同" for name, (a, b) in pairs.items() if a != b]


def read_table(path: Path, columns: tuple[str, ...]) -> list[dict[str, str]]:
    """表头必须逐列一致，每行列数必须相同；缺列、旧格式与截断行都报 ValueError。"""
    with path.open(encoding="utf-8", newline="") as source:
        header, *rows = list(csv.reader(source)) or [[]]
    if tuple(header) != columns:
        raise ValueError(f"{path.name} 的表头不是当前证据格式")
    if any(len(row) != len(columns) for row in rows):
        raise ValueError(f"{path.name} 有列数不符的行")
    return [dict(zip(columns, row)) for row in rows]


def soak_rows(folder: Path, key: tuple[str, str]) -> list[dict[str, float]]:
    return [{name: float(value) for name, value in row.items()}
            for row in read_table(folder / f"soak-{key[0]}-{key[1]}.csv", SOAK_COLUMNS)]


def integer_rows(path: Path, columns: tuple[str, ...], text: tuple[str, ...]) -> list[dict]:
    rows = [{name: value if name in text else int(value) for name, value in row.items()} for row in read_table(path, columns)]
    if any(value < 0 for row in rows for name, value in row.items() if name not in text):
        raise ValueError(f"{path.name} 含负值")
    return rows


def soak_segments(folder: Path, key: tuple[str, str]) -> list[dict]:
    return integer_rows(folder / f"soak-{key[0]}-{key[1]}-segments.csv", SOAK_SEGMENT_COLUMNS, ("scenario", "spec", "jit_mode"))


def soak_calls(folder: Path, key: tuple[str, str]) -> list[dict]:
    return integer_rows(folder / f"soak-{key[0]}-{key[1]}-calls.csv", SOAK_CALL_COLUMNS, ("scenario",))


def soak_host_problem(rows: list[dict[str, float]]) -> str | None:
    """编译用 1 个宿主，每个采样段再用 2 个；除最后一个顶替宿主外都必须检查过。"""
    for index, row in enumerate(rows, 1):
        if row["hosts_created"] != 2 * index + 1 or row["hosts_checked"] != 2 * index:
            return f"第 {index} 个采样点创建 {row['hosts_created']:.0f} 个宿主、检查 {row['hosts_checked']:.0f} 个，" \
                   f"应为 {2 * index + 1} 与 {2 * index}"
        if any(row[name] > row["hosts_checked"] or not row[name].is_integer()
               for name in ("alive_hosts", "alive_catalogs", "alive_dsl")):
            return f"第 {index} 个采样点的滞留宿主数非法"
    return None


def soak_call_problem(rows: list[dict[str, float]], segments: list[dict], calls: list[dict]) -> str | None:
    """每个采样段、负载与调用序号的次数都必须等于主表登记的虚拟机数，即没有漏记任何一次调用。"""
    expected = [(index, name) for index in range(1, len(rows) + 1) for name in SOAK_SCENARIOS]
    vms = {(s["sample"], s["scenario"]): s["vms"] for s in segments}
    if len(segments) != len(expected) or set(vms) != set(expected):
        return "采样段证据没有恰好覆盖每个采样段的每个负载"
    if len({(s["scenario"], s["spec"]) for s in segments}) != len(SOAK_SCENARIOS) or not all(s["spec"] for s in segments):
        return "同一负载的调用规格缺失或前后不一"
    previous = 0.0
    for index, row in enumerate(rows, 1):
        group = [s for s in segments if s["sample"] == index]
        # 主表的轮次不含段末顶替缓存的那一轮，每个负载多一个虚拟机。
        if any(s["vms"] < 1 for s in group) or \
                sum(s["vms"] for s in group) != row["iterations"] - previous + len(SOAK_SCENARIOS):
            return f"第 {index} 个采样段的虚拟机数与主表轮次不符"
        previous = row["iterations"]
        if not any(s["hot_delegates"] for s in group):
            return f"第 {index} 个采样段没有任何热调用执行编译代码"
        for s in group:
            if s["hot_compiles"]:
                return f"第 {index} 个采样段 {s['scenario']} 的热窗口内仍有 {s['hot_compiles']} 次编译，不是稳定的热调用"
    counted: dict[tuple, int] = {}
    seen: set[tuple] = set()
    for c in calls:
        place = (c["sample"], c["scenario"], c["call"])
        if c["count"] < 1 or (*place, c["bytes"]) in seen:
            return f"逐次分配证据 {place} 有重复或空记录"
        seen.add((*place, c["bytes"]))
        counted[place] = counted.get(place, 0) + c["count"]
    if counted != {(*segment, call): count for segment, count in vms.items() for call in range(1, SOAK_CALLS + 1)}:
        return "逐次分配证据没有恰好记录每个虚拟机的每一次调用"
    return None


def soak_problem(folder: Path, key: tuple[str, str], receipt: dict, run: dict) -> str | None:
    try:
        rows = soak_rows(folder, key)
    except (OSError, TypeError, ValueError) as error:
        return f"采样文件无法读取：{error}"
    if receipt.get("ExitCode") not in (0, 1):
        return f"长测中断，退出码 {receipt.get('ExitCode')}，只有 {len(rows)} 个采样点"
    if len(rows) != SOAK_SAMPLES:
        return f"只有 {len(rows)} 个采样点，需要 {SOAK_SAMPLES}"
    if run["parameters"].get("seconds", 0) < SOAK_SECONDS or rows[-1]["seconds"] < SOAK_SECONDS:
        return f"时长 {rows[-1]['seconds']:.0f} 秒，需要 {SOAK_SECONDS}"
    if any(not finite(v, positive=False) for row in rows for v in row.values()) or \
            any(b[k] <= a[k] for a, b in zip(rows, rows[1:]) for k in ("seconds", "iterations", "allocated")):
        return "采样值非法或没有推进"
    if problem := soak_host_problem(rows):
        return problem
    try:
        return soak_call_problem(rows, soak_segments(folder, key), soak_calls(folder, key))
    except (OSError, ValueError) as error:
        return f"逐次分配证据无法读取：{error}"


def judge_soak_calls(verdict: Verdict, key: tuple[str, str], candidate: tuple[Path, dict, dict] | None,
                     reference: tuple[Path, dict, dict] | None) -> None:
    """
    同工作量热执行无新增逐调用分配：候选的每一次热调用，都不得多于同模式 Eager 在同负载、同调用序号上的分配。
    对照取该序号在 Eager 全程出现过的最小值，Eager 偶发的较大值不能为候选开脱；逐次比较，别次节省也不能抵消。
    区间是一次 CallFunctionObject 的进入到返回，只含当前线程；同一次调用内部的增减只能看到净值。
    """
    name = f"M5 {key[0]}/{key[1]}"
    mismatches = soak_pair_mismatches(key, candidate, reference) if candidate and reference else []
    verdict.mismatches += mismatches
    if mismatches or not candidate or not reference:
        reason = "与 Eager 对照不匹配" if mismatches else "候选证据无效或缺失" if not candidate else \
            f"没有有效的 Eager/{key[1]} 长测作对照"
        verdict.add("G7", f"{name} 逐次新增分配", INVALID, reason)
        return
    folders = ((candidate[0], key), (reference[0], (SOAK_REFERENCE, key[1])))
    mine, eager = ([c for c in soak_calls(*source) if c["call"] > SOAK_WARM_CALLS] for source in folders)
    delegates = {s: sum(r["hot_delegates"] for r in soak_segments(*folders[0]) if r["scenario"] == s) for s in SOAK_SCENARIOS}
    allowed: dict[tuple[str, int], int] = {}
    for c in eager:
        place = (c["scenario"], c["call"])
        allowed[place] = min(c["bytes"], allowed.get(place, c["bytes"]))
    for scenario in SOAK_SCENARIOS:
        group, base = ([c for c in part if c["scenario"] == scenario] for part in (mine, eager))
        added = [c for c in group if c["bytes"] > allowed[scenario, c["call"]]]
        spans = [f"{min(c['bytes'] for c in part)}～{max(c['bytes'] for c in part)} B" for part in (group, base)]
        detail = f"{sum(c['count'] for c in group)} 次热调用中 {sum(c['count'] for c in added)} 次多于对照；" \
                 f"单次绝对分配 {spans[0]}，Eager {spans[1]}（含入口包装与返回值装箱）；" \
                 f"热窗口委托执行 {delegates[scenario]} 次"
        if added:
            first = added[0]
            detail += f"；首处为第 {first['sample']} 段第 {first['call']} 次调用，{first['bytes']} B，" \
                      f"对照 {allowed[scenario, first['call']]} B"
        verdict.check("G7", f"{name} {scenario} 逐次新增分配", not added, detail)


def judge_soak_rows(verdict: Verdict, gate: str, key: tuple[str, str], folder: Path) -> None:
    name = f"M5 {key[0]}/{key[1]}"
    rows = soak_rows(folder, key)
    alive, tracked = (max(row[field] for row in rows) for field in ("alive_vms", "max_tracked"))
    verdict.check(gate, f"{name} 滞留虚拟机", alive == 0, f"最多 {alive:.0f}")
    hosts, catalogs, plugins = (max(row[field] for row in rows) for field in ("alive_hosts", "alive_catalogs", "alive_dsl"))
    verdict.check(gate, f"{name} 滞留宿主", hosts == catalogs == plugins == 0,
                  f"宿主 {hosts:.0f}、模块目录 {catalogs:.0f}、DSL 目录 {plugins:.0f}；已检查 {rows[-1]['hosts_checked']:.0f} 个，"
                  f"不含最后 1 个顶替宿主")
    verdict.check(gate, f"{name} 状态量", tracked <= SOAK_TRACKED_LIMIT, f"单 VM 最多跟踪 {tracked:.0f} 个函数")
    steady = rows[SOAK_SAMPLES // 10:]
    half = len(steady) // 2
    early, late = (statistics.median(r["surviving"] for r in part) for part in (steady[:half], steady[half:]))
    verdict.check(gate, f"{name} 存活量", late - early <= max(5 * 1024 * 1024, early * 0.1),
                  f"前半 {early / 1024:.0f} KiB，后半 {late / 1024:.0f} KiB")
    rates = [(b["allocated"] - a["allocated"]) / (b["iterations"] - a["iterations"]) for a, b in zip(steady, steady[1:])]
    early, late = statistics.median(rates[:half]), statistics.median(rates[half:])
    verdict.check(gate, f"{name} 每轮分配", late <= early * (1 + SOAK_ALLOCATION_NOISE),
                  f"前半 {early:.0f} B，后半 {late:.0f} B")


def summarize(verdict: Verdict, gates: list[str], code: int, comparing: bool) -> dict:
    order = [PASS, FAIL, INSUFFICIENT, INVALID]
    counts = {gate: {status: sum(i["gate"] == gate and i["status"] == status for i in verdict.items) for status in order}
              for gate in dict.fromkeys(item["gate"] for item in verdict.items)}
    status = {gate: "未执行" for gate in GATES} | {
        gate: next((s for s in (INVALID, FAIL, INSUFFICIENT) if counts.get(gate, {}).get(s)), PASS)
        if counts.get(gate) else INVALID for gate in gates}
    scope = "归因对照，不是门禁结论" if comparing else "G1–G7 全部" if set(gates) == set(GATES) else f"仅 {'、'.join(gates)}"
    ratios = [item for item in verdict.items if "exceeded" in item]
    exceeded: dict[str, str] = {}
    for item in ratios:
        for key in (item["gate"], f"{item['gate']} {item['metric']}"):
            group = [i for i in ratios if key in (i["gate"], f"{i['gate']} {i['metric']}")]
            exceeded[key] = f"{sum(i['exceeded'] for i in group)}/{len(group)}"
    return {"scope": scope, "exit": code, "gates": status, "counts": counts, "exceeded": exceeded}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--gates", default="")
    parser.add_argument("--compare")
    parser.add_argument("--run", type=Path)
    parser.add_argument("--m4", type=Path)
    parser.add_argument("--soak", type=Path, action="append", default=[])
    parser.add_argument("--root", type=Path)
    parser.add_argument("--out", type=Path)
    parser.add_argument("--g4-arm", choices=G4_ARMS, default="adaptive",
                        help="G4/M4 候选 arm；默认 adaptive，显式 shared-osr 才启用新专用 arm")
    args = parser.parse_args()
    gates = [gate for gate in args.gates.split(",") if gate]
    if set(gates) - set(GATES) or bool(gates) == bool(args.compare):
        parser.error(f"--gates 取 {'、'.join(GATES)}，且与 --compare 二选一")

    verdict = Verdict()
    current = source_identity(args.root.resolve()) if args.root else None
    environments: list[tuple[Path, dict]] = []
    counts: dict = {}
    pairs = [tuple(pair.split(":")) for pair in args.compare.split(",")] if args.compare else []
    arms = {arm for pair in pairs for arm in pair} if pairs else required_arms(gates, args.g4_arm)
    if arms and args.run is None:
        verdict.invalid.append("缺少 M1–M3 采样")
    elif arms:
        planned = json.loads((args.run / "run.json").read_text())["scenarios"] \
            if pairs and (args.run / "run.json").exists() else SCENARIOS
        samples = Samples(args.run, verdict, current, arms, planned)
        counts = compile_counts(samples)
        if samples.run:
            environments.append((args.run, samples.run["environment"]))
            # 固定预热只用于归因，不能拿来做门禁结论。
            if gates and samples.run["parameters"].get("stableWarmupCalls"):
                verdict.mismatches.append("门禁样本使用了归因专用的固定预热")
        for new, old in pairs:
            for name in planned:
                for metric in METRICS:
                    judge_ratio(verdict, samples, "对照", (name, metric, new, old, 0.05), DEFAULT_MINIMUM_PROCESSES)
        for gate in gates:
            for rule in comparisons(gate, args.g4_arm):
                judge_ratio(verdict, samples, gate, rule, MINIMUM_PROCESSES.get(gate, DEFAULT_MINIMUM_PROCESSES))
            judge_counters(verdict, samples, gate, args.g4_arm)
    if "G4" in gates and (run := judge_m4(verdict, args.m4, current, args.g4_arm)):
        environments.append((args.m4, run["environment"]))
    if "G7" in gates:
        environments += judge_soak(verdict, args.soak, current, soak_required(args.g4_arm))
    check_environments(verdict, environments)

    code = exit_code([i["status"] for i in verdict.items if i["gate"] != "参考"], verdict.mismatches)
    if verdict.invalid and code not in (4,):
        code = EXIT_INVALID
    summary = summarize(verdict, gates, code, bool(pairs))
    for item in verdict.items:
        print(f"{item['gate']} {item['status']} {item['name']}：{item['detail']}")
    for title, entries in (("数据无效", verdict.invalid), ("身份不符", verdict.mismatches)):
        for entry in entries[:20]:
            print(f"{title}：{entry}")
        if len(entries) > 20:
            print(f"{title}：另有 {len(entries) - 20} 条，见 JSON")
    print(json.dumps(summary, ensure_ascii=False))
    if args.out:
        args.out.write_text(json.dumps({
            **summary, "runs": verdict.runs, "items": verdict.items, "invalid": verdict.invalid,
            "mismatches": verdict.mismatches, "compileCounts": counts,
            "current": current["digests"] if current else None}, ensure_ascii=False, indent=1), encoding="utf-8")
    return code


if __name__ == "__main__":
    sys.exit(main())
