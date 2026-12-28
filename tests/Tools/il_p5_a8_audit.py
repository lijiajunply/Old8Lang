#!/usr/bin/env python3
"""A8 特化开关差分的逐次证据核验。只读取数据，不执行候选代码。

  prepare  从已核验的普通门禁 artifact 生成预期清单（CaseId、测试方法数量）
  verify   对账 O8_TEST_IL_DIFF_AUDIT 的逐次记录、TRX、用例清单与执行证据

以下情况拒绝：缺失、重复、序号缺口（静默返回）、非 IL 模式、未知原因、零发现、未批准的差异。
以下情况不算通过：未真正比较的排除项、绕过审计的直接入口与命令行进程、不可重复的用例、超时、未登记的位置变化、
缺少环境，以及由 --accepted 列出的排除项。
返回码：0 通过；1 拒绝；2 输入不可用；3 证据完整但有未决项。
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import zipfile
from collections import Counter, defaultdict
from pathlib import Path

sys.dont_write_bytecode = True
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_entries as entries  # noqa: E402
from il_p5_common import EvidenceError, sha256_bytes  # noqa: E402

SCHEMA = "o8.il-p5.a8/2"
EXPECTED_SCHEMA = "o8.il-p5.a8-expected/1"
ACCEPTED_SCHEMA = "o8.il-p5.a8-accepted/1"
MIGRATED = re.compile(r"MIGRATED-Il-[0-9A-F]{16}")
DESCRIPTION = re.compile(r"status=(.*?)\nstdout=(.*)\nglobals=(.*?)\nfiles=(.*?)\nerror=(.*)", re.S)
OUTCOMES = {"same", "different", "nondeterministic", "excluded"}
REASONS = {"out_of_process", "external_side_effect_count", "ambient_dynamic"}
ACCEPTABLE = {"out_of_process", "external_side_effect_count", "nondeterministic"}
# 错误展示中的本地时间与随机请求 ID 必然不同，不属于可观察差异；与 TypedLoweringDifferential.StableStderr 保持一致。
VOLATILE_STDERR = re.compile(
    r"^\x1b\[34m时间:\x1b\[0m [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}\r?\n\x1b\[34m请求ID:\x1b\[0m [0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}(?=\r?$)",
    re.MULTILINE)
SIDE_EFFECT_CASE = "MIGRATED-Il-9B8792DCDC920C3E"
# spec.md §4 的 D1：经动态接收者向原生 int 字段写入错误类型。两侧都固定完整输出；D2、D3 裁定后两侧结果相同，没有例外。
# 特化一侧由现有测试断言；动态一侧由“关闭特化时静默接受”推出，尚未在本候选上实测，不符时会被拒绝。
APPROVED = {
    "MIGRATED-Il-BD83D3F10905A680": {
        "decision": "D1", "typed": ("LanguageError", "", r"Execute\|\w+\|TYPE_ERROR\|.+"), "dynamic": ("Succeeded", "s\n", "none")},
    "MIGRATED-Il-4BEA8D7F2AD505D6": {
        "decision": "D1", "typed": ("Succeeded", "TypeError\nTypeError\n4\n5\nTypeError\n", "none"),
        "dynamic": ("Succeeded", "null\n5\n", "none")},
}
# 测试自行比较两侧、因此抑制附加差分的用例；审计仍会比较，且必须相同。
SELF_COMPARED = {"MIGRATED-Il-98DF5CC161AF9F51", "MIGRATED-Il-22133C9C50BD5C6B"}
# P1 起已逐条记录的位置变化：溢出错误由被调函数的行改为实际运算所在行。
KNOWN_POSITIONS = {
    "MIGRATED-Il-510C3B2C8598AE44": ("1:20", "4:4"),
    "MIGRATED-Il-0F656E48B650B2ED": ("1:20", "4:4"),
}


def prepare(artifact: Path, digest: str, prefix: str) -> dict:
    if common.sha256_file(artifact) != digest:
        raise EvidenceError("artifact 摘要不符")
    with zipfile.ZipFile(artifact) as archive:
        def read(name: str) -> bytes:
            try:
                return archive.read(f"{prefix}/{name}")
            except KeyError as exc:
                raise EvidenceError(f"artifact 缺少 {name}") from exc
        plan = common.parse_json(read("run-plan.json"), "run-plan.json")
        inventory = common.parse_json(read("inventory.json"), "inventory.json")
        evidence = parse_jsonl(read(f"evidence/{plan['runId']}.jsonl"), "evidence")
        methods = {}
        for project in common.PROJECTS:
            payload = read(f"{project}/results.trx")
            methods[project] = common.method_counts(common.parse_trx(payload, project))
    planned = {case["caseId"] for case in inventory["cases"] if "Il" in case["modes"]}
    executed = {row["caseId"] for row in evidence if row["mode"] == "Il"}
    return {"schema": EXPECTED_SCHEMA, "artifactSha256": digest, "runId": plan["runId"], "gitHead": plan["gitHead"],
            "platform": plan["platform"], "ilCaseIds": sorted(planned | executed),
            "notExecutedInBase": sorted(planned - executed), "testMethods": methods}


def parse_jsonl(payload: bytes, label: str) -> list[dict]:
    if payload and not payload.endswith(b"\n"):
        raise EvidenceError(f"{label} 末行不完整")
    # 只按 LF 分行：splitlines 会在字符串内的 U+2028 等字符处误切。
    return [common.parse_json(line, f"{label}:{number}")
            for number, line in enumerate(payload.split(b"\n"), start=1) if line.strip()]


def describe(record: dict, side: str) -> tuple[str, str, str]:
    """拆出 (状态, 标准输出, 错误)，并核对文本与摘要一致。"""
    text = record.get(f"{side}Text")
    if not isinstance(text, str) or sha256_bytes(text.encode()) != record.get(f"{side}Digest"):
        raise EvidenceError(f"{record['caseId']}: {side} 文本与摘要不符")
    match = DESCRIPTION.fullmatch(text)
    if match is None or match[1] != record.get(f"{side}Status"):
        raise EvidenceError(f"{record['caseId']}: {side} 文本格式无效")
    # 登记的 D1 用例不观察全局变量和文件；出现任何内容都不在批准范围内。
    if record["caseId"] in APPROVED and (match[3] or match[4]):
        raise EvidenceError(f"{record['caseId']}: {side} 含未批准的全局变量或文件差异")
    return match[1], match[2], match[5]


def is_approved(record: dict) -> bool:
    approved = APPROVED.get(record["caseId"])
    if approved is None:
        return False
    for side in ("typed", "dynamic"):
        status, stdout, error = describe(record, side)
        wanted = approved[side]
        if (status, stdout) != wanted[:2] or re.fullmatch(wanted[2], error, re.S) is None:
            return False
    return True


def check_record(record: dict, run_id: str) -> list[str]:
    """单条记录的自洽性；返回问题，空表示可用。"""
    label = f"{record.get('caseId')}#{record.get('sequence')}"
    problems = [f"{label}: {key}={record.get(key)!r}，期望 {value!r}"
                for key, value in {"schema": SCHEMA, "mode": "Il", "runId": run_id}.items() if record.get(key) != value]
    if not isinstance(record.get("caseId"), str) or not record["caseId"] or not isinstance(record.get("sequence"), int):
        return [*problems, f"{label}: 缺少 caseId 或 sequence"]
    if record["caseId"].startswith("MIGRATED-") and not MIGRATED.fullmatch(record["caseId"]):
        problems.append(f"{label}: 其他模式的桥接用例")
    if not all(re.fullmatch(r"[0-9a-f]{32}", str(record.get(key))) for key in ("session", "testModule", "compilerModule")) or \
            not re.fullmatch(r"[0-9a-f]{64}", str(record.get("sourceDigest"))):
        problems.append(f"{label}: 会话、模块或源码标识无效")
    outcome = record.get("outcome")
    if outcome not in OUTCOMES:
        return [*problems, f"{label}: 未知结论 {outcome!r}"]
    if outcome == "excluded":
        if record.get("reason") not in REASONS:
            problems.append(f"{label}: 未知排除原因 {record.get('reason')!r}")
        elif record["reason"] == "external_side_effect_count" and record["caseId"] != SIDE_EFFECT_CASE:
            problems.append(f"{label}: 未登记的副作用排除")
        elif record["reason"] == "ambient_dynamic" and record.get("typedLowering") is not False:
            problems.append(f"{label}: 特化开启却声明为动态调用")
        return problems
    if record.get("reason") is not None or record.get("typedLowering") is not True:
        problems.append(f"{label}: 不是一次真实的开关比较")
    typed, dynamic = record.get("typedDigest"), record.get("dynamicDigest")
    if not all(re.fullmatch(r"[0-9a-f]{64}", str(value)) for value in (typed, dynamic)):
        return [*problems, f"{label}: 缺少结果摘要"]
    repeated = (record.get("typedRepeatDigest"), record.get("dynamicRepeatDigest"))
    actual = "same" if typed == dynamic else "different" if repeated == (typed, dynamic) else "nondeterministic"
    if actual != outcome or (actual == "nondeterministic" and None in repeated):
        problems.append(f"{label}: 结论 {outcome} 与摘要不符（应为 {actual}）")
    if record.get("typedStatus") is None or record.get("dynamicStatus") is None or not isinstance(record.get("stderrSame"), bool):
        problems.append(f"{label}: 缺少执行状态")
    if record.get("suppressed") and record["caseId"] not in APPROVED.keys() | SELF_COMPARED:
        problems.append(f"{label}: 未登记的差分抑制")
    return problems


def content_problems(records: list[dict]) -> tuple[list[str], dict[str, list[str]]]:
    """核对逐次保存的原文：有差异时须保留四次执行的全文，标准错误与清理结果也不能省略。"""
    rejected, pending = [], defaultdict(list)
    for record in records:
        label = f"{record.get('caseId')}#{record.get('sequence')}"
        if "testMethod" not in record or not isinstance(record["testMethod"], (str, type(None))):
            rejected.append(f"{label}: 缺少测试方法字段")
        if record.get("outcome") == "excluded":
            continue
        stderr = record.get("typedStderr"), record.get("dynamicStderr")
        if not all(isinstance(text, str) for text in stderr) or record.get("stderrSame") != (
                VOLATILE_STDERR.sub("#", stderr[0]) == VOLATILE_STDERR.sub("#", stderr[1])):
            rejected.append(f"{label}: 标准错误原文缺失或与结论不符")
        if not isinstance(record.get("cleanupSucceeded"), bool):
            rejected.append(f"{label}: 缺少资源清理结果")
        elif not record["cleanupSucceeded"]:
            pending["cleanup"].append(label)
        if record.get("outcome") != "same":
            for side in ("typed", "dynamic", "typedRepeat", "dynamicRepeat"):
                text = record.get(f"{side}Text")
                if not isinstance(text, str) or sha256_bytes(text.encode()) != record.get(f"{side}Digest"):
                    rejected.append(f"{label}: {side} 原文缺失或与摘要不符")
    return rejected, dict(pending)


def group_key(record: dict) -> tuple[str, str]:
    # 桥接用例的源码可能含随机临时目录，CaseId 已按归一化源码计算；其余用例同名不同源码须分别比较。
    return record["caseId"], "" if MIGRATED.fullmatch(record["caseId"]) else record["sourceDigest"]


def reconcile(records: list[dict], run_id: str, expected: dict, inventory: dict, evidence: list[dict]) -> dict:
    """返回拒绝项与未决项。纯函数，便于合成负例。"""
    rejected: list[str] = []
    pending: dict[str, list] = defaultdict(list)
    if not records:
        return {"rejected": ["审计记录为零"], "pending": {}, "statistics": {}}
    for record in records:
        rejected += check_record(record, run_id)
    if rejected:
        return {"rejected": rejected, "pending": {}, "statistics": {"records": len(records)}}

    for key in ("session", "testModule", "compilerModule"):
        if len({record[key] for record in records}) != 1:
            rejected.append(f"记录来自多个 {key}，不是同一次运行")
    sequences = Counter(record["sequence"] for record in records)
    rejected += [f"审计序号重复: {n}" for n, count in sequences.items() if count > 1]
    if gaps := sorted(set(range(1, max(sequences) + 1)) - sequences.keys())[:20]:
        rejected.append(f"审计序号缺口，执行后没有记录: {gaps}")
    if min(sequences) < 1:
        rejected.append("审计序号小于 1")

    groups: dict[tuple[str, str], list[dict]] = defaultdict(list)
    for record in records:
        groups[group_key(record)].append(record)
    for (case_id, _), items in groups.items():
        for record in items:
            if record["outcome"] == "different":
                try:
                    if not is_approved(record):
                        rejected.append(f"未批准的差异: {case_id}#{record['sequence']}")
                except EvidenceError as exc:
                    rejected.append(str(exc))
            elif record["outcome"] == "same" and case_id in APPROVED:
                rejected.append(f"已批准的 D1 差异没有出现: {case_id}")
            elif record["outcome"] == "nondeterministic":
                pending["nondeterministic"].append(case_id)
            if record["outcome"] == "excluded":
                continue
            if "Timeout" in (record["typedStatus"], record["dynamicStatus"]):
                pending["timeout"].append(case_id)
            if not record["stderrSame"]:
                pending["stderr"].append(case_id)
            before, after = record.get("dynamicPosition"), record.get("typedPosition")
            if record["outcome"] == "same" and before != after and KNOWN_POSITIONS.get(case_id) != (before, after):
                pending["position"].append(f"{case_id} {before} -> {after}")
        if all(record["outcome"] == "excluded" for record in items):
            pending["uncompared"] += [f"{case_id}|{reason}" for reason in {record["reason"] for record in items}]

    counts = Counter(record["caseId"] for record in records)
    executed = Counter(row["caseId"] for row in evidence
                       if row.get("mode") == "Il" and row.get("executionStatus") not in {"SkippedEnvironment", "Blocked"})
    if any(row.get("runId") != run_id for row in evidence) or inventory.get("runId") != run_id:
        rejected.append("用例清单或执行证据来自其他运行")
    if not executed:
        rejected.append("执行证据中没有 IL 用例")
    rejected += [f"审计次数少于执行证据: {c} {counts[c]} < {n}" for c, n in executed.items() if counts[c] < n]
    environment = {case["caseId"]: case.get("environmentDependencies") or [] for case in inventory["cases"] if "Il" in case["modes"]}
    if len(environment) != sum("Il" in case["modes"] for case in inventory["cases"]):
        rejected.append("用例清单 CaseId 重复")
    known = environment.keys() | executed.keys()
    baseline = set(expected["ilCaseIds"]) - set(expected["notExecutedInBase"])
    rejected += [f"预期用例已从清单消失: {c}" for c in expected["ilCaseIds"] if c not in known]
    for case_id in sorted(environment.keys() - counts.keys()):
        # 基线中执行过的用例这次缺失，不能归因于环境。
        if environment[case_id] and case_id not in baseline:
            pending["environment"].append(f"{case_id}|{','.join(environment[case_id])}")
        else:
            rejected.append(f"用例没有审计记录: {case_id}")
    required = {*APPROVED, *SELF_COMPARED, *KNOWN_POSITIONS, SIDE_EFFECT_CASE}
    rejected += [f"必有的定向用例没有审计记录: {c}" for c in sorted(required - counts.keys())]
    return {
        "rejected": rejected, "pending": {key: sorted(set(items)) for key, items in sorted(pending.items())},
        "statistics": {
            "records": len(records), "cases": len(counts), "outcomes": dict(Counter(r["outcome"] for r in records)),
            "exclusions": dict(Counter(r["reason"] for r in records if r["outcome"] == "excluded")),
            "migratedCases": sum(bool(MIGRATED.fullmatch(c)) for c in counts),
            # 不在预先准备的清单内、但同样按全部规则核验的用例（框架自测、随机对比等）。
            "supplementalCases": sorted(c for c in counts if c not in known and not MIGRATED.fullmatch(c))}}


def apply_accepted(result: dict, accepted: dict, sha: str) -> dict:
    """应用逐条列出的排除项；只认精确 CaseId 与原因，未用到或越权的条目都拒绝。"""
    decision = accepted.get("decision") or {}
    if accepted.get("schema") != ACCEPTED_SCHEMA or accepted.get("candidateSha") != sha or \
            not decision.get("by") or not decision.get("reference"):
        raise EvidenceError("接受清单缺少身份、决定人或依据")
    entries = [(entry.get("caseId"), entry.get("reason")) for entry in accepted.get("entries") or []]
    if len(set(entries)) != len(entries) or any(reason not in ACCEPTABLE for _, reason in entries):
        raise EvidenceError("接受清单含重复条目或不可接受的原因")
    remaining, pending = set(entries), {key: list(items) for key, items in result["pending"].items()}
    for case_id, reason in entries:
        key, item = ("nondeterministic", case_id) if reason == "nondeterministic" else ("uncompared", f"{case_id}|{reason}")
        if item in pending.get(key, []):
            pending[key].remove(item)
            remaining.discard((case_id, reason))
    if remaining:
        raise EvidenceError(f"接受清单含未出现的条目: {sorted(remaining)[:5]}")
    return result | {"pending": {key: items for key, items in pending.items() if items},
                     "accepted": {"decision": decision, "entries": sorted(map(list, entries))}}


def verify(args: argparse.Namespace) -> dict:
    run_dir: Path = args.run_dir
    expected = common.load_expected(args.expected)
    if expected.get("schema") != EXPECTED_SCHEMA or not expected.get("ilCaseIds"):
        raise EvidenceError("预期清单无效")
    plan, rows, problems = common.check_run(run_dir, args.candidate_sha, "default", "strict", ["Conformance"], expected["testMethods"])
    evidence_path = run_dir / "evidence" / f"{plan.get('runId')}.jsonl"
    inputs = {"audit": args.audit, "expected": args.expected, "entries": entries.MANIFEST, "runPlan": run_dir / "run-plan.json",
              "summary": run_dir / "summary.json", "trx": run_dir / "Conformance" / "results.trx",
              "inventory": run_dir / "inventory.json", "evidence": evidence_path}
    if args.accepted:
        inputs["accepted"] = args.accepted
    digests = {name: common.sha256_file(path) for name, path in inputs.items()}
    records, evidence = parse_jsonl(args.audit.read_bytes(), "audit"), parse_jsonl(evidence_path.read_bytes(), "evidence")
    inventory = common.load_json(run_dir / "inventory.json")
    result = reconcile(records, plan["runId"], expected, inventory, evidence)
    contents, unresolved = content_problems(records)
    scan = entries.Scan.load(args.root)
    direct = entries.reconcile(entries.generate(scan, expected), entries.load_manifest(), set(scan.tests()),
                               common.method_counts(rows.get("Conformance", [])), records, evidence, inventory)
    result["rejected"] = [*problems, *build.audit_problems(records, args.binaries, args.root), *contents, *direct["rejected"],
                          *result["rejected"]]
    result["pending"] = result["pending"] | unresolved | direct["pending"]
    result["statistics"] = result["statistics"] | {"entries": direct["statistics"]}
    if args.accepted:
        result = apply_accepted(result, common.load_json(args.accepted), args.candidate_sha)
    return {"schema": SCHEMA, "verdict": verdict(result), "candidateSha": args.candidate_sha, "runId": plan["runId"],
            "inputs": digests, **result}


def verdict(result: dict) -> str:
    """接受清单只影响显示：被接受的用例没有可靠比较，结论永远不是 PASS。决定人与依据由调用者填写，工具无法核实。"""
    if result["rejected"]:
        return "REJECTED"
    if result["pending"]:
        return "INCOMPLETE"
    return "ACCEPTED_WITH_EXCLUSIONS" if "accepted" in result else "PASS"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="action", required=True)
    command = commands.add_parser("prepare")
    command.add_argument("--artifact", type=Path, required=True)
    command.add_argument("--artifact-sha256", required=True)
    command.add_argument("--prefix", required=True, help="zip 内的运行目录，例如 tests/artifacts/<runId>")
    command.add_argument("--out", type=Path, required=True)
    command = commands.add_parser("verify")
    command.add_argument("--run-dir", type=Path, required=True)
    command.add_argument("--audit", type=Path, required=True)
    command.add_argument("--expected", type=Path, required=True)
    command.add_argument("--candidate-sha", required=True)
    command.add_argument("--root", type=Path, required=True, help="候选检出目录，用于扫描 IL 入口")
    command.add_argument("--build-receipt", type=Path, required=True, help="同一次验收的 step-build.json")
    command.add_argument("--accepted", type=Path, help="逐条列出的排除项；只改变显示，结论仍不是 PASS")
    command.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        if args.action == "prepare":
            result = prepare(args.artifact, args.artifact_sha256, args.prefix)
            common.write_json(args.out, result)
            print(json.dumps({"ilCases": len(result["ilCaseIds"]), "notExecutedInBase": result["notExecutedInBase"],
                              "tests": {p: sum(m.values()) for p, m in result["testMethods"].items()},
                              "sha256": common.sha256_file(args.out)}, ensure_ascii=False))
            return 0
        args.binaries = common.load_json(args.build_receipt).get("binaries")
        if problems := build.snapshot_problems(args.binaries):
            raise EvidenceError(f"构建收据不可用: {problems[:5]}")
        result = verify(args)
    except (EvidenceError, OSError, KeyError, TypeError, zipfile.BadZipFile) as exc:
        print(f"输入不可用: {type(exc).__name__}: {exc}", file=sys.stderr)
        return 2
    common.write_json(args.out, result)
    print(json.dumps(result | {"rejected": result["rejected"][:50]}, ensure_ascii=False, indent=2))
    return {"PASS": 0, "REJECTED": 1}.get(result["verdict"], 3)


if __name__ == "__main__":
    sys.exit(main())
