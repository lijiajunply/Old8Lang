#!/usr/bin/env python3
"""核对某个 C# 类在一份源码快照中确实没有指定成员，供 coverage_history.py 的 never_existed 使用。

不做完整的 C# 解析。只接受能够确定的简单写法，其余一律返回问题：

  类        全仓唯一声明、非 partial、非泛型、无特性标注的顶层 public class
  成员      类体（代码与字符串）中完全不出现该名称，不区分大小写；基类与接口逐级同样核对
  注册      只经模块描述的 NormalClass(typeof(类)) 导出一次；除该类与基类自身的声明外，
            任何文件（含实现文件）的代码和字符串都不再出现这些类名

快照为“相对路径 → 文本”，只含产品源码。
"""
from __future__ import annotations

import functools
import re

# 任何类都从 object 继承这些成员，因此它们不可能“不存在”。
OBJECT_MEMBERS = frozenset({
    "equals", "finalize", "gethashcode", "gettype", "memberwiseclone", "referenceequals", "tostring"})
DYNAMIC = re.compile(
    r"\b(?:dynamic|DynamicObject|ExpandoObject|IDynamicMetaObjectProvider|GetMetaObject|Try(?:Get|Set|Invoke)Member)\b"
    r"|\bthis\s*\[\s*(?:string|object)\b", re.I)
TYPE_KEYWORDS = r"(?:class|struct|record|interface|enum|union|delegate)"
STRING_START = re.compile(r'(?P<prefix>\$*@?\$*)(?P<quotes>"+)')
CHAR = re.compile(r"'(?:\\.[^'\n]*|[^'\\\n])'")
DIRECTIVE = re.compile(r"^[ \t]*#[ \t]*(\w*)[^\n]*$", re.M)
HARMLESS_DIRECTIVES = {"region", "endregion", "nullable", "pragma"}


class Unresolved(ValueError):
    """源码写法超出可确定的范围。"""


# ---------------------------------------------------------------- 词法


@functools.lru_cache(maxsize=512)
def lex(text: str) -> tuple[str, tuple[str, ...]]:
    """去掉注释，把字符串替换为 "序号"；插值中的表达式按代码保留。"""
    out: list[str] = []
    strings: list[str] = []
    end = _lex(text.lstrip("\ufeff"), 0, 0, out, strings)
    code = "".join(out)
    assert end is not None
    if "\\" in code:
        raise Unresolved("标识符含转义字符")
    for match in DIRECTIVE.finditer(code):
        if match[1] not in HARMLESS_DIRECTIVES:
            raise Unresolved(f"含条件编译指令 #{match[1]}")
    return DIRECTIVE.sub("", code), tuple(strings)


def _lex(text: str, i: int, closing: int, out: list[str], strings: list[str]) -> int:
    """closing 大于 0 时解析插值表达式，遇到同等数量的右花括号结束。"""
    depth = 0
    line_start = closing == 0
    while i < len(text):
        c = text[i]
        if line_start and c == "#":
            # 指令行（如 #region 说明）可含任意文字，整行原样保留，由 lex 判断。
            stop = text.find("\n", i)
            stop = len(text) if stop < 0 else stop
            out.append(text[i:stop].replace("\\", " "))
            i = stop
        elif text.startswith("//", i):
            stop = text.find("\n", i)
            i = len(text) if stop < 0 else stop
        elif text.startswith("/*", i):
            stop = text.find("*/", i + 2)
            if stop < 0:
                raise Unresolved("注释没有结束")
            out.append(" ")
            i = stop + 2
        elif c in "\"$@" and (match := STRING_START.match(text, i)):
            i = _string(text, match, out, strings)
        elif c == "'":
            if not (match := CHAR.match(text, i)):
                raise Unresolved("字符字面量无法解析")
            out.append(" ' ")
            i = match.end()
        elif closing and depth == 0 and c == "}":
            if not text.startswith("}" * closing, i):
                raise Unresolved("插值表达式无法解析")
            return i + closing
        else:
            depth += (c == "{") - (c == "}")
            if depth < 0:
                raise Unresolved("花括号不配对")
            out.append(c)
            i += 1
        line_start = closing == 0 and (c == "\n" or (line_start and c in " \t\r"))
    if closing or depth:
        raise Unresolved("花括号不配对")
    return i


