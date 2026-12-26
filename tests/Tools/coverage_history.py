#!/usr/bin/env python3
"""覆盖登记的历史不变量：用 Git 历史约束当前可编辑的清单、缺口基线与维度台账。

单看工作树无法区分“合法变更”与“同时改几个文件互相自证”，因此以不可变的 Git 对象为准：

  锚点    ANCHOR 提交，P1 首次引入基线与台账时的状态，固定 893 项缺口
  历史    锚点之后、HEAD 之前（含）每个包含锚点的提交，自然涵盖 PR 的目标分支与合并基点

当前文件与其中每个状态相比都必须满足：

  缺口基线  只减不增
  registered  只增不减
  retired   已有记录不得修改或删除；新记录须属于可核验的类别
  豁免      只减不增；理由可以改写，但须通过文字检查

历史不可用时一律失败，不回退为“只看当前文件”：不是 Git 仓库、浅克隆、锚点缺失、
HEAD 不包含锚点、历史状态缺文件或无法解析。

本模块约束的是数据文件。同一次改动若连本脚本、ANCHOR 或 CI 配置一起改掉，
脚本自身无法发现，只能靠代码评审。
"""
from __future__ import annotations

import functools
import itertools
import json
import os
import re
import subprocess
import sys
from collections.abc import Callable
from dataclasses import dataclass, field
from pathlib import Path

import member_history
import scenario_coverage

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

ANCHOR = "29e9e0143ba6830579b5a13c3603f2e84ca23be6"
ANCHOR_GAPS = 893

FILES = {
    "gaps": "tests/Catalog/coverage-gaps.json",
    "ledger": "tests/Catalog/scenario-dimensions.json",
    "syntax": "tests/Catalog/syntax-catalog.json",
    "api": "tests/Catalog/api-catalog.json",
}
SOURCE_EXCLUDES = {"bin", "obj", "tests", "archive", "changes", "node_modules", "TestResults"}
REGULAR_MODES = frozenset({"100644", "100755"})
SHA_RE = re.compile(r"[0-9a-f]{40}")


class HistoryError(Exception):
    """历史不可用；调用方必须按失败处理。"""


@dataclass(frozen=True)
class State:
    commit: str
    gaps: frozenset[str]
    registered: frozenset[str]
    retired: dict
    exemptions: dict[str, str]
    entries: dict[str, dict] = field(repr=False)


# ---------------------------------------------------------------- 读取历史


def _git(repo: Path, *args: str, data: bytes | None = None) -> bytes:
    # 忽略外部 GIT_* 变量与 replace 引用，避免读到替换过的对象。
    env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
    try:
        result = subprocess.run(
            ["git", "--no-replace-objects", "--literal-pathspecs", "-C", str(repo), *args],
            input=data, capture_output=True, env=env, timeout=120)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise HistoryError(f"无法运行 git: {exc}") from exc
    if result.returncode != 0:
        raise HistoryError(f"git {args[0]} 失败: {result.stderr.decode('utf-8', 'replace').strip()[:200]}")
    return result.stdout


def _text(repo: Path, *args: str) -> str:
    return _git(repo, *args).decode("utf-8", "replace").strip()


def exemptions_of(*catalogs: dict) -> dict[str, str]:
    return {
        f"{entry['id']}:{dimension}": reason
        for catalog in catalogs
        for entry in catalog.get("entries", [])
        for dimension, reason in (entry.get("excludedDimensions") or {}).items()
    }


def _validate_relative_path(relative: str) -> str:
    if not isinstance(relative, str) or not relative:
        raise HistoryError(f"路径无效: {relative!r}")
    if "\x00" in relative or "\n" in relative or "\r" in relative or "\\" in relative:
        raise HistoryError(f"路径不安全: {relative!r}")
    if relative.startswith("/") or relative.endswith("/"):
        raise HistoryError(f"路径不安全: {relative!r}")
    if any(part in ("", ".", "..") for part in relative.split("/")):
        raise HistoryError(f"路径不安全: {relative!r}")
    return relative


