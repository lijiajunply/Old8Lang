#!/usr/bin/env python3
"""Old8Lang 测试布局与工程门禁 v2（R-LAYOUT-01 ~ R-LAYOUT-11 + 文档断链）。

返回码：0 通过；2 存在违规 / 债务基线漂移 / 基础设施缺失。
存量违规登记在 tests/Catalog/legacy-layout-debt.json（只减不增）；
大文件基线登记在 tests/Catalog/legacy-large-files.json（新增代码 ≤ 600 行）。
R-LAYOUT-10、11（契约入口）由 contract_rules.py 实现，存量另受 Git 历史约束。
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
from dataclasses import asdict, dataclass
from pathlib import Path
from urllib.parse import unquote

import contract_rules

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

REPO = Path(__file__).resolve().parents[2]
TESTS = REPO / "tests"
PROJECT_NAMES = ["Parser", "Conformance", "Runtime", "Backends", "Libraries", "LanguageServer", "Integration"]
EXCLUDED_DIRS = {
    "bin", "obj", "TestResults", "archive", ".git", "BenchmarkDotNet.Artifacts",
    "node_modules", "conformance-artifacts", "artifacts",
}
STAGE_RE = re.compile(r"(?:Stage|Phase|Batch|Round)\d+|(?<![A-Za-z0-9])[ST]\d+", re.IGNORECASE)
PERF_USAGE_RE = re.compile(
    r"\bThread\.Sleep\s*\(|\bTask\.Delay\s*\(|\bStopwatch\b|"
    r"\bGC\.GetTotalMemory\b|\bGC\.GetAllocatedBytesForCurrentThread\b"
)
PERF_TRAIT_RE = re.compile(
    r'\[\s*Trait\s*\(\s*"Category"\s*,\s*"Performance(?:Smoke)?"\s*\)\s*\]'
)
CONSOLE_RE = re.compile(r"\bConsole\s*\.\s*(?:SetOut|SetError)\s*\(")
NAMESPACE_RE = re.compile(r"^\s*namespace\s+([A-Za-z_][\w.]*)\s*[;{]", re.MULTILINE)
ASSERT_CALL_RE = re.compile(r"\bAssert\s*\.\s*(\w+)\s*(?:<\s*([^;{}()]*?)\s*>)?\s*\(")
HELPER_ASSERT_RE = re.compile(
    r"\b(?:Assert|Verify|Expect)\w*\s*(?:<[^;{}()]*>)?\s*\("
    r"|\b(?:[\w]+\.)*(?:Assert|Verify|Expect)\w*\s*(?:<[^;{}()]*>)?\s*\("
    r"|\bRecord\s*\.\s*Exception\s*\("
)
ANY_METHOD_DECL_RE = re.compile(
    r"\b(?:public|private|internal|protected)\s+"
    r"(?:static\s+)?(?:async\s+)?(?:override\s+|virtual\s+)?"
    r"[\w<>\[\],.?\s]+?\s+(\w+)\s*\([^)]*\)\s*(?:where\s+[^{]+)?\{",
    re.DOTALL,
)
CALL_NAME_RE = re.compile(r"\b([A-Za-z_]\w*)\s*(?:<[^;{}()]*>)?\s*\(")
WEAK_ASSERT_NAMES = {"NotNull"}
TRIVIAL_BOOL_ASSERT_RE = re.compile(r"\bAssert\s*\.\s*(?:True|False)\s*\(\s*(?:true|false)\s*\)")
WEAK_NOTSAME_NULL_RE = re.compile(r"\bAssert\s*\.\s*NotSame\s*\(\s*null\s*!?\s*,")
GENERIC_EXCEPTION_ASSERT_RE = re.compile(
    r"\bAssert\s*\.\s*(?:Throws|ThrowsAny|ThrowsAsync|ThrowsAnyAsync)\s*<\s*"
    r"(?:global\s*::\s*)?(?:System\s*\.\s*)?Exception\s*>\s*\("
)
UNTYPED_RECORD_EXCEPTION_NOTNULL_RE = re.compile(
    r"\bAssert\s*\.\s*NotNull\s*\(\s*(?:await\s+)?Record\s*\.\s*Exception(?:Async)?\s*\("
)
LANG_ASSERT_SENTINEL = "__O8_LANG_ASSERT__"


def extract_asserts(body: str) -> list[tuple[str, str]]:
    return [
        (match.group(1), re.sub(r"\s+", "", match.group(2) or ""))
        for match in ASSERT_CALL_RE.finditer(body)
    ]


def is_weak_assert(name: str, type_argument: str = "") -> bool:
    return name in WEAK_ASSERT_NAMES or (name == "IsAssignableFrom" and type_argument == "object")


@dataclass(frozen=True)
class Violation:
    rule: str
    path: str
    detail: str

    def key(self) -> str:
        return f"{self.rule}|{self.path}|{self.detail}"


def iter_cs_files(root: Path):
    for path in sorted(root.rglob("*.cs")):
        directories = path.relative_to(root).parts[:-1]
        if any(part in EXCLUDED_DIRS for part in directories):
            continue
        if path.name.endswith(".generated.cs") or "Generated" in directories:
            continue
        yield path


def strip_csharp_comments_and_strings(text: str) -> str:
    """只保留代码结构，移除注释与字符串/字符字面量，供断言与方法体扫描。"""
    out: list[str] = []
    i = 0
    n = len(text)

    def string_marker(start: int, end: int) -> str:
        if re.search(r"Assert\s*[.(]", text[start:end]):
            return f' "{LANG_ASSERT_SENTINEL}" '
        return ' "" '

    while i < n:
        ch = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if ch == "/" and nxt == "/":
            j = text.find("\n", i)
            i = n if j < 0 else j
            continue
        if ch == "/" and nxt == "*":
            j = text.find("*/", i + 2)
            i = n if j < 0 else j + 2
            continue
        if ch == "#" or (ch == "\n" and text[max(0, text.rfind("\n", 0, i)):i].lstrip().startswith("#")):
            pass
        # 原始字符串 """...""" / """"..."""" 等（分隔符为连续 3 个及以上双引号）
        if text.startswith('"""', i):
            quote_count = 3
            while i + quote_count < n and text[i + quote_count] == '"':
                quote_count += 1
            delimiter = '"' * quote_count
            j = text.find(delimiter, i + quote_count)
            end = n if j < 0 else j + quote_count
            out.append(string_marker(i, end))
            i = end
            continue
        # 逐字字符串 @"..." 或 $@"..."
        if (ch == "@" and nxt == '"') or (ch == "$" and text.startswith('@"', i)):
            start = i + (3 if ch == "$" else 2)
            j = start
            while j < n:
                if text[j] == '"':
                    if j + 1 < n and text[j + 1] == '"':
                        j += 2
                        continue
                    break
                j += 1
            end = min(n, j + 1)
            out.append(string_marker(i, end))
            i = end
            continue
        if ch == '"':
            j = i + 1
            while j < n:
                if text[j] == "\\":
                    j += 2
                    continue
                if text[j] == '"':
                    break
                j += 1
            end = min(n, j + 1)
            out.append(string_marker(i, end))
            i = end
            continue
        if ch == "'":
            j = i + 1
            while j < n:
                if text[j] == "\\":
                    j += 2
                    continue
                if text[j] == "'":
                    break
                j += 1
            i = min(n, j + 1)
            out.append(" ' ' ")
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def find_matching_brace(text: str, open_index: int) -> int:
    depth = 0
    for idx in range(open_index, len(text)):
        if text[idx] == "{":
            depth += 1
        elif text[idx] == "}":
            depth -= 1
            if depth == 0:
                return idx
    return len(text) - 1


