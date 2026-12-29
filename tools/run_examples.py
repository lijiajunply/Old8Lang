#!/usr/bin/env python3
"""全文本官方示例运行测试（Docs/examples/*.old8 × 三模式）。

默认对 Docs/examples/ 下所有示例依次以 -f（解释）、-vm（虚拟机）、-il（IL）运行，
每个用例在独立临时工作目录执行，核对退出码与末尾完成标记（*-ok）。
明确登记的跨模式不兼容示例仍会实际执行并校验预期错误信息；若未来变为通过，会提示移除标注。

典型用法：
  python3 tools/run_examples.py                         # Debug 三模式全跑
  python3 tools/run_examples.py --modes f               # 仅解释模式（~5s）
  python3 tools/run_examples.py -c Release --no-build   # 复用 Release 构建产物
  python3 tools/run_examples.py --filter language-      # 只跑名称包含 language- 的示例
"""
from __future__ import annotations

import argparse
import os
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from dataclasses import dataclass
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[1]
EXAMPLES_DIR = REPO / "Docs" / "examples"
APP_PROJECT = REPO / "apps" / "Old8Lang.App" / "Old8Lang.App.csproj"

# 与 tests/Old8Lang.Tests.Parser/Differential/OfficialExamplesParseTests.cs 保持一致。
EXAMPLES: dict[str, str] = {
    "api-collections.old8": "api-collections-ok",
    "api-globals.old8": "api-globals-ok",
    "api-libraries.old8": "api-libraries-ok",
    "api-stdlib.old8": "api-stdlib-ok",
    "api-testing.old8": "api-testing-ok",
    "api-values.old8": "api-values-ok",
    "examples.old8": "examples-index-ok",
    "language-advanced.old8": "language-advanced-ok",
    "language-basics.old8": "language-basics-ok",
    "language-functions-classes.old8": "functions-classes-ok",
    "language-preprocessor.old8": "preprocessor-ok",
}

MODE_FLAGS: dict[str, str] = {
    "f": "-f",
    "vm": "-vm",
    "il": "-il",
}

# 明确排查并标注的不兼容项：(文件名, 模式) -> (原因, 预期错误片段)。
# 仍会实际运行以确认失败原因未漂移；若该模式已支持并通过，脚本会报错提示清理标注。
KNOWN_INCOMPATIBILITIES: dict[tuple[str, str], tuple[str, str]] = {
    (
        "api-globals.old8",
        "vm",
    ): ("Exec 动态注入编译期未声明变量 demoExecValue（解释器专属动态特性）", "demoExecValue"),
    (
        "api-globals.old8",
        "il",
    ): ("Exec 动态注入编译期未声明变量 demoExecValue（解释器专属动态特性）", "demoExecValue"),
    (
        "api-testing.old8",
        "il",
    ): ("Mock.CreateMock 在 IL 模式明确不支持", "Mock.CreateMock 在 IL 模式不支持"),
}


@dataclass(frozen=True)
class ExampleResult:
    file_name: str
    mode: str
    status: str  # PASS | EXPECTED_INCOMPAT | FAIL | RECOVERED
    elapsed: float
    detail: str = ""


def dotnet_env() -> dict[str, str]:
    env = os.environ.copy()
    env["DOTNET_CLI_UI_LANGUAGE"] = "en"
    env.setdefault("DOTNET_NOLOGO", "1")
    env.setdefault("DOTNET_CLI_TELEMETRY_OPTOUT", "1")
    return env


def app_dll_path(configuration: str) -> Path:
    return REPO / "apps" / "Old8Lang.App" / "bin" / configuration / "net10.0" / "Old8Lang.App.dll"


def ensure_app_built(configuration: str, no_build: bool) -> Path | None:
    dll = app_dll_path(configuration)
    if no_build:
        if not dll.exists():
            print(f"缺少已构建产物：{dll}（请去掉 --no-build 或先构建 Old8Lang.App）", file=sys.stderr)
            return None
        return dll
    command = [
        "dotnet", "build", str(APP_PROJECT),
        "--configuration", configuration,
        "-v", "q", "--nologo",
    ]
    completed = subprocess.run(command, cwd=REPO, env=dotnet_env())
    if completed.returncode != 0 or not dll.exists():
        print("构建 Old8Lang.App 失败。", file=sys.stderr)
        return None
    return dll


def run_one(dll: Path, file_name: str, end_marker: str, mode: str, timeout: int) -> ExampleResult:
    example_path = EXAMPLES_DIR / file_name
    flag = MODE_FLAGS[mode]
    incompat = KNOWN_INCOMPATIBILITIES.get((file_name, mode))
    started = time.monotonic()

    try:
        with tempfile.TemporaryDirectory(prefix="o8-example-") as workdir:
            completed = subprocess.run(
                ["dotnet", str(dll), flag, str(example_path)],
                cwd=workdir,
                env=dotnet_env(),
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                timeout=timeout,
            )
    except subprocess.TimeoutExpired:
        return ExampleResult(file_name, mode, "FAIL", time.monotonic() - started, f"运行超时（>{timeout}s）")

    elapsed = time.monotonic() - started
    stdout_lines = [line.strip() for line in completed.stdout.splitlines()]
    has_marker = end_marker in stdout_lines
    combined = (completed.stdout or "") + "\n" + (completed.stderr or "")

    if incompat is not None:
        reason, expected_snippet = incompat
        if completed.returncode == 0 and has_marker:
            return ExampleResult(
                file_name, mode, "RECOVERED", elapsed,
                f"原登记不兼容项现已通过，请从 KNOWN_INCOMPATIBILITIES 与示例头部注释中移除（原原因：{reason}）",
            )
        if completed.returncode != 0 and expected_snippet in combined:
            return ExampleResult(file_name, mode, "EXPECTED_INCOMPAT", elapsed, reason)
        return ExampleResult(
            file_name, mode, "FAIL", elapsed,
            f"不兼容项表现偏离预期（exit={completed.returncode}，未命中片段 {expected_snippet!r}）",
        )

    if completed.returncode == 0 and has_marker:
        return ExampleResult(file_name, mode, "PASS", elapsed)

    tail = [line for line in combined.splitlines() if line.strip()][-3:]
    detail = f"exit={completed.returncode}, marker={end_marker!r} {'found' if has_marker else 'missing'}"
    if tail:
        detail += " | " + " / ".join(line[:120] for line in tail)
    return ExampleResult(file_name, mode, "FAIL", elapsed, detail)