def _ls_tree_paths(repo: Path, commit: str, paths: tuple[str, ...]) -> dict[str, tuple[str, str, str]]:
    """查询提交中指定精确路径的树条目，返回 {path: (mode, kind, oid)}。"""
    for path in paths:
        _validate_relative_path(path)
    raw = _git(repo, "ls-tree", "-z", "--full-tree", commit, "--", *paths)
    found: dict[str, tuple[str, str, str]] = {}
    for record in raw.split(b"\0"):
        if not record:
            continue
        meta, sep, name_bytes = record.partition(b"\t")
        if sep != b"\t":
            raise HistoryError(f"历史提交 {commit[:9]} 目录树格式无效")
        parts = meta.decode("ascii", "replace").split(" ")
        if len(parts) != 3 or not SHA_RE.fullmatch(parts[2]):
            raise HistoryError(f"历史提交 {commit[:9]} 目录树条目不完整")
        name = name_bytes.decode("utf-8", "surrogateescape")
        if name in found:
            raise HistoryError(f"历史提交 {commit[:9]} 目录树含重复路径 {name}")
        found[name] = (parts[0], parts[1], parts[2])
    return found


def _unique_object(pairs: list[tuple[str, object]]) -> dict:
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("JSON 含重复键")
    return result


def _load_json_object(blob: bytes, label: str) -> dict:
    doc = json.loads(blob.decode("utf-8"), object_pairs_hook=_unique_object)
    if not isinstance(doc, dict):
        raise ValueError(f"{label} 根节点必须是对象")
    return doc


def _parse_state(commit: str, blobs: dict[str, bytes]) -> State:
    try:
        documents = {name: _load_json_object(blob, FILES[name]) for name, blob in blobs.items()}
        raw_gaps = documents["gaps"]["gaps"]
        if not isinstance(raw_gaps, list) or not all(isinstance(item, str) and item for item in raw_gaps):
            raise ValueError("gaps 必须是字符串列表")
        if len(raw_gaps) != len(set(raw_gaps)):
            raise ValueError("gaps 含重复条目")

        ledger = documents["ledger"]
        raw_registered = ledger["registered"]
        if not isinstance(raw_registered, dict):
            raise ValueError("registered 必须是对象")
        for entry_id, dims in raw_registered.items():
            if not isinstance(entry_id, str) or not entry_id:
                raise ValueError("registered 含无效入口 ID")
            if not isinstance(dims, list) or not all(isinstance(d, str) and d for d in dims):
                raise ValueError(f"registered[{entry_id}] 必须是字符串列表")
            if len(dims) != len(set(dims)):
                raise ValueError(f"registered[{entry_id}] 含重复维度")

        raw_retired = ledger["retired"]
        if not isinstance(raw_retired, dict):
            raise ValueError("retired 必须是对象")

        entries: dict[str, dict] = {}
        exemptions: dict[str, str] = {}
        for name in ("syntax", "api"):
            raw_entries = documents[name]["entries"]
            if not isinstance(raw_entries, list):
                raise ValueError(f"{name}.entries 必须是列表")
            for item in raw_entries:
                if not isinstance(item, dict):
                    raise ValueError(f"{name}.entries 含非对象条目")
                entry_id = item.get("id")
                if not isinstance(entry_id, str) or not entry_id:
                    raise ValueError(f"{name}.entries 缺少有效 id")
                if entry_id in entries:
                    raise ValueError(f"重复入口 id: {entry_id}")
                excluded = item.get("excludedDimensions", {})
                if not isinstance(excluded, dict) or not all(
                    isinstance(k, str) and k and isinstance(v, str) for k, v in excluded.items()
                ):
                    raise ValueError(f"{entry_id} 的 excludedDimensions 必须是字符串映射")
                entries[entry_id] = item
                for dimension, reason in excluded.items():
                    exemptions[f"{entry_id}:{dimension}"] = reason

        return State(
            commit=commit,
            gaps=frozenset(raw_gaps),
            registered=frozenset(scenario_coverage.scenario_ids(raw_registered)),
            retired=dict(raw_retired),
            exemptions=exemptions,
            entries=entries,
        )
    except (ValueError, KeyError, TypeError, AttributeError) as exc:
        raise HistoryError(f"历史提交 {commit[:9]} 的覆盖登记无法解析: {exc!r}") from exc


