#!/usr/bin/env python3
"""M4 端到端：对仅默认编译策略不同的 CLI 构建交替启动子进程，分别测 .old8 与 .o8c。

每个负载先让各构建启动一次作为文件系统缓存预热，不计入样本。逐次轮换策略先后顺序，记录外部负载、
脚本与字节码哈希和退出码；外部负载超限的一次作废重测并保留原因。输出不等于期望值立即以 3 退出。

用法：m4_end_to_end.py --builds <builds.json> --out <目录> [--arms Off,Adaptive,Eager] [--runs 15]
      m4_end_to_end.py --builds <builds.json> --out <目录> --arms Off,Adaptive,Eager,SharedOsr [--runs 15]
builds.json 中的构建名即策略名，由 gate_identity.py register 登记。
显式 SharedOsr arm 必须与 Eager 配对，构建登记须带 --default-policy SharedOsr，且与被对照的 Eager/Adaptive
保持不同的 DLL 身份；普通构建默认 Eager，旧调用默认 arms 不变。
"""
from __future__ import annotations

import argparse
import json
import statistics
import subprocess
import sys
import tempfile
import time
from pathlib import Path

from gate_identity import (
    APP_DLL_NAME, VM_DLL_NAME, read_actual_policy, same_build_identity, sha256, verify_build,
)
from gate_rules import (
    EXIT_INVALID, EXIT_MISMATCH, EXIT_TIMEOUT, EXTERNAL_CPU_LIMIT, M4_FORMATS, M4_LOADS, M4_MINIMUM_RUNS,
    VM_POLICY_MARKERS,
)
from gate_sampling import LoadGate, Monitor, load_builds, now, open_run, write_json

LAUNCH_TIMEOUT = 120

def loop(n: int, rounds: int) -> str:
    return f"""func sumLoop(n:int):int {{
    total:int <- 0
    turn:int <- 0
    while turn < {rounds} {{
        sum:int <- 0
        i:int <- 0
        while i < n {{
            sum <- sum + i
            i <- i + 1
        }}
        total <- sum
        turn <- turn + 1
    }}
    return total
}}
PrintLine("RESULT=" + sumLoop({n}).ToStr())
"""


def calls(n: int) -> str:
    return f"""func step(a:int, b:int):int {{
    r:int <- a
    j:int <- 0
    while j < 3 {{
        r <- r + b
        j <- j + 1
    }}
    return r
}}
func runSmall(n:int):int {{
    sum:int <- 0
    i:int <- 0
    while i < n {{
        sum <- step(sum, i)
        i <- i + 1
    }}
    return sum
}}
PrintLine("RESULT=" + runSmall({n}).ToStr())
"""


LOADS = dict(zip(M4_LOADS, (
    (loop(10, 1), 45),
    (loop(50_000, 1), 1_249_975_000),
    (loop(60_000, 16), 1_799_970_000),
    (calls(20_000), 599_970_000),
), strict=True))


def launch(dll: str, option: str, path: Path, expected: int) -> dict:
    started = time.perf_counter()
    try:
        result = subprocess.run(
            ["dotnet", dll, option, str(path)], capture_output=True, text=True, timeout=LAUNCH_TIMEOUT)
    except subprocess.TimeoutExpired:
        return {"Ms": None, "ExitCode": EXIT_TIMEOUT, "ResultOk": False, "Error": f"超过 {LAUNCH_TIMEOUT} 秒"}
    elapsed = (time.perf_counter() - started) * 1000
    ok = result.returncode == 0 and f"RESULT={expected}" in result.stdout.splitlines()
    return {"Ms": elapsed, "ExitCode": result.returncode, "ResultOk": ok,
            **({} if ok else {"Error": (result.stdout + result.stderr)[-4000:]})}