def check_catalog_coverage() -> list[str]:
    actual = sorted(p.name for p in EXAMPLES_DIR.glob("*.old8"))
    expected = sorted(EXAMPLES)
    problems: list[str] = []
    missing = set(actual) - set(expected)
    extra = set(expected) - set(actual)
    if missing:
        problems.append(f"Docs/examples 新增文件未登记到 tools/run_examples.py：{', '.join(sorted(missing))}")
    if extra:
        problems.append(f"tools/run_examples.py 登记了不存在的示例：{', '.join(sorted(extra))}")
    return problems


def parse_modes(raw: str) -> list[str]:
    modes = [item.strip().lower().lstrip("-") for item in raw.split(",") if item.strip()]
    invalid = [m for m in modes if m not in MODE_FLAGS]
    if not modes or invalid:
        raise ValueError(f"无效模式：{invalid or raw}（可选：f, vm, il）")
    return list(dict.fromkeys(modes))


def run_examples(
    configuration: str = "Debug",
    modes_raw: str = "f,vm,il",
    no_build: bool = False,
    jobs: int = 4,
    timeout: int = 60,
    name_filter: str = "",
) -> int:
    catalog_problems = check_catalog_coverage()
    if catalog_problems:
        for problem in catalog_problems:
            print(problem, file=sys.stderr)
        return 2

    try:
        modes = parse_modes(modes_raw)
    except ValueError as exc:
        print(str(exc), file=sys.stderr)
        return 2

    selected = {
        name: marker for name, marker in sorted(EXAMPLES.items())
        if not name_filter or name_filter in name
    }
    if not selected:
        print(f"未匹配到任何示例（--filter {name_filter!r}）。", file=sys.stderr)
        return 2

    dll = ensure_app_built(configuration, no_build)
    if dll is None:
        return 2

    tasks = [(name, marker, mode) for mode in modes for name, marker in selected.items()]
    started = time.monotonic()
    results: list[ExampleResult] = []
    workers = max(1, min(jobs, len(tasks)))
    with ThreadPoolExecutor(max_workers=workers) as pool:
        future_map = {
            pool.submit(run_one, dll, name, marker, mode, timeout): (mode, name)
            for name, marker, mode in tasks
        }
        for future in as_completed(future_map):
            results.append(future.result())

    order = {(mode, name): idx for idx, (name, _, mode) in enumerate(tasks)}
    results.sort(key=lambda r: order[(r.mode, r.file_name)])

    passed = [r for r in results if r.status == "PASS"]
    incompat = [r for r in results if r.status == "EXPECTED_INCOMPAT"]
    failed = [r for r in results if r.status in {"FAIL", "RECOVERED"}]

    for mode in modes:
        mode_results = [r for r in results if r.mode == mode]
        mode_pass = sum(1 for r in mode_results if r.status == "PASS")
        mode_incompat = sum(1 for r in mode_results if r.status == "EXPECTED_INCOMPAT")
        mode_fail = sum(1 for r in mode_results if r.status in {"FAIL", "RECOVERED"})
        print(f"  [-{mode}] 通过 {mode_pass}/{len(mode_results)}，已标注不兼容 {mode_incompat}，失败 {mode_fail}")
        for r in mode_results:
            if r.status == "EXPECTED_INCOMPAT":
                print(f"        [不兼容] {r.file_name}: {r.detail}")
            elif r.status in {"FAIL", "RECOVERED"}:
                print(f"        [{r.status}] {r.file_name} ({r.elapsed:.2f}s): {r.detail}", file=sys.stderr)

    total_elapsed = time.monotonic() - started
    print(
        f"Docs/examples 全文本运行汇总：通过 {len(passed)}，已标注不兼容 {len(incompat)}，"
        f"失败 {len(failed)}（模式={','.join(modes)}，耗时 {total_elapsed:.2f}s）。"
    )
    return 0 if not failed else 1


def main() -> int:
    parser = argparse.ArgumentParser(description="运行 Docs/examples/*.old8 全文本冒烟测试")
    parser.add_argument("-c", "--configuration", default="Debug")
    parser.add_argument("--modes", default="f,vm,il", help="逗号分隔模式：f,vm,il（默认三模式全跑）")
    parser.add_argument("--no-build", action="store_true", help="跳过构建，直接复用现有 Old8Lang.App.dll")
    parser.add_argument("--jobs", type=int, default=4, help="并发执行数（默认 4）")
    parser.add_argument("--timeout", type=int, default=60, help="单文件超时秒数（默认 60）")
    parser.add_argument("--filter", default="", help="只运行文件名包含指定子串的示例")
    args = parser.parse_args()
    return run_examples(
        configuration=args.configuration,
        modes_raw=args.modes,
        no_build=args.no_build,
        jobs=args.jobs,
        timeout=args.timeout,
        name_filter=args.filter,
    )


if __name__ == "__main__":
    raise SystemExit(main())
