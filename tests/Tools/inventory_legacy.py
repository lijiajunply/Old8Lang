#!/usr/bin/env python3
"""P0 盘点辅助：登记旧测试方法/数据行、结构化资源与候选落点。

只做机械盘点，不判定断言语义等价；结果必须经人工/批次复核后才能删除旧测试。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OLD_TESTS = os.path.join(REPO, "Old8Lang.Tests")
TESTFILES = os.path.join(REPO, "TestFiles")
CATALOG = os.path.join(REPO, "tests", "Catalog")

FACT_RE = re.compile(r"\[(Fact|Theory)\b([^\]]*)\]")
TRAIT_RE = re.compile(r"\[Trait\(\s*\"([^\"]+)\"\s*,\s*\"([^\"]+)\"\s*\)\]")
COLLECTION_RE = re.compile(r"\[Collection\(\s*\"([^\"]+)\"\s*\)\]")
NAMESPACE_RE = re.compile(r"^\s*namespace\s+([\w.]+)", re.M)
CLASS_RE = re.compile(r"^\s*(?:public|internal|sealed|abstract|partial|\s)*class\s+(\w+)", re.M)
METHOD_RE = re.compile(
    r"(?:public|private|internal|protected|static|async|void|\s)+"
    r"([\w<>\[\],.? ]+?)\s+(\w+)\s*\(",
)
USING_RE = re.compile(r"^\s*using\s+([\w.]+)\s*;", re.M)


def rel(path: str, base: str = REPO) -> str:
    return os.path.relpath(path, base).replace(os.sep, "/")


def sha256(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    text = re.sub(r"//[^\n]*", "", text)
    return text


def method_body(text: str, start: int) -> str:
    """从方法名后的 '(' 找到配对 ')'，再取到配对 '}'。"""
    depth = 0
    i = start
    while i < len(text):
        if text[i] == "(":
            depth += 1
        elif text[i] == ")":
            depth -= 1
            if depth == 0:
                break
        i += 1
    brace = text.find("{", i)
    if brace < 0:
        return ""
    depth = 0
    j = brace
    while j < len(text):
        if text[j] == "{":
            depth += 1
        elif text[j] == "}":
            depth -= 1
            if depth == 0:
                return text[brace : j + 1]
        j += 1
    return text[brace:]


def parse_test_methods(text: str) -> list[dict]:
    clean = strip_comments(text)
    methods = []
    for match in FACT_RE.finditer(clean):
        kind = match.group(1)
        tail = clean[match.end() :]
        sig = METHOD_RE.search(tail)
        if not sig:
            continue
        name = sig.group(2)
        body = method_body(clean, match.end() + sig.end() - 1)
        asserts = re.findall(r"\bAssert\.\w+", body)
        traits = TRAIT_RE.findall(match.group(2))
        only_not_null = bool(asserts) and set(asserts) <= {"Assert.NotNull"}
        methods.append(
            {
                "name": name,
                "kind": kind,
                "line": clean[: match.start()].count("\n") + 1,
                "assertions": asserts,
                "assertionCount": len(asserts),
                "weakAssertion": only_not_null,
                "traits": [{"category": c, "value": v} for c, v in traits],
                "dataKeys": "dynamic-provider" if kind == "Theory" else None,
            }
        )
    return methods


def map_test_source(old_rel: str) -> tuple[str, str, str]:
    """返回 (targetProject, targetPath, dispositionCandidate)。"""
    parts = old_rel.split("/")
    top = parts[0]
    leaf = parts[-1]
    rest = "/".join(parts[1:-1])

    if top == "Architecture":
        return "Integration", f"tests/Old8Lang.Tests.Integration/Architecture/{leaf}", "Move"
    if top == "ProjectManagement":
        return "Integration", f"tests/Old8Lang.Tests.Integration/ProjectSystem/{rest}/{leaf}".replace("//", "/"), "Move"
    if top == "LanguageServer":
        sub = rest or ""
        return "LanguageServer", f"tests/Old8Lang.Tests.LanguageServer/{sub}/{leaf}".replace("//", "/"), "Move"
    if top == "Parser":
        sub = map_parser_dir(rest)
        return "Parser", f"tests/Old8Lang.Tests.Parser/{sub}/{leaf}".replace("//", "/"), "Move"
    if top == "Compiler":
        return "Backends", f"tests/Old8Lang.Tests.Backends/Compiler/{rest}/{leaf}".replace("//", "/"), "Move"
    if top == "VirtualMachine":
        return "Backends", f"tests/Old8Lang.Tests.Backends/VirtualMachine/{rest}/{leaf}".replace("//", "/"), "Move"
    if top == "Interpreter":
        return "Backends", f"tests/Old8Lang.Tests.Backends/Interpreter/{rest}/{leaf}".replace("//", "/"), "Move"
    if top == "Conformance":
        if rest.startswith("Syntax"):
            feature = map_language_feature(leaf)
            return "Conformance", f"tests/Old8Lang.Tests.Conformance/Language/{feature}/{leaf}", "Move"
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/{rest}/{leaf}".replace("//", "/"), "Move"
    if top == "Language":
        feature = map_language_feature(leaf)
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/Language/{feature}/{leaf}", "Move"
    if top == "EdgeCases":
        feature = map_language_feature(leaf)
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/Language/{feature}/{leaf}", "Move"
    if top == "Error":
        return "Runtime", f"tests/Old8Lang.Tests.Runtime/Diagnostics/{leaf}", "Move"
    if top == "Diagnostics":
        return "Runtime", f"tests/Old8Lang.Tests.Runtime/Diagnostics/{leaf}", "Move"
    if top == "InstanceMethods":
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/Api/Instances/{leaf}", "Move"
    if top in {"Runtime", "TypeSystem", "Concurrency"}:
        target_sub = "Values" if top == "Runtime" and not rest else top
        if top == "Runtime" and rest:
            target_sub = rest
        if top == "TypeSystem":
            target_sub = "TypeSystem"
        if top == "Concurrency":
            target_sub = "Concurrency"
        return "Runtime", f"tests/Old8Lang.Tests.Runtime/{target_sub}/{leaf}", "Move"
    if top == "Libraries":
        group = "Standard"
        lower = leaf.lower()
        if any(k in lower for k in ("http", "socket", "network")):
            group = "Net"
        elif "database" in lower:
            group = "Database"
        elif any(k in lower for k in ("serializer", "messagepack")):
            group = "Serialization"
        elif "machinelearning" in lower:
            group = "MachineLearning"
        return "Libraries", f"tests/Old8Lang.Tests.Libraries/{group}/{leaf}", "Move"
    if top == "NetLib":
        return "Libraries", f"tests/Old8Lang.Tests.Libraries/Net/{leaf}", "Move"
    if top == "Performance":
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/Combinatorial/Directed/{leaf}", "Move"
    if top == "TestInfrastructure":
        return "Conformance", f"tests/Old8Lang.Tests.Conformance/Infrastructure/{leaf}", "Move"
    if top == "OldLib":
        return "Resources", f"tests/TestFiles/Libraries/OldLib/{leaf}", "MoveResource"
    if old_rel in {
        "AstLegacyExtensions.cs",
        "ModuleRegistration.cs",
        "SequentialCollection.cs",
    }:
        return "Shared", f"tests/Old8Lang.Tests.<Project>/Infrastructure/{leaf}", "ReplicatePerProject"
    return "Unresolved", f"tests/Catalog/unresolved/{old_rel}", "NeedsReview"


def map_parser_dir(rest: str) -> str:
    root = rest.split("/")[0] if rest else ""
    return {
        "Basic": "Lexing",
        "Advanced": "Expressions",
        "Async": "Statements",
        "Classes": "Declarations",
        "EdgeCases": "Diagnostics",
        "ErrorCases": "Diagnostics",
        "ExceptionHandling": "Statements",
        "Expression": "Expressions",
        "FunctionCalls": "Expressions",
        "Functions": "Declarations",
        "Interfaces": "Declarations",
        "Lambda": "Expressions",
        "Linq": "Expressions",
        "Statement": "Statements",
        "Types": "Types",
    }.get(root, root or "Statements")


def map_language_feature(leaf: str) -> str:
    name = leaf.lower()
    rules = [
        ("async", "AsyncGenerators"),
        ("generator", "AsyncGenerators"),
        ("lock", "Concurrency"),
        ("thread", "Concurrency"),
        ("destructur", "Collections"),
        ("comprehension", "Collections"),
        ("spread", "Collections"),
        ("range", "Collections"),
        ("defer", "ExceptionsResources"),
        ("using", "ExceptionsResources"),
        ("try", "ExceptionsResources"),
        ("except", "ExceptionsResources"),
        ("select", "ControlFlow"),
        ("switch", "ControlFlow"),
        ("preprocess", "Lexical"),
        ("directive", "Lexical"),
        ("builtin", "Functions"),
        ("closure", "Functions"),
        ("class", "Classes"),
        ("interface", "Classes"),
        ("mixin", "Classes"),
        ("generic", "Types"),
        ("type", "Types"),
        ("import", "ModulesInterop"),
        ("module", "ModulesInterop"),
        ("extern", "ModulesInterop"),
        ("pattern", "PatternsQuery"),
        ("linq", "PatternsQuery"),
    ]
    for key, feature in rules:
        if key in name:
            return feature
    return "Operators" if "expression" in name or "arithmetic" in name else "ControlFlow"


def scan_csharp() -> list[dict]:
    entries = []
    for dirpath, _, filenames in os.walk(OLD_TESTS):
        if any(part in {"bin", "obj", "TestResults"} for part in dirpath.split(os.sep)):
            continue
        for filename in sorted(filenames):
            if not filename.endswith(".cs"):
                continue
            path = os.path.join(dirpath, filename)
            old_rel = rel(path, OLD_TESTS)
            text = open(path, encoding="utf-8-sig", errors="replace").read()
            project, target, disposition = map_test_source(old_rel)
            methods = parse_test_methods(text)
            entries.append(
                {
                    "migrationId": "MIG-" + hashlib.sha1(old_rel.encode()).hexdigest()[:12],
                    "oldPath": f"Old8Lang.Tests/{old_rel}",
                    "oldType": (CLASS_RE.search(text).group(1) if CLASS_RE.search(text) else None),
                    "namespace": (NAMESPACE_RE.search(text).group(1) if NAMESPACE_RE.search(text) else None),
                    "usings": sorted(set(USING_RE.findall(text))),
                    "sourceSha256": sha256(path),
                    "sourceBytes": os.path.getsize(path),
                    "testMethods": methods,
                    "testMethodCount": len(methods),
                    "weakAssertionMethods": [m["name"] for m in methods if m["weakAssertion"]],
                    "traits": sorted({t["value"] for m in methods for t in m["traits"]}),
                    "collections": sorted(set(COLLECTION_RE.findall(text))),
                    "disposition": disposition,
                    "targetProject": project,
                    "targetPaths": [target],
                    "observations": [
                        {
                            "id": f"{m['name']}#{i + 1}",
                            "assertions": m["assertions"],
                            "weak": m["weakAssertion"],
                        }
                        for i, m in enumerate(methods)
                    ],
                    "oldRun": None,
                    "newRun": None,
                    "resultComparison": None,
                    "removedPathsOrMethods": None,
                    "batchId": None,
                    "reviewedEvidence": None,
                    "notes": "机械盘点；断言语义与新旧等价须批次复核",
                }
            )
    return entries


def scan_testfiles() -> list[dict]:
    entries = []
    for dirpath, _, filenames in os.walk(TESTFILES):
        for filename in sorted(filenames):
            if filename == ".DS_Store":
                continue
            path = os.path.join(dirpath, filename)
            old_rel = rel(path, TESTFILES)
            text = ""
            if filename.endswith((".old8", ".json", ".md", ".sh", ".py", ".conf", ".txt", ".c", ".cs", ".proto", ".csv")):
                try:
                    text = open(path, encoding="utf-8", errors="replace").read()
                except OSError:
                    text = ""
            last_line = text.strip().splitlines()[-1].strip() if text.strip() else ""
            entries.append(
                {
                    "oldPath": f"TestFiles/{old_rel}",
                    "sha256": sha256(path),
                    "bytes": os.path.getsize(path),
                    "extension": os.path.splitext(filename)[1],
                    "lastLine": last_line,
                    "expectsError": last_line.lower() == "error",
                    "candidateOwner": testfile_owner(old_rel),
                    "targetPath": testfile_target(old_rel),
                    "role": "entry" if last_line.lower() == "error" or filename.endswith(".old8") else "resource",
                    "reviewState": "MechanicalOnly",
                }
            )
    return entries


def testfile_owner(old_rel: str) -> str:
    top = old_rel.split("/")[0]
    return {
        "Conformance": "Conformance",
        "SyntaxTests": "Parser",
        "InterpreterTests": "Backends",
        "CompilerTests": "Backends",
        "VirtualMachine": "Backends",
        "Library": "Libraries",
        "Performance": "Runtime/Backends(performance)",
        "ManualTests": "Manual",
        "TestProjects": "Integration",
        "Scripts": "Integration/TestTooling",
    }.get(top, "Unresolved")


def testfile_target(old_rel: str) -> str:
    top, _, rest = old_rel.partition("/")
    mapping = {
        "Conformance": "tests/TestFiles/Conformance",
        "SyntaxTests": "tests/TestFiles/Parser/Syntax",
        "InterpreterTests": "tests/TestFiles/Backends/Interpreter",
        "CompilerTests": "tests/TestFiles/Backends/Compiler",
        "VirtualMachine": "tests/TestFiles/Backends/VirtualMachine",
        "Library": "tests/TestFiles/Libraries",
        "Performance": "tests/TestFiles/Performance",
        "ManualTests": "tests/TestFiles/Manual",
        "TestProjects": "tests/TestFiles/Integration/Projects",
        "Scripts": "tests/TestFiles/Scripts",
    }
    base = mapping.get(top)
    if base is None:
        return f"tests/TestFiles/Unresolved/{old_rel}"
    return f"{base}/{rest}" if rest else base


def git(*args: str) -> str:
    try:
        return subprocess.check_output(["git", *args], cwd=REPO, text=True).strip()
    except (subprocess.CalledProcessError, FileNotFoundError):
        return ""


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", default=CATALOG)
    args = parser.parse_args()
    os.makedirs(args.output, exist_ok=True)

    tests = scan_csharp()
    resources = scan_testfiles()

    by_project = Counter(t["targetProject"] for t in tests)
    by_disposition = Counter(t["disposition"] for t in tests)
    weak = sum(1 for t in tests for m in t["testMethods"] if m["weakAssertion"])
    methods = sum(t["testMethodCount"] for t in tests)

    migration = {
        "schemaVersion": 1,
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "source": "Old8Lang.Tests",
        "limitations": "机械盘点只登记路径、方法、断言调用与候选落点；断言语义、TRX 数据行和等价性须批次人工复核。",
        "summary": {
            "files": len(tests),
            "testMethods": methods,
            "weakAssertionMethods": weak,
            "byProject": dict(sorted(by_project.items())),
            "byDisposition": dict(sorted(by_disposition.items())),
        },
        "entries": tests,
    }
    with open(os.path.join(args.output, "migration-map.json"), "w", encoding="utf-8") as handle:
        json.dump(migration, handle, ensure_ascii=False, indent=1)

    baseline = {
        "schemaVersion": 1,
        "capturedAt": datetime.now(timezone.utc).isoformat(),
        "gitHead": git("rev-parse", "HEAD"),
        "gitStatus": git("status", "--porcelain").splitlines(),
        "dotnet": git("--version") or os.popen("dotnet --version").read().strip(),
        "oldTestFiles": len(tests),
        "oldTestMethods": methods,
        "weakAssertionMethods": weak,
        "projects": dict(sorted(by_project.items())),
        "resources": {
            "files": len(resources),
            "byOwner": dict(sorted(Counter(r["candidateOwner"] for r in resources).items())),
            "withErrorMarker": sum(1 for r in resources if r["expectsError"]),
        },
        "notes": "基线只描述盘点时刻的工作树；运行发现/执行统计由 tests/Tools/run_tests.py 生成。",
    }
    with open(os.path.join(args.output, "baseline-p0.json"), "w", encoding="utf-8") as handle:
        json.dump(baseline, handle, ensure_ascii=False, indent=1)

    resource_index = {
        "schemaVersion": 1,
        "description": "全部静态测试资源、候选归属与执行角色；未登记为入口的文件只作资源。",
        "entries": resources,
    }
    os.makedirs(os.path.join(REPO, "tests", "TestFiles"), exist_ok=True)
    with open(os.path.join(REPO, "tests", "TestFiles", "resource-index.json"), "w", encoding="utf-8") as handle:
        json.dump(resource_index, handle, ensure_ascii=False, indent=1)

    print(json.dumps(migration["summary"], ensure_ascii=False, indent=1))
    print("resources:", len(resources))
    return 0


if __name__ == "__main__":
    sys.exit(main())
