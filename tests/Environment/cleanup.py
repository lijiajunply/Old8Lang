#!/usr/bin/env python3
"""清理 prepare.py 为本轮 runId 创建的 Compose 资源；不触碰共享服务。"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
ARTIFACTS = REPO / "tests" / "artifacts" / "environment"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-id", required=True)
    args = parser.parse_args()

    plan_path = ARTIFACTS / args.run_id / "env.json"
    if not plan_path.exists():
        print(f"没有本轮 ownership 记录，拒绝清理: {plan_path}", file=sys.stderr)
        return 3
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
    if plan.get("runId") != args.run_id:
        print("ownership runId 不匹配，拒绝清理。", file=sys.stderr)
        return 3

    ownership = plan.get("ownership", {})
    project = ownership.get("composeProject")
    compose_file = ownership.get("composeFile")
    if not project or not compose_file:
        print("本轮没有容器资源需要清理。")
        return 0

    completed = subprocess.run(
        ["docker", "compose", "-f", compose_file, "-p", project, "down", "-v", "--remove-orphans"],
    )
    if completed.returncode != 0:
        print("Compose 清理失败，请人工核查本轮 project。", file=sys.stderr)
        return 3
    print(f"已清理 Compose project: {project}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