def load_history(
    repo: Path, anchor: str = ANCHOR, anchor_gaps: int = ANCHOR_GAPS, head: str = "HEAD",
) -> list[State]:
    """按提交顺序返回各不相同的历史状态，首个为锚点。任何异常情况都抛出 HistoryError。"""
    repo = repo.resolve()
    try:
        top_level = Path(_text(repo, "rev-parse", "--show-toplevel")).resolve()
    except HistoryError as exc:
        raise HistoryError(f"{repo} 不是可用的 Git 工作树，无法核对历史（{exc}）") from exc
    if top_level != repo:
        raise HistoryError(f"{repo} 不是 Git 工作树的根目录（实际为 {top_level}）")
    if _text(repo, "rev-parse", "--is-shallow-repository") != "false":
        raise HistoryError("当前是浅克隆，历史不完整；CI 须设置 fetch-depth: 0，本地执行 git fetch --unshallow")
    if not isinstance(head, str) or not head or head.startswith("-"):
        raise HistoryError(f"目标提交引用无效: {head!r}")
    try:
        _git(repo, "cat-file", "-e", f"{anchor}^{{commit}}")
    except HistoryError as exc:
        raise HistoryError(f"找不到锚点提交 {anchor[:9]}，无法核对历史") from exc
    try:
        head_commit = _text(repo, "rev-parse", "--verify", f"{head}^{{commit}}")
    except HistoryError as exc:
        raise HistoryError(f"找不到目标提交 {head[:9]}，无法核对历史") from exc
    try:
        _git(repo, "merge-base", "--is-ancestor", anchor, head_commit)
    except HistoryError as exc:
        label = "HEAD" if head == "HEAD" else head[:9]
        raise HistoryError(
            f"{label} 不包含锚点提交 {anchor[:9]}；引入 P1 的分支须以快进或合并提交合入，不能压缩或变基") from exc

    # 只取锚点的后代：从更早位置分出的分支，其提交本来就没有这些文件。
    commits = [
        anchor,
        *_text(repo, "rev-list", "--reverse", "--topo-order", "--ancestry-path", f"{anchor}..{head_commit}").split(),
    ]
    names = list(FILES)
    paths = tuple(FILES[name] for name in names)

    states: list[State] = []
    seen: set[tuple[str, ...]] = set()
    for commit in commits:
        entries = _ls_tree_paths(repo, commit, paths)
        oids: list[str] = []
        for name in names:
            relative = FILES[name]
            entry = entries.get(relative)
            if entry is None:
                raise HistoryError(f"历史提交 {commit[:9]} 缺少 {relative}")
            mode, kind, oid = entry
            if kind != "blob" or mode not in REGULAR_MODES:
                raise HistoryError(f"历史提交 {commit[:9]} 的 {relative} 不是普通文件（{mode} {kind}）")
            oids.append(oid)
        key = tuple(oids)
        if key not in seen:
            seen.add(key)
            states.append(_parse_state(commit, {n: _git(repo, "cat-file", "blob", oid) for n, oid in zip(names, key)}))
    if len(states[0].gaps) != anchor_gaps:
        raise HistoryError(f"锚点缺口数为 {len(states[0].gaps)}，应为 {anchor_gaps}")
    return states


# ---------------------------------------------------------------- 比较


