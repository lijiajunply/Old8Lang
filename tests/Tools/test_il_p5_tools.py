#!/usr/bin/env python3
"""IL P5 验收工具的合成负例。全部数据均为虚构，只证明核验规则会拒绝什么，不是任何验收结果。"""
from __future__ import annotations

import contextlib
import copy
import fcntl
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import il_p5_a8_audit as a8  # noqa: E402
import il_p5_acceptance as acceptance  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_perf as perf  # noqa: E402
from il_p5_common import FAIL, INVALID, NEEDS_DECISION, PASS, PENDING, EvidenceError  # noqa: E402

SHA, TREE, RUN = "a" * 40, "b" * 40, "synthetic"


def text(status: str, stdout: str, error: str = "none") -> str:
    return f"status={status}\nstdout={stdout}\nglobals=\nfiles=\nerror={error}"


def record(sequence: int, case_id: str, outcome: str = "same", **changes) -> dict:
    base = {"schema": a8.SCHEMA, "session": "1" * 32, "runId": RUN, "sequence": sequence, "caseId": case_id, "mode": "Il",
            "outcome": outcome, "reason": None, "typedLowering": True, "suppressed": False, "sourceDigest": "2" * 64,
            "testModule": "3" * 32, "compilerModule": "4" * 32}
    if outcome != "excluded":
        base |= {"typedStatus": "Succeeded", "dynamicStatus": "Succeeded", "typedDigest": "5" * 64, "dynamicDigest": "5" * 64,
                 "typedRepeatDigest": None, "dynamicRepeatDigest": None, "stderrSame": True, "typedPosition": None,
                 "dynamicPosition": None, "typedText": None, "dynamicText": None}
    return base | changes


def different(sequence: int, case_id: str, typed: tuple, dynamic: tuple, **changes) -> dict:
    left, right = text(*typed), text(*dynamic)
    digests = [common.sha256_bytes(value.encode()) for value in (left, right)]
    return record(sequence, case_id, "different", typedText=left, dynamicText=right, typedDigest=digests[0], dynamicDigest=digests[1],
                  typedRepeatDigest=digests[0], dynamicRepeatDigest=digests[1], typedStatus=typed[0], dynamicStatus=dynamic[0], **changes)


D1_FIRST, D1_SECOND = a8.APPROVED


def corpus() -> list[dict]:
    """一份能通过全部规则的最小合成语料。"""
    records = [
        record(1, "CASE-1"),
        record(2, "CASE-2"),
        different(3, D1_FIRST, ("LanguageError", "", "Execute|TypeError|TYPE_ERROR|m"), ("Succeeded", "s\n"), suppressed=True),
        different(4, D1_SECOND, a8.APPROVED[D1_SECOND]["typed"], a8.APPROVED[D1_SECOND]["dynamic"], suppressed=True),
        record(5, a8.SIDE_EFFECT_CASE, "excluded", reason="external_side_effect_count", suppressed=True),
    ]
    for case_id in sorted(a8.SELF_COMPARED):
        records.append(record(len(records) + 1, case_id, "excluded", reason="ambient_dynamic", typedLowering=False, suppressed=True))
        records.append(record(len(records) + 1, case_id, suppressed=True))
    for case_id, (before, after) in a8.KNOWN_POSITIONS.items():
        records.append(record(len(records) + 1, case_id, dynamicPosition=before, typedPosition=after))
    return records


def context() -> tuple[dict, dict, list[dict]]:
    cases = [{"caseId": c, "modes": ["Interpreter", "Il"], "environmentDependencies": []} for c in ("CASE-1", "CASE-2")]
    evidence = [{"runId": RUN, "caseId": c, "mode": "Il", "executionStatus": "Succeeded"} for c in ("CASE-1", "CASE-2")]
    return {"ilCaseIds": ["CASE-1", "CASE-2"], "notExecutedInBase": []}, {"runId": RUN, "cases": cases}, evidence


def reconcile(records: list[dict], change=None) -> dict:
    parts = context()
    if change:
        change(*parts)
    return a8.reconcile(records, RUN, *parts)