def extract_test_methods(text: str):
    """产出 (method_name, start_line, body)。输入应为去注释/字符串后的代码。"""
    attr_re = re.compile(r"\[\s*(?:Fact|Theory)\b[^\]]*\]")
    method_re = re.compile(
        r"\b(?:public|private|internal|protected)\s+"
        r"(?:static\s+)?(?:async\s+)?(?:override\s+|virtual\s+)?"
        r"[\w<>\[\],.?\s]+?\s+(\w+)\s*\([^)]*\)\s*(?:where\s+[^{]+)?\{",
        re.DOTALL,
    )
    for attr in attr_re.finditer(text):
        method = method_re.search(text, attr.end())
        if method is None:
            continue
        # 方法必须在下一个测试属性之前，否则说明属性与函数不匹配
        next_attr = attr_re.search(text, attr.end())
        if next_attr is not None and method.start() > next_attr.start():
            continue
        open_brace = method.end() - 1
        close_brace = find_matching_brace(text, open_brace)
        body = text[open_brace + 1:close_brace]
        start_line = text.count("\n", 0, method.start(1)) + 1
        yield method.group(1), start_line, body


def collect_method_bodies(code: str) -> dict[str, list[str]]:
    methods: dict[str, list[str]] = {}
    for match in ANY_METHOD_DECL_RE.finditer(code):
        open_brace = match.end() - 1
        close_brace = find_matching_brace(code, open_brace)
        methods.setdefault(match.group(1), []).append(code[open_brace + 1:close_brace])
    return methods


def body_has_strong_assertion(body: str, methods: dict[str, list[str]], stack: set[str]) -> bool:
    sanitized = TRIVIAL_BOOL_ASSERT_RE.sub("", body)
    if any(not is_weak_assert(name, type_arg) for name, type_arg in extract_asserts(sanitized)):
        return True
    if HELPER_ASSERT_RE.search(sanitized):
        return True
    for call in CALL_NAME_RE.findall(sanitized):
        if call in stack or call not in methods:
            continue
        stack.add(call)
        if any(body_has_strong_assertion(helper_body, methods, stack) for helper_body in methods[call]):
            return True
        stack.remove(call)
    return False


def reachable_method_bodies(
    body: str,
    methods: dict[str, list[str]],
    visited: set[str] | None = None,
) -> list[str]:
    seen = visited if visited is not None else set()
    bodies = [body]
    for call in CALL_NAME_RE.findall(body):
        if call in seen or call not in methods:
            continue
        seen.add(call)
        for helper_body in methods[call]:
            bodies.append(helper_body)
            bodies.extend(reachable_method_bodies(helper_body, methods, seen))
    return bodies


def weak_test_methods(text: str) -> list[tuple[str, int, str]]:
    """返回 (方法名, 行号, 原因)。"""
    code = strip_csharp_comments_and_strings(text)
    methods = collect_method_bodies(code)
    sentinel_names = set(re.findall(
        rf"\b(\w+)\s*=\s*\"\s*{LANG_ASSERT_SENTINEL}\s*\"",
        code,
    ))
    result: list[tuple[str, int, str]] = []
    for name, line, body in extract_test_methods(code):
        sanitized_body = TRIVIAL_BOOL_ASSERT_RE.sub("", body)
        asserts = extract_asserts(sanitized_body)
        helpers = HELPER_ASSERT_RE.findall(sanitized_body)
        helper_resolved = body_has_strong_assertion(body, methods, {name})
        if not asserts and not helpers and not helper_resolved:
            # 仅当方法自身或其实际调用的执行辅助方法同时引用 Old8Lang 断言字符串（直接字符串或
            # 同文件静态常量）与执行入口时，才认可断言位于被测语言源码中；
            # 文件里任意字符串不得让整文件免检。
            scopes = reachable_method_bodies(body, methods)
            has_language_assert = any(
                LANG_ASSERT_SENTINEL in scope or any(
                    re.search(rf"\b{re.escape(field)}\b", scope) for field in sentinel_names
                )
                for scope in scopes)
            executes_language = any(re.search(
                r"\b(?:LangInterpreter|Old8HostBuilder|BytecodeCompiler|VirtualMachine|VM|"
                r"Interpreter|Compiler|CompileToBytecode|CompileHelper)\b"
                r"|\.Build\s*\(|\.Execute\s*\(|\.Run\s*\(",
                scope)
                for scope in scopes)
            if has_language_assert and executes_language:
                helper_resolved = True
        if not asserts and not helpers and not helper_resolved:
            result.append((name, line, "无有效断言"))
            continue
        trivial_bool = TRIVIAL_BOOL_ASSERT_RE.findall(body)
        if trivial_bool:
            result.append((name, line, "禁止字面量 Assert.True(true)/Assert.False(false) 断言"))
            continue
        if WEAK_NOTSAME_NULL_RE.search(body):
            result.append((name, line, "禁止 Assert.NotSame(null, ...) 恒真弱断言"))
            continue
        if not helpers and not helper_resolved and asserts and all(
            is_weak_assert(name_, type_arg) for name_, type_arg in asserts
        ):
            result.append((name, line, "仅含 NotNull/True/False/IsAssignableFrom<object> 弱断言"))
    return result


