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
from dataclasses import dataclass, field
from pathlib import Path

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
            ["git", "--no-replace-objects", "-C", str(repo), *args], input=data, capture_output=True, env=env, timeout=120)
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


def _parse_state(commit: str, blobs: dict[str, bytes]) -> State:
    try:
        documents = {name: json.loads(blob.decode("utf-8")) for name, blob in blobs.items()}
        ledger = documents["ledger"]
        return State(
            commit=commit,
            gaps=frozenset(documents["gaps"]["gaps"]),
            registered=frozenset(scenario_coverage.scenario_ids(ledger["registered"])),
            retired=dict(ledger["retired"]),
            exemptions=exemptions_of(documents["syntax"], documents["api"]),
            entries={e["id"]: e for name in ("syntax", "api") for e in documents[name]["entries"]},
        )
    except (ValueError, KeyError, TypeError, AttributeError) as exc:
        raise HistoryError(f"历史提交 {commit[:9]} 的覆盖登记无法解析: {exc!r}") from exc


def load_history(repo: Path, anchor: str = ANCHOR, anchor_gaps: int = ANCHOR_GAPS) -> list[State]:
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
    try:
        _git(repo, "cat-file", "-e", f"{anchor}^{{commit}}")
    except HistoryError as exc:
        raise HistoryError(f"找不到锚点提交 {anchor[:9]}，无法核对历史") from exc
    try:
        _git(repo, "merge-base", "--is-ancestor", anchor, "HEAD")
    except HistoryError as exc:
        raise HistoryError(
            f"HEAD 不包含锚点提交 {anchor[:9]}；引入 P1 的分支须以快进或合并提交合入，不能压缩或变基") from exc

    # 只取锚点的后代：从更早位置分出的分支，其提交本来就没有这些文件。
    commits = [anchor, *_text(repo, "rev-list", "--reverse", "--topo-order", "--ancestry-path", f"{anchor}..HEAD").split()]
    names = list(FILES)
    query = "".join(f"{commit}:{FILES[name]}\n" for commit in commits for name in names)
    rows = _git(repo, "cat-file", "--batch-check=%(objectname) %(objecttype)", data=query.encode()).decode().splitlines()
    if len(rows) != len(commits) * len(names):
        raise HistoryError("git cat-file 返回的条目数不符")

    states: list[State] = []
    seen: set[tuple[str, ...]] = set()
    for index, commit in enumerate(commits):
        chunk = rows[index * len(names):(index + 1) * len(names)]
        for name, row in zip(names, chunk):
            if not row.endswith(" blob"):
                raise HistoryError(f"历史提交 {commit[:9]} 缺少 {FILES[name]}")
        key = tuple(row.split()[0] for row in chunk)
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
    known_reasons: dict[str, set[str]] = {}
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
        for scenario_id, reason in state.exemptions.items():
            known_reasons.setdefault(scenario_id, set()).add(reason)

    errors += [f"缺口基线只减不增，{s} 不在历史基线中（{c[:9]}）" for s, c in sorted(grown.items())]
    errors += [f"维度台账只增不减，{s} 被移出 registered（{c[:9]}）" for s, c in sorted(lost.items())]
    errors += [f"撤销记录不得修改或删除: {s}（{c[:9]}）" for s, c in sorted(changed.items())]
    errors += [f"豁免只减不增，{s} 是新增豁免（{c[:9]}）；请补充用例" for s, c in sorted(added.items())]
    for scenario_id, reason in sorted(exemptions.items()):
        if scenario_id not in added and reason not in known_reasons.get(scenario_id, set()):
            if problem := scenario_coverage.reason_problem(reason):
                errors.append(f"豁免理由无效: {scenario_id}（{problem}）")
    errors += _validate_retired(
        states, retired, syntax_catalog, api_catalog, ebnf_rules, source_root, statuses)
    return errors


def _validate_retired(
    states: list[State], retired: dict, syntax_catalog: dict, api_catalog: dict,
    ebnf_rules: set[str], source_root: Path, statuses: dict[str, str] | None,
) -> list[str]:
    errors: list[str] = []
    dimensions = scenario_coverage.catalog_dimensions(syntax_catalog, api_catalog)
    declared = scenario_coverage.scenario_ids(dimensions)
    used: dict[str, str] = {}
    for scenario_id, record in sorted(retired.items()):
        if problem := scenario_coverage.retirement_problem(record):
            errors.append(f"撤销记录无效: {scenario_id}（{problem}）")
            continue
        entry_id = scenario_id.split(":", 1)[0]
        if record["kind"] == "feature_removed":
            if entry_id in dimensions:
                errors.append(f"撤销记录无效: {scenario_id}（{entry_id} 仍在清单中，不能按特性移除撤销）")
            elif problem := _still_present(states, entry_id, ebnf_rules, source_root):
                errors.append(f"撤销记录无效: {scenario_id}（{problem}）")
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


def _still_present(states: list[State], entry_id: str, ebnf_rules: set[str], source_root: Path) -> str | None:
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
            if problem := _implementation_present(source_root, state.commit, *registration):
                return problem
    return None


@functools.lru_cache(maxsize=None)
def _source_at(repo: Path, commit: str, relative: str) -> str:
    return _git(repo, "cat-file", "blob", f"{commit}:{relative}").decode("utf-8", "replace")


def _implementation_present(source_root: Path, commit: str, implementation: str, impl_file: str, name: str) -> str | None:
    """先在登记时的提交中定位实现，再确认它已从当前源码消失；定位不到就无法证明移除，按未移除处理。"""
    # implClass 可以是 "A / B"、"Result.Capture (prelude)"，实现也可能是 struct 或 record。
    types = re.findall(r"[^\W\d]\w*", re.sub(r"\(.*?\)", "", implementation))
    name = name.split(".")[-1]
    if not types or not name:
        return "没有实现类信息，无法核对是否已移除"
    declaration = re.compile(rf"\b(?:class|struct|record|interface|enum|union)\s+(?:{'|'.join(types)})\b")
    usage = re.compile(rf"\b{re.escape(name)}\b")
    try:
        original = _source_at(source_root, commit, impl_file)
    except HistoryError:
        return f"实现文件 {impl_file or '未登记'} 不在历史提交 {commit[:9]} 中，无法核对是否已移除"
    if not declaration.search(original):
        return f"{impl_file} 未声明 {implementation}（历史提交 {commit[:9]}），无法核对是否已移除"
    # 包装类的源码可能不含入口名（如 TupleIndexOfMethod 之于 IndexOf），这时只有类被删除才算移除。
    named = usage.search(original) is not None
    current = source_root / impl_file
    others = (p for p in source_root.rglob("*.cs") if SOURCE_EXCLUDES.isdisjoint(p.relative_to(source_root).parts[:-1]))
    for path in itertools.chain([current] if current.is_file() else [], others):
        text = path.read_text(encoding="utf-8", errors="ignore")
        if declaration.search(text) and (not named or usage.search(text)):
            return f"实现仍在 {path.relative_to(source_root).as_posix()}"
    return None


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