def validate(
    states: list[State],
    gaps: set[str],
    syntax_catalog: dict,
    api_catalog: dict,
    ledger: dict,
    ebnf_rules: set[str],
    source_root: Path,
    statuses: dict[str, str] | None = None,
    *,
    head: str | None = None,
    current_sources: dict[str, str] | None = None,
) -> list[str]:
    """statuses 为本轮“场景 → 覆盖状态”；构建前的预检没有证据，传 None 时跳过替代维度的覆盖检查。"""
    errors: list[str] = []
    registered = scenario_coverage.scenario_ids(ledger.get("registered") or {})
    retired = ledger.get("retired") or {}
    exemptions = exemptions_of(syntax_catalog, api_catalog)

    grown: dict[str, str] = {}
    lost: dict[str, str] = {}
    changed: dict[str, str] = {}
    added: dict[str, str] = {}
    for state in states:
        for scenario_id in gaps - state.gaps:
            grown.setdefault(scenario_id, state.commit)
        for scenario_id in state.registered - registered:
            lost.setdefault(scenario_id, state.commit)
        for scenario_id, record in state.retired.items():
            if retired.get(scenario_id) != record:
                changed.setdefault(scenario_id, state.commit)
        for scenario_id in exemptions.keys() - state.exemptions.keys():
            added.setdefault(scenario_id, state.commit)

    errors += [f"缺口基线只减不增，{s} 不在历史基线中（{c[:9]}）" for s, c in sorted(grown.items())]
    errors += [f"维度台账只增不减，{s} 被移出 registered（{c[:9]}）" for s, c in sorted(lost.items())]
    errors += [f"撤销记录不得修改或删除: {s}（{c[:9]}）" for s, c in sorted(changed.items())]
    errors += [f"豁免只减不增，{s} 是新增豁免（{c[:9]}）；请补充用例" for s, c in sorted(added.items())]
    for scenario_id, reason in sorted(exemptions.items()):
        if scenario_id not in added and not (
            states and all(state.exemptions.get(scenario_id) == reason for state in states)
        ):
            if problem := scenario_coverage.reason_problem(reason):
                errors.append(f"豁免理由无效: {scenario_id}（{problem}）")
    errors += _validate_retired(
        states, retired, syntax_catalog, api_catalog, ebnf_rules, source_root, statuses,
        head=head, current_sources=current_sources)
    return errors


