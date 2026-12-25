#!/usr/bin/env python3
"""依次执行验收步骤：每步独立限时、独立日志、独立退出码，一步超时不影响其他步骤的结果。

用法：run_steps.py --plan <steps.json> --out <新目录> [--gate <serial_gate.py> --lane vm]
steps.json 为 [{"name", "timeout", "command": [...], "requires": [步骤名]}]。
指定 --gate 时每步各自取得共享锁，本脚本自身不得再放进 serial_gate.py 中运行。
总退出码是按顺序遇到的首个非零值；前置步骤失败而未执行的步骤记为“未执行”，不会算作通过。
"""
from __future__ import annotations

import argparse
import json
import os
import signal
import subprocess
import sys
import time
from pathlib import Path

from gate_rules import EXIT_INVALID, EXIT_TIMEOUT
from gate_sampling import now, write_json


def execute(command: list[str], timeout: int, log: Path, gate: list[str]) -> int:
    """限时执行；有 serial_gate 时由它限时，否则在这里终止整个进程组并返回 124。"""
    with log.open("xb") as output:
        child = subprocess.Popen([*gate, *([str(timeout)] if gate else []), *command],
                                 stdout=output, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            return child.wait(None if gate else timeout)
        except subprocess.TimeoutExpired:
            os.killpg(child.pid, signal.SIGTERM)
            try:
                child.wait(10)
            except subprocess.TimeoutExpired:
                os.killpg(child.pid, signal.SIGKILL)
                child.wait()
            return EXIT_TIMEOUT


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--plan", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--gate", type=Path)
    parser.add_argument("--lane", default="vm")
    args = parser.parse_args()
    steps = json.loads(args.plan.read_text())
    if not steps or len({step["name"] for step in steps}) != len(steps):
        parser.error("步骤为空或重名")
    args.out.mkdir(parents=True)
    gate = [sys.executable, str(args.gate), args.lane] if args.gate else []
    results: list[dict] = []
    first = 0
    for step in steps:
        passed = {r["name"] for r in results if r["code"] == 0}
        blocked = [name for name in step.get("requires", []) if name not in passed]
        row = {"name": step["name"], "command": step["command"], "timeout": step["timeout"], "startedAt": now()}
        if blocked:
            row |= {"code": None, "status": "未执行", "blockedBy": blocked}
            first = first or EXIT_INVALID
        else:
            started = time.monotonic()
            code = execute(step["command"], step["timeout"], args.out / f"{step['name']}.log", gate)
            row |= {"code": code, "status": "超时" if code == EXIT_TIMEOUT else "通过" if code == 0 else "失败",
                    "seconds": round(time.monotonic() - started, 1)}
            first = first or code
        results.append(row)
        write_json(args.out / "steps-result.json", {"exit": first, "complete": len(results) == len(steps), "steps": results})
        print(f"{row['name']}：{row['status']}（{row['code']}）", flush=True)
    return first


if __name__ == "__main__":
    sys.exit(main())
