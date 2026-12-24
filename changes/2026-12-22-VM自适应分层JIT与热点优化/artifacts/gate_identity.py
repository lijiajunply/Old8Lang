#!/usr/bin/env python3
"""源码、构建产物与机器环境的身份记录。采样与判定都以这里的摘要关联，避免混用不同版本的样本。

用法：
  gate_identity.py source   --root <仓库> --out <json>                       工作树分类摘要
  gate_identity.py register --builds <json> --label <名称> --dll <dll>
                            --root <源码目录> [--commit <提交>] [--note <文字>]  登记一份构建
  gate_identity.py verify   --builds <json> [--root <仓库>]                  复核登记（不符退出 4）
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import platform
import subprocess
import sys
from pathlib import Path

EXIT_MISMATCH = 4
IGNORED_PARTS = {"bin", "obj", ".git"}
SAMPLERS = ("isolated_recheck.py", "m4_end_to_end.py", "m5_soak.py", "gate_sampling.py", "gate_identity.py")
ENVIRONMENT_PREFIXES = ("DOTNET_", "COMPLUS_", "CORECLR_", "O8")
# 这些变量不影响被测进程的代码生成或调度，记录会让无关差异阻断续跑。
ENVIRONMENT_IGNORED = {
    "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE", "DOTNET_NOLOGO", "DOTNET_ROOT",
}


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def digest(entries: dict[str, str]) -> str:
    return hashlib.sha256(json.dumps(entries, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


def category(name: str) -> str:
    """把仓库内路径归入一类；只有 implementation 与 measurement 的变化会使性能样本失效。"""
    top = name.split("/", 1)[0]
    if name.endswith(".md"):
        return "docs"
    if top == "Old8Lang.Benchmarks" or (top == "changes" and name.rsplit("/", 1)[-1] in SAMPLERS):
        return "measurement"
    if top == "tools" or name.startswith("tests/Tools/") or (top == "changes" and name.endswith(".py")):
        return "tools"
    if top == "tests":
        return "tests"
    if top in ("libs", "apps", "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props") or \
            top.startswith("Old8Lang."):
        return "implementation"
    return "docs"


def list_files(root: Path) -> list[str]:
    """工作树用 git 列出已跟踪与未忽略文件；脱离仓库的源码副本直接遍历，跳过构建输出。"""
    if (root / ".git").exists():
        raw = subprocess.check_output(
            ["git", "-C", str(root), "ls-files", "-co", "--exclude-standard", "-z"],
            env={**os.environ, "GIT_OPTIONAL_LOCKS": "0"})
        names = {os.fsdecode(item) for item in raw.split(b"\0") if item}
    else:
        names = {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()}
    return sorted(n for n in names if not IGNORED_PARTS & set(n.split("/")) and (root / n).is_file())


def source_identity(root: Path) -> dict:
    groups: dict[str, dict[str, str]] = {
        "implementation": {}, "measurement": {}, "tools": {}, "tests": {}, "docs": {}}
    for name in list_files(root):
        groups[category(name)][name] = sha256(root / name)
    commit = None
    if (root / ".git").exists():
        commit = subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip()
    return {
        "root": str(root),
        "commit": commit,
        "digests": {group: digest(files) for group, files in groups.items()},
        "counts": {group: len(files) for group, files in groups.items()},
    }


def dll_hashes(dll: Path) -> dict[str, str]:
    """被测目录里的全部产品程序集，以及决定运行时版本的 runtimeconfig。"""
    names = sorted([*dll.parent.glob("Old8Lang*.dll"), dll.with_suffix(".runtimeconfig.json")])
    return {p.name: sha256(p) for p in names if p.is_file()}


def environment() -> dict:
    def text(*command: str) -> str:
        try:
            return subprocess.run(command, capture_output=True, text=True, timeout=60).stdout.strip()
        except (OSError, subprocess.TimeoutExpired):
            return ""

    power = [line.split() for line in text("pmset", "-g").splitlines() if "lowpowermode" in line or "powermode" in line]
    source = text("pmset", "-g", "batt").splitlines()
    return {
        "cpu": text("sysctl", "-n", "machdep.cpu.brand_string") or platform.processor(),
        "model": text("sysctl", "-n", "hw.model"),
        "os": f"{platform.system()} {platform.release()} {text('sw_vers', '-buildVersion')}".strip(),
        "architecture": platform.machine(),
        "sdk": text("dotnet", "--version"),
        "runtimes": sorted(line.split(" [")[0] for line in text("dotnet", "--list-runtimes").splitlines()),
        "power": {row[0]: row[1] for row in power if len(row) > 1},
        "powerSource": source[0] if source else "",
        "variables": {k: v for k, v in sorted(os.environ.items())
                      if k.upper().startswith(ENVIRONMENT_PREFIXES) and k not in ENVIRONMENT_IGNORED},
    }


def verify_build(label: str, build: dict) -> list[str]:
    """返回登记与磁盘产物之间的差异；空列表表示一致。"""
    dll = Path(build["dll"])
    if not dll.is_file():
        return [f"{label}：找不到 {dll}"]
    actual = dll_hashes(dll)
    names = sorted(set(actual) | set(build["dlls"]))
    return [f"{label}：{n} 与登记不符" for n in names if actual.get(n) != build["dlls"].get(n)]


def main() -> int:
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    source = commands.add_parser("source")
    source.add_argument("--root", type=Path, required=True)
    source.add_argument("--out", type=Path, required=True)
    register = commands.add_parser("register")
    register.add_argument("--builds", type=Path, required=True)
    register.add_argument("--label", required=True)
    register.add_argument("--dll", type=Path, required=True)
    register.add_argument("--root", type=Path, required=True)
    register.add_argument("--commit")
    register.add_argument("--note", default="")
    verify = commands.add_parser("verify")
    verify.add_argument("--builds", type=Path, required=True)
    verify.add_argument("--root", type=Path, help="同时要求 candidate 的实现摘要等于该工作树")
    args = parser.parse_args()

    if args.command == "source":
        result = {**source_identity(args.root.resolve()), "environment": environment()}
        args.out.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps(result["digests"], ensure_ascii=False))
        return 0

    builds = json.loads(args.builds.read_text()) if args.builds.exists() else {}
    if args.command == "register":
        if args.label in builds:
            print(f"{args.label} 已登记，不覆盖；请使用新的登记文件或名称", file=sys.stderr)
            return EXIT_MISMATCH
        identity = source_identity(args.root.resolve())
        builds[args.label] = {
            "dll": str(args.dll.resolve()), "commit": args.commit or identity["commit"],
            "source": identity["root"], "digests": identity["digests"], "note": args.note,
            "dlls": dll_hashes(args.dll.resolve()),
        }
        args.builds.write_text(json.dumps(builds, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({args.label: builds[args.label]["digests"]}, ensure_ascii=False))
        return 0

    problems = [problem for label, build in builds.items() for problem in verify_build(label, build)]
    if args.root and "candidate" in builds:
        current = source_identity(args.root.resolve())
        for group in ("implementation", "measurement"):
            if builds["candidate"]["digests"][group] != current["digests"][group]:
                problems.append(f"candidate 的 {group} 摘要与工作树不符")
    for problem in problems:
        print(problem, file=sys.stderr)
    return EXIT_MISMATCH if problems else 0


if __name__ == "__main__":
    sys.exit(main())
