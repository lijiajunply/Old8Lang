#!/usr/bin/env python3
"""按 P0 迁移映射把旧 C# 测试移动到新项目，并做最小命名空间/宿主适配。

用法: python3 tests/Tools/migrate_tests.py --project Parser [--dry-run]
只移动目标项目匹配的条目；旧文件不存在表示已迁移。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
MAP_PATH = os.path.join(REPO, "tests", "Catalog", "migration-map.json")


def git_mv(src: str, dst: str) -> None:
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    subprocess.check_call(["git", "mv", src, dst], cwd=REPO)


def transform_parser(text: str) -> str:
    text = text.replace("using Old8Lang.Interpreter;\n", "using Old8Lang.Tests.Parser.Infrastructure;\n")
    text = text.replace("LangInterpreter.Tokenize(", "ParserTestHost.Tokenize(")
    text = text.replace("new LangInterpreter().Build(", "ParserTestHost.Parse(")
    return text


def transform_common(text: str, project: str) -> str:
    if project == "Parser":
        text = transform_parser(text)
    return text


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--project", required=True)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    data = json.load(open(MAP_PATH, encoding="utf-8"))
    moved = skipped = missing = 0
    for entry in data["entries"]:
        if entry["targetProject"] != args.project:
            continue
        if entry["disposition"] == "ReplicatePerProject":
            skipped += 1
            continue
        src = os.path.join(REPO, entry["oldPath"])
        if not os.path.exists(src):
            missing += 1
            continue
        dst = os.path.join(REPO, entry["targetPaths"][0])
        if os.path.exists(dst):
            print(f"目标已存在，跳过: {dst}")
            missing += 1
            continue
        if args.dry_run:
            print(f"{entry['oldPath']} -> {entry['targetPaths'][0]}")
            moved += 1
            continue
        text = open(src, encoding="utf-8-sig", errors="replace").read()
        text = transform_common(text, args.project)
        git_mv(src, dst)
        with open(dst, "w", encoding="utf-8") as handle:
            handle.write(text)
        moved += 1

    print(f"project={args.project} moved={moved} skipped={skipped} missing={missing}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
