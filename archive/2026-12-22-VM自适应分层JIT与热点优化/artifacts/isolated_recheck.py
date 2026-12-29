#!/usr/bin/env python3
"""M1–M3 隔离采样：每个（负载, 对照组, 序号）使用独立进程，避免同进程内其他负载改变 CLR 画像。

开始前登记构建哈希、参数、环境与固定进程数，之后不能改变；续跑只接受完全相同的登记。
采样期间每秒统计本脚本进程树之外的 CPU 占用，均值超限则该次作废重测，作废样本与原因写入 discarded.json。
同一负载、同一序号的各组相邻执行，且逐序号轮换先后顺序。

用法：isolated_recheck.py --builds <builds.json> --out <目录> --processes <N>
      [--arms baseline,eager-host,eager,off,observe,adaptive,shared-osr,tier2] [--filter 名称,名称]
      [--stable-warmup-calls N]
组的写法为 名称[=构建:策略]。省略时 baseline 取 baseline 构建的 eager，其余取 candidate 构建的同名策略；
显式 G4 测量用 shared-osr，门禁会核对其真实策略与 adopted=/osr= 标记。
builds.json 由 gate_identity.py register 生成。
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
from pathlib import Path

from gate_rules import EXIT_INVALID, EXIT_TIMEOUT, EXTERNAL_CPU_LIMIT, ROUNDS, SCENARIOS
from gate_sampling import LoadGate, Monitor, load_builds, now, open_run, write_json

CHILD_TIMEOUT = 600


def parse_arm(text: str) -> tuple[str, dict[str, str]]:
    name, separator, target = text.partition("=")
    if not separator:
        return name, {"build": "baseline", "policy": "eager"} if name == "baseline" else \
            {"build": "candidate", "policy": name}
    build, _, policy = target.partition(":")
    return name, {"build": build, "policy": policy}


def measure(dll: str, scenario: str, policy: str, index: int, parameters: dict) -> tuple[int, dict | None, str]:
    with tempfile.TemporaryDirectory() as folder:
        result = Path(folder) / "result.json"
        try:
            child = subprocess.run(
                ["dotnet", dll, "--vm-tiering", "--child", policy, "--process-index", str(index),
                 "--filter", scenario, "--warmup", str(parameters["warmup"]), "--rounds", str(parameters["rounds"]),
                 "--stable-warmup-calls", str(parameters["stableWarmupCalls"]), "--result", str(result)],
                capture_output=True, text=True, timeout=CHILD_TIMEOUT)
        except subprocess.TimeoutExpired:
            return EXIT_TIMEOUT, None, f"超过 {CHILD_TIMEOUT} 秒"
        if child.returncode != 0:
            return child.returncode, None, child.stderr[-4000:]
        rows = [row for row in json.loads(result.read_text()) if row["Scenario"] == scenario]
        return 0, rows[0], ""


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--builds", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--processes", type=int, required=True)
    parser.add_argument("--arms", default="baseline,eager-host,eager,off,observe,adaptive,tier2")
    parser.add_argument("--filter")
    parser.add_argument("--warmup", type=int, default=5)
    parser.add_argument("--rounds", type=int, default=ROUNDS)
    parser.add_argument("--stable-warmup-calls", type=int, default=0, help="M2 固定预热次数，仅供归因；0 为原口径")
    parser.add_argument("--limit", type=float, default=EXTERNAL_CPU_LIMIT, help="允许的外部 CPU 均值（单核为 100）")
    parser.add_argument("--max-wait", type=float, default=7_200, help="累计等待空闲的秒数上限")
    args = parser.parse_args()

    arms = dict(parse_arm(item) for item in args.arms.split(","))
    names = SCENARIOS if not args.filter else args.filter.split(",")
    unknown = set(names) - set(SCENARIOS)
    if unknown:
        parser.error(f"未知负载：{'、'.join(sorted(unknown))}")
    parameters = {"warmup": args.warmup, "rounds": args.rounds, "stableWarmupCalls": args.stable_warmup_calls,
                  "externalCpuLimit": args.limit}
    builds = load_builds(args.builds, {arm["build"] for arm in arms.values()})
    identity = open_run(args.out, {
        "kind": "m1-m3", "builds": builds, "arms": arms, "scenarios": names,
        "processes": args.processes, "parameters": parameters})

    target, rejected = args.out / "samples.json", args.out / "discarded.json"
    samples: list[dict] = json.loads(target.read_text()) if target.exists() else []
    discarded: list[dict] = json.loads(rejected.read_text()) if rejected.exists() else []
    done = {(x["Scenario"], x["Policy"], x["ProcessIndex"]) for x in samples}
    gate = LoadGate(args.limit, args.max_wait)
    order = list(arms)
    for index in range(args.processes):
        for scenario in names:
            shift = index % len(order)
            for position, arm in enumerate(order[shift:] + order[:shift]):
                if (scenario, arm, index) in done:
                    continue
                while True:
                    gate.wait()
                    started = now()
                    with Monitor() as monitor:
                        code, sample, error = measure(
                            builds[arms[arm]["build"]]["dll"], scenario, arms[arm]["policy"], index, parameters)
                    context = {"Policy": arm, "ProcessIndex": index, "RunId": identity, "Position": position,
                               "StartedAt": started, "ExternalCpu": monitor.mean, "ExitCode": code}
                    if sample is None:
                        discarded.append({"Scenario": scenario, **context, "Reason": "进程失败", "Error": error})
                        write_json(rejected, discarded)
                        print(f"{scenario}/{arm} 第 {index} 个进程失败（{code}）：{error}", file=sys.stderr)
                        return EXIT_TIMEOUT if code == EXIT_TIMEOUT else EXIT_INVALID
                    if monitor.mean <= args.limit:
                        break
                    discarded.append({**sample, **context, "Reason": "外部负载超限"})
                    write_json(rejected, discarded)
                samples.append({**sample, **context})
                write_json(target, samples)
        print(f"第 {index + 1}/{args.processes} 轮完成，累计作废 {len(discarded)} 次，等待空闲 {gate.waited:.0f} 秒", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
