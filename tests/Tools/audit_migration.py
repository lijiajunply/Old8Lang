#!/usr/bin/env python3
"""核对 migration-map 的旧文件指纹、目标落点与方法名存留。

旧源以迁移清单记录的 sourceRevision 为准；字节相同视为强等价，差异文件仍需人工复核。
缺失目标、缺失旧方法或指纹不符时返回非零。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
MAP_PATH = REPO / "tests" / "Catalog" / "migration-map.json"
ALLOW_PATH = REPO / "tests" / "Catalog" / "assertion-changes.json"
DEDUP_PATH = REPO / "tests" / "Catalog" / "dedup-map.json"
DECL_RE = re.compile(
    r"(?:public|private|internal|protected)\s+(?:static\s+|async\s+|override\s+|virtual\s+|sealed\s+)*"
    r"[\w<>\[\],.?]+\s+(\w+)\s*\("
)
ASSERT_RE = re.compile(r"\bAssert\.[A-Za-z_]\w*")


def method_bodies(text: str) -> dict[str, list[str]]:
    """按方法名收集方法体文本，用于逐方法比对断言。"""
    bodies: dict[str, list[str]] = {}
    for match in DECL_RE.finditer(text):
        name = match.group(1)
        open_brace = text.find("{", match.end())
        if open_brace < 0:
            continue
        depth = 0
        end = -1
        for index in range(open_brace, len(text)):
            char = text[index]
            if char == "{":
                depth += 1
            elif char == "}":
                depth -= 1
                if depth == 0:
                    end = index + 1
                    break
        if end > 0:
            bodies.setdefault(name, []).append(text[open_brace:end])
    return bodies


def assertion_counts(text: str, method: str) -> dict[str, int]:
    counts: dict[str, int] = {}
    for body in method_bodies(text).get(method, []):
        for token in ASSERT_RE.findall(body):
            counts[token] = counts.get(token, 0) + 1
    return counts


def assertion_statements(text: str, method: str) -> Counter[str]:
    statements: Counter[str] = Counter()
    for body in method_bodies(text).get(method, []):
        for match in ASSERT_RE.finditer(body):
            depth = 0
            index = body.find("(", match.start())
            if index < 0:
                continue
            end = index
            while end < len(body):
                char = body[end]
                if char == "(":
                    depth += 1
                elif char == ")":
                    depth -= 1
                    if depth == 0:
                        end += 1
                        break
                end += 1
            text_value = re.sub(r"\s+", " ", body[match.start():end]).strip()
            statements[text_value] += 1
    return statements


def declared_methods() -> dict[str, list[str]]:
    index: dict[str, list[str]] = {}
    for path in (REPO / "tests").rglob("*.cs"):
        if "/bin/" in path.as_posix() or "/obj/" in path.as_posix():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        for name in DECL_RE.findall(text):
            index.setdefault(name, []).append(str(path.relative_to(REPO)))
    return index


def show_source(revision: str, path: str) -> bytes | None:
    completed = subprocess.run(
        ["git", "show", f"{revision}:{path}"], cwd=REPO, capture_output=True
    )
    if completed.returncode != 0:
        return None
    return completed.stdout


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", default=str(MAP_PATH))
    parser.add_argument("--report", default="")
    parser.add_argument("--source-revision", default="", help="覆盖清单中的旧源码提交")
    args = parser.parse_args()

    data = json.loads(Path(args.map).read_text(encoding="utf-8"))
    revision = args.source_revision or data.get("sourceRevision")
    if not revision:
        print("缺少旧源码 sourceRevision，无法审计", file=sys.stderr)
        return 2
    entries = data.get("entries", [])
    identical: list[str] = []
    changed: list[dict] = []
    missing_targets: list[str] = []
    missing_methods: list[str] = []
    relocated_methods: list[dict] = []
    hash_mismatches: list[str] = []
    missing_sources: list[str] = []
    assertion_losses: list[dict] = []
    approved_token_losses: list[dict] = []
    assertion_additions: list[dict] = []
    assertion_changes: list[dict] = []
    unreviewed_assertion_changes: list[dict] = []
    declarations = declared_methods()
    allow_entries: list[dict] = []
    if ALLOW_PATH.exists():
        allow_entries = json.loads(ALLOW_PATH.read_text(encoding="utf-8")).get("entries", [])
    allow_map = {(item.get("oldPath"), item.get("method")): item for item in allow_entries}
    seen_allow: set[tuple[str, str]] = set()

    dedup_entries: list[dict] = []
    if DEDUP_PATH.exists():
        dedup_entries = json.loads(DEDUP_PATH.read_text(encoding="utf-8")).get("entries", [])
    dedup_by_path = {item.get("oldPath"): item for item in dedup_entries}
    map_methods = {
        entry["oldPath"]: [m.get("name", "") for m in entry.get("testMethods") or [] if m.get("name")]
        for entry in entries
    }
    unknown_dedup: list[str] = []
    dedup_method_mismatches: list[dict] = []
    for old_path, item in dedup_by_path.items():
        if old_path not in map_methods:
            unknown_dedup.append(old_path)
            continue
        registered = set(item.get("methods") or [])
        actual = set(map_methods[old_path])
        if registered != actual:
            dedup_method_mismatches.append(
                {
                    "oldPath": old_path,
                    "missing": sorted(actual - registered),
                    "extra": sorted(registered - actual),
                }
            )
    stale_dedup: list[str] = []
    deduped_files: list[str] = []
    deduped_method_total = 0

    for entry in entries:
        old_path = entry["oldPath"]
        old_bytes = show_source(revision, old_path)
        if old_bytes is None:
            missing_sources.append(old_path)
            continue
        digest = hashlib.sha256(old_bytes).hexdigest()
        expected = entry.get("sourceSha256")
        if expected and digest != expected:
            hash_mismatches.append(old_path)

        targets = entry.get("targetPaths") or []
        dedup_item = dedup_by_path.get(old_path)
        if dedup_item is not None:
            absent = [target for target in targets if not (REPO / target).exists()]
            if targets and len(absent) == len(targets):
                deduped_files.append(old_path)
                deduped_method_total += len(dedup_item.get("methods") or [])
                continue
            stale_dedup.append(old_path)
        if not targets:
            missing_targets.append(f"{old_path}: 无目标")
            continue
        contents: list[str] = []
        target_texts: list[tuple[str, str]] = []
        file_identical = True
        for target in targets:
            path = REPO / target
            if not path.exists():
                missing_targets.append(f"{old_path} -> {target}")
                file_identical = False
                continue
            payload = path.read_bytes()
            if payload != old_bytes:
                file_identical = False
            text = payload.decode("utf-8", errors="replace")
            contents.append(text)
            target_texts.append((target, text))

        joined = "\n".join(contents)
        old_text = old_bytes.decode("utf-8", errors="replace")
        for method in entry.get("testMethods") or []:
            name = method.get("name", "")
            if not name:
                continue
            found_in_targets = [
                target for target, text in target_texts if name in method_bodies(text)
            ]
            if name not in joined or not re.search(r"\b" + re.escape(name) + r"\s*\(", joined):
                relocated = declarations.get(name, [])
                if relocated:
                    relocated_methods.append(
                        {"oldPath": old_path, "method": name, "foundIn": relocated}
                    )
                else:
                    missing_methods.append(f"{old_path}::{name}")
                    continue
            else:
                relocated = found_in_targets

            old_counts = assertion_counts(old_text, name)
            new_counts: dict[str, int] = {}
            for source_text in contents:
                for token, count in assertion_counts(source_text, name).items():
                    new_counts[token] = new_counts.get(token, 0) + count
            if not found_in_targets:
                for candidate in relocated:
                    path = REPO / candidate
                    if not path.exists():
                        continue
                    text = path.read_text(encoding="utf-8", errors="replace")
                    for token, count in assertion_counts(text, name).items():
                        new_counts[token] = new_counts.get(token, 0) + count

            missing = {
                token: old - new_counts.get(token, 0)
                for token, old in old_counts.items()
                if old > new_counts.get(token, 0)
            }
            added = {
                token: new - old_counts.get(token, 0)
                for token, new in new_counts.items()
                if new > old_counts.get(token, 0)
            }
            if missing:
                key = (old_path, name)
                if key in allow_map and allow_map[key].get("acceptTokenLoss"):
                    approved_token_losses.append(
                        {
                            "oldPath": old_path,
                            "method": name,
                            "missing": missing,
                            "reason": allow_map[key].get("reason", ""),
                        }
                    )
                else:
                    assertion_losses.append(
                        {"oldPath": old_path, "method": name, "missing": missing}
                    )
            if added:
                assertion_additions.append(
                    {"oldPath": old_path, "method": name, "added": added}
                )

            old_statements = assertion_statements(old_text, name)
            new_statements: Counter[str] = Counter()
            for source_text in contents:
                new_statements.update(assertion_statements(source_text, name))
            if not found_in_targets:
                for candidate in relocated:
                    path = REPO / candidate
                    if not path.exists():
                        continue
                    text = path.read_text(encoding="utf-8", errors="replace")
                    new_statements.update(assertion_statements(text, name))
            missing_statements = sorted((old_statements - new_statements).elements())
            added_statements = sorted((new_statements - old_statements).elements())
            if missing_statements or added_statements:
                change = {
                    "oldPath": old_path,
                    "method": name,
                    "missing": missing_statements,
                    "added": added_statements,
                    "targets": found_in_targets or relocated,
                }
                key = (old_path, name)
                if key in allow_map:
                    seen_allow.add(key)
                    change["reason"] = allow_map[key].get("reason", "")
                    assertion_changes.append(change)
                else:
                    unreviewed_assertion_changes.append(change)

        if file_identical and targets:
            identical.append(old_path)
        else:
            changed.append({"oldPath": old_path, "targets": targets})

    stale_assertion_approvals = [
        {"oldPath": key[0], "method": key[1]}
        for key in allow_map
        if key not in seen_allow
    ]
    report = {
        "ok": not (
            missing_sources
            or missing_targets
            or missing_methods
            or hash_mismatches
            or assertion_losses
            or unreviewed_assertion_changes
            or stale_assertion_approvals
            or unknown_dedup
            or dedup_method_mismatches
            or stale_dedup
        ),
        "entries": len(entries),
        "identicalFiles": len(identical),
        "changedFiles": len(changed),
        "dedupedFiles": sorted(deduped_files),
        "dedupedMethods": deduped_method_total,
        "staleDedupEntries": stale_dedup,
        "unknownDedupPaths": unknown_dedup,
        "dedupMethodMismatches": dedup_method_mismatches,
        "missingSources": missing_sources,
        "missingTargets": missing_targets,
        "missingMethods": missing_methods,
        "relocatedMethods": relocated_methods,
        "assertionLosses": assertion_losses,
        "approvedTokenLosses": approved_token_losses,
        "assertionAdditions": assertion_additions,
        "assertionChanges": assertion_changes,
        "unreviewedAssertionChanges": unreviewed_assertion_changes,
        "staleAssertionApprovals": stale_assertion_approvals,
        "hashMismatches": hash_mismatches,
        "changed": changed,
    }
    text = json.dumps(report, ensure_ascii=False, indent=2)
    print(text)
    if args.report:
        Path(args.report).write_text(text + "\n", encoding="utf-8")
    return 0 if report["ok"] else 2


if __name__ == "__main__":
    sys.exit(main())