def _string(text: str, match: re.Match, out: list[str], strings: list[str]) -> int:
    prefix, quotes = match["prefix"], len(match["quotes"])
    verbatim, dollars = "@" in prefix, prefix.count("$")
    raw = quotes >= 3 and not verbatim
    index = len(strings)
    strings.append("")
    out.append(f'"{index}"')
    if quotes == 2 and not verbatim:
        return match.end()
    size = quotes if raw else 1
    i = match.start("quotes") + size
    content: list[str] = []
    while i < len(text):
        c = text[i]
        if c == '"':
            if raw:
                run = len(re.compile('"+').match(text, i)[0])
                if run >= size:
                    strings[index] = "".join(content)
                    return i + run
                content.append('"' * run)
                i += run
            elif verbatim and text.startswith('""', i):
                content.append('"')
                i += 2
            else:
                strings[index] = "".join(content)
                return i + 1
        elif c == "\\" and not raw and not verbatim:
            # 转义后的文字可能拼出别的名称，不去猜测。
            if text[i + 1:i + 2] in ("u", "U", "x"):
                raise Unresolved("字符串含字符编码转义")
            content.append(" ")
            i += 2
        elif c == "\n" and not raw and not verbatim:
            raise Unresolved("字符串没有结束")
        elif c == "{" and dollars:
            run = len(re.compile(r"\{+").match(text, i)[0])
            need = dollars if raw else 1
            if not raw and run % 2 == 0 or raw and run < need:
                content.append("{" * run)
                i += run
            else:
                out.append(" ")
                i = _lex(text, i + run, need, out, strings)
                out.append(" ")
                content.append(" ")
        else:
            content.append(c)
            i += 1
    raise Unresolved("字符串没有结束")


# ---------------------------------------------------------------- 类与成员


def _word(name: str, flags: int = 0) -> re.Pattern:
    return re.compile(rf"\b{re.escape(name)}\b", flags)


def _declaration(snapshot: dict[str, str], name: str) -> tuple[str, str, tuple[str, ...], re.Match]:
    """返回唯一声明所在的文件、代码、字符串与匹配。"""
    pattern = re.compile(rf"\b{TYPE_KEYWORDS}\s+(?:(?:class|struct)\s+)?@?{re.escape(name)}\b")
    found = []
    for path, text in snapshot.items():
        if path.endswith(".cs") and name in text:
            code, strings = _lexed(path, text)
            found += [(path, code, strings, match) for match in pattern.finditer(code)]
    if len(found) != 1:
        raise Unresolved(f"类型 {name} " + ("没有声明" if not found else f"有 {len(found)} 处声明"))
    return found[0]


def _lexed(path: str, text: str) -> tuple[str, tuple[str, ...]]:
    try:
        return lex(text)
    except Unresolved as exc:
        raise Unresolved(f"{path} 无法解析：{exc}") from exc


def _class_parts(snapshot: dict[str, str], name: str, exported: bool) -> tuple[str, list[str], str, tuple[int, int]]:
    """返回声明文件、基类列表、类体（含其中的字符串）与整个声明在代码中的范围。"""
    path, code, strings, match = _declaration(snapshot, name)
    keyword = match[0].split()[0]
    if keyword != "class" and (exported or keyword != "interface"):
        raise Unresolved(f"{name} 不是 class")
    start = max(code.rfind(c, 0, match.start()) for c in ";{}") + 1
    modifiers = code[start:match.start()].split()
    allowed = {"public", "sealed"} if exported else {"public", "internal", "sealed", "abstract"}
    if not set(modifiers) <= allowed or exported and "public" not in modifiers:
        raise Unresolved(f"{name} 的声明含无法核对的修饰或特性：{' '.join(modifiers) or '无 public'}")
    enclosing: list[int] = []
    for position, c in enumerate(code[:match.start()]):
        if c == "{":
            enclosing.append(position)
        elif c == "}":
            enclosing.pop()
    if any(not re.search(r"\bnamespace\s+[\w.]+\s*$", code[:position]) for position in enclosing):
        raise Unresolved(f"{name} 不是顶层类型")
    header = re.compile(r"\s*(?::\s*([\w.\s,]+?))?\s*\{").match(code, match.end())
    if header is None:
        raise Unresolved(f"{name} 的声明不是简单形式")
    depth = 1
    end = header.end()
    while depth:
        depth += (code[end] == "{") - (code[end] == "}")
        end += 1
    body = code[header.end():end - 1]
    body = re.sub(r'"(\d+)"', lambda m: f' {strings[int(m[1])]} ', body)
    return path, [b.strip() for b in header[1].split(",")] if header[1] else [], body, (start, end)


