#!/usr/bin/env python3
"""A8 的 IL 执行入口清单：从源码静态扫描全部入口，并与 TRX、执行证据和审计记录对账。

经 IlAdapter、OutOfProcessCliAdapter 的执行有逐次审计记录；其余入口（直接编译、持久化 DLL、真实命令行进程）
绕过审计，没有可比较的另一侧结果，只能逐个测试方法登记为未比较，永远不算通过。

  generate  扫描当前源码并写出 il_p5_entries.json；写出后须人工复核再入库
  check     重新扫描并与入库清单逐项比对，任何增减都失败

扫描按类型名识别入口：别名、typeof、using static 和目标类型 new() 都绕不开类型名。
纯反射字符串无法静态识别，因此清单另外要求 TRX 中的每个测试方法都能在源码中找到。
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path

sys.dont_write_bytecode = True
import contract_rules  # noqa: E402
import il_p5_common as common  # noqa: E402
from il_p5_common import EvidenceError  # noqa: E402

SCHEMA = "o8.il-p5.a8-entries/1"
MANIFEST = Path(__file__).resolve().with_name("il_p5_entries.json")
SUITE = "tests/Old8Lang.Tests.Conformance"
SCANNED = (SUITE, "tests/Old8Lang.Tests.Shared")
SITES = {
    # 不要求左括号：方法组 Func<…> f = Compiler.Compile 同样能执行，按入口登记。
    "direct_compile": r"\bCompiler\s*\.\s*@?Compile\b",
    "persisted_dll": r"\bPersistedIlCompiler\b",
    "roslyn_internal": r"\bRoslynIlCompiler\s*\.\s*(?!GenerateSource\b)@?\w+|\bRoslynIlCompiler\b(?!\s*\.)|\bCSharpTranspiler\b",
    "alias": r"\busing\s+(?:static|\w+\s*=)\s*[\w.:]*\b(?:\w*Compiler|MigratedHostInspection|TypedLoweringDifferential)\s*;",
    "reflection": r"\btypeof\s*\(\s*[\w.:]*\bCompiler\s*\)|\bnameof\s*\(\s*[\w.:]*\bCompiler\s*\.\s*Compile\s*\)",
    "process": r"\bProcessRunner\b|\bProcessStartInfo\b|\bProcess\s*\.\s*Start\b|\bnew\s+(?:[\w.]+\.)?Process\b|\b(?:Find)?AppAssembly(?:Path)?\b",
    "cli_contract": r"\.\s*VerifyAsync\b",
    "assembly_load": r"\bLoadFrom(?:AssemblyPath|AssemblyName|Stream)\b|\bAssembly\s*\.\s*Load\w*\b|\bAssemblyLoadContext\b",
    # 以下两类只生成或校验代码，不执行程序；登记数量以便发现变化，但不要求比较。
    "compile_only": r"\bRoslynIlCompiler\s*\.\s*GenerateSource\b|\bEcmaIlVerificationService\b",
    "compiler_api": r"\bCompiler\s*\.\s*(?!Compile\b|Compiler\b|Roslyn\b|Persistence\b|Verification\b|CompilationOptions\b|CompilerLogLevel\b)@?[A-Za-z_]\w*",
}
SITE_PATTERNS = {kind: re.compile(pattern) for kind, pattern in SITES.items()}
EXECUTING = set(SITES) - {"compile_only", "compiler_api"}
# 审计边界：执行必经适配器并留下逐次记录，调用图到此为止。
AUDITED = {"IlAdapter", "InProcessBackendAdapter", "OutOfProcessCliAdapter", "ConformanceRunner", "ConformanceHarness",
           "MigratedConformanceBridge"}
# 形如 MigratedConformanceBridge.Run( 的限定调用：接收者明确，方法名不可能指向测试类自己的同名成员。
AUDITED_CALL = re.compile(rf"\b({'|'.join(sorted(AUDITED))})\s*\.\s*(\w+)(?=\s*(?:<[\w\s.,<>?\[\]]*>\s*)?\()")
AUDITED_NAME = re.compile(rf"@?\b({'|'.join(sorted(AUDITED))})\b")
# 名称之后的这些词是模式或查询语法，说明名称本身是刚声明的变量，而不是类型。
NOT_A_DECLARATOR = {"when", "and", "or", "in", "is", "as", "switch", "with", "into", "on", "equals", "join", "from", "where", "select",
                    "let", "orderby", "group", "by"}


def _safe_use(text: str, match: re.Match) -> bool:
    """审计类型名是否出现在明确不会声明同名变量、别名或成员的位置。只列安全写法，其余（包括各种模式匹配）一律不安全。"""
    before, after = text[:match.start()].rstrip(), text[match.end():].lstrip()
    word = re.search(r"\w*$", before)[0]
    if match[0].startswith("@"):
        return False
    if after.startswith(".") and not after.startswith(".."):
        return True  # 作为接收者使用
    if word in {"class", "record", "struct", "interface"} or word == "new" and after.startswith("("):
        return True  # 类型声明、对象创建
    if word in {"public", "private", "internal", "protected"} and after.startswith("("):
        return True  # 构造函数
    if re.search(r"\btypeof\s*\($", before) and after.startswith(")"):
        return True
    if re.search(r"\bclass\s+\w+(?:\s*\([^()]*\))?\s*:$", before) and after.startswith("{"):
        return True  # 基类
    # 作为类型：后面是被声明的名称，前面必须是语句、形参或修饰符的边界，不能是另一个类型。
    declared = re.match(r"\??\s*(\w+)", after)
    return declared is not None and declared[1] not in NOT_A_DECLARATOR and (
        before[-1:] in {"", ";", "{", "}", "(", ",", "]"} or word in {"public", "private", "internal", "protected", "static", "readonly"})


# 只剩这些入口不由任何测试方法直接到达：它们属于审计边界，或只读取程序集标识而不执行程序。
INFRASTRUCTURE = {
    "BackendAdapters.cs#IlAdapter.RunBackend", "BackendAdapters.cs#OutOfProcessCliAdapter.Execute",
    "BackendAdapters.cs#OutOfProcessCliAdapter.LocateAppAssembly",
    "TypedLoweringDifferential.cs#TypedLoweringDifferential.CompilerAssembly",
    "TypedLoweringDifferential.cs#TypedLoweringDifferential.CompilerModule",
}
# 到达审计边界且可能选择 IL 的写法；只用解释器或 VM 的测试不在此列。
IL_WORDS = {"Il", "VerifyAllModes", "VerifyAllModesAgree", "VerifyAllModesByName", "AssertAllModesThrow", "RunModeByName",
            "Verify", "RunCase", "ConformanceRunner"}
# 直接写明 IL 且没有按模式分支的测试，每个数据行至少应有一条审计记录。
CERTAIN = re.compile(r"\bMigratedConformanceBridge\s*\.\s*(?:Il|VerifyAllModes|VerifyAllModesAgree|AssertAllModesThrow)\s*[(<]")
BRANCHING = re.compile(r"\b(?:switch|if|case)\b|\?(?!\.|\?)|\bExecutionMode\b|\bSkip")
TYPE = re.compile(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(@?\w+)")
METHOD = re.compile(r"(@?\w+)\s*(?:<[^<>()]*(?:<[^<>()]*>[^<>()]*)*>)?\s*\(")
PROPERTY = re.compile(r"(@?\w+)\s*$")
MODIFIERS = {"public", "private", "internal", "protected", "static", "async", "override", "virtual", "abstract", "sealed",
             "extern", "unsafe", "partial", "new", "readonly", "required", "where"}
TEST = re.compile(r"\b(?:Fact|Theory)(?:Attribute)?\b")
NAMESPACE = re.compile(r"\bnamespace\s+([\w.]+)\s*([;{])")
NON_DEFAULT = re.compile(r'"Category"\s*,\s*"(?:EnvironmentRequired|Performance|Nightly)"')
CLI_CASE = re.compile(r'(?:\bnew|\bPublish(?:Rejected)?)\s*\(\s*"((?:API-CLI|SYN-[A-Z]+)-\d+-\w+)"')
# 命令行步骤中可能执行 IL 的写法；-c 只在作为执行模式时计入，不含 sign 的证书参数。
CLI_IL = re.compile(r'"-il"|"-c"(?=\s*(?:\)|,\s*"[^"]*\.old8"))|"build-dll"|"--mode"\s*,\s*"(?:il|IL|c|C|-il)"|"run"\s*,\s*"(?!--mode")|\bAssembly\s*=')


@dataclass
class Member:
    file: str
    type: str
    name: str
    text: str = ""
    raw: str = ""
    is_test: bool = False
    sites: Counter = field(default_factory=Counter)

    @property
    def key(self) -> str:
        return f"{self.file}#{self.type.rsplit('.', 1)[-1]}.{self.name}"


def _skip(text: str, i: int) -> int:
    """text[i] 是左括号；返回配对右括号之后的位置。"""
    pairs, stack = {"(": ")", "[": "]", "{": "}"}, []
    while i < len(text):
        if text[i] in pairs:
            stack.append(pairs[text[i]])
        elif stack and text[i] == stack[-1]:
            stack.pop()
            if not stack:
                return i + 1
        i += 1
    raise EvidenceError("源码括号不配对，无法扫描")


def _mask(source: str) -> str:
    """contract_rules 的掩码会原样留下插值孔前的转义花括号，这里按孔的闭括号数量去掉多余的开括号。"""
    text = list(contract_rules.mask_csharp(source))
    for run in reversed(list(re.finditer(r"\{{2,}", "".join(text)))):
        depth, i = 0, run.end()
        while i < len(text) and (depth or text[i] != "}"):
            depth += {"{": 1, "}": -1}.get(text[i], 0)
            i += 1
        closing = 0
        while closing < run.end() - run.start() and text[i + closing:i + closing + 1] == ["}"]:
            closing += 1
        for k in range(run.start(), run.end() - closing):
            text[k] = "§"
    # #region 等预处理行会挡在特性前面；条件编译的两个分支都保留，宁多勿漏。
    return re.sub(r"^[ \t]*#[^\n]*", lambda m: " " * len(m[0]), "".join(text), flags=re.M)


def _name(header: str) -> str | None:
    """成员名；返回元组的方法在名称之前就有括号，须跳过修饰符后的那一组。"""
    for match in METHOD.finditer(header):
        if match[1] not in MODIFIERS:
            return match[1]
    match = PROPERTY.search(header.rstrip())
    return match[1] if match else None


def _attributes(header: str) -> tuple[str, str]:
    """拆出声明前的特性列表。"""
    start = len(header) - len(header.lstrip())
    while header[start:start + 1] == "[":
        start = _skip(header, start)
        start += len(header[start:]) - len(header[start:].lstrip())
    return header[:start], header[start:]


def members(relative: str, source: str) -> tuple[list[Member], dict[str, list[str]]]:
    """返回成员与各类型的基类型名。成员文本包含特性，MemberData 引用因此也算调用关系。"""
    masked = _mask(source)
    result: list[Member] = []
    bases: dict[str, list[str]] = {}
    match = NAMESPACE.search(masked)
    namespace = match[1] if match else ""

    def add(owner: str, name: str, start: int, end: int, attributes: str) -> Member:
        member = Member(relative, owner, name.lstrip("@"), masked[start:end], source[start:end], bool(TEST.search(attributes)))
        result.append(member)
        return member

    def scope(i: int, owner: str | None) -> int:
        start, previous = i, None
        while i < len(masked):
            ch = masked[i]
            if ch in "([":
                i = _skip(masked, i)
            elif ch == "}":
                return i + 1
            elif ch == ";" or masked.startswith("=>", i) or (ch == "=" and masked[i:i + 2] != "=="):
                end = i
                while masked[end] != ";":
                    end = _skip(masked, end) if masked[end] in "([{" else end + 1
                attributes, header = _attributes(masked[start:i])
                end += 1
                if owner is None:
                    # 顶层只有 using、namespace 与无主体类型；别名在这里登记为入口。
                    if TYPE.search(header):
                        add(declare(header, owner), TYPE.search(header)[1], start, end, "")
                    elif header.strip() and not NAMESPACE.match(header.strip()):
                        add(namespace + ".<file>", "<file>", start, end, "")
                elif not header.strip() and previous is not None:
                    previous.text += masked[start:end]
                    previous.raw += source[start:end]
                    previous.sites = Counter()
                elif TYPE.search(header) and ch == ";":
                    add(declare(header, owner), TYPE.search(header)[1], start, end, "")
                elif found := _name(header):
                    previous = add(owner, found, start, end, attributes)
                i = start = end
            elif ch == "{":
                attributes, header = _attributes(masked[start:i])
                if NAMESPACE.search(masked[start:i + 1]):
                    i = start = scope(i + 1, None)
                elif declared := TYPE.search(header):
                    name = declare(header, owner)
                    # 类型头按构造函数登记，主构造函数与基类实参也在扫描范围内。
                    add(name, declared[1], start, i, "")
                    if re.search(r"\benum\b", header[:declared.end()]):
                        i = start = _skip(masked, i)
                    else:
                        i = start = scope(i + 1, name)
                else:
                    end = _skip(masked, i)
                    found = _name(header)
                    if owner is None or not found:
                        raise EvidenceError(f"{relative}: 无法识别的声明: {header.strip()[:80]!r}")
                    previous = add(owner, found, start, end, attributes)
                    i = start = end
            else:
                i += 1
        return i

    def declare(header: str, owner: str | None) -> str:
        found = TYPE.search(header)
        name = f"{owner}+{found[1]}" if owner else f"{namespace}.{found[1]}"
        tail = re.sub(r"\([^()]*(?:\([^()]*\)[^()]*)*\)", "", header[found.end():]).split(" where ")[0]
        bases.setdefault(name, []).extend(re.findall(r"\w+", tail.split(":", 1)[1]) if ":" in tail else [])
        return name

    scope(0, None)
    for member in result:
        for kind, pattern in SITE_PATTERNS.items():
            if count := len(pattern.findall(member.text)):
                member.sites[kind] = count
    total = {kind: len(pattern.findall(masked)) for kind, pattern in SITE_PATTERNS.items()}
    found_total = {kind: sum(m.sites[kind] for m in result) for kind in SITE_PATTERNS}
    if missing := {k: (total[k], found_total[k]) for k in total if total[k] != found_total[k]}:
        raise EvidenceError(f"{relative}: 有入口不在任何成员中: {missing}")
    return result, bases


class Scan:
    """整个契约测试项目的入口、调用关系与测试方法。"""

    def __init__(self, sources: dict[str, str]):
        self.members: list[Member] = []
        self.bases: dict[str, list[str]] = defaultdict(list)
        self.sources = sources
        for relative, source in sorted(sources.items()):
            found, bases = members(relative, source)
            self.members += found
            for name, items in bases.items():
                self.bases[name] += items
        self.by_type: dict[str, dict[str, list[Member]]] = defaultdict(lambda: defaultdict(list))
        for member in self.members:
            self.by_type[member.type][member.name].append(member)
        self.simple: dict[str, set[str]] = defaultdict(set)
        for name in {*self.by_type, *self.bases}:
            self.simple[re.split(r"[.+]", name)[-1]].add(name)
        shadowed = {match[1] for text in map(_mask, sources.values()) for match in AUDITED_NAME.finditer(text)
                    if not _safe_use(text, match)}
        self.certain = {name for name in AUDITED - shadowed
                        if len(self.simple.get(name, ())) <= 1 and not any(name in names for type_name, names in self.by_type.items()
                                                                          if re.split(r"[.+]", type_name)[-1] != name)}
        self.words = {id(m): set(re.findall(r"\w+", m.text)) for m in self.members}
        # 调用关系使用的词：只去掉确定指向审计边界的方法名，接收者、实参和其他同名调用都保留。
        self.edges = {id(m): set(re.findall(r"\w+", self._without_audited_calls(m.text))) for m in self.members}

    def _without_audited_calls(self, text: str) -> str:
        """遮去 ``审计类型.方法(`` 中的方法名。命名空间限定、成员访问和 @ 标识符的接收者不确定，保守保留。"""
        def blank(match: re.Match) -> str:
            before = match.start() - 1
            while before >= 0 and text[before].isspace():
                before -= 1
            if match[1] not in self.certain or (before >= 0 and text[before] in ".:@"):
                return match[0]
            return match[0][:match.start(2) - match.start()] + " " * len(match[2])
        return AUDITED_CALL.sub(blank, text)

    @classmethod
    def load(cls, root: Path) -> "Scan":
        names = common.git(root, "ls-files", "-z", "--", *(f"{base}/*.cs" for base in SCANNED)).decode().split("\0")
        return cls({name: (root / name).read_text(encoding="utf-8-sig") for name in names if name})

    def family(self, name: str) -> set[str]:
        """同一类型的外层、内层与基类型；测试类经常调用它们的非限定成员。"""
        result, queue = set(), [name]
        while queue:
            current = queue.pop()
            if current in result:
                continue
            result.add(current)
            if "+" in current:
                queue.append(current.rsplit("+", 1)[0])
            queue += [t for t in self.bases if t.startswith(current + "+")]
            queue += [t for base in self.bases.get(current, []) for t in self.simple.get(base, ())]
        return result

    def closure(self, test: Member) -> list[Member]:
        """从测试方法可达的全部成员，到审计边界为止。宁多勿漏：按名称匹配，不解析重载。"""
        constructor = re.split(r"[.+]", test.type)[-1]
        seen: dict[int, Member] = {}
        queue = [test, *self.by_type[test.type].get(constructor, [])]
        while queue:
            member = queue.pop()
            if id(member) in seen:
                continue
            seen[id(member)] = member
            words = self.edges[id(member)]
            reachable = self.family(member.type) | {
                t for word in words & self.simple.keys() - AUDITED for t in self.simple[word]}
            for name in reachable:
                if re.split(r"[.+]", name)[-1] not in AUDITED and name in self.by_type:
                    queue += [m for word in words & self.by_type[name].keys() for m in self.by_type[name][word]]
        return list(seen.values())

    def tests(self) -> dict[str, list[Member]]:
        result: dict[str, list[Member]] = defaultdict(list)
        for member in self.members:
            if member.is_test:
                result[f"{member.type}.{member.name}"].append(member)
        return result


def cli_cases(sources: dict[str, str]) -> dict[str, dict]:
    """命令行契约按用例区分是否可能执行 IL；同一编号出现两次即失败。"""
    cases: dict[str, dict] = {}
    for relative, source in sorted(sources.items()):
        starts = list(CLI_CASE.finditer(source)) if "IReadOnlyList<CliContract> Cases" in source else []
        for current, following in zip(starts, [m.start() for m in starts[1:]] + [len(source)]):
            if current[1] in cases:
                raise EvidenceError(f"命令行用例重复: {current[1]}")
            segment = source[current.start():following].split("\n    ];", 1)[0]
            cases[current[1]] = {"file": relative, "il": bool(CLI_IL.search(segment))}
    return cases


def generate(scan: Scan, expected: dict) -> dict:
    counts = expected["testMethods"]["Conformance"]
    tests, audited, boundary, reached = {}, {}, [], set()
    for name, items in sorted(scan.tests().items()):
        closure = [member for item in items for member in scan.closure(item)]
        reached |= {member.key for member in closure if member.sites}
        if kinds := sorted({kind for member in closure for kind in member.sites} & EXECUTING):
            tests[name] = {"kinds": kinds, "rows": counts.get(name, 0)}
        words = set().union(*(scan.words[id(member)] for member in closure))
        if words & AUDITED and words & IL_WORDS and name in counts:
            boundary.append(name)
            text = "\n".join(item.text for item in items)
            if CERTAIN.search(text) and not BRANCHING.search(text):
                audited[name] = counts[name]
    sites: dict[str, Counter] = defaultdict(Counter)
    for member in scan.members:
        if member.sites:
            sites[member.key].update(member.sites)
    cases = cli_cases(scan.sources)
    return {
        "schema": SCHEMA, "baseCommit": expected["gitHead"], "artifactSha256": expected["artifactSha256"],
        "sites": {key: dict(sorted(value.items())) for key, value in sorted(sites.items())},
        "unreached": sorted(key for key, value in sites.items() if set(value) & EXECUTING and key not in reached),
        "directTests": tests, "auditedTests": audited, "boundaryTests": boundary,
        "boundary": {"count": len(boundary), "sha256": common.sha256_bytes("\n".join(boundary).encode())},
        "cli": {"sourceSha256": {name: common.sha256_bytes(scan.sources[name].encode())
                                 for name in sorted({case["file"] for case in cases.values()})},
                "cases": dict(sorted(cases.items()))}}


def dump(manifest: dict) -> str:
    """每个入口一行，便于复核差异；经审计边界的测试只保存数量与摘要。"""
    def section(value: object) -> str:
        if not isinstance(value, dict) or not value:
            return json.dumps(value, ensure_ascii=False)
        nested = [f"    {json.dumps(key)}: {json.dumps(item, ensure_ascii=False)}" for key, item in value.items()]
        return "{\n" + ",\n".join(nested) + "\n  }"
    flat = {key: value for key, value in manifest.items() if key not in {"boundaryTests", "cli"}}
    flat |= {"cliSources": manifest["cli"]["sourceSha256"], "cliCases": manifest["cli"]["cases"]}
    return "{\n" + ",\n".join(f"  {json.dumps(key)}: {section(value)}" for key, value in flat.items()) + "\n}\n"


def load_manifest(path: Path = MANIFEST) -> dict:
    value = common.load_json(path)
    try:
        return value | {"cli": {"sourceSha256": value.pop("cliSources"), "cases": value.pop("cliCases")}}
    except KeyError as exc:
        raise EvidenceError("入口清单缺少命令行部分") from exc


def differences(current: dict, manifest: dict) -> list[str]:
    """源码与入库清单的逐项差异；未登记的入口、消失的入口和数量变化都拒绝。"""
    problems = [f"入口清单 {key} 不符" for key in ("schema", "baseCommit", "artifactSha256") if current[key] != manifest.get(key)]
    for section in ("sites", "directTests", "auditedTests"):
        actual, listed = current[section], manifest.get(section) or {}
        problems += [f"未登记的 IL 入口（{section}）: {key}" for key in sorted(actual.keys() - listed.keys())]
        problems += [f"清单中的入口已不存在（{section}）: {key}" for key in sorted(listed.keys() - actual.keys())]
        problems += [f"入口数量或类别变化（{section}）: {key} {listed[key]} -> {actual[key]}"
                     for key in sorted(actual.keys() & listed.keys()) if actual[key] != listed[key]]
    for section in ("unreached", "boundary", "cli"):
        if current[section] != manifest.get(section):
            problems.append(f"入口清单 {section} 与源码不一致")
    problems += [f"入口无法对应到任何测试方法: {key}" for key in current["unreached"]
                 if key.rsplit("/", 1)[-1] not in INFRASTRUCTURE]
    return problems


def reconcile(current: dict, manifest: dict, known_tests: set[str], counts: dict[str, int], records: list[dict],
              evidence: list[dict], inventory: dict) -> dict:
    """把清单与一次真实运行对账。纯函数；没有比较结果的入口一律列为未决，不会变成通过。"""
    rejected, pending = differences(current, manifest), defaultdict(list)
    rejected += [f"TRX 中的测试方法不在源码中: {name}" for name in sorted(counts.keys() - known_tests)]
    not_in_profile = []
    for name, entry in manifest["directTests"].items():
        if counts.get(name, 0) != entry["rows"]:
            rejected.append(f"直接入口的测试数量不符: {name} 登记 {entry['rows']}，实际 {counts.get(name, 0)}")
        if entry["rows"]:
            pending["direct_entry"].append(f"{name}|{','.join(entry['kinds'])}|{entry['rows']}")
        else:
            not_in_profile.append(name)

    attributed = Counter(record.get("testMethod") for record in records)
    unattributed = attributed.pop(None, 0)
    if unattributed:
        pending["unattributed"].append(f"{unattributed} 条审计记录没有测试方法")
    rejected += [f"审计记录的测试方法不在本轮 TRX 中: {name}" for name in sorted(attributed.keys() - counts.keys())]
    for name, rows in manifest["auditedTests"].items():
        if counts.get(name, 0) < rows:
            rejected.append(f"审计用例的测试数量减少: {name} {rows} -> {counts.get(name, 0)}")
        if attributed[name] < counts.get(name, 0):
            message = f"{name}: 测试 {counts[name]}，审计记录 {attributed[name]}"
            # 有未归属记录时无法断定缺失，但同样不能算作已比较。
            (pending["record_shortfall"] if unattributed else rejected).append(f"审计记录少于测试数据行: {message}")
    pending["unobserved_entry"] += [name for name in current["boundaryTests"]
                                    if name not in manifest["auditedTests"] and counts.get(name) and not attributed[name]]

    cases = manifest["cli"]["cases"]
    rows = [row for row in evidence if row.get("mode") == "Cli"]
    executed = Counter(row.get("caseId") for row in rows)
    planned = {case["caseId"]: case["assertionIdsByMode"]["Cli"] for case in inventory["cases"] if case["modes"] == ["Cli"]}
    rejected += [f"未登记的命令行契约: {case}" for case in sorted((executed.keys() | planned.keys()) - cases.keys())]
    rejected += [f"命令行契约执行 {executed[case]} 次，应为 1 次: {case}" for case in cases if executed[case] != 1]
    for row in rows:
        if [item.get("assertionId") for item in row.get("assertions") or []] != planned.get(row.get("caseId")):
            rejected.append(f"命令行契约的步骤与计划不符: {row.get('caseId')}")
    pending["cli_contract"] += [case for case, entry in cases.items() if entry["il"]]
    return {"rejected": rejected, "pending": {key: sorted(items) for key, items in sorted(pending.items()) if items},
            "statistics": {"directTests": len(manifest["directTests"]), "directRows": sum(e["rows"] for e in manifest["directTests"].values()),
                           "sites": len(manifest["sites"]), "notInDefaultProfile": not_in_profile, "unattributedRecords": unattributed,
                           "attributedTests": len(attributed)}}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("action", choices=["generate", "check"])
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--expected", type=Path, required=True)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    args = parser.parse_args()
    try:
        current = generate(Scan.load(args.root), common.load_expected(args.expected))
        if args.action == "generate":
            args.manifest.write_text(dump(current), encoding="utf-8")
            problems = differences(current, load_manifest(args.manifest))
        else:
            problems = differences(current, load_manifest(args.manifest))
    except (EvidenceError, OSError, KeyError) as exc:
        print(f"输入不可用: {type(exc).__name__}: {exc}", file=sys.stderr)
        return 2
    print(json.dumps({"sites": len(current["sites"]), "directTests": len(current["directTests"]),
                      "directRows": sum(e["rows"] for e in current["directTests"].values()),
                      "auditedTests": len(current["auditedTests"]), "boundaryTests": len(current["boundaryTests"]),
                      "cliCases": len(current["cli"]["cases"]), "problems": problems}, ensure_ascii=False, indent=2))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