def check_namespace(text: str, expected: str) -> str | None:
    declarations = NAMESPACE_RE.findall(text)
    if not declarations:
        return "缺少 namespace 声明"
    for declared in declarations:
        if declared != expected:
            return f"namespace {declared} != {expected}"
    return None


def scan_test_tree(
    repo: Path,
    layout: dict,
    *,
    include_perf: bool = True,
    include_weak: bool = True,
) -> list[Violation]:
    violations: list[Violation] = []
    allow_console = set(layout.get("consoleSetOutAllowlist", []))
    timing_exempt = {entry["path"] for entry in layout.get("timingExemptFiles", [])}
    for entry in layout.get("projects", []):
        if not entry.get("isTest"):
            continue
        project_root = repo / "tests" / f"Old8Lang.Tests.{entry['name']}"
        if not project_root.exists():
            continue
        rel_project = project_root.relative_to(repo).as_posix()
        allowed_root = set(entry.get("allowedRootFiles", []))
        allowed_dirs = set(entry.get("allowedTopDirectories", []))
        root_ns = entry.get("rootNamespace", f"Old8Lang.Tests.{entry['name']}")

        # 目录规则
        for directory in sorted(p for p in project_root.iterdir() if p.is_dir()):
            if directory.name in {"bin", "obj"}:
                continue
            if directory.name == "TestResults":
                violations.append(Violation("R-LAYOUT-02", f"{rel_project}/{directory.name}", "项目内禁止残留 TestResults 目录"))
                continue
            if directory.name not in allowed_dirs:
                violations.append(Violation("R-LAYOUT-02", f"{rel_project}/{directory.name}", "一级目录不在 file-layout.json 白名单"))
        for nested in sorted(project_root.rglob("TestResults")):
            if nested.is_dir() and nested.parent != project_root:
                violations.append(Violation("R-LAYOUT-02", nested.relative_to(repo).as_posix(), "项目内禁止残留 TestResults 目录"))

        # 阶段代号命名（目录 / 文件 / 类名）
        stage_seen: set[str] = set()
        for path in sorted(project_root.rglob("*")):
            if any(part in {"bin", "obj", "TestResults"} for part in path.parts):
                continue
            rel = path.relative_to(repo).as_posix()
            if path.is_dir() and STAGE_RE.search(path.name) and rel not in stage_seen:
                stage_seen.add(rel)
                violations.append(Violation("R-LAYOUT-03", rel, f"禁止阶段/批次代号目录名: {path.name}"))
            elif path.is_file() and path.suffix == ".cs" and STAGE_RE.search(path.stem) and rel not in stage_seen:
                stage_seen.add(rel)
                violations.append(Violation("R-LAYOUT-03", rel, f"禁止阶段/批次代号文件名: {path.name}"))

        for path in iter_cs_files(project_root):
            rel = path.relative_to(repo).as_posix()
            rel_in_project = path.relative_to(project_root)
            text = path.read_text(encoding="utf-8", errors="replace")

            # R-LAYOUT-01 根目录文件
            if len(rel_in_project.parts) == 1 and path.name not in allowed_root:
                violations.append(Violation("R-LAYOUT-01", rel, "测试项目根目录禁止放置业务测试文件"))

            # R-LAYOUT-03 类名
            code = strip_csharp_comments_and_strings(text)
            for match in re.finditer(r"\b(?:class|record|struct|interface)\s+(\w+)", code):
                if STAGE_RE.search(match.group(1)):
                    violations.append(Violation("R-LAYOUT-03", rel, f"禁止阶段/批次代号类名: {match.group(1)}"))

            # R-LAYOUT-04 namespace 对齐目录
            expected_parts = [root_ns, *rel_in_project.parent.parts] if len(rel_in_project.parts) > 1 else [root_ns]
            expected_ns = ".".join(expected_parts)
            is_infra_without_ns = rel_in_project.parent == Path(".") and path.name in allowed_root and not NAMESPACE_RE.search(text)
            if not is_infra_without_ns:
                mismatch = check_namespace(text, expected_ns)
                if mismatch:
                    violations.append(Violation("R-LAYOUT-04", rel, mismatch))

            # R-LAYOUT-05 Backends 三模式逃逸
            if entry["name"] == "Backends":
                if "CrossMode" in path.name:
                    violations.append(Violation("R-LAYOUT-05", rel, "三模式契约必须放入 Old8Lang.Tests.Conformance"))
                else:
                    uses_interp = bool(re.search(r"\bLangInterpreter\b|Old8Lang\.Interpreter", code))
                    uses_il = bool(re.search(r"Old8Lang\.Compiler\.Compiler|\bCompiler\.Compile\b|CompilerVisitor", code))
                    uses_vm = bool(re.search(r"\bBytecodeCompiler\b|\bVirtualMachine\b|Old8Lang\.Bytecode|Old8Lang\.VirtualMachine", code))
                    if uses_interp and uses_il and uses_vm:
                        violations.append(Violation("R-LAYOUT-05", rel, "同一文件同时调用解释/IL/VM 三后端，必须迁入 Conformance"))

            # R-LAYOUT-06 全局 Console 劫持
            if rel not in allow_console and CONSOLE_RE.search(text):
                violations.append(Violation("R-LAYOUT-06", rel, "禁止全局 Console.SetOut/SetError，改用实例级 Output/StringWriter"))

            # R-LAYOUT-07 延时/计时未标性能分类
            if include_perf and rel not in timing_exempt and PERF_USAGE_RE.search(code) and not PERF_TRAIT_RE.search(text):
                violations.append(Violation("R-LAYOUT-07", rel, "含 Sleep/Delay/Stopwatch/GC 计量但未标 Performance Trait"))

            # R-LAYOUT-08 无断言 / 纯弱断言
            if include_weak:
                for method, _line, reason in weak_test_methods(text):
                    violations.append(Violation("R-LAYOUT-08", rel, f"{method}: {reason}"))
                for match in GENERIC_EXCEPTION_ASSERT_RE.finditer(code):
                    line = code.count("\n", 0, match.start()) + 1
                    violations.append(Violation(
                        "R-LAYOUT-08", rel,
                        f"L{line}: 禁止笼统异常断言 {match.group(0).strip()}，请断言精确异常类型"))
                for match in UNTYPED_RECORD_EXCEPTION_NOTNULL_RE.finditer(code):
                    line = code.count("\n", 0, match.start()) + 1
                    violations.append(Violation(
                        "R-LAYOUT-08", rel,
                        f"L{line}: 禁止 Assert.NotNull(Record.Exception(...)) 无类型弱断言，请精确断言异常类型"))

    return violations


