#!/usr/bin/env python3
"""Old8Lang 开发者秒级自检入口（< 15 秒目标）。

步骤：
  1. python3 tests/Tools/check_layout.py（布局、命名空间、行数、弱断言、文档断链）
  2. dotnet build Old8Lang.slnx -warnaserror -v q（增量编译 + C# 14 / xUnit1004 零新增告警）
  3. Architecture 程序集边界测试
可选 --rider 对 changed .cs 运行 jb inspectcode。
--fast 仅执行布局门禁，适合 pre-commit 钩子。
"""
from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[1]


def run_step(title: str, command: list[str], cwd: Path = REPO) -> int:
    print(f"\n==> {title}\n$ {' '.join(command)}")
    completed = subprocess.run(command, cwd=cwd)
    if completed.returncode != 0:
        print(f"步骤失败（退出码 {completed.returncode}）：{title}", file=sys.stderr)
    return completed.returncode


def changed_cs_files() -> list[str]:
    completed = subprocess.run(
        ["git", "diff", "--name-only", "HEAD"],
        cwd=REPO, capture_output=True, text=True,
    )
    files = [line for line in completed.stdout.splitlines() if line.endswith(".cs")]
    untracked = subprocess.run(
        ["git", "ls-files", "--others", "--exclude-standard"],
        cwd=REPO, capture_output=True, text=True,
    )
    files.extend(line for line in untracked.stdout.splitlines() if line.endswith(".cs"))
    return sorted(set(files))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--fast", action="store_true", help="仅运行布局门禁（pre-commit 用）")
    parser.add_argument("--rider", action="store_true", help="对变更 .cs 运行 jb inspectcode")
    parser.add_argument("--configuration", default="Debug")
    args = parser.parse_args()

    layout = run_step(
        "布局与规范门禁",
        [sys.executable, str(REPO / "tests" / "Tools" / "check_layout.py")],
    )
    if layout != 0 or args.fast:
        return layout

    build = run_step(
        "全解决方案增量编译（warnaserror）",
        ["dotnet", "build", "Old8Lang.slnx", "--configuration", args.configuration, "-warnaserror", "-v", "q", "-clp:ErrorsOnly", "--nologo"],
    )
    if build != 0:
        return build

    test_command = [
        "dotnet", "test",
        "tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj",
        "--configuration", args.configuration,
        "--no-build",
        "--filter", "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture",
        "--nologo",
    ]
    print(f"\n==> Architecture 程序集边界测试\n$ {' '.join(test_command)}")
    completed = subprocess.run(test_command, cwd=REPO, capture_output=True, text=True)
    output = (completed.stdout or "") + (completed.stderr or "")
    print(output)
    if completed.returncode != 0 or "Passed!" not in output:
        print("Architecture 测试未通过或零发现。", file=sys.stderr)
        return completed.returncode or 1

    if args.rider:
        jb = shutil.which("jb")
        if jb is None:
            print("未找到 jb（JetBrains.ReSharper.GlobalTools），跳过 Rider 静态检查。", file=sys.stderr)
            return 1
        changed = changed_cs_files()
        if not changed:
            print("没有变更的 .cs 文件，跳过 jb inspectcode。")
        else:
            result = run_step(
                "Rider inspectcode（变更文件）",
                [
                    jb, "inspectcode", str(REPO / "Old8Lang.slnx"),
                    f"--properties:Configuration={args.configuration}",
                    "--severity=WARNING", "--no-build", "--output=-",
                ],
            )
            if result != 0:
                return result
    print("\n开发自检通过。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
