#!/usr/bin/env python3
"""校验七项目测试布局、资源根、运行配置与旧体系残留。"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
TESTS = REPO / "tests"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()

    layout = json.loads((TESTS / "Catalog" / "file-layout.json").read_text(encoding="utf-8"))
    problems: list[str] = []

    for entry in layout["projects"]:
        path = REPO / entry["path"]
        if not path.exists():
            problems.append(f"缺少测试项目: {entry['path']}")
            continue
        text = path.read_text(encoding="utf-8")
        effective = re.sub(r"<!--.*?-->", "", text, flags=re.S)
        imports_test_packages = "TestPackages.props" in effective
        if entry.get("isTest"):
            if not imports_test_packages:
                problems.append(f"测试项目未导入 TestPackages.props: {entry['path']}")
        else:
            if imports_test_packages:
                problems.append(f"非测试项目不得导入 TestPackages.props: {entry['path']}")
    for relative in layout["requiredPaths"]:
        if not (REPO / relative).exists():
            problems.append(f"缺少必需路径: {relative}")
    for relative in layout["forbiddenPaths"]:
        if (REPO / relative).exists():
            problems.append(f"旧体系路径仍存在: {relative}")
    for directory in layout["testFileGroups"]:
        if not (TESTS / "TestFiles" / directory).is_dir():
            problems.append(f"缺少 TestFiles 分组: {directory}")

    resource_check = subprocess.run(
        [sys.executable, str(TESTS / "Tools" / "refresh_resource_index.py"), "--check"],
        capture_output=True,
        text=True,
    )
    if resource_check.returncode != 0:
        problems.append("资源索引未覆盖全部 TestFiles 或哈希不一致（运行 tests/Tools/refresh_resource_index.py）")
        problems.extend(
            line for line in resource_check.stdout.splitlines() if line.startswith("- ")
        )

    migration = json.loads((TESTS / "Catalog" / "migration-map.json").read_text(encoding="utf-8"))
    dedup = json.loads((TESTS / "Catalog" / "dedup-map.json").read_text(encoding="utf-8"))
    deduped_targets = {(e["oldPath"], e["deletedTarget"]) for e in dedup["entries"]}
    entries = migration["entries"]
    if len(entries) != migration["summary"]["files"]:
        problems.append(f"迁移映射条目数 {len(entries)} 与 summary.files {migration['summary']['files']} 不一致")
    if sum(e["testMethodCount"] for e in entries) != migration["summary"]["testMethods"]:
        problems.append("迁移映射方法总数与 summary.testMethods 不一致")
    by_project: dict[str, int] = {}
    for e in entries:
        by_project[e["targetProject"]] = by_project.get(e["targetProject"], 0) + 1
    if by_project != migration["summary"]["byProject"]:
        problems.append(f"迁移映射按项目计数不一致: {by_project} != {migration['summary']['byProject']}")
    seen_ids: set[str] = set()
    for e in entries:
        old_path = e["oldPath"]
        if e["migrationId"] in seen_ids:
            problems.append(f"迁移映射 ID 重复: {e['migrationId']}")
        seen_ids.add(e["migrationId"])
        if e["disposition"] not in ("Move", "ReplicatePerProject"):
            problems.append(f"未知迁移方式 {e['disposition']}: {old_path}")
        if not e["targetPaths"]:
            problems.append(f"迁移映射缺少目标路径: {old_path}")
        for target in e["targetPaths"]:
            if "<" in target:
                problems.append(f"迁移目标仍是占位符: {old_path} -> {target}")
            elif not (REPO / target).exists():
                if (old_path, target) not in deduped_targets:
                    problems.append(f"迁移目标不存在: {old_path} -> {target}")
            elif e["disposition"] == "Move" and not target.startswith(
                f"tests/Old8Lang.Tests.{e['targetProject']}/"
            ):
                problems.append(f"迁移目标与目标项目不符: {old_path} -> {target}")

    solution = (REPO / "Old8Lang.slnx").read_text(encoding="utf-8")
    if "Old8Lang.Tests\\Old8Lang.Tests.csproj" in solution or "Old8Lang.Tests/Old8Lang.Tests.csproj" in solution:
        problems.append("解决方案仍包含退役的 Old8Lang.Tests 项目")

    benchmarks_csproj = REPO / "Old8Lang.Benchmarks" / "Old8Lang.Benchmarks.csproj"
    benchmarks_text = benchmarks_csproj.read_text(encoding="utf-8")
    for marker in ("Microsoft.NET.Test.Sdk", "xunit"):
        if marker in benchmarks_text:
            problems.append(f"Benchmarks 不得引用测试框架: {marker}")
    if (REPO / "Old8Lang.Benchmarks" / "Tests").exists():
        problems.append("Benchmarks 下不得保留 xUnit 测试目录")

    report = {"ok": not problems, "problems": problems}
    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    elif problems:
        print("布局检查失败：")
        for problem in problems:
            print(f"- {problem}")
    else:
        print("布局检查通过。")
    return 0 if not problems else 2


if __name__ == "__main__":
    sys.exit(main())
