#!/usr/bin/env python3
"""刷新 tests/TestFiles/resource-index.json：登记全部静态资源并保留旧路径迁移映射。"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
TESTFILES = REPO / "tests" / "TestFiles"
INDEX = TESTFILES / "resource-index.json"
IGNORED = {".DS_Store", "resource-index.json"}
# 由 prepare-dlls.sh 从构建产物生成、不入库的包夹具 DLL
GENERATED_DLL_SUFFIX = "packages/OldLib/dll/"
TEXT_SUFFIXES = {".old8", ".json", ".md", ".sh", ".py", ".conf", ".txt", ".c", ".cs", ".proto", ".csv"}


def is_ignored(path: Path) -> bool:
    return path.name in IGNORED or GENERATED_DLL_SUFFIX in path.as_posix()

OWNERS = {
    "Backends": "Backends",
    "Conformance": "Conformance",
    "Integration": "Integration",
    "Libraries": "Libraries",
    "Manual": "Manual",
    "Parser": "Parser",
    "Performance": "Runtime/Backends(performance)",
    "Scripts": "Integration/TestTooling",
}


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def last_line(path: Path) -> str:
    if path.suffix not in TEXT_SUFFIXES:
        return ""
    try:
        text = path.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return ""
    lines = text.strip().splitlines()
    return lines[-1].strip() if lines else ""


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="只校验不写入")
    parser.add_argument("--verify-referenced", action="store_true", help="校验 Backends 语料均为被引用的 Fixtures")
    args = parser.parse_args()

    if args.verify_referenced:
        backends = TESTFILES / "Backends"
        if not backends.exists():
            print("TestFiles/Backends 不存在：僵尸语料为 0。")
            return 0
        source_texts = []
        for source in list((REPO / "tests").rglob("*.cs")):
            if any(part in {"bin", "obj", "artifacts"} for part in source.parts):
                continue
            source_texts.append(source.read_text(encoding="utf-8", errors="ignore"))
        problems = []
        for old8 in sorted(backends.rglob("*.old8")):
            relative = old8.relative_to(REPO).as_posix()
            if "Fixtures" not in old8.parts:
                problems.append(f"Backends 非 Fixtures 语料: {relative}")
                continue
            if not any(old8.name in text or relative in text for text in source_texts):
                problems.append(f"未被测试引用的僵尸语料: {relative}")
        if problems:
            print("Backends 语料引用校验失败：")
            for problem in problems:
                print(f"- {problem}")
            return 2
        print(f"Backends 语料引用校验通过：{len(list(backends.rglob('*.old8')))} 个 Fixtures 文件均被引用。")
        return 0

    previous = {}
    if INDEX.exists():
        for entry in json.loads(INDEX.read_text(encoding="utf-8")).get("entries", []):
            if entry.get("targetPath"):
                previous[entry["targetPath"]] = entry

    if args.check:
        if not INDEX.exists():
            print(f"缺少资源索引: {INDEX}")
            return 2
        indexed = {
            entry["targetPath"]: entry
            for entry in json.loads(INDEX.read_text(encoding="utf-8")).get("entries", [])
        }
        actual = {
            path.relative_to(REPO).as_posix(): path
            for path in TESTFILES.rglob("*")
            if path.is_file() and not is_ignored(path)
        }
        problems = [f"未登记资源: {path}" for path in sorted(set(actual) - set(indexed))]
        problems.extend(f"登记资源不存在: {path}" for path in sorted(set(indexed) - set(actual)))
        for path in sorted(set(actual) & set(indexed)):
            if indexed[path].get("sha256") != sha256(actual[path]):
                problems.append(f"资源哈希不一致: {path}")
        if problems:
            print("资源索引校验失败：")
            print("\n".join(f"- {problem}" for problem in problems))
            return 2
        print(f"资源索引校验通过：{len(actual)} 个文件。")
        return 0

    entries = []
    for path in sorted(TESTFILES.rglob("*")):
        if not path.is_file() or is_ignored(path):
            continue
        relative = path.relative_to(REPO).as_posix()
        top = path.relative_to(TESTFILES).parts[0]
        tail = last_line(path)
        previous_entry = previous.get(relative)
        entries.append(
            {
                "targetPath": relative,
                "oldPath": previous_entry.get("oldPath") if previous_entry else None,
                "sha256": sha256(path),
                "bytes": path.stat().st_size,
                "extension": path.suffix,
                "lastLine": tail,
                "expectsError": tail.lower() == "error",
                "candidateOwner": OWNERS.get(top, "Unresolved"),
                "role": "entry" if path.suffix == ".old8" else "resource",
                "reviewState": (previous_entry.get("reviewState") if previous_entry else None) or "New",
            }
        )

    present = {entry["targetPath"] for entry in entries}
    removed = sorted(target for target in previous if target not in present)
    migrated = sum(1 for entry in entries if entry["oldPath"])
    index = {
        "schemaVersion": 2,
        "description": "tests/TestFiles 全部静态资源与旧路径迁移映射；未登记为入口的文件只作资源。",
        "summary": {
            "files": len(entries),
            "entries": sum(1 for entry in entries if entry["role"] == "entry"),
            "migrated": migrated,
            "new": len(entries) - migrated,
            "removedTargets": removed,
        },
        "entries": entries,
    }

    if args.check:
        problems = []
        actual = {
            path.relative_to(REPO).as_posix()
            for path in TESTFILES.rglob("*")
            if path.is_file() and not is_ignored(path)
        }
        tracked = {entry["targetPath"] for entry in entries}
        problems.extend(f"未登记资源: {path}" for path in sorted(actual - tracked))
        problems.extend(f"登记资源不存在: {path}" for path in sorted(tracked - actual))
        if problems:
            print("资源索引校验失败：")
            print("\n".join(f"- {problem}" for problem in problems))
            return 2
        print(f"资源索引校验通过：{len(entries)} 个文件。")
        return 0

    INDEX.write_text(json.dumps(index, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(json.dumps(index["summary"], ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
