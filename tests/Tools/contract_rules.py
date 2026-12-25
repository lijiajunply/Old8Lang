#!/usr/bin/env python3
"""契约入口规则：新用例只能经 Contract / ConformanceHarness 执行，负例必须写明错误码与行号。

  R-LAYOUT-10  Conformance 中 Infrastructure/ 以外的文件不得直接创建 LangInterpreter、VirtualMachine
               或调用 Compiler.Compile
  R-LAYOUT-11  负例（C# 预期与共享文件清单）必须同时给出错误码和行号

存量记录在 tests/Catalog/legacy-contract-debt.json，按文件计数，只减不增。清单不能自证：

  清单 = 当前扫描结果      少登记、多登记、计数不符都失败
  清单 ≤ 引入时的提交      BASE 中实际存在的违规，直接后端另须在 P1 锚点已经存在（共 25 个文件）
  清单 ≤ 其后每个历史版本  清理过的条目不能再加回来

因此新增、换名、移动条目或删除清单都会失败；Git 历史不可用时同样失败。
与 coverage_history.py 相同，本脚本自身的改动只能靠代码评审发现。

清理存量后移除对应条目（只会减少）：

  python3 tests/Tools/contract_rules.py --shrink
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

import coverage_history
import scenario_coverage

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

BASE = "aeaf559de8f1374c9b591067de0d692247ea95bb"
LEDGER = "tests/Catalog/legacy-contract-debt.json"
SUITE = "tests/Old8Lang.Tests.Conformance"
MANIFEST = "tests/TestFiles/Conformance/manifest.json"
RULES = {
    "directBackends": ("R-LAYOUT-10", "直接创建后端；请改用 Contract.Ok / Contract.Error，经 ConformanceHarness 执行"),
    "looseErrors": ("R-LAYOUT-11", "负例缺少错误码或行号；请改用 Contract.Error，或补全 errorCode 与行号"),
}
Counts = dict[str, int]
Debt = dict[str, Counts]

# ---------------------------------------------------------------- C# 掩码

STRING_START = re.compile(r'([$@]*)("{3,}|")')
CHAR_LITERAL = re.compile(r"'(?:\\[^\n]{1,9}?|[^'\\\n])'")


def mask_csharp(text: str) -> str:
    """等长掩码：注释变空格，字符串内容变 §，插值中的表达式按代码保留。"""
    out = list(text)

    def blank(start: int, end: int, fill: str = " ") -> None:
        for k in range(start, min(end, len(text))):
            if not text[k].isspace():
                out[k] = fill

    def code(i: int, in_hole: bool) -> int:
        depth = 0
        while i < len(text):
            ch = text[i]
            if text.startswith("//", i):
                end = text.find("\n", i)
                end = len(text) if end < 0 else end
                blank(i, end)
                i = end
            elif text.startswith("/*", i):
                end = text.find("*/", i + 2)
                end = len(text) if end < 0 else end + 2
                blank(i, end)
                i = end
            elif ch in '"$@' and (match := STRING_START.match(text, i)):
                i = string(match)
            elif ch == "'" and (match := CHAR_LITERAL.match(text, i)):
                blank(i + 1, match.end() - 1, "§")
                i = match.end()
            else:
                if ch == "{":
                    depth += 1
                elif ch == "}":
                    if in_hole and depth == 0:
                        return i
                    depth -= 1
                i += 1
        return i

    def string(match: re.Match) -> int:
        prefix, quote = match.groups()
        dollars, verbatim, raw = prefix.count("$"), "@" in prefix, len(quote) >= 3
        i = match.end()
        while i < len(text):
            ch = text[i]
            if text.startswith(quote, i):
                if not (verbatim and text.startswith('""', i)):
                    return i + len(quote)
                width = 2
            elif ch == "\\" and not verbatim and not raw:
                width = 2
            elif ch == "{" and dollars:
                run = len(text) - i - len(text[i:].lstrip("{"))
                # 原始字符串以 $ 的个数决定插值括号；普通插值中成对的 { 是转义。
                if run >= dollars if raw else run % 2:
                    i = code(i + run, True) + (dollars if raw else 1)
                    continue
                width = run
            else:
                width = 1
            blank(i, i + width, "§")
            i += width
        return i

    code(0, False)
    return "".join(out)


# ---------------------------------------------------------------- 扫描

BACKEND_HINT = re.compile(r"LangInterpreter|VirtualMachine|CreateInterpreter|Compiler|MigratedHostInspection")
ERROR_HINT = re.compile(r"ExpectError|ExpectUnsupported|ErrorExpectation|OutcomeKind")
NAMESPACE_ONLY = re.compile(r"\bnamespace\s+[\w.]+|\busing\s+(?!static\b)[\w.:]+\s*;")
# 只要出现后端类型名就计数：别名、目标类型 new()、typeof 和反射创建都绕不开类型名。
BACKEND_SITE = re.compile(
    r"\bLangInterpreter\b|\bVirtualMachine\b(?!\s*\.)|\.\s*@?Create(?:Interpreter|VirtualMachine)\b"
    r"|\bCompiler\s*\.\s*@?Compile\b|\busing\s+(?:static|\w+\s*=)\s*[\w.:]*\bCompiler\s*;")
INSPECTION_SITE = re.compile(r"\bMigratedHostInspection\b")
GLOBAL_ALIAS = re.compile(
    r"\bglobal\s+using\s+(?:static|\w+\s*=)\s*[\w.:]*\b(?:LangInterpreter|VirtualMachine|Compiler|MigratedHostInspection)\s*;")
ERROR_SITE = re.compile(
    r"\b(ExpectError|ExpectUnsupported)\b(\s*\()?|\bnew\s+ErrorExpectation\b|\bOutcomeKind\s*=(?![=>])")
ERROR_PARAMETERS = {
    "ExpectError": ("stage", "errorCode", "exceptionTypeName", "messageContains", "expectedLine", "differenceDocAnchor"),
    "ExpectUnsupported": (
        "stage", "differenceDocAnchor", "errorCode", "exceptionTypeName", "messageContains", "expectedLine"),
}
MISSING_VALUE = re.compile(r'(?:null|default(?:\([^)]*\))?)?!?|[sS]tring\.Empty|[$@]*"+\s*"+|-\s*\d+|0+')


def direct_backend_sites(relative: str, text: str) -> int:
    if not BACKEND_HINT.search(text):
        return 0
    masked = NAMESPACE_ONLY.sub("", mask_csharp(text))
    sites = len(BACKEND_SITE.findall(masked))
    # 宿主探针属于 Infrastructure，但只供历史用例使用；别处引用等同于直接创建后端。
    if not relative.startswith("Language/Migrated/"):
        sites += len(INSPECTION_SITE.findall(masked))
    return sites


def loose_error_sites(text: str) -> int:
    if not ERROR_HINT.search(text):
        return 0
    masked = mask_csharp(text)
    count = 0
    for match in ERROR_SITE.finditer(masked):
        # 直接构造预期对象或把工厂方法当委托传递，都绕过了参数检查。
        if not match[2]:
            count += 1
            continue
        arguments = _arguments(masked, match.end())
        bound = dict(zip(ERROR_PARAMETERS[match[1]], arguments["positional"])) | arguments["named"]
        if any(MISSING_VALUE.fullmatch(bound.get(name, "").strip()) for name in ("errorCode", "expectedLine")):
            count += 1
    return count


def _arguments(masked: str, start: int) -> dict:
    """拆分从左括号之后开始的顶层实参。"""
    depth, begin, parts = 0, start, []
    for i in range(start, len(masked)):
        ch = masked[i]
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth -= 1
        if depth < 0 or (ch == "," and depth == 0):
            parts.append(masked[begin:i])
            begin = i + 1
        if depth < 0:
            break
    result: dict = {"positional": [], "named": {}}
    for part in parts:
        if named := re.match(r"\s*(\w+)\s*:(?!:)", part):
            result["named"][named[1]] = part[named.end():]
        elif part.strip():
            result["positional"].append(part)
    return result


def loose_manifest_entries(document: dict) -> list[str]:
    def loose(expectation: dict) -> bool:
        line = expectation.get("line")
        return expectation.get("kind") != "success" and not (
            str(expectation.get("errorCode") or "").strip() and type(line) is int and line > 0)

    return [
        str(entry.get("id")) for entry in document.get("entries", [])
        if any(loose(e) for e in [entry.get("expectation") or {}, *(entry.get("modeOverrides") or {}).values()])
    ]


def scan(repo: Path) -> tuple[Debt, list[str]]:
    debt: Debt = {name: {} for name in RULES}
    problems: list[str] = []
    root = repo / SUITE
    for path in sorted(root.rglob("*.cs")):
        inside = path.relative_to(root)
        if {"bin", "obj"} & set(inside.parts):
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        relative = path.relative_to(repo).as_posix()
        if BACKEND_HINT.search(text) and GLOBAL_ALIAS.search(mask_csharp(text)):
            problems.append(f"[R-LAYOUT-10] {relative}: 禁止用 global using 为后端类型取别名")
        if inside.parts[0] == "Infrastructure":
            continue
        for name, count in (
            ("directBackends", direct_backend_sites(inside.as_posix(), text)),
            ("looseErrors", loose_error_sites(text)),
        ):
            if count:
                debt[name][relative] = count
    if (manifest := repo / MANIFEST).exists():
        for entry_id in loose_manifest_entries(json.loads(manifest.read_text(encoding="utf-8"))):
            debt["looseErrors"][f"{MANIFEST}#{entry_id}"] = 1
    return debt, problems


# ---------------------------------------------------------------- 清单与历史


def parse_ledger(text: str) -> Debt:
    def unique(pairs: list[tuple[str, object]]) -> dict:
        if len({key for key, _ in pairs}) != len(pairs):
            raise ValueError("含重复条目")
        return dict(pairs)

    document = json.loads(text, object_pairs_hook=unique)
    debt = {name: document[name] for name in RULES}
    for name, counts in debt.items():
        if not isinstance(counts, dict) or any(type(n) is not int or n < 1 for n in counts.values()):
            raise ValueError(f"{name} 必须是“路径: 正整数”")
    return debt


def dump_ledger(debt: Debt) -> str:
    document = {
        "schemaVersion": 1,
        "policy": "只减不增。directBackends 为仍直接创建后端的文件，looseErrors 为缺少错误码或行号的负例，数值是处数。"
                  "清理后运行 contract_rules.py --shrink；不得新增、改名或移动条目。",
        **{name: dict(sorted(debt[name].items())) for name in RULES},
    }
    return json.dumps(document, ensure_ascii=False, indent=2) + "\n"


def compare(current: Debt, ledger: Debt) -> list[str]:
    problems: list[str] = []
    for name, (rule, advice) in RULES.items():
        for key in sorted(current[name].keys() | ledger[name].keys()):
            now, registered = current[name].get(key, 0), ledger[name].get(key, 0)
            if now > registered:
                problems.append(f"[{rule}] {key}: {now} 处，存量上限 {registered}。{advice}")
            elif now < registered:
                problems.append(f"[DEBT-STALE] {rule} {key}: 登记 {registered} 处，实际 {now} 处（运行 contract_rules.py --shrink）")
    return problems


def _above(ledger: Debt, limit: Debt, origin: str) -> list[str]:
    return [
        f"[{RULES[name][0]}] 存量清单只减不增，{key} 登记 {count} 处，{origin}为 {limit[name].get(key, 0)} 处"
        for name in RULES for key, count in sorted(ledger[name].items()) if count > limit[name].get(key, 0)
    ]


def _ceiling(repo: Path, ledger: Debt, base: str, anchor: str) -> Debt:
    """清单条目在引入时的实际处数；提交中没有该文件时为 0。"""
    def source(commit: str, relative: str) -> str:
        # ls-tree 对不存在的路径返回空，从而与“无法读取对象”区分开。
        if not coverage_history._git(repo, "ls-tree", "-z", commit, "--", relative):
            return ""
        return coverage_history._git(repo, "cat-file", "blob", f"{commit}:{relative}").decode("utf-8", "replace")

    limit: Debt = {name: {} for name in RULES}
    for key in ledger["directBackends"]:
        inside = key.removeprefix(SUITE + "/")
        if direct_backend_sites(inside, source(anchor, key)):
            limit["directBackends"][key] = direct_backend_sites(inside, source(base, key))
    manifest = {f"{MANIFEST}#{i}" for i in loose_manifest_entries(json.loads(source(base, MANIFEST) or "{}"))}
    for key in ledger["looseErrors"]:
        limit["looseErrors"][key] = int(key in manifest) if "#" in key else loose_error_sites(source(base, key))
    return limit


def history_problems(repo: Path, ledger: Debt, base: str = BASE, anchor: str = coverage_history.ANCHOR) -> list[str]:
    git = coverage_history._git
    if git(repo, "rev-parse", "--is-shallow-repository").strip() != b"false":
        raise coverage_history.HistoryError("当前是浅克隆，历史不完整；CI 须设置 fetch-depth: 0")
    if Path(git(repo, "rev-parse", "--show-toplevel").decode().strip()).resolve() != repo.resolve():
        raise coverage_history.HistoryError(f"{repo} 不是 Git 工作树的根目录")
    for commit in (anchor, base):
        git(repo, "merge-base", "--is-ancestor", commit, "HEAD")

    problems = _above(ledger, _ceiling(repo, ledger, base, anchor), "引入时")
    commits = git(repo, "rev-list", "--ancestry-path", f"{base}..HEAD").decode().split()
    rows = git(repo, "cat-file", "--batch-check=%(objectname) %(objecttype)",
               data="".join(f"{commit}:{LEDGER}\n" for commit in commits).encode()).decode().splitlines()
    versions = {row.split()[0]: commit for commit, row in zip(commits, rows, strict=True) if row.endswith(" blob")}
    for oid, commit in versions.items():
        try:
            state = parse_ledger(git(repo, "cat-file", "blob", oid).decode("utf-8"))
        except (ValueError, KeyError, TypeError) as exc:
            raise coverage_history.HistoryError(f"历史提交 {commit[:9]} 的清单无法解析: {exc!r}") from exc
        problems += _above(ledger, state, f"历史提交 {commit[:9]} ")
    return problems


def check(repo: Path, base: str = BASE, anchor: str = coverage_history.ANCHOR) -> list[str]:
    try:
        ledger = parse_ledger((repo / LEDGER).read_text(encoding="utf-8"))
        current, problems = scan(repo)
        return problems + compare(current, ledger) + history_problems(repo, ledger, base, anchor)
    except (OSError, ValueError, KeyError, TypeError, AttributeError, coverage_history.HistoryError) as exc:
        return [f"[R-LAYOUT-10] 契约入口规则无法核对，按失败处理: {exc!r}"]


def shrink(repo: Path) -> list[str]:
    """把清单收缩到当前扫描结果；存在任何新增时不写入。"""
    ledger = parse_ledger((repo / LEDGER).read_text(encoding="utf-8"))
    current, problems = scan(repo)
    problems += [p for p in compare(current, ledger) if not p.startswith("[DEBT-STALE]")]
    if not problems and current != ledger:
        scenario_coverage.atomic_write(repo / LEDGER, dump_ledger(current))
    return problems


def main() -> int:
    parser = argparse.ArgumentParser(description="契约入口规则")
    parser.add_argument("--shrink", action="store_true", help="移除已清理的存量条目；存在新增违规时不写入")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    problems = (shrink(repo) if args.shrink else []) or check(repo)
    for problem in problems:
        print(f"- {problem}", file=sys.stderr)
    if not problems:
        ledger = parse_ledger((repo / LEDGER).read_text(encoding="utf-8"))
        print("契约入口规则通过：" + "，".join(
            f"{name} {len(counts)} 项 {sum(counts.values())} 处" for name, counts in ledger.items()))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