def _validate_retired(
    states: list[State], retired: dict, syntax_catalog: dict, api_catalog: dict,
    ebnf_rules: set[str], source_root: Path, statuses: dict[str, str] | None,
    *,
    head: str | None = None,
    current_sources: dict[str, str] | None = None,
) -> list[str]:
    errors: list[str] = []
    dimensions = scenario_coverage.catalog_dimensions(syntax_catalog, api_catalog)
    declared = scenario_coverage.scenario_ids(dimensions)
    used: dict[str, str] = {}
    verdicts: dict[tuple[str, str], str | None] = {}
    repo = source_root.resolve()
    resolved_head: str | None = None
    if head is not None:
        if not isinstance(head, str) or not head or head.startswith("-"):
            raise HistoryError(f"目标提交引用无效: {head!r}")
        resolved_head = _text(repo, "rev-parse", "--verify", f"{head}^{{commit}}")
    if current_sources is not None:
        worktree: Callable[[], dict[str, str]] = lambda: current_sources
        fixed_sources: Callable[[], dict[str, str]] | None = worktree
    elif resolved_head is not None:
        target_commit = resolved_head
        worktree = functools.cache(lambda: _commit_sources(repo, target_commit))
        fixed_sources = worktree
    else:
        worktree = functools.cache(lambda: _worktree_sources(source_root))
        fixed_sources = None
    for scenario_id, record in sorted(retired.items()):
        if problem := scenario_coverage.retirement_problem(record):
            errors.append(f"撤销记录无效: {scenario_id}（{problem}）")
            continue
        entry_id = scenario_id.split(":", 1)[0]
        if record["kind"] == "feature_removed":
            if entry_id in dimensions:
                errors.append(f"撤销记录无效: {scenario_id}（{entry_id} 仍在清单中，不能按特性移除撤销）")
            elif problem := _still_present(
                states, entry_id, ebnf_rules, source_root, fixed_sources, head=resolved_head
            ):
                errors.append(f"撤销记录无效: {scenario_id}（{problem}）")
            continue
        if record["kind"] == "never_existed":
            if entry_id in dimensions:
                errors.append(f"撤销记录无效: {scenario_id}（{entry_id} 仍在清单中，不能按误收撤销）")
                continue
            key = (entry_id, record["member"])
            if key not in verdicts:
                verdicts[key] = _once_existed(
                    states, *key, api_catalog, source_root, worktree, head=resolved_head)
            if verdicts[key]:
                errors.append(f"撤销记录无效: {scenario_id}（{verdicts[key]}）")
            continue
        for replacement in record["by"]:
            problem = None
            if replacement.split(":", 1)[0] != entry_id:
                problem = "替代维度须属于同一入口"
            elif replacement in used:
                problem = f"已用于替代 {used[replacement]}"
            elif replacement not in declared and replacement not in retired:
                problem = "替代维度不在清单中"
            elif not any(scenario_id in s.registered and replacement not in s.registered for s in states):
                problem = "替代维度并非在其后新增，不能借用原有维度"
            elif statuses is not None and replacement in declared and statuses.get(replacement) not in (
                    scenario_coverage.COVERED, scenario_coverage.DEFERRED):
                problem = "替代维度没有通过的用例"
            used.setdefault(replacement, scenario_id)
            if problem:
                errors.append(f"撤销记录无效: {scenario_id} -> {replacement}（{problem}）")
    return errors


def _still_present(
    states: list[State], entry_id: str, ebnf_rules: set[str], source_root: Path,
    current_sources: Callable[[], dict[str, str]] | None = None,
    *,
    head: str | None = None,
) -> str | None:
    """核对特性确已从语言中移除；无法核对时同样返回问题。

    从最早含该入口的状态开始核对每个历史版本：只看最近的登记，会被“先改登记、再删除入口”的两次提交绕过。
    """
    versions = [s for s in states if entry_id in s.entries]
    if not versions:
        return "历史中没有该入口"
    if "ebnfRules" in versions[0].entries[entry_id]:
        own: set[str] = set()
        for state in versions:
            shared = {r for other_id, other in state.entries.items() if other_id != entry_id for r in other.get("ebnfRules") or []}
            own |= set(state.entries[entry_id].get("ebnfRules") or []) - shared
            # 首轮即最早的登记：当时就没有专属规则的，不能靠后来追加的规则充当移除证据。
            if not own:
                return "最早的登记没有专属 EBNF 规则，无法核对是否已移除"
        remaining = sorted(own & ebnf_rules)
        return f"EBNF 仍有规则 {', '.join(remaining)}" if remaining else None
    checked: set[tuple[str, ...]] = set()
    for state in versions:
        registration = tuple(str(state.entries[entry_id].get(key) or "") for key in ("implClass", "implFile", "name"))
        if registration not in checked:
            checked.add(registration)
            if problem := _implementation_present(
                    source_root, state.commit, *registration, current_sources=current_sources, head=head):
                return problem
    return None


@functools.lru_cache(maxsize=None)
def _blob_at(repo: Path, commit: str, relative: str) -> bytes | None:
    """读取提交中指定普通文件的字节内容；路径不存在返回 None，路径不安全或非普通文件抛出 HistoryError。"""
    _validate_relative_path(relative)
    entries = _ls_tree_paths(repo, commit, (relative,))
    entry = entries.get(relative)
    if entry is None:
        return None
    mode, kind, oid = entry
    if kind != "blob" or mode not in REGULAR_MODES:
        raise HistoryError(f"提交 {commit[:9]} 的 {relative} 不是普通文件（{mode} {kind}）")
    return _git(repo, "cat-file", "blob", oid)


