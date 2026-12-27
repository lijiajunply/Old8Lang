"""步骤的一次性收据：执行前写意图，结束后仍持锁时冻结全部原始产物。

- 意图文件与收据都以独占方式新建，永不改写。只有意图没有收据即为 UNKNOWN：命令可能已执行或仍在执行，不得重跑或覆盖。
- 收据列出每个产物的路径、长度与 SHA-256，并记录此前全部收据的摘要，顺序交换或事后补写都会断链。
- 核验只与收据比对，不会把核验时才计算的摘要当作历史。

收据防止误用、重跑和部分替换。能同时改写全部收据的人不在防护范围内，因此执行后应把输出的收据摘要另行保存。
"""
from __future__ import annotations

import json
import os
from pathlib import Path

import il_p5_common as common
from il_p5_common import EvidenceError

SCHEMA = "o8.il-p5.receipt/1"
CLOCK_SLACK = 2.0


def intent_path(out: Path, step: str) -> Path:
    return out / f"step-{step}.intent.json"


def receipt_path(out: Path, step: str) -> Path:
    return out / f"step-{step}.json"


def create(path: Path, value: object) -> str:
    """独占新建并设为只读；返回摘要。"""
    data = (json.dumps(value, ensure_ascii=False, indent=2) + "\n").encode()
    with path.open("xb") as handle:
        handle.write(data)
        handle.flush()
        os.fsync(handle.fileno())
    path.chmod(0o444)
    return common.sha256_bytes(data)


def require_absent(paths: list[Path]) -> None:
    """运行目录、日志和报告都必须是新的；符号链接也算已存在。"""
    if found := [str(path) for path in paths if os.path.lexists(path)]:
        raise EvidenceError(f"输出已存在，拒绝重用运行标识或覆盖证据: {found}")


def state(out: Path, step: str) -> str:
    intent, receipt = os.path.lexists(intent_path(out, step)), os.path.lexists(receipt_path(out, step))
    return {(False, False): "NEW", (True, False): "UNKNOWN", (True, True): "RECORDED"}.get((intent, receipt), "INVALID")


def chain(out: Path) -> dict[str, str]:
    """当前全部收据的摘要。"""
    return {path.name[5:-5]: common.sha256_file(path) for path in sorted(out.glob("step-*.json"))
            if not path.name.endswith(".intent.json")}


def begin(out: Path, step: str, identity: dict) -> dict:
    if (current := state(out, step)) != "NEW":
        raise EvidenceError(f"{current}：步骤 {step} 已开始过，不重复执行")
    if unknown := [path.name for path in out.glob("step-*.intent.json") if state(out, path.name[5:-12]) != "RECORDED"]:
        raise EvidenceError(f"UNKNOWN：存在没有收据的步骤，须先查明: {unknown}")
    intent = {"schema": SCHEMA, "step": step, "state": "STARTED", "previous": chain(out)} | identity
    create(intent_path(out, step), intent)
    return intent


def list_files(root: Path, relative: str) -> list[str]:
    """目录树或单个文件；链接、特殊文件和越界路径一律拒绝。"""
    base = root / relative
    if not common.is_inside(relative) or base.resolve() != root.resolve() / relative:
        raise EvidenceError(f"产物路径越界或经过符号链接: {relative}")
    if base.is_file():
        return [relative]
    result = []
    for directory, names, files in os.walk(base):
        for name in [*names, *files]:
            path = Path(directory) / name
            if path.is_symlink() or not (path.is_dir() or path.is_file()):
                raise EvidenceError(f"产物含链接或特殊文件: {path}")
        result += [(Path(directory) / name).relative_to(root).as_posix() for name in files]
    return sorted(result)


def freeze(roots: dict[str, Path], trees: dict[str, list[str]], start: float) -> dict:
    """trees 按根目录列出要整体冻结的相对路径；没有产生的路径记为缺失，不会悄悄略过。"""
    files, missing = {}, []
    for root_name, paths in trees.items():
        root = roots[root_name]
        for relative in paths:
            if not os.path.lexists(root / relative):
                missing.append(f"{root_name}:{relative}")
                continue
            for name in list_files(root, relative):
                path = root / name
                before = path.stat()
                digest = common.sha256_file(path)
                after = path.stat()
                if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                    raise EvidenceError(f"冻结时文件仍在变化: {name}")
                if before.st_mtime < start - CLOCK_SLACK:
                    raise EvidenceError(f"产物早于本步骤开始时间: {name}")
                files[f"{root_name}:{name}"] = {"size": before.st_size, "sha256": digest, "mtimeNs": before.st_mtime_ns}
    return {"trees": trees, "missing": missing, "files": files}


