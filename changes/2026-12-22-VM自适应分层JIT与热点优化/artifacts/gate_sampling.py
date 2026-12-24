"""采样脚本共用部分：外部负载监测、运行登记与原子落盘。"""
from __future__ import annotations

import datetime
import json
import os
import statistics
import subprocess
import sys
import threading
import time
from pathlib import Path

from gate_identity import digest, environment, verify_build
from gate_rules import EXIT_INVALID, EXIT_MISMATCH


def external_cpu(own: int) -> float:
    """返回本进程树之外的 CPU 占用之和（单核为 100）。"""
    rows = subprocess.run(["ps", "-Ao", "pid=,ppid=,%cpu="], capture_output=True, text=True).stdout.split("\n")
    table = {int(p): (int(q), float(c)) for p, q, c in (row.split() for row in rows if row.strip())}
    mine = {own}
    grown = True
    while grown:
        grown = False
        for pid, (parent, _) in table.items():
            if parent in mine and pid not in mine:
                mine.add(pid)
                grown = True
    return sum(cpu for pid, (_, cpu) in table.items() if pid not in mine)


class Monitor(threading.Thread):
    """采样期间每秒记录一次外部负载；用作上下文管理器，退出后读取 mean。"""

    def __init__(self) -> None:
        super().__init__(daemon=True)
        self.values: list[float] = []
        self.done = threading.Event()

    def run(self) -> None:
        while not self.done.is_set():
            self.values.append(external_cpu(os.getpid()))
            self.done.wait(1)

    def __enter__(self) -> "Monitor":
        self.start()
        return self

    def __exit__(self, *_: object) -> None:
        self.done.set()
        self.join()

    @property
    def mean(self) -> float:
        return round(statistics.mean(self.values), 1)


class LoadGate:
    """等到外部负载低于上限才放行；累计等待超过预算时以数据不完整结束，已有样本保留可续跑。"""

    def __init__(self, limit: float, max_wait: float) -> None:
        self.limit = limit
        self.max_wait = max_wait
        self.waited = 0.0

    def wait(self) -> None:
        while external_cpu(os.getpid()) > self.limit:
            if self.waited >= self.max_wait:
                print(f"外部负载持续高于 {self.limit}，累计等待 {self.waited:.0f} 秒后放弃；样本不完整", file=sys.stderr)
                sys.exit(EXIT_INVALID)
            time.sleep(2)
            self.waited += 2


def write_json(path: Path, value: object) -> None:
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False), encoding="utf-8")
    temporary.replace(path)


def now() -> str:
    return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")


def run_id(plan: dict) -> str:
    return digest({key: json.dumps(plan[key], sort_keys=True, ensure_ascii=False)
                   for key in plan if key not in ("id", "created")})


def open_run(out: Path, plan: dict) -> str:
    """
    登记一次采样：构建、参数、环境、负载、策略与进程数在开始前固定。
    目录已有登记时必须完全一致才能续跑，否则退出 4，不会混入其他版本的样本。
    """
    problems = [p for label, build in plan["builds"].items() for p in verify_build(label, build)]
    if problems:
        print("\n".join(problems), file=sys.stderr)
        sys.exit(EXIT_MISMATCH)
    plan = {**plan, "environment": environment()}
    plan["id"] = run_id(plan)
    out.mkdir(parents=True, exist_ok=True)
    target = out / "run.json"
    if target.exists():
        existing = json.loads(target.read_text())
        if existing.get("id") != plan["id"]:
            changed = [k for k in plan if k != "id" and existing.get(k) != plan[k]]
            print(f"{out} 已登记另一组采样，差异字段：{'、'.join(changed)}；请使用新目录", file=sys.stderr)
            sys.exit(EXIT_MISMATCH)
    else:
        if any(out.glob("*samples.json")):
            print(f"{out} 有样本但没有登记，不能续跑；请使用新目录", file=sys.stderr)
            sys.exit(EXIT_MISMATCH)
        write_json(target, {**plan, "created": now()})
    return plan["id"]


def load_builds(path: Path, labels: set[str]) -> dict:
    builds = json.loads(path.read_text())
    missing = labels - builds.keys()
    if missing:
        print(f"{path} 没有登记：{'、'.join(sorted(missing))}", file=sys.stderr)
        sys.exit(EXIT_MISMATCH)
    return {label: builds[label] for label in sorted(labels)}