@functools.lru_cache(maxsize=None)
def _source_at(repo: Path, commit: str, relative: str) -> str:
    blob = _blob_at(repo, commit, relative)
    if blob is None:
        raise HistoryError(f"提交 {commit[:9]} 缺少 {relative}")
    return blob.decode("utf-8", "replace")


def _implementation_present(
    source_root: Path, commit: str, implementation: str, impl_file: str, name: str,
    current_sources: Callable[[], dict[str, str]] | None = None,
    *,
    head: str | None = None,
) -> str | None:
    """先在登记时的提交中定位实现，再确认它已从当前源码消失；定位不到就无法证明移除，按未移除处理。"""
    # implClass 可以是 "A / B"、"Result.Capture (prelude)"，实现也可能是 struct 或 record。
    types = re.findall(r"[^\W\d]\w*", re.sub(r"\(.*?\)", "", implementation))
    name = name.split(".")[-1]
    if not types or not name:
        return "没有实现类信息，无法核对是否已移除"
    declaration = re.compile(rf"\b(?:class|struct|record|interface|enum|union)\s+(?:{'|'.join(types)})\b")
    usage = re.compile(rf"\b{re.escape(name)}\b")
    repo = source_root.resolve()
    try:
        original = _source_at(repo, commit, impl_file)
    except HistoryError:
        return f"实现文件 {impl_file or '未登记'} 不在历史提交 {commit[:9]} 中，无法核对是否已移除"
    if not declaration.search(original):
        return f"{impl_file} 未声明 {implementation}（历史提交 {commit[:9]}），无法核对是否已移除"
    # 包装类的源码可能不含入口名（如 TupleIndexOfMethod 之于 IndexOf），这时只有类被删除才算移除。
    named = usage.search(original) is not None
    if current_sources is not None:
        try:
            sources = current_sources()
        except (HistoryError, OSError) as exc:
            return f"无法核对候选源码：{exc}"
        if impl_file in sources:
            text = sources[impl_file]
            if declaration.search(text) and (not named or usage.search(text)):
                return f"实现仍在 {impl_file}"
        elif head is not None:
            try:
                blob = _blob_at(repo, head, impl_file)
            except (HistoryError, OSError) as exc:
                return f"无法核对候选源码：{exc}"
            if blob is not None:
                text = blob.decode("utf-8", "replace")
                if declaration.search(text) and (not named or usage.search(text)):
                    return f"实现仍在 {impl_file}"
        for relative, text in sorted(sources.items()):
            if relative != impl_file and relative.endswith(".cs"):
                if declaration.search(text) and (not named or usage.search(text)):
                    return f"实现仍在 {relative}"
        return None
    current = source_root / impl_file
    others = (p for p in source_root.rglob("*.cs") if SOURCE_EXCLUDES.isdisjoint(p.relative_to(source_root).parts[:-1]))
    for path in itertools.chain([current] if current.is_file() else [], others):
        text = path.read_text(encoding="utf-8", errors="ignore")
        if declaration.search(text) and (not named or usage.search(text)):
            return f"实现仍在 {path.relative_to(source_root).as_posix()}"
    return None


# ---------------------------------------------------------------- 误收条目


REGISTRATION = ("callForm", "receiverOrModule", "name", "aliases", "implClass", "implFile")