def scan_large_files(repo: Path) -> tuple[dict[str, int], list[Violation]]:
    """返回当前所有 >600 行文件行数表与相对基线的违规列表。"""
    sizes: dict[str, int] = {}
    violations: list[Violation] = []
    for path in iter_cs_files(repo):
        if any(part in {"tests", "docs"} and part == "docs" for part in path.parts):
            pass
        try:
            text = path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        lines = len(text.splitlines())
        if lines > 600:
            sizes[path.relative_to(repo).as_posix()] = lines
    baseline_path = repo / "tests" / "Catalog" / "legacy-large-files.json"
    baseline: dict[str, int] = {}
    if baseline_path.exists():
        payload = json.loads(baseline_path.read_text(encoding="utf-8"))
        baseline = {e["path"]: int(e["lines"]) for e in payload.get("entries", [])}
    for relative, lines in sorted(sizes.items()):
        if relative not in baseline:
            violations.append(Violation("R-LAYOUT-09", relative, f"新增文件 {lines} 行超过 600 行上限，请按职责拆分"))
        else:
            limit = int(baseline[relative] * 1.05)
            if lines > limit:
                violations.append(Violation("R-LAYOUT-09", relative, f"存量大文件由 {baseline[relative]} 行膨胀到 {lines} 行（上限 +5% = {limit}）"))
    return sizes, violations


def resolve_doc_link(base: Path, target: str) -> Path:
    clean = unquote(target.split("#", 1)[0].split("?", 1)[0])
    return (base / clean).resolve()


def markdown_link_targets(text: str) -> list[str]:
    """提取忽略围栏代码块后的 Markdown 链接目标（保留原始行号无关）。"""
    stripped = re.sub(r"```.*?```", lambda m: "\n" * m.group(0).count("\n"), text, flags=re.S)
    return [match.group(1).strip() for match in re.finditer(r"\[[^\]]+\]\(([^)]+)\)", stripped)]


def resolve_link_set(base: Path, targets: list[str]) -> set[Path]:
    resolved: set[Path] = set()
    for target in targets:
        if not target or target.startswith(("#", "http://", "https://", "mailto:")):
            continue
        if "<" in target or ">" in target:
            continue
        resolved.add(resolve_doc_link(base, target))
    return resolved


def check_changelog_structure(text: str) -> list[str]:
    problems: list[str] = []
    lines = text.splitlines()
    in_section = False
    for index, line in enumerate(lines):
        if line.startswith("## "):
            in_section = True
            continue
        if in_section and line.lstrip().startswith("```"):
            problems.append(f"[R-DOCS-03] Docs/CHANGELOG.md:{index + 1} 章节正文不得包含围栏代码块")
    sections = [(index, line.strip()) for index, line in enumerate(lines) if line.startswith("## ")]
    boundary = "## v1.0.0 (2026-11-28)"
    for position, (start, heading) in enumerate(sections):
        if heading == boundary:
            break
        end = sections[position + 1][0] if position + 1 < len(sections) else len(lines)
        group_count = 0
        for offset in range(start + 1, end):
            line = lines[offset]
            if not line.startswith("**"):
                continue
            group_count += 1
            heading_text = line.strip()
            if heading_text not in ("**语法**", "**API**"):
                problems.append(
                    f"[R-DOCS-03] Docs/CHANGELOG.md:{offset + 1} 非法分组标题: {heading_text}（仅允许 **语法** 或 **API**）")
        if group_count == 0:
            problems.append(
                f"[R-DOCS-03] Docs/CHANGELOG.md:{start + 1} 章节缺少 **语法** 或 **API** 分组: {heading}")
    return problems


def check_agents_budget(text: str) -> list[str]:
    problems: list[str] = []
    line_count = len(text.splitlines())
    if line_count > 180:
        problems.append(f"[R-DOCS-04] AGENTS.md 共 {line_count} 行，超过 180 行文本债预算，请下沉到 Docs/ 或门禁")
    for index, line in enumerate(text.splitlines()):
        if re.search(r"changes/\d{4}-\d{2}-\d{2}-", line):
            problems.append(
                f"[R-DOCS-04] AGENTS.md:{index + 1} 不得混入具体日期 change 目录链接或单次任务进度: {line.strip()}")
    return problems


def check_doc_governance(repo: Path) -> list[str]:
    problems: list[str] = []
    docs_dir = repo / "Docs"
    readme = docs_dir / "README.md"
    agents = repo / "AGENTS.md"
    if docs_dir.is_dir() and readme.exists():
        readme_links = resolve_link_set(readme.parent, markdown_link_targets(readme.read_text(encoding="utf-8", errors="replace")))
        agents_links = (
            resolve_link_set(repo, markdown_link_targets(agents.read_text(encoding="utf-8", errors="replace")))
            if agents.exists() else None
        )
        for doc in sorted(docs_dir.glob("*.md")):
            if doc.name == "README.md":
                continue
            rel = doc.relative_to(repo).as_posix()
            if doc.resolve() not in readme_links:
                problems.append(f"[R-DOCS-02] {rel}: 未在 Docs/README.md 中建立有效链接")
            if agents_links is not None and doc.resolve() not in agents_links:
                problems.append(f"[R-DOCS-02] {rel}: 未在 AGENTS.md 中建立有效链接")
    changelog = docs_dir / "CHANGELOG.md"
    if changelog.exists():
        problems.extend(check_changelog_structure(changelog.read_text(encoding="utf-8", errors="replace")))
    if agents.exists():
        problems.extend(check_agents_budget(agents.read_text(encoding="utf-8", errors="replace")))
    return problems


def check_docs(repo: Path) -> list[str]:
    problems: list[str] = []
    doc_files: list[Path] = []
    if (repo / "AGENTS.md").exists():
        doc_files.append(repo / "AGENTS.md")
    if (repo / "CLAUDE.md").exists():
        doc_files.append(repo / "CLAUDE.md")
    docs_dir = repo / "Docs"
    if docs_dir.is_dir():
        doc_files.extend(sorted(docs_dir.glob("*.md")))
    agents_dir = repo / ".agents"
    if agents_dir.is_dir():
        doc_files.extend(sorted(agents_dir.rglob("*.md")))
    link_re = re.compile(r"\[[^\]]+\]\(([^)]+)\)")
    for path in doc_files:
        text = path.read_text(encoding="utf-8", errors="replace")
        # 忽略围栏代码块，保留等量换行以维持后续链接的行号定位
        text = re.sub(r"```.*?```", lambda m: "\n" * m.group(0).count("\n"), text, flags=re.S)
        for match in link_re.finditer(text):
            target = match.group(1).strip()
            if not target or target.startswith(("#", "http://", "https://", "mailto:")):
                continue
            if "<" in target or ">" in target:
                continue
            resolved = resolve_doc_link(path.parent, target)
            if not resolved.exists():
                rel = path.relative_to(repo).as_posix()
                line = text.count("\n", 0, match.start()) + 1
                problems.append(f"[R-DOCS] {rel}:{line} 失效链接: {target}")
    problems.extend(check_doc_governance(repo))
    return problems


