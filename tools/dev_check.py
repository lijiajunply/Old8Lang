#!/usr/bin/env python3
"""Old8Lang 开发者自检入口。

步骤：
  1. python3 tests/Tools/check_layout.py（布局、命名空间、行数、弱断言、文档断链）
  2. dotnet build Old8Lang.slnx -warnaserror -v q（增量编译 + C# 14 / xUnit1004 零新增告警）
  3. Architecture 程序集边界测试
  4. 受影响特性的契约用例（tests/Tools/affected_contracts.py）；没有相关改动时不运行
前三步为秒级；第 4 步的耗时取决于改动范围，修改语言实现时会运行全部契约用例，
开发中可用 --features SYN-OP-013 只运行指定特性。
可选 --rider 对 changed .cs 运行 jb inspectcode。
--fast 仅执行布局门禁，适合 pre-commit 钩子。
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPO / "tests" / "Tools"))


def dotnet_env() -> dict[str, str]:
    """固定 dotnet 测试输出语言并隔离遥测，保证门禁输出解析稳定。"""
    env = os.environ.copy()
    env["DOTNET_CLI_UI_LANGUAGE"] = "en"
    env.setdefault("DOTNET_NOLOGO", "1")
    env.setdefault("DOTNET_CLI_TELEMETRY_OPTOUT", "1")
    return env


def run_step(title: str, command: list[str], cwd: Path = REPO) -> int:
    print(f"\n==> {title}\n$ {' '.join(command)}")
    env = dotnet_env() if command and command[0] == "dotnet" else None
    completed = subprocess.run(command, cwd=cwd, env=env)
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
    parser.add_argument("--features", default="", help="逗号分隔的特性 ID；无法对应到特性的改动不再触发全部契约用例")
    parser.add_argument("--base", help="受影响范围的比较基准，默认为与 master 的合并基点")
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
    completed = subprocess.run(test_command, cwd=REPO, capture_output=True, text=True, env=dotnet_env())
    output = (completed.stdout or "") + (completed.stderr or "")
    print(output)
    passed_marker = any(marker in output for marker in ("Passed!", "已通过!"))
    if completed.returncode != 0 or not passed_marker:
        print("Architecture 测试未通过或零发现。", file=sys.stderr)
        return completed.returncode or 1

    import affected_contracts  # 延后导入：--fast 不需要

    print("\n==> 受影响特性的契约用例")
    contracts = affected_contracts.run(
        REPO, args.configuration, dotnet_env(), args.base,
        {feature.strip() for feature in args.features.split(",") if feature.strip()})
    if contracts != 0:
        return contracts

    if args.rider:
        jb = shutil.which("jb")
        if jb is None:
            print("未找到 jb（JetBrains.ReSharper.GlobalTools），跳过 Rider 静态检查。", file=sys.stderr)
            return 1
        changed = changed_cs_files()
        if not changed:
            print("没有变更的 .cs 文件，跳过 jb inspectcode。")
        else:
            with tempfile.NamedTemporaryFile(suffix=".sarif", delete=False) as report_file:
                report_path = Path(report_file.name)
            try:
                result = run_step(
                    "Rider inspectcode（变更文件）",
                    [
                        jb, "inspectcode", str(REPO / "Old8Lang.slnx"),
                        f"--properties:Configuration={args.configuration}",
                        "--severity=WARNING", "--no-build",
                        f"--include={';'.join(changed)}",
                        "--format=Sarif", f"--output={report_path}",
                    ],
                )
                if result != 0:
                    return result
                problems = parse_inspectcode_report(report_path)
                if problems:
                    print(f"Rider inspectcode 发现 {len(problems)} 条 warning/error：", file=sys.stderr)
                    for problem in problems[:50]:
                        print(f"- {problem}", file=sys.stderr)
                    return 1
            finally:
                report_path.unlink(missing_ok=True)
    print("\n开发自检通过。")
    return 0


def parse_inspectcode_report(path: Path) -> list[str]:
    """读取 InspectCode SARIF 报告，返回 warning/error 级问题；jb 进程退出码本身不反映告警。"""
    if not path.exists() or path.stat().st_size == 0:
        return ["InspectCode 未生成 SARIF 报告"]
    payload = json.loads(path.read_text(encoding="utf-8"))
    problems: list[str] = []
    for run in payload.get("runs", []):
        for result in run.get("results", []):
            level = str(result.get("level", "warning")).lower()
            if level not in {"warning", "error"}:
                continue
            rule_id = result.get("ruleId", "unknown")
            message = (result.get("message") or {}).get("text", "")
            locations = result.get("locations") or []
            location = ""
            if locations:
                physical = locations[0].get("physicalLocation") or {}
                artifact = (physical.get("artifactLocation") or {}).get("uri", "")
                region = physical.get("region") or {}
                line = region.get("startLine")
                location = f"{artifact}:{line}" if line else artifact
            problems.append(f"{location} [{rule_id}] {message}".strip())
    return problems


if __name__ == "__main__":
    raise SystemExit(main())
