#!/usr/bin/env python3
"""Old8Lang 分级开发自检入口。

分级（--tier）：
  fast     (L0 纯文档/配置，等价 --fast)
           仅运行布局与文档断链门禁（check_layout.py，~2s）。
  small    (L1 小功能 / 局部 Bug 修复)
           布局门禁 → 全仓零警告增量编译 → 相关测试（--project/--filter 或 --features 或精确映射的受影响契约，
           不因未映射源码回退全量契约）→ Docs/examples 全文本三模式运行测试。
  standard (L2 中等改动 / 跨后端新特性，默认)
           布局门禁 → 全仓零警告增量编译 → Architecture 边界测试 → 受影响特性的契约用例
           （+ 可选 --project/--filter）→ Docs/examples 全文本三模式运行测试。
  full     (L3 大改动 / 公共运行时 / 合入验收)
           七项目默认档门禁（run_tests.py --profile default --gate pr）→ Docs/examples 全文本三模式运行测试。

可选参数：
  --features SYN-OP-013,API-GLB-001   指定运行对应特性的契约用例
  --project Parser --filter FooTests  对指定测试项目运行定向 xUnit 用例
  --examples-modes f,vm,il            控制全文本示例运行模式（默认三模式全跑；可用 f 提速）
  --no-examples                       显式跳过 Docs/examples 全文本运行测试
  --rider                             对变更 .cs 运行 jb inspectcode
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[1]
TOOLS_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(REPO / "tests" / "Tools"))
sys.path.insert(0, str(TOOLS_DIR))

TEST_PROJECTS = ("Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration")
CODEGEN_CONFIG = "Old8Lang.CodeGen/visitor-codegen.json"


def codegen_check_command(configuration: str) -> list[str]:
    return [
        "dotnet",
        f"Old8Lang.CodeGen/bin/{configuration}/net10.0/Old8Lang.CodeGen.dll",
        "--check",
        "--config",
        CODEGEN_CONFIG,
    ]


def run_codegen_check(configuration: str, repo: Path = REPO) -> int:
    dll = repo / "Old8Lang.CodeGen" / "bin" / configuration / "net10.0" / "Old8Lang.CodeGen.dll"
    if not dll.exists():
        print(
            f"未找到 Old8Lang.CodeGen 构建产物：{dll.relative_to(repo) if repo in dll.parents else dll}；请先构建 Old8Lang.slnx。",
            file=sys.stderr,
        )
        return 1
    return run_step("CodeGen 生成物漂移检查（--check）", codegen_check_command(configuration))


def hooks_configured(repo: Path = REPO) -> bool:
    try:
        completed = subprocess.run(
            ["git", "config", "--get", "core.hooksPath"],
            cwd=repo, capture_output=True, text=True,
        )
    except OSError:
        return False
    return completed.returncode == 0 and completed.stdout.strip() == ".githooks"


def install_hooks(repo: Path = REPO) -> int:
    completed = subprocess.run(["git", "config", "core.hooksPath", ".githooks"], cwd=repo)
    if completed.returncode != 0:
        print("设置 git core.hooksPath 失败。", file=sys.stderr)
        return completed.returncode or 1
    for name in ("pre-commit", "commit-msg"):
        hook = repo / ".githooks" / name
        if hook.exists():
            hook.chmod(hook.stat().st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
    print("已启用仓库 Git Hooks：core.hooksPath=.githooks。")
    return 0


def maybe_hint_hooks(repo: Path = REPO, environ: dict[str, str] | None = None) -> None:
    env = os.environ if environ is None else environ
    if env.get("CI"):
        return
    if not hooks_configured(repo):
        print(
            "提示：尚未启用仓库 Git Hooks，可运行 python3 tools/dev_check.py --install-hooks 启用。",
            file=sys.stderr,
        )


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


def run_dotnet_test(title: str, project: str, configuration: str, test_filter: str = "") -> int:
    csproj = f"tests/Old8Lang.Tests.{project}/Old8Lang.Tests.{project}.csproj"
    command = [
        "dotnet", "test", csproj,
        "--configuration", configuration,
        "--no-build",
        "--nologo",
    ]
    if test_filter:
        command.extend(["--filter", test_filter])
    print(f"\n==> {title}\n$ {' '.join(command)}")
    completed = subprocess.run(command, cwd=REPO, capture_output=True, text=True, encoding="utf-8", errors="replace", env=dotnet_env())
    output = (completed.stdout or "") + (completed.stderr or "")
    print(output)
    passed_marker = any(marker in output for marker in ("Passed!", "已通过!"))
    if completed.returncode != 0 or not passed_marker:
        print(f"{title} 未通过或零发现。", file=sys.stderr)
        return completed.returncode or 1
    return 0


def parse_projects(raw_items: list[str]) -> list[str]:
    projects: list[str] = []
    for item in raw_items:
        for name in item.split(","):
            cleaned = name.strip()
            if cleaned:
                projects.append(cleaned)
    invalid = [p for p in projects if p not in TEST_PROJECTS]
    if invalid:
        raise ValueError(f"未知测试项目：{', '.join(invalid)}（可选：{', '.join(TEST_PROJECTS)}）")
    return list(dict.fromkeys(projects))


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


def run_examples_step(configuration: str, modes: str) -> int:
    import run_examples

    print(f"\n==> Docs/examples 全文本运行测试（模式：{modes}）")
    return run_examples.run_examples(
        configuration=configuration,
        modes_raw=modes,
        no_build=True,
    )


def run_rider_step(configuration: str) -> int:
    jb = shutil.which("jb")
    if jb is None:
        print("未找到 jb（JetBrains.ReSharper.GlobalTools），跳过 Rider 静态检查。", file=sys.stderr)
        return 1
    changed = changed_cs_files()
    if not changed:
        print("没有变更的 .cs 文件，跳过 jb inspectcode。")
        return 0
    with tempfile.NamedTemporaryFile(suffix=".sarif", delete=False) as report_file:
        report_path = Path(report_file.name)
    try:
        result = run_step(
            "Rider inspectcode（变更文件）",
            [
                jb, "inspectcode", str(REPO / "Old8Lang.slnx"),
                f"--properties:Configuration={configuration}",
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
        return 0
    finally:
        report_path.unlink(missing_ok=True)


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


def main() -> int:
    parser = argparse.ArgumentParser(description="Old8Lang 分级开发自检入口")
    parser.add_argument(
        "--tier",
        choices=("fast", "small", "standard", "full"),
        default="standard",
        help="自检级别：fast(L0文档) | small(L1小功能) | standard(L2中等改动,默认) | full(L3七项目默认档)",
    )
    parser.add_argument("--fast", action="store_true", help="等价 --tier fast（仅运行布局门禁，pre-commit 用）")
    parser.add_argument("--rider", action="store_true", help="对变更 .cs 运行 jb inspectcode")
    parser.add_argument("-c", "--configuration", default=None, help="构建配置（full 默认 Release，其余默认 Debug）")
    parser.add_argument("--features", default="", help="逗号分隔的特性 ID（如 SYN-OP-013,API-GLB-001）")
    parser.add_argument("--project", action="append", default=[], dest="projects", help="定向运行的测试项目（可重复或逗号分隔）")
    parser.add_argument("--filter", default="", help="定向 xUnit 过滤表达式（须配合 --project 使用）")
    parser.add_argument("--examples-modes", default="f,vm,il", help="全文本示例运行模式（默认 f,vm,il）")
    parser.add_argument("--no-examples", action="store_true", help="跳过 Docs/examples 全文本运行测试")
    parser.add_argument("--base", help="受影响范围的比较基准，默认为与 master 的合并基点")
    parser.add_argument("--install-hooks", action="store_true", help="配置 git core.hooksPath=.githooks 并确保钩子可执行")
    args = parser.parse_args()

    if args.install_hooks:
        return install_hooks()
    maybe_hint_hooks()

    tier = "fast" if args.fast else args.tier
    configuration = args.configuration or ("Release" if tier == "full" else "Debug")

    try:
        projects = parse_projects(args.projects)
    except ValueError as exc:
        print(str(exc), file=sys.stderr)
        return 2

    if args.filter and not projects:
        print("使用 --filter 时请同时通过 --project 指定测试项目（如 --project Backends）。", file=sys.stderr)
        return 2

    features = {feature.strip() for feature in args.features.split(",") if feature.strip()}

    if tier == "full":
        gate = run_step(
            f"七项目默认档门禁（{configuration} / gate=pr）",
            [
                sys.executable,
                str(REPO / "tests" / "Tools" / "run_tests.py"),
                "--profile", "default",
                "--configuration", configuration,
                "--gate", "pr",
            ],
        )
        if gate != 0:
            return gate
        if not args.no_examples:
            ex_rc = run_examples_step(configuration, args.examples_modes)
            if ex_rc != 0:
                return ex_rc
        if args.rider:
            rider_rc = run_rider_step(configuration)
            if rider_rc != 0:
                return rider_rc
        print("\n开发自检通过（tier=full）。")
        return 0

    layout = run_step(
        "布局与规范门禁",
        [sys.executable, str(REPO / "tests" / "Tools" / "check_layout.py")],
    )
    if layout != 0 or tier == "fast":
        return layout

    build = run_step(
        f"全解决方案增量编译（{configuration} / warnaserror）",
        [
            "dotnet", "build", "Old8Lang.slnx",
            "--configuration", configuration,
            "-warnaserror", "-v", "q", "-clp:ErrorsOnly", "--nologo",
        ],
    )
    if build != 0:
        return build

    codegen_rc = run_codegen_check(configuration)
    if codegen_rc != 0:
        return codegen_rc

    if tier == "standard":
        arch_rc = run_dotnet_test(
            "Architecture 程序集边界测试",
            "Integration",
            configuration,
            "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture",
        )
        if arch_rc != 0:
            return arch_rc

    for project in projects:
        title = f"定向测试：{project}" + (f"（filter={args.filter}）" if args.filter else "")
        proj_rc = run_dotnet_test(title, project, configuration, args.filter)
        if proj_rc != 0:
            return proj_rc

    run_contracts = tier == "standard" or bool(features) or not projects
    if run_contracts:
        import affected_contracts  # 延后导入：fast 不需要

        print("\n==> 受影响特性的契约用例")
        contracts = affected_contracts.run(
            REPO,
            configuration,
            dotnet_env(),
            args.base,
            features,
            skip_unmapped=(tier == "small" and not features),
        )
        if contracts != 0:
            return contracts

    if not args.no_examples:
        ex_rc = run_examples_step(configuration, args.examples_modes)
        if ex_rc != 0:
            return ex_rc

    if args.rider:
        rider_rc = run_rider_step(configuration)
        if rider_rc != 0:
            return rider_rc

    print(f"\n开发自检通过（tier={tier}）。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