class DifferentialAuditTests(unittest.TestCase):
    def rejects(self, records: list[dict], fragment: str, change=None) -> None:
        rejected = reconcile(records, change)["rejected"]
        self.assertTrue(any(fragment in problem for problem in rejected), (fragment, rejected))

    def test_complete_corpus_leaves_only_the_side_effect_case_uncompared(self):
        result = reconcile(corpus())
        self.assertEqual([], result["rejected"])
        self.assertEqual({"uncompared": [f"{a8.SIDE_EFFECT_CASE}|external_side_effect_count"]}, result["pending"])

    def test_zero_records_duplicates_gaps_and_foreign_sessions_are_rejected(self):
        self.rejects([], "审计记录为零")
        self.rejects([*corpus(), record(1, "CASE-1")], "序号重复")
        self.rejects([r for r in corpus() if r["sequence"] != 2], "序号缺口")
        self.rejects([*corpus()[:-1], corpus()[-1] | {"session": "9" * 32}], "多个 session")
        self.rejects([*corpus()[:-1], corpus()[-1] | {"compilerModule": "9" * 32}], "多个 compilerModule")

    def test_malformed_records_are_rejected(self):
        for changes, fragment in (
                ({"mode": "Vm"}, "mode='Vm'"), ({"runId": "old"}, "runId='old'"), ({"schema": "x"}, "schema='x'"),
                ({"outcome": "skipped"}, "未知结论"), ({"typedLowering": False}, "不是一次真实的开关比较"),
                ({"dynamicDigest": "6" * 64}, "与摘要不符"), ({"typedDigest": None}, "缺少结果摘要"),
                ({"suppressed": True}, "未登记的差分抑制"), ({"caseId": "MIGRATED-Vm-0123456789ABCDEF"}, "其他模式"),
                ({"stderrSame": None}, "缺少执行状态"), ({"sourceDigest": ""}, "标识无效")):
            with self.subTest(fragment):
                records = corpus()
                records[0] |= changes
                self.rejects(records, fragment)

    def test_exclusion_reasons_are_exact(self):
        for reason, fragment in (("flaky", "未知排除原因"), (None, "未知排除原因"), ("differential_disabled", "未知排除原因"),
                                 ("external_side_effect_count", "未登记的副作用"), ("ambient_dynamic", "特化开启却声明")):
            with self.subTest(reason):
                records = corpus()
                records[0] = record(1, "CASE-1", "excluded", reason=reason)
                self.rejects(records, fragment)

    def test_missing_cases_are_rejected_even_when_sequences_are_contiguous(self):
        records = corpus()
        records[1] = record(2, "CASE-1")
        self.rejects(records, "审计次数少于执行证据: CASE-2")
        self.rejects(records, "用例没有审计记录: CASE-2", lambda e, i, v: v.pop())
        self.rejects(corpus(), "预期用例已从清单消失", lambda e, i, v: e["ilCaseIds"].append("GONE"))
        self.rejects(corpus(), "其他运行", lambda e, i, v: i.update(runId="old"))
        self.rejects(corpus(), "没有 IL 用例", lambda e, i, v: v.clear())
        records = corpus()
        records[2] = record(3, "CASE-1")
        self.rejects(records, f"必有的定向用例没有审计记录: {D1_FIRST}")

    def test_environment_gap_is_pending_only_when_the_base_did_not_execute_it(self):
        case = {"caseId": "CASE-PY", "modes": ["Il"], "environmentDependencies": ["python_runtime"]}

        def absent(expected, inventory, _):
            inventory["cases"].append(case)
            expected["ilCaseIds"].append("CASE-PY")
            expected["notExecutedInBase"].append("CASE-PY")
        self.assertEqual(["CASE-PY|python_runtime"], reconcile(corpus(), absent)["pending"]["environment"])
        self.rejects(corpus(), "用例没有审计记录: CASE-PY",
                     lambda e, i, v: (absent(e, i, v), e["notExecutedInBase"].clear()))

    def test_only_the_exact_d1_difference_is_approved(self):
        records = corpus()
        records[0] = different(1, "CASE-1", ("Succeeded", "1\n"), ("Succeeded", "2\n"))
        self.rejects(records, "未批准的差异: CASE-1")
        for typed, dynamic in ((("LanguageError", "", "Execute|TypeError|INDEX_ERROR|m"), ("Succeeded", "s\n")),
                               (("LanguageError", "", "Execute|TypeError|TYPE_ERROR|m"), ("Succeeded", "0\n")),
                               (("Succeeded", "0\n"), ("Succeeded", "s\n"))):
            records = corpus()
            records[2] = different(3, D1_FIRST, typed, dynamic, suppressed=True)
            self.rejects(records, f"未批准的差异: {D1_FIRST}")
        records = corpus()
        records[2] = record(3, D1_FIRST, suppressed=True)
        self.rejects(records, "D1 差异没有出现")
        records = corpus()
        records[2]["typedText"] += "x"
        self.rejects(records, "文本与摘要不符")

    def test_unresolved_outcomes_are_never_green(self):
        unstable = record(1, "CASE-1", "nondeterministic", dynamicDigest="6" * 64, typedRepeatDigest="7" * 64,
                          dynamicRepeatDigest="6" * 64)
        for replacement, key in ((unstable, "nondeterministic"),
                                 (record(1, "CASE-1", typedStatus="Timeout", dynamicStatus="Timeout"), "timeout"),
                                 (record(1, "CASE-1", stderrSame=False), "stderr"),
                                 (record(1, "CASE-1", dynamicPosition="1:1", typedPosition="2:2"), "position"),
                                 (record(1, "CASE-1", "excluded", reason="out_of_process"), "uncompared")):
            with self.subTest(key):
                result = reconcile([replacement, *corpus()[1:]])
                self.assertEqual([], result["rejected"])
                self.assertTrue(any("CASE-1" in item for item in result["pending"][key]))
        self.rejects([unstable | {"dynamicRepeatDigest": None}, *corpus()[1:]], "与摘要不符")

    def test_excluded_run_is_covered_only_by_the_same_source(self):
        extra = record(len(corpus()) + 1, "CASE-1", "excluded", reason="out_of_process")
        self.assertNotIn("CASE-1|out_of_process", reconcile([*corpus(), extra])["pending"]["uncompared"])
        other = extra | {"sourceDigest": "8" * 64}
        self.assertIn("CASE-1|out_of_process", reconcile([*corpus(), other])["pending"]["uncompared"])

    def test_accepted_exclusions_must_be_exact_and_used(self):
        result = reconcile(corpus())
        good = {"schema": a8.ACCEPTED_SCHEMA, "candidateSha": SHA, "decision": {"by": "维护者", "reference": "合成"},
                "entries": [{"caseId": a8.SIDE_EFFECT_CASE, "reason": "external_side_effect_count"}]}
        self.assertEqual({}, a8.apply_accepted(result, good, SHA)["pending"])
        for changes in ({"candidateSha": TREE}, {"decision": {}}, {"entries": good["entries"] * 2},
                        {"entries": [{"caseId": "CASE-1", "reason": "out_of_process"}]},
                        {"entries": [{"caseId": "CASE-1", "reason": "different"}]}):
            with self.subTest(changes), self.assertRaises(EvidenceError):
                a8.apply_accepted(result, good | changes, SHA)

    def test_jsonl_rejects_truncation_and_duplicate_keys(self):
        self.assertEqual([{"a": "\u2028"}], a8.parse_jsonl('{"a":"\u2028"}\n'.encode(), "x"))
        for payload in (b'{"a":1}', b'{"a":1,"a":2}\n', b"[]\n", b"{\n"):
            with self.subTest(payload), self.assertRaises(EvidenceError):
                a8.parse_jsonl(payload, "x")