def _once_existed(
    states: list[State], entry_id: str, member: str, api_catalog: dict, source_root: Path,
    worktree: Callable[[], dict[str, str]],
    *,
    head: str | None = None,
) -> str | None:
    """核对该成员从未存在；任何一处无法证明都返回问题。

    与 feature_removed 相反：后者要求历史中有实现、现已删除，这里要求每个版本都有该类而没有该成员。
    资格只看锚点提交中的 phantom 标记，其后补上的标记无效。
    """
    anchor = states[0].entries.get(entry_id)
    if anchor is None or anchor.get("phantom") is not True:
        return f"锚点 {states[0].commit[:9]} 中没有 phantom 标记，不能按误收撤销"
    call_form, receiver, name, aliases, impl_class, impl_file = (anchor.get(key) for key in REGISTRATION)
    simple = r"[^\W\d]\w*"
    if call_form != "ModuleClassMethod" or aliases or not all(isinstance(x, str) for x in (receiver, name, impl_class, impl_file)):
        return "只支持没有别名的模块类成员"
    if not re.fullmatch(simple, name) or not re.fullmatch(rf"{simple}\.{simple}", receiver) or receiver.split(".")[1] != impl_class:
        return f"锚点登记的接收者 {receiver} 与实现类 {impl_class} 不符"
    if member != f"{receiver}.{name}":
        return f"member 须为锚点登记的 {receiver}.{name}"
    for state in states:
        entry = state.entries.get(entry_id)
        if entry is not None and any(entry.get(key) != anchor.get(key) for key in REGISTRATION):
            return f"登记在历史提交 {state.commit[:9]} 中被改写"
    for entry in api_catalog.get("entries", []):
        if entry.get("receiverOrModule") == receiver and name in (entry.get("name"), *(entry.get("aliases") or [])):
            return f"清单仍以 {entry['id']} 登记该成员"
    module = receiver.split(".")[0]
    try:
        repo = source_root.resolve()
        target_head = (
            _text(repo, "rev-parse", "HEAD") if head is None
            else _text(repo, "rev-parse", "--verify", f"{head}^{{commit}}")
        )
        problem = _problem_in_history(repo, states[0].commit, target_head, impl_file, impl_class, module, name)
        if problem:
            return problem
        label = "当前工作树" if head is None else f"候选提交 {target_head[:9]}"
        return _problem_in(label, worktree(), impl_file, impl_class, module, name)
    except (HistoryError, OSError) as exc:
        return f"无法核对源码历史：{exc}"


def _problem_in(label: str, sources: dict[str, str], *target: str) -> str | None:
    problem = member_history.member_problem(sources, *target)
    return f"{label}：{problem}" if problem else None


@functools.lru_cache(maxsize=None)
def _problem_in_history(repo: Path, anchor: str, head: str, *target: str) -> str | None:
    return next(filter(None, (_problem_in(*snapshot, *target) for snapshot in _source_history(repo, anchor, head))), None)


def _is_product_source(relative: str) -> bool:
    return relative.endswith((".cs", ".old8")) and SOURCE_EXCLUDES.isdisjoint(relative.split("/")[:-1])


@functools.lru_cache(maxsize=4)
def _commit_sources(repo: Path, commit: str) -> dict[str, str]:
    """从固定 Git 提交对象构建产品源码快照，不依赖工作树或 HEAD。"""
    files = []
    for row in _git(repo, "ls-tree", "-r", "-z", commit).decode("utf-8", "replace").split("\0"):
        if not row:
            continue
        meta, _, relative = row.partition("\t")
        if _is_product_source(relative):
            mode, kind, oid = meta.split()
            if kind != "blob" or mode not in {"100644", "100755"}:
                raise HistoryError(f"提交 {commit[:9]} 的 {relative} 不是普通文件")
            files.append((relative, oid))
    texts = _read_blobs(repo, sorted({oid for _, oid in files}))
    return {relative: texts[oid] for relative, oid in files}