def summarize(samples: list[dict], arms: list[str], runs: int) -> str:
    lines = [f"每配置 {runs} 个独立进程，中位数 ms（四分位距）。判定见 gates.py。", "",
             "| 负载 | " + " | ".join(arms) + " |", "|---|" + "---:|" * len(arms)]
    for load in M4_LOADS:
        for suffix in M4_FORMATS:
            cells = []
            for arm in arms:
                values = [x["Ms"] for x in samples if (x["Load"], x["Format"], x["Policy"]) == (load, suffix, arm)]
                low, middle, high = statistics.quantiles(values, n=4)
                cells.append(f"{middle:.1f} ({high - low:.1f})")
            lines.append(f"| {load} {suffix} | " + " | ".join(cells) + " |")
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--builds", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--arms", default="Off,Adaptive,Eager")
    parser.add_argument("--runs", type=int, default=M4_MINIMUM_RUNS)
    parser.add_argument("--limit", type=float, default=EXTERNAL_CPU_LIMIT)
    parser.add_argument("--max-wait", type=float, default=7_200)
    args = parser.parse_args()
    arms = args.arms.split(",")
    builds = load_builds(args.builds, set(arms))
    problems: list[str] = []
    for label, build in builds.items():
        problems += verify_build(label, build)
        dll = Path(build.get("dll", ""))
        if dll.name != APP_DLL_NAME:
            problems.append(f"M4 {label} 必须使用 {APP_DLL_NAME}（apps/Old8Lang.App 构建），实际 {dll.name}")
        if label not in VM_POLICY_MARKERS:
            problems.append(f"M4 arm {label} 不是已知默认策略构建")
            continue
        if build.get("defaultPolicy") != label:
            problems.append(f"M4 {label} 必须登记 --default-policy {label}")
        vm_dll = dll.parent / VM_DLL_NAME
        try:
            marker = read_actual_policy(vm_dll)
        except (OSError, ValueError) as error:
            problems.append(f"M4 {label} 无法读取实际 {VM_DLL_NAME} 策略：{error}")
        else:
            if marker != label:
                problems.append(f"M4 {label} 的 {VM_DLL_NAME} 实际默认策略为 {marker}，不是 {label}")
            if build.get("vmDefaultPolicy") != marker:
                problems.append(f"M4 {label} 的 vmDefaultPolicy 与实物读取 {marker} 不符")
    hashes = {label: build.get("dlls", {}).get(VM_DLL_NAME) for label, build in builds.items()}
    if len(set(hashes.values())) != len(hashes) or any(value is None for value in hashes.values()):
        problems.append("M4 各策略必须来自各自独立且不同的 Old8Lang.VirtualMachine.dll 产物")
    identities = {(build.get("source"), build.get("commit")) for build in builds.values()}
    if len(identities) > 1:
        problems.append("M4 各策略构建的源码目录或提交不一致")
    if "SharedOsr" in arms:
        if "Eager" not in arms:
            problems.append("显式 SharedOsr arm 必须同时包含 Eager 对照")
        for other_label in ("Eager", "Adaptive"):
            other = builds.get(other_label)
            if other is not None and same_build_identity(builds["SharedOsr"], other):
                problems.append(f"SharedOsr 构建与 {other_label} 不是不同的 DLL 身份")
    if problems:
        print("\n".join(problems), file=sys.stderr)
        return EXIT_MISMATCH
    identity = open_run(args.out, {
        "kind": "m4", "builds": builds, "arms": {arm: {"build": arm, "policy": arm} for arm in arms},
        "scenarios": list(LOADS), "processes": args.runs, "parameters": {"externalCpuLimit": args.limit}})

    target, rejected = args.out / "m4-samples.json", args.out / "discarded.json"
    samples: list[dict] = json.loads(target.read_text()) if target.exists() else []
    discarded: list[dict] = json.loads(rejected.read_text()) if rejected.exists() else []
    done = {(x["Load"], x["Format"], x["Policy"], x["ProcessIndex"]) for x in samples}
    gate = LoadGate(args.limit, args.max_wait)
    with tempfile.TemporaryDirectory() as work:
        for number, (load, (source, expected)) in enumerate(LOADS.items()):
            script = Path(work, f"load{number}.old8")
            script.write_text(source, encoding="utf-8")
            image = script.with_suffix(".o8c")
            compiled = subprocess.run(["dotnet", builds[arms[0]]["dll"], "-compile", str(script), str(image)],
                                      capture_output=True, text=True)
            if compiled.returncode != 0 or not image.exists():
                print(f"{load} 编译字节码失败：{compiled.stdout}{compiled.stderr}", file=sys.stderr)
                return EXIT_INVALID
            for option, path in (("-vm", script), ("-execute", image)):
                for run in range(-1, args.runs):
                    shift = max(run, 0) % len(arms)
                    for position, arm in enumerate(arms[shift:] + arms[:shift]):
                        if (load, path.suffix, arm, run) in done:
                            continue
                        while True:
                            gate.wait()
                            started = now()
                            with Monitor() as monitor:
                                row = launch(builds[arm]["dll"], option, path, expected)
                            row = {"Load": load, "Format": path.suffix, "Policy": arm, "ProcessIndex": run, **row,
                                   "RunId": identity, "Position": position, "StartedAt": started,
                                   "ExternalCpu": monitor.mean, "InputSha256": sha256(path)}
                            if not row["ResultOk"]:
                                discarded.append({**row, "Reason": "结果错误或进程失败"})
                                write_json(rejected, discarded)
                                print(f"{load}{path.suffix}/{arm} 失败：{row['Error']}", file=sys.stderr)
                                return EXIT_TIMEOUT if row["ExitCode"] == EXIT_TIMEOUT else EXIT_INVALID
                            if run < 0 or monitor.mean <= args.limit:
                                break
                            discarded.append({**row, "Reason": "外部负载超限"})
                            write_json(rejected, discarded)
                        if run >= 0:
                            samples.append(row)
                            write_json(target, samples)
            print(f"{load} 完成，累计作废 {len(discarded)} 次", flush=True)

    report = summarize(samples, arms, args.runs)
    (args.out / "m4-summary.md").write_text(report, encoding="utf-8")
    print(report)
    return 0


if __name__ == "__main__":
    sys.exit(main())