def frozen_problems(frozen: dict, roots: dict[str, Path], trees: dict[str, list[str]]) -> list[str]:
    """重新列出并逐一比对；多出、缺少、替换和追加都算问题。"""
    if frozen.get("trees") != trees:
        return ["冻结范围与步骤定义不符"]
    problems, seen, missing = [], set(), []
    for root_name, paths in trees.items():
        for relative in paths:
            if not os.path.lexists(roots[root_name] / relative):
                missing.append(f"{root_name}:{relative}")
                continue
            for name in list_files(roots[root_name], relative):
                key, path = f"{root_name}:{name}", roots[root_name] / name
                seen.add(key)
                listed = frozen["files"].get(key)
                if listed is None:
                    problems.append(f"执行后多出文件: {key}")
                elif (path.stat().st_size, common.sha256_file(path)) != (listed["size"], listed["sha256"]):
                    problems.append(f"执行后文件被改动: {key}")
    problems += [f"执行后文件消失: {key}" for key in frozen["files"].keys() - seen]
    if missing != frozen.get("missing"):
        problems.append(f"缺失产物与收据不符: {missing}")
    return sorted(problems)


def load(out: Path, step: str) -> dict | None:
    """读取收据；没有开始过返回 None，未完成或与意图不符则拒绝。"""
    current = state(out, step)
    if current == "NEW":
        return None
    if current != "RECORDED":
        raise EvidenceError(f"{current}：步骤 {step} 只有部分记录，结果不可用")
    if intent_path(out, step).is_symlink() or receipt_path(out, step).is_symlink():
        raise EvidenceError(f"{step}: 收据是符号链接")
    intent, receipt = common.load_json(intent_path(out, step)), common.load_json(receipt_path(out, step))
    if receipt.get("intentSha256") != common.sha256_file(intent_path(out, step)) or intent.get("schema") != SCHEMA or \
            intent.get("step") != step or any(receipt.get(key) != value for key, value in intent.items() if key not in {"state", "schema"}):
        raise EvidenceError(f"{step}: 收据与执行前的意图不符")
    if not (isinstance(receipt.get("start"), float) and isinstance(receipt.get("end"), float) and receipt["start"] <= receipt["end"]):
        raise EvidenceError(f"{step}: 执行时间无效")
    return receipt


def chain_problems(out: Path, receipts: dict[str, dict], first: str) -> list[str]:
    """收据按时间首尾相接，每份都引用此前全部收据的摘要，且第一步固定为构建。"""
    digests, problems = chain(out), []
    if digests.keys() != receipts.keys():
        problems.append(f"收据集合不符: {sorted(digests.keys() ^ receipts.keys())}")
    ordered = sorted(receipts, key=lambda name: receipts[name]["start"])
    for position, name in enumerate(ordered):
        if receipts[name].get("previous") != {earlier: digests.get(earlier) for earlier in ordered[:position]}:
            problems.append(f"{name}: 引用的先前收据不符，顺序或内容被改动")
        if position and receipts[name]["start"] < receipts[ordered[position - 1]]["end"]:
            problems.append(f"{name}: 与 {ordered[position - 1]} 的执行时间重叠")
    if ordered and ordered[0] != first:
        problems.append(f"第一个步骤是 {ordered[0]}，应为 {first}")
    return problems


def unexpected_files(out: Path, allowed: set[str]) -> list[str]:
    """证据目录顶层不得有来历不明的文件。"""
    return sorted(path.name for path in out.iterdir() if path.name not in allowed) if out.is_dir() else []


def summary_problems(log: str, summary_text: str) -> list[str]:
    """run_tests.py 会把 summary 原文打印到控制台；日志与冻结文件必须是同一次运行的结果。"""
    text = summary_text.strip()
    return [] if text and text in log else ["控制台日志与 summary.json 不是同一结果"]