def _member_problem(snapshot: dict[str, str], name: str, member: str, project: str | None,
                    seen: dict[str, tuple[str, int, int]]) -> str | None:
    """seen 收集该类与各级基类的声明位置。"""
    if name in seen:
        raise Unresolved(f"{name} 的继承关系成环")
    path, bases, body, span = _class_parts(snapshot, name, project is None)
    seen[name] = (path, *span)
    owner = path.rsplit("/", 1)[0]
    if project is not None and owner != project and not owner.startswith(project + "/"):
        raise Unresolved(f"基类 {name} 不在 {project} 中")
    if _word(member, re.I).search(body):
        return f"{path} 的 {name} 中出现 {member}"
    if DYNAMIC.search(body):
        raise Unresolved(f"{name} 可能动态提供成员")
    for base in bases:
        if base in ("object", "System.Object"):
            continue
        if not re.fullmatch(r"[^\W\d]\w*", base):
            raise Unresolved(f"{name} 的基类 {base} 无法核对")
        if problem := _member_problem(snapshot, base, member, project or owner, seen):
            return problem
    return None


def _registration_problem(
    snapshot: dict[str, str], name: str, module: str, declarations: dict[str, tuple[str, int, int]],
) -> str | None:
    """该类只能经模块描述原样导出。

    去掉该类与基类自身的声明后，其他位置再出现类名（引用、别名、扩展、文字形式的注册）都可能额外提供成员，
    不区分用途，也不论是否在实现文件中，一律拒绝。
    """
    export = r"StandardLibraryTypeExport\s*\.\s*NormalClass\s*\(\s*typeof\s*\(\s*\w+\s*\)\s*\)"
    descriptor = re.compile(
        rf'\bnew\s+StandardLibraryModuleDescriptor\s*\(\s*"(\d+)"\s*,\s*"\d+"\s*,\s*\[\s*({export}(?:\s*,\s*{export})*)\s*,?\s*\]\s*\)')
    word = _word(name)
    names = re.compile(rf"\b(?:{'|'.join(map(re.escape, declarations))})\b")
    registered = 0
    named = 0
    for path, text in snapshot.items():
        if not path.endswith(".cs"):
            # 不解析语言侧源码：同一文件既有 extension 又有类名即拒绝，不受换行和注释影响。
            if re.search(r"\bextension\b", text, re.I) and names.search(text):
                return f"{path} 可能为 {name} 声明了扩展"
            continue
        describes = "StandardLibraryModuleDescriptor" in text
        if not describes and not any(owner in text for owner in declarations):
            continue
        code, strings = _lexed(path, text)
        for owner, start, end in declarations.values():
            if owner == path:
                code = code[:start] + " " * (end - start) + code[end:]
        if describes:
            named += strings.count(module)
            for match in descriptor.finditer(code):
                if strings[int(match[1])] == module:
                    registered += len(word.findall(match[2]))
                    code = code[:match.start(2)] + word.sub("_" * len(name), match[2]) + code[match.end(2):]
        if found := names.search(re.sub(r'"(\d+)"', lambda m: f" {strings[int(m[1])]} ", code)):
            return f"{path} 另有对 {found[0]} 的引用，无法排除额外注册"
    if registered != 1 or named != 1:
        return f"{name} 没有按模块 {module} 的固定形式唯一注册，无法核对"
    return None


def member_problem(snapshot: dict[str, str], impl_file: str, name: str, module: str, member: str) -> str | None:
    """类存在且确实没有该成员时返回 None；其余情况返回原因。"""
    if member.lower() in OBJECT_MEMBERS:
        return f"{member} 继承自 object"
    try:
        path = _declaration(snapshot, name)[0]
        if path != impl_file:
            return f"{name} 声明在 {path}，不在登记的 {impl_file}"
        declarations: dict[str, tuple[str, int, int]] = {}
        return (_member_problem(snapshot, name, member, None, declarations)
                or _registration_problem(snapshot, name, module, declarations))
    except Unresolved as exc:
        return str(exc)