def repo_structure_problems(repo: Path, layout: dict, *, check_resources: bool = True) -> list[str]:
    problems: list[str] = []
    for entry in layout.get("projects", []):
        path = repo / entry["path"]
        if not path.exists():
            problems.append(f"缺少测试项目: {entry['path']}")
            continue
        text = path.read_text(encoding="utf-8")
        effective = re.sub(r"<!--.*?-->", "", text, flags=re.S)
        imports_test_packages = "TestPackages.props" in effective
        if entry.get("isTest"):
            if not imports_test_packages:
                problems.append(f"测试项目未导入 TestPackages.props: {entry['path']}")
        elif imports_test_packages:
            problems.append(f"非测试项目不得导入 TestPackages.props: {entry['path']}")
    for relative in layout.get("requiredPaths", []):
        if not (repo / relative).exists():
            problems.append(f"缺少必需路径: {relative}")
    for relative in layout.get("forbiddenPaths", []):
        if (repo / relative).exists():
            problems.append(f"旧体系路径仍存在: {relative}")
    for directory in layout.get("testFileGroups", []):
        if not (repo / "tests" / "TestFiles" / directory).is_dir():
            problems.append(f"缺少 TestFiles 分组: {directory}")
    if check_resources:
        resource_check = subprocess.run(
            [sys.executable, str(repo / "tests" / "Tools" / "refresh_resource_index.py"), "--check"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
        if resource_check.returncode != 0:
            problems.append("资源索引未覆盖全部 TestFiles 或哈希不一致（运行 tests/Tools/refresh_resource_index.py）")
            if resource_check.stdout is None:
                detail = (resource_check.stderr or "").strip()
                problems.append(
                    f"  资源索引子进程未返回标准输出（exit={resource_check.returncode}）"
                    + (f": {detail}" if detail else "")
                )
            else:
                problems.extend(
                    f"  {line}" for line in resource_check.stdout.splitlines() if line.startswith("- ")
                )
    solution_path = repo / "Old8Lang.slnx"
    if solution_path.exists():
        solution = solution_path.read_text(encoding="utf-8")
        if "Old8Lang.Tests\\Old8Lang.Tests.csproj" in solution or "Old8Lang.Tests/Old8Lang.Tests.csproj" in solution:
            problems.append("解决方案仍包含退役的 Old8Lang.Tests 项目")
    benchmarks_csproj = repo / "Old8Lang.Benchmarks" / "Old8Lang.Benchmarks.csproj"
    if benchmarks_csproj.exists():
        benchmarks_text = benchmarks_csproj.read_text(encoding="utf-8")
        for marker in ("Microsoft.NET.Test.Sdk", "xunit"):
            if marker in benchmarks_text:
                problems.append(f"Benchmarks 不得引用测试框架: {marker}")
    if (repo / "Old8Lang.Benchmarks" / "Tests").exists():
        problems.append("Benchmarks 下不得保留 xUnit 测试目录")
    problems.extend(check_workflow_paths(repo))
    return problems


def check_workflow_paths(repo: Path) -> list[str]:
    """校验 GitHub Actions 工作流中引用的静态语料路径真实存在。"""
    problems: list[str] = []
    workflows = repo / ".github" / "workflows"
    if not workflows.is_dir():
        return problems
    path_re = re.compile(r"(?<![\w./-])((?:tests|libs|apps)/[A-Za-z0-9_./-]+\.(?:old8|csproj|json|py|sh))")
    for workflow in sorted(workflows.glob("*.y*ml")):
        text = workflow.read_text(encoding="utf-8", errors="replace")
        for match in path_re.finditer(text):
            relative = match.group(1)
            if (repo / relative).exists() or (repo / relative).is_dir():
                continue
            # 仅拦截明确指向仓库工作树内文件的路径；通配符与变量占位不参与校验。
            if any(token in relative for token in ("$", "*", "{", "}")):
                continue
            rel_workflow = workflow.relative_to(repo).as_posix()
            line = text.count("\n", 0, match.start()) + 1
            problems.append(f"[R-WORKFLOW] {rel_workflow}:{line} 引用的路径不存在: {relative}")
    return problems


def load_debt(path: Path) -> list[Violation]:
    if not path.exists():
        return []
    payload = json.loads(path.read_text(encoding="utf-8"))
    return [Violation(e["rule"], e["path"], e["detail"]) for e in payload.get("entries", [])]


def compare_debt(violations: list[Violation], debt: list[Violation]) -> tuple[list[str], list[str]]:
    current = {v.key(): v for v in violations}
    baseline = {v.key(): v for v in debt}
    new = [v for key, v in current.items() if key not in baseline]
    stale = [v for key, v in baseline.items() if key not in current]
    problems = [f"[{v.rule}] {v.path}: {v.detail}" for v in new]
    problems.extend(
        f"[DEBT-STALE] {v.rule} {v.path}: {v.detail}（已修复，请从 legacy-layout-debt.json 删除该债务项）"
        for v in stale
    )
    return problems, [v.key() for v in new]


def build_report(repo: Path, layout: dict, *, check_resources: bool = True) -> tuple[list[str], list[Violation], dict[str, int]]:
    problems = repo_structure_problems(repo, layout, check_resources=check_resources)
    violations = scan_test_tree(repo, layout)
    debt = load_debt(repo / "tests" / "Catalog" / "legacy-layout-debt.json")
    if (repo / "tests" / "Catalog" / "legacy-layout-debt.json").exists():
        debt_problems, _ = compare_debt(violations, debt)
        problems.extend(debt_problems)
    else:
        problems.extend(f"[{v.rule}] {v.path}: {v.detail}" for v in violations)
    sizes, large_problems = scan_large_files(repo)
    problems.extend(f"[{v.rule}] {v.path}: {v.detail}" for v in large_problems)
    problems.extend(check_docs(repo))
    return problems, violations, sizes


def write_baselines(repo: Path, violations: list[Violation], sizes: dict[str, int]) -> None:
    catalog = repo / "tests" / "Catalog"
    catalog.mkdir(parents=True, exist_ok=True)
    debt_payload = {
        "schemaVersion": 1,
        "policy": "只减不增：存量违规快照；修复后必须从本文件删除对应项，新增违例直接导致门禁失败。",
        "entries": [asdict(v) for v in sorted(violations, key=lambda v: v.key())],
    }
    (catalog / "legacy-layout-debt.json").write_text(
        json.dumps(debt_payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    large_payload = {
        "schemaVersion": 1,
        "policy": "新增 .cs 文件 ≤ 600 行；存量 > 600 行文件登记基线，只允许下降或删除，禁止增长超过基线 5%。",
        "entries": [{"path": p, "lines": n} for p, n in sorted(sizes.items())],
    }
    (catalog / "legacy-large-files.json").write_text(
        json.dumps(large_payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


# ------------------------------------------------------------------ self-test


def _self_test() -> int:
    base_layout = {
        "schemaVersion": 2,
        "projects": [
            {
                "name": "Parser",
                "path": "tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj",
                "rootNamespace": "Old8Lang.Tests.Parser",
                "isTest": True,
                "allowedRootFiles": ["GlobalUsings.cs"],
                "allowedTopDirectories": ["Lexing"],
            },
            {
                "name": "Backends",
                "path": "tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj",
                "rootNamespace": "Old8Lang.Tests.Backends",
                "isTest": True,
                "allowedRootFiles": ["GlobalUsings.cs"],
                "allowedTopDirectories": ["Interpreter", "Compiler", "VirtualMachine"],
            },
            {
                "name": "Integration",
                "path": "tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj",
                "rootNamespace": "Old8Lang.Tests.Integration",
                "isTest": True,
                "allowedRootFiles": ["GlobalUsings.cs"],
                "allowedTopDirectories": ["Ide", "Architecture"],
            },
        ],
        "consoleSetOutAllowlist": [],
        "requiredPaths": [],
        "forbiddenPaths": [],
        "testFileGroups": [],
    }
    valid_file = (
        "namespace Old8Lang.Tests.Parser.Lexing;\n"
        "public class ValidTests {\n"
        "    [Fact]\n"
        "    public void ComputesValue() { Assert.Equal(2, 1 + 1); }\n"
        "}\n"
    )
    checks: list[tuple[str, str, bool]] = []
    failures: list[str] = []

    def run_case(name: str, files: dict[str, str], expected_rule: str | None, layout: dict | None = None) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            # 创建目录骨架
            for proj in (layout or base_layout)["projects"]:
                project_root = root / "tests" / f"Old8Lang.Tests.{proj['name']}"
                project_root.mkdir(parents=True, exist_ok=True)
            (root / "tests" / "Old8Lang.Tests.Parser" / "Lexing").mkdir(parents=True, exist_ok=True)
            (root / "tests" / "Old8Lang.Tests.Backends" / "Interpreter").mkdir(parents=True, exist_ok=True)
            (root / "tests" / "Old8Lang.Tests.Integration" / "Ide").mkdir(parents=True, exist_ok=True)
            base_rel = "tests/Old8Lang.Tests.Parser/Lexing/ValidTests.cs"
            all_files = {base_rel: valid_file, **files}
            for rel, content in all_files.items():
                path = root / rel
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
            violations = scan_test_tree(root, layout or base_layout)
            # 对文件体量单独校验
            _, large_violations = scan_large_files(root)
            rules = {v.rule for v in violations} | {v.rule for v in large_violations}
            if expected_rule is None:
                if rules:
                    failures.append(f"{name}: 期望通过但命中 {sorted(rules)}")
                checks.append((name, expected_rule or "clean", True))
            else:
                ok = expected_rule in rules
                if not ok:
                    failures.append(f"{name}: 期望命中 {expected_rule}，实际 {sorted(rules)}")
                checks.append((name, expected_rule, ok))

    # 基线干净用例
    run_case("clean", {}, None)
    # M-01 根目录裸放测试
    run_case(
        "M-01-root-file",
        {
            "tests/Old8Lang.Tests.Integration/FooTests.cs":
                "namespace Old8Lang.Tests.Integration;\npublic class FooTests { [Fact] public void A() { Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-01",
    )
    # M-02 阶段/批次命名
    for bad_name in ("Stage5SyntaxTests", "S10ErrorTests", "Batch99Tests"):
        run_case(
            f"M-02-{bad_name}",
            {
                f"tests/Old8Lang.Tests.Parser/Lexing/{bad_name}.cs":
                    "namespace Old8Lang.Tests.Parser.Lexing;\npublic class XTests { [Fact] public void A() { Assert.Equal(1, 1); } }\n"
            },
            "R-LAYOUT-03",
        )
    # M-03 namespace 失配
    run_case(
        "M-03-namespace",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/BadNsTests.cs":
                "namespace Old8Lang.Tests.Lexing;\npublic class BadNsTests { [Fact] public void A() { Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-04",
    )
    # M-04 Backends 跨模式逃逸
    run_case(
        "M-04-cross-mode-name",
        {
            "tests/Old8Lang.Tests.Backends/Interpreter/FooCrossModeTests.cs":
                "namespace Old8Lang.Tests.Backends.Interpreter;\n"
                "public class FooCrossModeTests { [Fact] public void A() { Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-05",
    )
    run_case(
        "M-04-cross-mode-content",
        {
            "tests/Old8Lang.Tests.Backends/Interpreter/AllBackendsTests.cs":
                "using Old8Lang.Interpreter;\nnamespace Old8Lang.Tests.Backends.Interpreter;\n"
                "public class AllBackendsTests { [Fact] public void A() {\n"
                "var a = new LangInterpreter(); Old8Lang.Compiler.Compiler.Compile(null!, \"x\", a);\n"
                "var b = new BytecodeCompiler(); Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-05",
    )
    # M-06 弱断言 / 无断言
    run_case(
        "M-06-weak-assert",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/WeakTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class WeakTests { [Fact] public void A() { var x = new object(); Assert.NotNull(x); } }\n"
        },
        "R-LAYOUT-08",
    )
    run_case(
        "M-06-no-assert",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/NoAssertTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class NoAssertTests { [Fact] public void A() { var x = 1 + 1; } }\n"
        },
        "R-LAYOUT-08",
    )
    run_case(
        "M-06-trivial-bool-assert",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/TrivialBoolTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class TrivialBoolTests { [Fact] public void A() { Assert.True(true); } }\n"
        },
        "R-LAYOUT-08",
    )
    run_case(
        "M-06-notsame-null-assert",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/NotSameNullTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class NotSameNullTests { [Fact] public void A() { var x = new object(); Assert.NotSame(null, x); } }\n"
        },
        "R-LAYOUT-08",
    )
    run_case(
        "M-06-object-assignable-assert",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/ObjectAssignableTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class ObjectAssignableTests { [Fact] public void A() { var x = new object(); Assert.NotNull(x); Assert.IsAssignableFrom<object>(x); } }\n"
        },
        "R-LAYOUT-08",
    )
    run_case(
        "M-06-unrelated-string-assert-does-not-bypass",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/StringBypassTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class StringBypassTests {\n"
                "    private const string Unrelated = \"Assert.Equal(1, 1)\";\n"
                "    [Fact] public void A() { var i = new LangInterpreter(); }\n"
                "}\n"
        },
        "R-LAYOUT-08",
    )
    for forbidden_name, body in (
        ("M-06-throwsany-exception",
         "Assert.ThrowsAny<Exception>(() => new object());"),
        ("M-06-throws-exception",
         "Assert.Throws<Exception>(() => new object());"),
        ("M-06-throwsany-system-exception",
         "Assert.ThrowsAny<System.Exception>(() => new object());"),
        ("M-06-throws-global-system-exception",
         "Assert.Throws<global::System.Exception>(() => new object());"),
        ("M-06-throwsanyasync-exception",
         "await Assert.ThrowsAnyAsync<Exception>(() => Task.CompletedTask);"),
        ("M-06-throwsasync-exception",
         "await Assert.ThrowsAsync<Exception>(() => Task.CompletedTask);"),
        ("M-06-notnull-record-exception",
         "Assert.NotNull(Record.Exception(() => new object()));"),
        ("M-06-notnull-record-exceptionasync",
         "Assert.NotNull(Record.ExceptionAsync(() => Task.CompletedTask));"),
        ("M-06-notnull-await-record-exceptionasync",
         "Assert.NotNull(await Record.ExceptionAsync(() => Task.CompletedTask));"),
    ):
        run_case(
            forbidden_name,
            {
                "tests/Old8Lang.Tests.Parser/Lexing/ForbiddenExceptionAssertTests.cs":
                    "namespace Old8Lang.Tests.Parser.Lexing;\n"
                    "public class ForbiddenExceptionAssertTests {\n"
                    f"    [Fact] public void A() {{ {body} Assert.Equal(1, 1); }}\n"
                    "}\n"
            },
            "R-LAYOUT-08",
        )
    run_case(
        "M-06-typed-record-exception-ok",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/TypedRecordExceptionTests.cs":
                "using Xunit.Sdk;\nnamespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class TypedRecordExceptionTests {\n"
                "    [Fact] public void A() {\n"
                "        var ex = Assert.IsType<InvalidOperationException>(Record.Exception(() => new object()));\n"
                "        Assert.NotNull(ex.Message);\n"
                "    }\n"
                "}\n"
        },
        None,
    )
    # M-07 Console.SetOut / 未标 Performance
    run_case(
        "M-07-console-setout",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/ConsoleTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class ConsoleTests { [Fact] public void A() { Console.SetOut(new StringWriter()); Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-06",
    )
    run_case(
        "M-07-sleep-without-trait",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/SleepTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\n"
                "public class SleepTests { [Fact] public void A() { Thread.Sleep(200); Assert.Equal(1, 1); } }\n"
        },
        "R-LAYOUT-07",
    )
    # M-08 超大新文件
    big_body = "\n".join(f"    // line {i}" for i in range(750))
    run_case(
        "M-08-large-file",
        {
            "tests/Old8Lang.Tests.Parser/Lexing/BigTests.cs":
                "namespace Old8Lang.Tests.Parser.Lexing;\npublic class BigTests {\n"
                f"{big_body}\n    [Fact] public void A() {{ Assert.Equal(1, 1); }}\n}}\n"
        },
        "R-LAYOUT-09",
    )

    # 债务基线只减不增 + 过期检测
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "tests/Old8Lang.Tests.Parser/Lexing").mkdir(parents=True)
        (root / "tests/Old8Lang.Tests.Integration").mkdir(parents=True)
        (root / "tests/Old8Lang.Tests.Backends/Interpreter").mkdir(parents=True)
        (root / "tests/Old8Lang.Tests.Parser/Lexing/WeakTests.cs").write_text(
            "namespace Old8Lang.Tests.Parser.Lexing;\n"
            "public class WeakTests { [Fact] public void A() { var x = new object(); Assert.NotNull(x); } }\n",
            encoding="utf-8",
        )
        v = scan_test_tree(root, base_layout)
        if len(v) != 1 or v[0].rule != "R-LAYOUT-08":
            failures.append("debt: 基线扫描结果异常")
        new_problem, _ = compare_debt(v, [])
        if not new_problem:
            failures.append("debt: 新违规未被拒绝")
        same_problem, _ = compare_debt(v, v)
        if same_problem:
            failures.append(f"debt: 已登记债务不应报错: {same_problem}")
        stale_problem, _ = compare_debt([], v)
        if not any("DEBT-STALE" in p for p in stale_problem):
            failures.append("debt: 已修复债务未提示清理")

    # M-docs 文档断链
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "AGENTS.md").write_text("[ok](Docs/a.md) [bad](Docs/missing.md)\n", encoding="utf-8")
        (root / "Docs").mkdir()
        (root / "Docs" / "a.md").write_text("ok\n", encoding="utf-8")
        docs_problems = check_docs(root)
        if len(docs_problems) != 1 or "[R-DOCS]" not in docs_problems[0]:
            failures.append(f"docs: 断链检测异常 {docs_problems}")

    # M-docs-fence 围栏代码块后的断链行号不得偏移
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "Docs").mkdir()
        (root / "Docs" / "a.md").write_text("ok\n", encoding="utf-8")
        fenced = "intro\n```python\nbroken = 1\n```\nmid\n```old8\nprint(1)\n```\n[bad](Docs/missing.md)\n"
        (root / "AGENTS.md").write_text(fenced, encoding="utf-8")
        docs_problems = check_docs(root)
        actual_line = fenced.splitlines().index("[bad](Docs/missing.md)") + 1
        if len(docs_problems) != 1 or not docs_problems[0].startswith(f"[R-DOCS] AGENTS.md:{actual_line} "):
            failures.append(f"docs: 代码块后断链行号偏移 {docs_problems}, expected line {actual_line}")
        else:
            checks.append(("M-docs-fence-line", "R-DOCS", True))

    # M-docs-governance R-DOCS-02/03/04 正反例
    def expect_docs_governance(name: str, files: dict[str, str], rule: str | None) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for relative, content in files.items():
                path = root / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
            problems = check_doc_governance(root)
            matched = [problem for problem in problems if rule is None or rule in problem]
            if rule is None:
                ok = not problems
                if not ok:
                    failures.append(f"{name}: 期望通过但命中 {problems}")
            else:
                ok = bool(matched)
                if not ok:
                    failures.append(f"{name}: 期望命中 {rule}，实际 {problems}")
            checks.append((name, rule or "clean", ok))

    governance_base = {
        "Docs/README.md": "[a](./a.md) [b](./b.md)\n",
        "Docs/a.md": "ok\n",
        "Docs/b.md": "ok\n",
        "AGENTS.md": "[a](Docs/a.md) [b](Docs/b.md)\n",
    }
    expect_docs_governance("M-docs-02-clean", governance_base, None)
    for name, files in (
        ("M-docs-02-missing-readme-link", {**governance_base, "Docs/README.md": "[a](./a.md)\n"}),
        ("M-docs-02-missing-agents-link", {**governance_base, "AGENTS.md": "[a](Docs/a.md)\n"}),
    ):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for relative, content in files.items():
                path = root / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
            problems = check_doc_governance(root)
            if not any("[R-DOCS-02]" in p and "b.md" in p for p in problems):
                failures.append(f"{name}: 未检测到孤儿文档 {problems}")
            else:
                checks.append((name, "R-DOCS-02", True))

    changelog_clean = """# 更新记录

## 2026-12-31

**语法**

- 新语法

**API**

- 新 API

- **说明**：列表项加粗不算分组标题

## v1.0.0 (2026-11-28)

**语法 / 语义**

- 历史冻结格式允许保留
"""
    expect_docs_governance("M-docs-03-clean", {"Docs/CHANGELOG.md": changelog_clean}, None)
    for name, text in (
        ("M-docs-03-fence", changelog_clean.replace("- 新语法", "```old8\nx <- 1\n```")),
        ("M-docs-03-bad-group", changelog_clean.replace("**语法**", "**语法**（数组）")),
        ("M-docs-03-unknown-group", changelog_clean.replace("**API**", "**语义**")),
        ("M-docs-03-missing-group", "## 2026-12-31\n\n只有正文，没有分组标题。\n"),
    ):
        expect_docs_governance(name, {"Docs/CHANGELOG.md": text}, "R-DOCS-03")

    expect_docs_governance("M-docs-04-clean", {"AGENTS.md": "[待办](changes/Todo.md)\nchanges/<日期>-<简述>/\n"}, None)
    expect_docs_governance("M-docs-04-budget", {"AGENTS.md": "\n".join(f"line {i}" for i in range(181)) + "\n"}, "R-DOCS-04")
    expect_docs_governance(
        "M-docs-04-dated-change",
        {"AGENTS.md": "见 [方案](changes/2026-12-31-AI治理与门禁加固/spec.md)\n"},
        "R-DOCS-04",
    )
    expect_docs_governance("M-docs-04-exactly-180", {"AGENTS.md": "\n".join(f"line {i}" for i in range(180)) + "\n"}, None)

    if failures:
        print("布局门禁自测失败：", file=sys.stderr)
        for failure in failures:
            print(f"- {failure}", file=sys.stderr)
        return 2
    print(f"布局门禁反向注入自测通过：{len(checks)} 个注入用例 + 债务只减不增 + 文档断链检测。")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--check-docs", action="store_true", help="兼容参数：默认已包含文档断链检查")
    parser.add_argument("--check-file-size", action="store_true", help="兼容参数：默认已包含文件行数检查")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--write-baseline", action="store_true", help="生成存量债务与大文件基线快照")
    parser.add_argument("--no-resources", action="store_true", help="跳过资源索引校验（自测/沙箱用）")
    args = parser.parse_args()

    if args.self_test:
        return _self_test()

    layout = json.loads((TESTS / "Catalog" / "file-layout.json").read_text(encoding="utf-8"))
    if args.write_baseline:
        violations = scan_test_tree(REPO, layout)
        sizes, _ = scan_large_files_without_baseline(REPO)
        write_baselines(REPO, violations, sizes)
        print(f"已写入基线：{len(violations)} 条布局债务，{len(sizes)} 个 >600 行文件。")
        return 0

    problems = repo_structure_problems(REPO, layout, check_resources=not args.no_resources)
    violations = scan_test_tree(REPO, layout)
    debt_path = TESTS / "Catalog" / "legacy-layout-debt.json"
    if debt_path.exists():
        debt = load_debt(debt_path)
        debt_problems, _ = compare_debt(violations, debt)
        problems.extend(debt_problems)
    else:
        problems.extend(f"[{v.rule}] {v.path}: {v.detail}" for v in violations)
    sizes, large_problems = scan_large_files(REPO)
    problems.extend(f"[{v.rule}] {v.path}: {v.detail}" for v in large_problems)
    problems.extend(check_docs(REPO))
    problems.extend(contract_rules.check(REPO))

    if args.json:
        print(json.dumps(
            {
                "ok": not problems,
                "problems": problems,
                "violations": [asdict(v) for v in violations],
                "largeFileCount": len(sizes),
            },
            ensure_ascii=False,
            indent=2,
        ))
    elif problems:
        print("布局检查失败：")
        for problem in problems:
            print(f"- {problem}")
    else:
        print(
            f"布局检查通过：{len(violations)} 条已登记存量债务，"
            f"{len(sizes)} 个 >600 行存量文件在基线内。"
        )
    return 0 if not problems else 2


def scan_large_files_without_baseline(repo: Path) -> tuple[dict[str, int], list[Violation]]:
    sizes: dict[str, int] = {}
    for path in iter_cs_files(repo):
        try:
            lines = len(path.read_text(encoding="utf-8", errors="replace").splitlines())
        except OSError:
            continue
        if lines > 600:
            sizes[path.relative_to(repo).as_posix()] = lines
    return sizes, []


if __name__ == "__main__":
    sys.exit(main())