def table(rows: dict[str, dict] | None = None, only: str | None = None) -> str:
    lines = ["| " + " | ".join(perf.HEADER) + " |", "|---|" + "---:|" * 9]
    for name in perf.SCENARIOS:
        if only not in (None, name):
            continue
        values = {"csharp": 1.0, "typed": 1.0, "alloc": 2000, "vm": 2.0, "object": "—", "object_alloc": "—"}
        if name == "CollectionList_10k":
            values |= {"object": 1.0, "object_alloc": 2000}
        values |= (rows or {}).get(name, {})
        lines.append(f"| {name} | {values['csharp']} | {values['typed']} | 1.00 | {values['alloc']} | 9 | 9 | {values['vm']} "
                     f"| {values['object']} | {values['object_alloc']} |")
    return "\n".join(lines) + "\n"


class PerformanceTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.out = Path(temporary.name)

    def build(self, override=lambda label: None) -> dict:
        """写出一份合成的完整测量目录。"""
        measured, clock = [], 100.0
        for step in perf.steps():
            label = step["label"]
            only = next((name for name in perf.PAIRED if label.startswith(name)), None)
            body = override(label) or ("1\nB4_OK\nIL Compile Time : 500.0ms\n" if label.startswith("cold") else table(only=only))
            log = self.out / f"{label}.log"
            log.write_text(json.dumps(step["command"], ensure_ascii=False) + "\n" + body + "\nexit=0\n", encoding="utf-8")
            measured.append(step | {"cwd": step["side"], "log": log.name, "sha256": common.sha256_file(log), "exitCode": 0,
                                    "start": clock, "end": clock + 1, "admission": {"busyPercent": 10.0}})
            clock += 2
        binaries = {side: {name: f"{side}{name}" for name in perf.BINARIES} for side in ("p0", "candidate")}
        manifest = {"schema": perf.SCHEMA, "status": "MEASURED", "p0Commit": perf.P0_COMMIT, "candidate": {"sha": SHA, "tree": TREE},
                    "host": {"h": 1}, "hostAfter": {"h": 1}, "binariesBefore": binaries, "binariesAfter": copy.deepcopy(binaries),
                    "steps": measured}
        self.save(manifest)
        return manifest

    def save(self, manifest: dict) -> None:
        common.write_json(self.out / "manifest.json", manifest)

    def gates(self) -> dict[str, str]:
        return perf.evaluate(self.out, SHA, TREE)["gates"]

    def test_plan_alternates_and_covers_every_original_run(self):
        labels = [step["label"] for step in perf.steps()]
        self.assertEqual(3 + 10 + 12, len(labels))
        self.assertEqual(["cold-0-p0", "cold-0-candidate", "cold-1-candidate", "cold-1-p0"], labels[3:7])
        self.assertEqual(11, len(perf.SCENARIOS))
        self.assertTrue(all("--no-cache" in s["command"] for s in perf.steps() if s["label"].startswith("cold")))

    def test_absent_evidence_is_pending_and_complete_evidence_passes(self):
        self.assertEqual({PENDING}, set(self.gates().values()))
        self.build()
        self.assertEqual({PASS}, set(self.gates().values()), perf.evaluate(self.out, SHA, TREE)["problems"])

    def test_every_steady_run_must_meet_the_original_limit(self):
        for name, change, gate in (
                ("ArithmeticLoop_50k", {"typed": 2.01}, "A1"), ("PolymorphicDispatch_10k", {"alloc": 4097}, "A1"),
                ("ObjectCreateAndField_10k", {"typed": 2.51}, "A2"), ("ObjectCreateAndField_10k", {"alloc": 404_097}, "A2"),
                ("CollectionList_10k", {"typed": 2.01}, "A3"), ("CollectionList_10k", {"alloc": 2201}, "A3"),
                ("ClosureCall_8Captures_50k", {"typed": 3.01}, "A4"), ("ClosureCreateAndCall_10k", {"typed": 2.01}, "A5"),
                ("ClosureCreateAndCall_10k", {"alloc": 2_000_001}, "A5")):
            with self.subTest(name=name, change=change):
                self.build(lambda label: table({name: change}) if label == "steady-1" else None)
                gates = self.gates()
                self.assertEqual(FAIL, gates.pop(gate))
                self.assertEqual({PASS}, set(gates.values()))

    def test_a2_counts_raw_allocation_in_every_run(self):
        for size, expected in ((400_000, PASS), (400_001, FAIL), (402_064, FAIL)):
            with self.subTest(size=size):
                self.build(lambda label: table({"ObjectCreateAndField_10k": {"alloc": size}}) if label == "steady-1" else None)
                self.assertEqual(expected, self.gates()["A2"])

    def test_paired_gates_use_the_median_and_ten_percent(self):
        name = perf.PAIRED[0]
        self.build(lambda label: table({name: {"typed": 1.11}}, name) if label in (f"{name}-0-candidate", f"{name}-1-candidate") else None)
        self.assertEqual(FAIL, self.gates()["A6"])
        self.build(lambda label: table({name: {"typed": 1.11}}, name) if label == f"{name}-0-candidate" else None)
        self.assertEqual(PASS, self.gates()["A6"])
        self.build(lambda label: table({name: {"alloc": 2001}}, name) if label.startswith(name) and label.endswith("candidate") else None)
        self.assertEqual(FAIL, self.gates()["A6"])
        self.build(lambda label: "1\nB4_OK\nIL Compile Time : 551ms\n" if label.startswith("cold") and label.endswith("candidate") else None)
        self.assertEqual(FAIL, self.gates()["A7"])

    def test_tampered_or_mismatched_evidence_is_invalid(self):
        def swap(m):
            m["steps"][3], m["steps"][4] = m["steps"][4], m["steps"][3]
        for label, change in (
                ("候选", lambda m: m.update(candidate={"sha": TREE, "tree": TREE})), ("P0", lambda m: m.update(p0Commit=SHA)),
                ("主机", lambda m: m.update(hostAfter={"h": 2})), ("状态", lambda m: m.update(status="BLOCKED")),
                ("程序变化", lambda m: m["binariesAfter"]["p0"].popitem()), ("缺步骤", lambda m: m["steps"].pop()), ("顺序", swap),
                ("相同编译器", lambda m: m.update(binariesBefore={s: dict.fromkeys(perf.BINARIES, "x") for s in ("p0", "candidate")},
                                              binariesAfter={s: dict.fromkeys(perf.BINARIES, "x") for s in ("p0", "candidate")})),
                ("负载", lambda m: m["steps"][0]["admission"].update(busyPercent=125.0)), ("摘要", lambda m: m["steps"][0].update(sha256="0")),
                ("退出码", lambda m: m["steps"][0].update(exitCode=1)), ("重叠", lambda m: m["steps"][1].update(start=100.0))):
            with self.subTest(label):
                manifest = self.build()
                change(manifest)
                self.save(manifest)
                self.assertEqual({INVALID}, set(self.gates().values()))

    def test_incomplete_or_nonsense_logs_are_invalid(self):
        for label, body in (("steady-0", table(only="StringConcat_2k")), ("steady-0", table() + table()), ("steady-0", "no table"),
                            ("steady-0", table({"StringConcat_2k": {"typed": "nan"}})), ("steady-0", table({"StringConcat_2k": {"typed": 0}})),
                            ("cold-0-p0", "B4_OK\n"), ("cold-0-p0", "other\nB4_OK\nIL Compile Time : 1ms\n")):
            with self.subTest(label=label, body=body[:20]):
                self.build(lambda current: body if current == label else None)
                self.assertEqual({INVALID}, set(self.gates().values()))


