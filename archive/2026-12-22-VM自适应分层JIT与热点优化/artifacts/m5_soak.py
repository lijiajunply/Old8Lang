#!/usr/bin/env python3
"""M5 长时验证的单组采样：一种策略、一种字节码模式，记录构建身份、时长与真实退出码。

用法：m5_soak.py --builds <builds.json> --out <目录> --policy adaptive|tier2|shared-osr|eager --mode fixed|rotating [--seconds 1800]
每组使用独立输出目录并单独限时，互不影响。逐点写入的 CSV 在中断后仍然保留，由 gates.py 判为时长不足。
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path

from gate_rules import SOAK_MODES, SOAK_SAMPLES, SOAK_SECONDS
from gate_sampling import Monitor, load_builds, now, open_run, write_json


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--builds", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--policy", required=True)
    parser.add_argument("--mode", choices=SOAK_MODES, required=True)
    parser.add_argument("--seconds", type=int, default=SOAK_SECONDS)
    args = parser.parse_args()
    builds = load_builds(args.builds, {"candidate"})
    identity = open_run(args.out, {
        "kind": "m5", "builds": builds, "arms": {args.policy: {"build": "candidate", "policy": args.policy}},
        "scenarios": [args.mode], "processes": 1,
        "parameters": {"seconds": args.seconds, "samples": SOAK_SAMPLES}})
    receipt = args.out / "receipt.json"
    if receipt.exists():
        parser.error(f"{receipt} 已存在；长测不续跑，请使用新目录")
    result = {"RunId": identity, "Policy": args.policy, "Mode": args.mode, "StartedAt": now(), "ExitCode": None}
    write_json(receipt, result)
    with Monitor() as monitor:
        code = subprocess.run(
            ["dotnet", builds["candidate"]["dll"], "--vm-tiering", "--soak", args.mode, "--policies", args.policy,
             "--seconds", str(args.seconds), "--out", str(args.out)]).returncode
    # 长测不判耗时，外部负载只作记录。
    write_json(receipt, {**result, "ExitCode": code, "FinishedAt": now(), "ExternalCpu": monitor.mean})
    return code


if __name__ == "__main__":
    sys.exit(main())