@functools.lru_cache(maxsize=4)
def _source_history(repo: Path, anchor: str, head: str) -> tuple[tuple[str, dict[str, str]], ...]:
    """锚点与其后每个提交的产品源码，内容相同的快照只保留一份。

    不限于锚点的后代：从更早位置分出、后来合入的分支同样属于历史。
    """
    if _text(repo, "rev-parse", "--is-shallow-repository") != "false":
        raise HistoryError("当前是浅克隆，历史不完整")
    _git(repo, "merge-base", "--is-ancestor", anchor, head)
    trees: dict[tuple[tuple[str, str], ...], str] = {}
    for commit in [anchor, *_text(repo, "rev-list", "--reverse", "--topo-order", f"{anchor}..{head}").split()]:
        files = []
        for row in _git(repo, "ls-tree", "-r", "-z", commit).decode("utf-8", "replace").split("\0"):
            if not row:
                continue
            meta, _, relative = row.partition("\t")
            if _is_product_source(relative):
                mode, kind, oid = meta.split()
                if kind != "blob" or mode not in {"100644", "100755"}:
                    raise HistoryError(f"历史提交 {commit[:9]} 的 {relative} 不是普通文件")
                files.append((relative, oid))
        trees.setdefault(tuple(files), commit)
    texts = _read_blobs(repo, sorted({oid for files in trees for _, oid in files}))
    return tuple(
        (f"历史提交 {commit[:9]}", {relative: texts[oid] for relative, oid in files}) for files, commit in trees.items())


def _read_blobs(repo: Path, oids: list[str]) -> dict[str, str]:
    if not oids:
        return {}
    data = _git(repo, "cat-file", "--batch", data="".join(f"{oid}\n" for oid in oids).encode())
    texts: dict[str, str] = {}
    position = 0
    for oid in oids:
        stop = data.find(b"\n", position)
        header = data[position:stop].split()
        if stop < 0 or len(header) != 3 or header[0].decode() != oid or header[1] != b"blob":
            raise HistoryError(f"历史对象 {oid[:9]} 缺失")
        end = stop + 1 + int(header[2])
        texts[oid] = data[stop + 1:end].decode("utf-8", "replace")
        position = end + 1
    return texts


def _worktree_sources(root: Path) -> dict[str, str]:
    """包含未跟踪和被忽略的文件：它们同样会参与编译。"""
    sources: dict[str, str] = {}
    for directory, folders, names in os.walk(root):
        folders[:] = [f for f in folders if f not in SOURCE_EXCLUDES and f != ".git"]
        for name in names:
            path = Path(directory, name)
            relative = path.relative_to(root).as_posix()
            if _is_product_source(relative):
                sources[relative] = path.read_bytes().decode("utf-8", "replace")
    return sources


def main() -> int:
    """构建前预检：不需要测试证据的全部历史检查。"""
    repo = Path(__file__).resolve().parents[2]
    try:
        states = load_history(repo)
        gaps = scenario_coverage.load_baseline(repo / FILES["gaps"])
        ledger = scenario_coverage.load_ledger(repo / FILES["ledger"])
        syntax, api = (json.loads((repo / FILES[k]).read_text(encoding="utf-8")) for k in ("syntax", "api"))
        rules = scenario_coverage.ebnf_rules((repo / "Docs" / "Old8Lang.ebnf").read_text(encoding="utf-8"))
        errors = validate(states, gaps, syntax, api, ledger, rules, repo)
        errors += scenario_coverage.validate_catalogs(syntax, api, None)
        errors += scenario_coverage.validate_dimensions(syntax, api, None, ledger)
    except (HistoryError, OSError, ValueError, KeyError, AttributeError) as exc:
        errors = [f"历史校验无法完成: {exc}"]
    if errors:
        print("覆盖登记历史校验失败:", file=sys.stderr)
        for error in errors:
            print(f"  - {error}", file=sys.stderr)
        return 1
    print(f"覆盖登记历史校验通过：锚点 {ANCHOR[:9]}，{len(states)} 个历史状态，缺口 {ANCHOR_GAPS} → {len(gaps)}。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