def trx(names: list[str], outcome: str = "Passed", total: int | None = None) -> bytes:
    rows = "".join(f'<UnitTestResult testName="{n}" outcome="{outcome}" executionId="{n}-{i}" />' for i, n in enumerate(names))
    return (f'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{rows}</Results><ResultSummary>'
            f'<Counters total="{len(names) if total is None else total}" /></ResultSummary></TestRun>').encode()


class AcceptanceTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)

    def run_dir(self, payload: bytes = trx(["N.C.a", "N.C.a", "N.C.b"]), **plan) -> Path:
        directory = self.root / "run"
        (directory / "Parser").mkdir(parents=True, exist_ok=True)
        (directory / "Parser" / "results.trx").write_bytes(payload)
        common.write_json(directory / "run-plan.json", {
            "runId": RUN, "gitHead": SHA, "gitStatus": [], "profile": "default", "gate": "strict", "configuration": "Release",
            "projects": ["Parser"], "runsettings": "tests/RunSettings/default.runsettings"} | plan)
        common.write_json(directory / "summary.json", {"runId": RUN} | {key: [] for key in (
            "failures", "knownFailures", "knownDefectRecovered", "skippedFailures", "infrastructureErrors", "emptyProjects")})
        return directory

    def problems(self, *args, expected=None, **plan) -> list[str]:
        return common.check_run(self.run_dir(*args, **plan), SHA, "default", "strict", ["Parser"], expected)[2]

    def test_run_identity_outcomes_and_method_counts(self):
        self.assertEqual([], self.problems(expected={"Parser": {"N.C.a": 2, "N.C.b": 1}}))
        self.assertIn("测试减少 N.C.b 2 -> 1", self.problems(expected={"Parser": {"N.C.b": 2}})[0])
        for args, plan, fragment in (((), {"gitHead": TREE}, "gitHead"), ((), {"gitStatus": [" M x"]}, "gitStatus"),
                                     ((), {"gate": "pr"}, "gate"), ((), {"profile": "performance"}, "profile"),
                                     ((trx([]),), {}, "零发现"), ((trx(["a"], total=2),), {}, "计数"),
                                     ((trx(["a"], "NotExecuted"),), {}, "NotExecuted"), ((b"<!DOCTYPE x>",), {}, "DTD")):
            with self.subTest(fragment):
                self.assertTrue(any(fragment in problem for problem in self.problems(*args, **plan)))

    def test_strict_errors_separate_registered_items_from_real_failures(self):
        known = ["严格档不允许 KnownFailure: X [Il] (f:1)", "严格档不接受等待清洁基线的模式: Y [Vm] (f:2)",
                 "严格档不接受待裁定用例: Z [Il] (f:3)", "严格档存在 25 个覆盖缺口"]
        status, detail = acceptance.classify_strict(known, 1)
        self.assertEqual((FAIL, 4), (status, len(detail[0])))
        self.assertEqual(PASS, acceptance.classify_strict([], 0)[0])
        with self.assertRaises(acceptance.GateFailure):
            acceptance.classify_strict([*known, "执行失败: X [Il]"], 1)
        for errors, code in (([], 1), (known, 0)):
            with self.assertRaises(EvidenceError):
                acceptance.classify_strict(errors, code)

    def test_pr_gate_decides_a9_while_strict_is_recorded_separately(self):
        verifier = self.verifier()
        verifier.inspect = lambda: None
        verifier.measured = lambda: {"gates": {f"A{i}": PASS for i in range(1, 8)}, "scenarios": [], "problems": []}
        verifier.differential = lambda: (PASS, [])
        verifier.default_pr = lambda: (PASS, [])
        known = ["严格档存在 24 个覆盖缺口"]
        verifier.default_strict = lambda: acceptance.classify_strict(known, 1)
        verifier.performance = lambda: (PASS, [])
        verifier.verify_dll = lambda: (PASS, [])
        verifier.dev_check = lambda: (PASS, [])
        verifier.file_size = lambda: (PASS, [])
        with mock.patch.object(acceptance, "APPROVED_STRICT_SHA256", common.sha256_bytes(known[0].encode())):
            result = verifier.verify()
        self.assertEqual(PASS, result["mainGates"]["A9"])
        self.assertEqual(FAIL, result["gates"]["A9.default-strict"]["status"])
        self.assertEqual(24, result["gates"]["A9.default-strict"]["detail"][0]["既有覆盖缺口"])
        for errors, code, expected in ((known, 1, FAIL), (known, 0, INVALID), (["执行失败: X [Il]"], 1, FAIL)):
            verifier.default_strict = lambda: acceptance.classify_strict(errors, code)
            self.assertEqual(expected, verifier.verify()["mainGates"]["A9"])
        verifier.default_strict = lambda: (PENDING, [])
        self.assertEqual(PENDING, verifier.verify()["mainGates"]["A9"])
        verifier.default_pr = lambda: (FAIL, ["real failure"])
        verifier.default_strict = lambda: (PASS, [])
        result = verifier.verify()
        self.assertEqual(FAIL, result["mainGates"]["A9"])

    def test_default_strict_checks_gap_consistency_and_approved_baselines(self):
        verifier = self.verifier()
        verifier.default_rows = lambda: ({"runId": RUN}, {})
        out = verifier.root / "out"
        coverage_path = verifier.root / "conformance-artifacts" / "coverage.json"
        gaps_path = verifier.root / "tests/Catalog/coverage-gaps.json"
        gaps_path.parent.mkdir(parents=True)
        gaps_path.write_text('{"gaps": []}\n', encoding="utf-8")
        common.write_json(out / "step-default-strict.json", {"exitCode": 1})

        def write_coverage(errors: list[str], gap: int) -> None:
            coverage = {"runId": RUN, "strict": True, "errors": errors, "scenarios": {"total": {"gap": gap}}}
            common.write_json(out / "default-strict-coverage.json", coverage)
            coverage_path.parent.mkdir(parents=True, exist_ok=True)
            coverage_path.write_bytes((out / "default-strict-coverage.json").read_bytes())

        errors = ["严格档存在 24 个覆盖缺口"]
        write_coverage(errors, 24)
        approved = common.sha256_bytes(errors[0].encode())
        with mock.patch.object(acceptance, "APPROVED_STRICT_SHA256", approved):
            with mock.patch.object(acceptance, "APPROVED_GAPS_SHA256", "0" * 64):
                status, detail = verifier.default_strict()
                self.assertEqual(FAIL, status)
                self.assertIn("覆盖缺口清单与批准版本不同", detail[-1])
            with mock.patch.object(acceptance, "APPROVED_GAPS_SHA256", common.sha256_file(gaps_path)):
                self.assertEqual(acceptance.REGISTERED_ONLY, verifier.default_strict()[0])

        with mock.patch.object(acceptance, "APPROVED_STRICT_SHA256", approved):
            write_coverage(errors, 25)
            with self.assertRaisesRegex(EvidenceError, "严格档覆盖缺口数与场景统计不一致"):
                verifier.default_strict()
            write_coverage([], 0)
            common.write_json(out / "step-default-strict.json", {"exitCode": 0})
            self.assertEqual((PASS, ["严格档零错误"]), verifier.default_strict())
            write_coverage([], 1)
            with self.assertRaisesRegex(EvidenceError, "严格档覆盖缺口数与场景统计不一致"):
                verifier.default_strict()

    def test_file_size_uses_first_parent_and_modified_blobs(self):
        verifier = self.verifier()
        root = verifier.root
        (root / "tests/Catalog").mkdir(parents=True)
        large = "Old8Lang.VirtualMachine/VM/VirtualMachine.Core.FrameLoopAndBuffers.cs"
        (root / large).parent.mkdir(parents=True)
        (root / large).write_text("\n" * 1394, encoding="utf-8")
        added = "Added.cs"
        (root / added).write_text("\n" * 700, encoding="utf-8")
        common.write_json(root / "tests/Catalog/legacy-large-files.json", {"entries": [
            {"path": large, "lines": 1442}, {"path": added, "lines": 700}]})
        sha, first_parent = verifier.candidate["sha"], "c" * 40
        calls = []

        def fake_git(_root, *args, changed=b""):
            calls.append(args)
            if args[:2] == ("rev-parse", "--is-inside-work-tree"):
                return b"true"
            if args[:2] == ("rev-list", "--parents"):
                return f"{sha} {first_parent}\n".encode()
            if args[:1] == ("diff",):
                self.assertIn("--diff-filter=M", args)
                self.assertIn(verifier._size_base or first_parent, args)
                return changed
            if args[:1] == ("show",):
                return b"x\n" * 1393
            raise AssertionError(args)

        with mock.patch.object(common, "git", side_effect=fake_git):
            self.assertEqual(PASS, verifier.file_size()[0])
        self.assertFalse(any(call[0] == "show" for call in calls))

        verifier._size_base = "d" * 40
        calls.clear()
        with mock.patch.object(common, "git", side_effect=lambda _root, *args: fake_git(_root, *args,
                                                                                         changed=f"{large}\0".encode())):
            with self.assertRaisesRegex(acceptance.GateFailure, "存量 ≥800 行文件增长"):
                verifier.file_size()
        self.assertIn(("show", f"dddddddddddddddddddddddddddddddddddddddd:{large}"), calls)

    def test_file_scan_under_artifacts_rejects_empty_and_oversized(self):
        verifier = self.verifier()
        root = verifier.root = self.root / "artifacts" / "candidate"
        (root / "tests/Catalog").mkdir(parents=True)
        common.write_json(root / "tests/Catalog/legacy-large-files.json", {"entries": []})
        with mock.patch.object(common, "git", return_value=b"true"):
            with self.assertRaises(EvidenceError):
                verifier.file_size()
            (root / "New.cs").write_text("\n" * 601)
            with self.assertRaisesRegex(acceptance.GateFailure, "New.cs"):
                verifier.file_size()

    def verifier(self) -> acceptance.Verifier:
        expected = self.root / "expected.json"
        common.write_json(expected, {"schema": a8.EXPECTED_SCHEMA, "gitHead": acceptance.BASE_COMMIT, "runId": "1",
                                     "artifactSha256": "0", "ilCaseIds": ["x"], "notExecutedInBase": [], "testMethods": {}})
        return acceptance.Verifier(acceptance.argparse.Namespace(
            out=self.root / "out", root=self.root, candidate_sha=SHA, candidate_tree=TREE, run_id=RUN, expected=expected,
            perf_out=None, a8_accepted=None))

    def test_empty_evidence_is_pending_everywhere_and_never_passes(self):
        result = self.verifier().verify()
        size = result["gates"].pop("A9.file-size")  # 合成目录不是 git 仓库
        self.assertEqual(INVALID, size["status"])
        self.assertEqual({PENDING}, {gate["status"] for gate in result["gates"].values()})
        self.assertEqual({f"A{i}" for i in range(1, 9)}, {name for name in result["gates"] if "." not in name})
        self.assertNotEqual(PASS, result["overall"])

    def test_step_record_is_bound_to_candidate_command_log_and_exit_code(self):
        out = self.root / "out"
        command = acceptance.steps(RUN, out.resolve())["dev-check"]["command"]
        log = out / "dev-check.log"

        def write(**changes):
            out.mkdir(exist_ok=True)
            log.write_text("开发自检通过。\nexit=0\n", encoding="utf-8")
            common.write_json(out / "step-dev-check.json", {
                "candidate": {"sha": SHA, "tree": TREE}, "runId": RUN, "command": command, "environment": {}, "log": log.name,
                "sha256": common.sha256_file(log), "exitCode": 0} | changes)
        write()
        self.assertIn("开发自检通过。", self.verifier().step("dev-check"))
        for changes in ({"candidate": {"sha": TREE, "tree": TREE}}, {"command": ["true"]}, {"sha256": "0"}, {"environment": {"X": "1"}}):
            write(**changes)
            with self.subTest(changes), self.assertRaises(EvidenceError):
                self.verifier().step("dev-check")
        write(exitCode=1)
        with self.assertRaises(acceptance.GateFailure):
            self.verifier().step("dev-check")

    def test_execution_requires_explicit_authorisation(self):
        arguments = ["x", "exec", "--run-id", RUN, "--out", str(self.root / "o"), "--root", str(self.root), "--candidate-sha", SHA,
                     "--candidate-tree", TREE, "--step", "build", "--lock", str(self.root / "none.lock")]
        with contextlib.redirect_stderr(io.StringIO()), mock.patch.object(common.subprocess, "call") as call:
            for extra in ([], ["--execute"]):
                with mock.patch.object(sys, "argv", arguments + extra):
                    self.assertEqual(2, acceptance.main())
            call.assert_not_called()
        self.assertFalse((self.root / "none.lock").exists())

    def test_lock_is_nonblocking_and_load_limit_is_not_lowered(self):
        lock = self.root / "l.lock"
        lock.touch()
        with lock.open("r+") as holder:
            fcntl.flock(holder, fcntl.LOCK_EX)
            with self.assertRaisesRegex(EvidenceError, "BLOCKED_LOCK"), common.shared_lock(lock):
                self.fail("不应取得锁")
        samples = iter([300.0, 125.0, 124.9])
        state = common.admit(lambda: {"busyPercent": next(samples)}, lambda _: None)
        self.assertEqual(3, state["attempts"])
        with self.assertRaisesRegex(EvidenceError, "BLOCKED_LOAD"):
            common.admit(lambda: {"busyPercent": 125.0}, lambda _: None)


if __name__ == "__main__":
    unittest.main()
