#!/usr/bin/env python3
"""platform 档离线模拟：固定三角色 default/PR 端到端、上游/输入绑定与 strict 兼容。"""
from __future__ import annotations

import inspect
import io
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import threading
import time
import types
import unittest
from pathlib import Path
from unittest import mock

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parents[1]
for entry in (TOOLS, TOOLS / "fixtures" / "cloud_acceptance"):
    if str(entry) not in sys.path:
        sys.path.append(str(entry))

import check_layout  # noqa: E402
import cloud_acceptance  # noqa: E402
import cloud_acceptance_platform  # noqa: E402
import cloud_acceptance_process  # noqa: E402
import cloud_acceptance_windows  # noqa: E402
import cloud_evidence_platform  # noqa: E402
import platform_harness as h  # noqa: E402
from platform_harness import PlatformRun, PlatformSandbox  # noqa: E402
from test_cloud_acceptance import (Runner as StrictRunner, DEFAULT_GAPS, DEFAULT_REGISTERED,
                                   baseline_document, ledger_document)  # noqa: E402

WORKFLOW = REPO / ".github" / "workflows" / "cloud-acceptance.yml"
KNOWN_ENTRY = {
    "defectId": "CMD-900", "caseId": "SYN-A", "mode": "Il", "stage": "Observe",
    "assertionId": "stdout", "failureContains": ["stdout mismatch fixture"],
}
RUNTIME_ENTRY = {
    "defectId": "CMD-900", "testId": "Old8Lang.Tests.Backends.Area.KnownFailureFixture.Test",
    "platforms": ["linux-x86_64", "win32-amd64", "darwin-arm64", "darwin-x86_64"],
    "assertionId": "test", "failurePattern": "fixture known failure",
}
PARAM_TEST_BAD = 'Old8Lang.Tests.Backends.Area.KnownFailureFixture.TheoryCase(mode: "bad")'
PARAM_TEST_FQN = "Old8Lang.Tests.Backends.Area.KnownFailureFixture.TheoryCase"
PARAM_RUNTIME_ENTRY = {
    "defectId": "CMD-900", "testId": PARAM_TEST_BAD,
    "platforms": ["linux-x86_64", "win32-amd64", "darwin-arm64", "darwin-x86_64"],
    "assertionId": "test", "failurePattern": "parameterized failure",
}


def known_files(entries=(), conformance=()) -> dict[str, str]:
    return {"tests/Catalog/known-defects.json": json.dumps({
        "entries": list(entries), "skippedEntries": [], "conformanceEntries": list(conformance)})}


class PlatformAcceptanceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.sandbox = PlatformSandbox(Path(cls.temp.name).resolve())

    def platform_run(self, scenario: str = "good", files: dict[str, str] | None = None, **kwargs) -> PlatformRun:
        inputs = self.sandbox.platform_inputs(scenario, files)
        if files:
            inputs = h.approve_gate_review(self.sandbox, inputs)
        run = PlatformRun(self.sandbox, inputs, **kwargs).execute()
        return run.verify_platform()

    def assert_rejected(self, run: PlatformRun, message: str) -> None:
        self.assertEqual(1, run.verify.returncode, run.verify.stdout + run.verify.stderr)
        self.assertEqual("rejected", run.verdict.get("decision"), run.verdict)
        haystack = "\n".join(run.verdict.get("problems", [])) + run.verify.stderr
        self.assertIn(message, haystack)

    def test_default_runs_only_linux_and_full_requires_special_evidence(self):
        inputs = self.sandbox.platform_inputs("good")
        inputs["O8_PROFILE"] = "default"
        run = PlatformRun(self.sandbox, inputs, skip_roles=("windows", "macos")).execute().verify_platform()
        self.assertEqual("accepted", run.verdict["decision"], run.verdict.get("problems"))
        self.assertEqual(["linux"], run.verdict["identity"]["platforms"])
        files = {"tests/Catalog/coverage-gaps.json": baseline_document([])}
        inputs = self.sandbox.platform_inputs("strict-complete", files)
        inputs["O8_PROFILE"] = "full"
        inputs = h.approve_gate_review(self.sandbox, inputs)
        run = PlatformRun(self.sandbox, inputs).execute().verify_platform()
        self.assert_rejected(run, "performance 上游 RESULT")
        self.assert_rejected(run, "soak 上游 RESULT")

    def test_timeout_probe_never_accepts_even_complete_green_evidence(self):
        inputs = self.sandbox.platform_inputs("good")
        inputs.update(O8_PROFILE="default", O8_TIMEOUT_PROBE="true")
        run = PlatformRun(self.sandbox, inputs, skip_roles=("windows", "macos")).execute().verify_platform()
        self.assertEqual(0, run.workers["linux"]["gate"].returncode)
        self.assert_rejected(run, "原生超时探针仅核验拒绝路径")
        self.assertEqual(True, run.verdict["identity"]["timeoutProbe"])
        self.assertEqual("default 原生硬超时负例", run.verdict["scope"]["covers"])

    def test_platform_strict_requires_complete_correct_evidence(self):
        files = {"tests/Catalog/coverage-gaps.json": baseline_document([])}
        inputs = self.sandbox.platform_inputs("strict-complete", files)
        inputs["O8_PROFILE"] = "platform-strict"
        inputs = h.approve_gate_review(self.sandbox, inputs)
        run = PlatformRun(self.sandbox, inputs).execute().verify_platform()
        self.assertEqual("accepted", run.verdict["decision"], run.verdict.get("problems"))
        for role in ("linux", "windows", "macos"):
            context = json.loads((run.workers[role]["evidence"] / "context.json").read_text())
            self.assertEqual("platform-strict", context["identity"]["profile"])
            self.assertEqual({"python_runtime": True}, context["environmentProbe"])

    def test_platform_strict_rejects_registered_failure_and_deferred_case(self):
        for scenario, files, fragment in (
            ("known-failure", known_files(conformance=[KNOWN_ENTRY]), "KnownFailure"),
            ("deferred", None, "延期"),
        ):
            inputs = self.sandbox.platform_inputs(scenario, files)
            inputs["O8_PROFILE"] = "platform-strict"
            if files:
                inputs = h.approve_gate_review(self.sandbox, inputs)
            run = PlatformRun(self.sandbox, inputs).execute().verify_platform()
            self.assert_rejected(run, fragment)

    def test_three_platforms_accepted_with_bound_identity_and_artifacts(self):
        run = self.platform_run()
        self.assertEqual((0, 0, 0), (run.validate.returncode, run.workers["linux"]["gate"].returncode,
                                     run.verify.returncode))
        self.assertEqual("accepted", run.verdict["decision"], run.verdict["problems"])
        self.assertEqual("platform", run.verdict["identity"]["profile"])
        self.assertEqual(list(h.ROLES), run.verdict["identity"]["platforms"])
        expected = {"linux": "linux-x86_64", "windows": "win32-amd64", "macos": "darwin-arm64"}
        for role, platform_id in expected.items():
            platform_facts = run.verdict["facts"]["platforms"][role]
            self.assertEqual(platform_id, platform_facts["identity"]["platform"])
            self.assertEqual(role, platform_facts["identity"]["platformRole"])
            self.assertEqual(14, platform_facts["facts"]["total"])
            self.assertIs(False, platform_facts["facts"]["environmentProbe"]["python_runtime"])
            self.assertEqual(platform_id, platform_facts["facts"]["environment"]["platformId"])
        artifacts = run.verdict["artifacts"]
        self.assertEqual(3, len({artifacts[role]["id"] for role in h.ROLES}))
        self.assertEqual(3, len({artifacts[role]["digest"] for role in h.ROLES}))
        self.assertIs(False, run.verdict["scope"]["authorizesMerge"])
        self.assertIn("strict 门禁", run.verdict["scope"]["notCovered"])
        self.assertIn("性能", run.verdict["scope"]["notCovered"])

    def test_macos_x64_arch_is_recorded_and_linux_arm_rejected(self):
        inputs = self.sandbox.platform_inputs("good")
        run = PlatformRun(self.sandbox, inputs, worker_env_overrides={"macos": {"RUNNER_ARCH": "X64"}}).execute()
        run.verify_platform()
        self.assertEqual("accepted", run.verdict["decision"], run.verdict["problems"])
        mac = run.verdict["facts"]["platforms"]["macos"]
        self.assertEqual("darwin-x86_64", mac["identity"]["platform"])
        self.assertEqual("X64", mac["identity"]["runnerArch"])
        bad = PlatformRun(self.sandbox, inputs, worker_env_overrides={"linux": {"RUNNER_ARCH": "ARM64"}}).execute()
        bad.verify_platform()
        self.assertNotEqual(0, bad.workers["linux"]["context"].returncode)
        self.assertIn("Linux X64", bad.workers["linux"]["context"].stderr)
        self.assert_rejected(bad, "platform-linux 结论为 failure")

    def test_pr_tolerant_outcomes_require_registration(self):
        accepted = self.platform_run("known-failure", known_files(conformance=[KNOWN_ENTRY]))
        self.assertEqual("accepted", accepted.verdict["decision"], accepted.verdict["problems"])
        self.assertEqual(1, accepted.verdict["facts"]["platforms"]["linux"]["facts"]["contract"]["knownFailures"])
        self.assert_rejected(self.platform_run("known-failure"), "KnownFailure 表现与登记基线不一致或未登记")
        self.assert_rejected(self.platform_run("unknown-known-failure", known_files()),
                             "KnownFailure 表现与登记基线不一致或未登记")
        self.assert_rejected(self.platform_run("forged-recovered", known_files(conformance=[KNOWN_ENTRY])),
                             "PR 不接受已修复缺陷记录")
        self.assert_rejected(self.platform_run("forged-undecided"), "Undecided 未精确登记待裁定问题")
        # Synthetic fixture models a gap that ALREADY exists in baseline/master, not added by candidate.
        with tempfile.TemporaryDirectory() as awaiting_tmp:
            awaiting_sandbox = PlatformSandbox(
                Path(awaiting_tmp).resolve(), initial_gaps=[*DEFAULT_GAPS, "SYN-A:normal"])
            awaiting_inputs = awaiting_sandbox.platform_inputs("awaiting")
            awaiting = PlatformRun(awaiting_sandbox, awaiting_inputs).execute().verify_platform()
            self.assertEqual("accepted", awaiting.verdict["decision"], awaiting.verdict["problems"])
        undecided = self.platform_run("undecided")
        self.assertEqual("accepted", undecided.verdict["decision"], undecided.verdict["problems"])
        runtime = self.platform_run("runtime-known-failure", known_files(entries=[RUNTIME_ENTRY]))
        self.assertEqual("accepted", runtime.verdict["decision"], runtime.verdict["problems"])
        self.assertIn("Backends: Old8Lang.Tests.Backends.Area.KnownFailureFixture.Test [CMD-900]",
                      runtime.verdict["facts"]["platforms"]["linux"]["facts"]["knownFailures"])
        self.assert_rejected(self.platform_run("runtime-known-failure"), "失败未精确登记")
        self.assert_rejected(
            self.platform_run("runtime-known-failure", known_files(entries=[{
                **RUNTIME_ENTRY, "platforms": ["linux-x86_64"]}])),
            "失败未精确登记")
        self.assert_rejected(
            self.platform_run("runtime-known-failure-changed", known_files(entries=[RUNTIME_ENTRY])),
            "失败未精确登记")
        self.assert_rejected(
            self.platform_run("runtime-known-recovered", known_files(entries=[{
                **RUNTIME_ENTRY, "testId": "Old8Lang.Tests.Backends.Area.RecoveredFixture.Test",
                "failurePattern": "anything"}])),
            "KnownDefectRecovered")

    def test_windows_runsettings_exact_path(self):
        run = self.platform_run()
        self.assertEqual(
            r"tests\RunSettings\default.runsettings",
            json.loads((run.evidence / "windows" / "run" / "run-plan.json").read_text(encoding="utf-8"))["runsettings"],
        )
        for role in ("linux", "macos"):
            self.assertEqual(
                "tests/RunSettings/default.runsettings",
                json.loads((run.evidence / role / "run" / "run-plan.json").read_text(encoding="utf-8"))["runsettings"],
            )
        self.assertEqual("accepted", run.verdict["decision"], run.verdict.get("problems"))

        def set_runsettings(role: str, value: str):
            def mutate(root: Path) -> None:
                path = root / role / "run" / "run-plan.json"
                plan = json.loads(path.read_text(encoding="utf-8"))
                plan["runsettings"] = value
                path.write_text(json.dumps(plan, ensure_ascii=False), encoding="utf-8")
            return mutate

        posix_result, posix_verdict = run.mutated_verify(
            set_runsettings("windows", "tests/RunSettings/default.runsettings"))
        self.assertEqual(0, posix_result.returncode, posix_verdict)
        self.assertEqual("accepted", posix_verdict.get("decision"), posix_verdict.get("problems"))

        rejected_cases = [
            ("windows", r"..\tests\RunSettings\default.runsettings"),
            ("windows", r"tests\RunSettings\..\RunSettings\default.runsettings"),
            ("windows", r"C:\repo\tests\RunSettings\default.runsettings"),
            ("windows", r"\\server\share\tests\RunSettings\default.runsettings"),
            ("windows", r".\tests\RunSettings\default.runsettings"),
            ("windows", r"tests\RunSettings\sub\default.runsettings"),
            ("windows", r"tests/RunSettings\default.runsettings"),
            ("windows", r"tests\RunSettings/default.runsettings"),
            ("windows", r" tests\RunSettings\default.runsettings"),
            ("windows", r"tests\RunSettings\default.runsettings "),
            ("windows", r"tests\RunSettings\other.runsettings"),
            ("windows", r"tests\runsettings\default.runsettings"),
            ("linux", r"tests\RunSettings\default.runsettings"),
            ("macos", r"tests\RunSettings\default.runsettings"),
        ]
        for role, bad_path in rejected_cases:
            with self.subTest(role=role, runsettings=bad_path):
                result, verdict = run.mutated_verify(set_runsettings(role, bad_path))
                self.assertEqual(1, result.returncode, verdict)
                self.assertEqual("rejected", verdict.get("decision"), verdict)
                self.assertIn(f"platform-{role}: 计划 runsettings 不符", "\n".join(verdict.get("problems", [])))

    def test_runtime_trx_outcome_for_registered_failures(self):
        exact_run = self.platform_run(
            "runtime-known-failure-parameterized", known_files(entries=[PARAM_RUNTIME_ENTRY]))
        backends_trx = (exact_run.evidence / "linux" / "run" / "Backends" / "results.trx").read_text(encoding="utf-8")
        self.assertIn('<ResultSummary outcome="Failed">', backends_trx)
        self.assertEqual("accepted", exact_run.verdict["decision"], exact_run.verdict.get("problems"))
        self.assertIn(f"Backends: {PARAM_TEST_BAD} [CMD-900]",
                      exact_run.verdict["facts"]["platforms"]["linux"]["facts"]["knownFailures"])

        fqn_run = self.platform_run(
            "runtime-known-failure-parameterized",
            known_files(entries=[{**PARAM_RUNTIME_ENTRY, "testId": PARAM_TEST_FQN}]),
        )
        self.assertEqual("accepted", fqn_run.verdict["decision"], fqn_run.verdict.get("problems"))

        def replace_trx(project: str, old: str, new: str):
            def mutate(root: Path) -> None:
                path = root / "linux" / "run" / project / "results.trx"
                text = path.read_text(encoding="utf-8")
                assert old in text, f"missing fixture snippet: {old}"
                path.write_text(text.replace(old, new, 1), encoding="utf-8")
            return mutate

        def mutate_wrong_param(root: Path) -> None:
            trx_path = root / "linux" / "run" / "Backends" / "results.trx"
            trx_path.write_text(
                trx_path.read_text(encoding="utf-8").replace(
                    'TheoryCase(mode: &quot;bad&quot;)', 'TheoryCase(mode: &quot;other&quot;)'),
                encoding="utf-8",
            )
            summary_path = root / "linux" / "run" / "summary.json"
            summary = json.loads(summary_path.read_text(encoding="utf-8"))
            summary["knownFailures"] = [item.replace('mode: "bad"', 'mode: "other"') for item in summary["knownFailures"]]
            summary_path.write_text(json.dumps(summary, ensure_ascii=False), encoding="utf-8")

        def mutate_recovered_row(root: Path) -> None:
            trx_path = root / "linux" / "run" / "Backends" / "results.trx"
            text = trx_path.read_text(encoding="utf-8")
            text = text.replace(
                'outcome="Failed"><Output><ErrorInfo><Message>fixture parameterized failure detail</Message>'
                '</ErrorInfo></Output>',
                'outcome="Passed">',
            )
            text = text.replace('<ResultSummary outcome="Failed">', '<ResultSummary outcome="Completed">')
            text = text.replace('passed="3" failed="1"', 'passed="4" failed="0"')
            trx_path.write_text(text, encoding="utf-8")
            summary_path = root / "linux" / "run" / "summary.json"
            summary = json.loads(summary_path.read_text(encoding="utf-8"))
            summary["knownFailures"] = []
            summary["projects"]["Backends"].update(exitCode=0, passed=4, failed=0, knownFailure=0)
            summary_path.write_text(json.dumps(summary, ensure_ascii=False), encoding="utf-8")

        def mutate_conformance_failed(root: Path) -> None:
            trx_path = root / "linux" / "run" / "Conformance" / "results.trx"
            text = trx_path.read_text(encoding="utf-8")
            text = text.replace(
                'outcome="Passed"></UnitTestResult>',
                'outcome="Failed"><Output><ErrorInfo><Message>conformance fail</Message></ErrorInfo></Output></UnitTestResult>',
                1,
            )
            text = text.replace('<ResultSummary outcome="Completed">', '<ResultSummary outcome="Failed">')
            text = text.replace('passed="2" failed="0"', 'passed="1" failed="1"')
            trx_path.write_text(text, encoding="utf-8")

        def mutate_summary_mismatch(root: Path) -> None:
            summary_path = root / "linux" / "run" / "summary.json"
            summary = json.loads(summary_path.read_text(encoding="utf-8"))
            summary["projects"]["Backends"]["knownFailure"] = 0
            summary["projects"]["Backends"]["unregisteredFailure"] = 1
            summary_path.write_text(json.dumps(summary, ensure_ascii=False), encoding="utf-8")

        mutations = [
            ("abnormal-warning", replace_trx("Backends", '<ResultSummary outcome="Failed">', '<ResultSummary outcome="Warning">'), "Backends TRX 结论"),
            ("abnormal-aborted", replace_trx("Backends", '<ResultSummary outcome="Failed">', '<ResultSummary outcome="Aborted">'), "Backends TRX 结论"),
            ("completed-with-failure", replace_trx("Backends", '<ResultSummary outcome="Failed">', '<ResultSummary outcome="Completed">'), "Backends TRX 结论"),
            ("zero-failure-failed-summary", replace_trx("Parser", '<ResultSummary outcome="Completed">', '<ResultSummary outcome="Failed">'), "Parser TRX 结论"),
            ("conformance-failed-summary", replace_trx("Conformance", '<ResultSummary outcome="Completed">', '<ResultSummary outcome="Failed">'), "Conformance TRX 结论"),
            ("conformance-failed-row", mutate_conformance_failed, "Conformance TRX 含失败行"),
            ("counters-mismatch", replace_trx("Backends", 'passed="3" failed="1"', 'passed="4" failed="0"'), "Backends TRX Counters"),
            ("skipped-row", replace_trx("Backends", 'outcome="Passed"', 'outcome="NotExecuted"'), "含非终态/跳过结果"),
            ("wrong-parameter-row", mutate_wrong_param, "失败未精确登记"),
            ("wrong-pattern", replace_trx("Backends", "fixture parameterized failure detail", "unrelated error detail"), "失败未精确登记"),
            ("missing-message", replace_trx("Backends", "fixture parameterized failure detail", "   "), "缺少失败信息"),
            ("recovered-exact-row", mutate_recovered_row, "KnownDefectRecovered"),
            ("summary-mismatch", mutate_summary_mismatch, "Backends summary knownFailure"),
        ]
        for label, mutator, expected_error in mutations:
            with self.subTest(case=label):
                result, verdict = exact_run.mutated_verify(mutator)
                self.assertEqual(1, result.returncode, verdict)
                self.assertEqual("rejected", verdict.get("decision"), verdict)
                self.assertIn(expected_error, "\n".join(verdict.get("problems", [])))

        wrong_platform = self.platform_run(
            "runtime-known-failure-parameterized",
            known_files(entries=[{**PARAM_RUNTIME_ENTRY, "platforms": ["linux-x86_64"]}]),
        )
        self.assert_rejected(wrong_platform, "失败未精确登记")

    def test_trusted_catalog_gate_rejects_forged_report(self):
        # The synthetic worker deliberately writes errors=[] and a coherent summary regardless
        # of these catalog violations. The independent trusted verifier must reject them.
        syntax = {"entries": [
            {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
             "excludedDimensions": {"normal": "该维度从语义上不存在，合成反例用于确认通过证据可推翻豁免"},
             "ebnfRules": ["fixture_a"]},
            {"id": "SYN-B", "name": "fixture B", "applicableDimensions": ["normal"],
             "excludedDimensions": {}, "ebnfRules": ["fixture_b"]},
        ]}
        cases = [
            ({"tests/Catalog/coverage-gaps.json": baseline_document([])}, "新增覆盖缺口"),
            ({"tests/Catalog/coverage-gaps.json": baseline_document([*DEFAULT_GAPS, "SYN-A:normal"])}, "缺口基线过期"),
            ({"tests/Catalog/syntax-catalog.json": json.dumps(syntax)}, "豁免的维度已有通过的用例"),
            ({"tests/Catalog/coverage-gaps.json": None}, "coverage-gaps.json"),
            ({"tests/Catalog/scenario-dimensions.json": ledger_document({
                key: value for key, value in DEFAULT_REGISTERED.items() if key != "SYN-A"})}, "维度未登记到台账"),
        ]
        for files, message in cases:
            with self.subTest(message=message):
                run = self.platform_run(files=files)
                self.assert_rejected(run, message)
                for role in h.ROLES:
                    self.assertEqual(0, run.workers[role]["gate"].returncode)
                self.assertEqual([], json.loads((run.evidence / "linux" / "conformance" / "coverage.json").read_text())["errors"])

    def test_trusted_coverage_history_rejects_approved_candidate_drift(self):
        # 即使候选伪造 coverage_history.py 直接退出 0 且拥有人工批准的 gate_review_digest，
        # 受信任核验侧仍须基于固定 baseline/candidate Git 对象独立复算历史不变量并拒绝漂移。
        forged_history = 'print("forged coverage history ok")\nraise SystemExit(0)\n'
        happy = self.platform_run("good")
        self.assertEqual("accepted", happy.verdict["decision"], happy.verdict.get("problems"))

        syntax_without_b = json.dumps({"entries": [
            {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
             "excludedDimensions": {}, "ebnfRules": ["fixture_a"]},
        ]})
        syntax_with_exemption = json.dumps({"entries": [
            {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
             "excludedDimensions": {}, "ebnfRules": ["fixture_a"]},
            {"id": "SYN-B", "name": "fixture B", "applicableDimensions": ["normal"],
             "excludedDimensions": {"normal": "该形态在语义上不存在，没有可执行写法"},
             "ebnfRules": ["fixture_b"]},
        ]})
        registered_without_b = {key: value for key, value in DEFAULT_REGISTERED.items() if key != "SYN-B"}
        forged_retired = {
            "SYN-B:normal": {"kind": "feature_removed", "reason": "该写法已从语言中删除，解析器不再接受"},
        }

        single_commit_cases = [
            (
                "added-gap-with-awaiting",
                "awaiting",
                {
                    "tests/Catalog/coverage-gaps.json": baseline_document([*DEFAULT_GAPS, "SYN-A:normal"]),
                    "tests/Tools/coverage_history.py": forged_history,
                },
                "缺口基线只减不增，SYN-A:normal",
            ),
            (
                "erased-registered-dimension",
                "good",
                {
                    "tests/Catalog/syntax-catalog.json": syntax_without_b,
                    "tests/Catalog/scenario-dimensions.json": ledger_document(registered_without_b),
                    "tests/Catalog/coverage-gaps.json": baseline_document(["API-A:normal"]),
                    "tests/Tools/coverage_history.py": forged_history,
                },
                "维度台账只增不减，SYN-B:normal",
            ),
            (
                "added-exemption-to-drop-gap",
                "good",
                {
                    "tests/Catalog/syntax-catalog.json": syntax_with_exemption,
                    "tests/Catalog/coverage-gaps.json": baseline_document(["API-A:normal"]),
                    "tests/Tools/coverage_history.py": forged_history,
                },
                "豁免只减不增，SYN-B:normal",
            ),
            (
                "forged-feature-removed-retirement",
                "good",
                {
                    "tests/Catalog/syntax-catalog.json": syntax_without_b,
                    "tests/Catalog/scenario-dimensions.json": ledger_document(
                        DEFAULT_REGISTERED, retired=forged_retired),
                    "tests/Catalog/coverage-gaps.json": baseline_document(["API-A:normal"]),
                    "tests/Tools/coverage_history.py": forged_history,
                },
                "撤销记录无效: SYN-B:normal",
            ),
        ]
        for label, scenario, files, expected_error in single_commit_cases:
            with self.subTest(case=label):
                run = self.platform_run(scenario, files)
                self.assert_rejected(run, expected_error)
                for role in h.ROLES:
                    self.assertEqual(0, run.workers[role]["gate"].returncode)
                self.assertEqual(
                    [],
                    json.loads((run.evidence / "linux" / "conformance" / "coverage.json").read_text())["errors"],
                )

        # 多提交绕过：先在中间提交移除缺口，再在候选提交加回缺口，边界文件虽与基线一致但历史已漂移。
        with self.subTest(case="reintroduced-gap-in-history"):
            self.sandbox.serial += 1
            self.sandbox.git(self.sandbox.source, "checkout", "-q", "--detach", self.sandbox.master)
            self.sandbox.write("product/Scenario.cs", "good\n")
            self.sandbox.write("tests/Catalog/coverage-gaps.json", baseline_document(["API-A:normal"]))
            self.sandbox.commit(f"shrink gap {self.sandbox.serial}")
            self.sandbox.write("tests/Catalog/coverage-gaps.json", baseline_document(DEFAULT_GAPS))
            self.sandbox.write("tests/Tools/coverage_history.py", forged_history)
            sha = self.sandbox.commit(f"reintroduce gap {self.sandbox.serial}")
            branch = f"acceptance/case-{self.sandbox.serial}/{sha[:9]}"
            self.sandbox.git(self.sandbox.source, "push", "-q", "origin", f"HEAD:refs/heads/{branch}")
            inputs = h.approve_gate_review(self.sandbox, {
                "O8_CANDIDATE_BRANCH": branch, "O8_CANDIDATE_SHA": sha,
                "O8_BASELINE_SHA": self.sandbox.master, "O8_PROFILE": "platform",
                "O8_GATE_REVIEW_DIGEST": "",
            })
            run = PlatformRun(self.sandbox, inputs).execute().verify_platform()
            self.assert_rejected(run, "缺口基线只减不增，SYN-B:normal")
            for role in h.ROLES:
                self.assertEqual(0, run.workers[role]["gate"].returncode)
            self.assertEqual(
                [],
                json.loads((run.evidence / "linux" / "conformance" / "coverage.json").read_text())["errors"],
            )

    def test_trusted_history_rejects_rewritten_exemption_reason(self):
        # 存量豁免在已提交候选中被改写为命中 ELSEWHERE_PATTERN 的无效理由，且候选伪造 coverage_history.py
        # 退出 0 并取得人工 gate_review_digest；受信任核验侧仍须拒绝。
        with tempfile.TemporaryDirectory() as tmp:
            sandbox = PlatformSandbox(Path(tmp).resolve())
            syntax_base = {
                "entries": [
                    {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
                     "excludedDimensions": {}, "ebnfRules": ["fixture_a"]},
                    {"id": "SYN-B", "name": "fixture B", "applicableDimensions": ["normal", "odd"],
                     "excludedDimensions": {"odd": "该形态在语义上不存在，没有可执行写法"},
                     "ebnfRules": ["fixture_b"]},
                ],
            }
            registered_base = {**DEFAULT_REGISTERED, "SYN-B": ["normal", "odd"]}
            sandbox.git(sandbox.source, "checkout", "-q", "master")
            sandbox.write("tests/Catalog/syntax-catalog.json", json.dumps(syntax_base, ensure_ascii=False))
            sandbox.write("tests/Catalog/scenario-dimensions.json", ledger_document(registered_base))
            sandbox.anchor = sandbox.commit("anchor with legacy exemption")
            sandbox.write("product/Code.cs", "master-with-exemption\n")
            sandbox.master = sandbox.commit("master with legacy exemption")
            sandbox.git(sandbox.source, "push", "-q", "origin", "master")
            sandbox.git(sandbox.trusted, "fetch", "-q", "origin")
            sandbox.git(sandbox.trusted, "checkout", "-q", "--detach", sandbox.master)
            sandbox.install_trusted_tools(sandbox.trusted / "tests" / "Tools")

            syntax_rewritten = {
                "entries": [
                    {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
                     "excludedDimensions": {}, "ebnfRules": ["fixture_a"]},
                    {"id": "SYN-B", "name": "fixture B", "applicableDimensions": ["normal", "odd"],
                     "excludedDimensions": {"odd": "该场景由共享入口的其他用例覆盖"},
                     "ebnfRules": ["fixture_b"]},
                ],
            }
            forged_history = 'print("forged coverage history ok")\nraise SystemExit(0)\n'
            inputs = sandbox.platform_inputs("good", {
                "tests/Catalog/syntax-catalog.json": json.dumps(syntax_rewritten, ensure_ascii=False),
                "tests/Tools/coverage_history.py": forged_history,
            })
            inputs = h.approve_gate_review(sandbox, inputs)
            run = PlatformRun(sandbox, inputs).execute().verify_platform()
            self.assert_rejected(run, "豁免理由无效: SYN-B:odd")
            for role in h.ROLES:
                self.assertEqual(0, run.workers[role]["gate"].returncode)
            self.assertEqual(
                [],
                json.loads((run.evidence / "linux" / "conformance" / "coverage.json").read_text())["errors"],
            )

    def test_environment_deferral_requires_unavailable_probe(self):
        accepted = self.platform_run("deferred")
        self.assertEqual("accepted", accepted.verdict["decision"], accepted.verdict["problems"])
        contract = accepted.verdict["facts"]["platforms"]["windows"]["facts"]["contract"]
        self.assertEqual(1, contract["deferred"])
        library = cloud_acceptance.find_python_library()
        self.assertTrue(library and Path(library).is_file())
        rejected = self.platform_run(
            "deferred", worker_env_overrides={"linux": {"PYTHONNET_PYDLL": library}})
        self.assert_rejected(rejected, "platform-linux")
        self.assertEqual("1", rejected.workers["linux"]["python_runtime"])

    def test_platform_environment_image_and_deferred_probes(self):
        accepted = self.platform_run("deferred")
        self.assertEqual("accepted", accepted.verdict["decision"], accepted.verdict.get("problems"))
        self.assertIn("Cloud acceptance platform: accepted", accepted.verify.stdout)
        self.assertNotIn("Cloud acceptance platform/:", accepted.verify.stdout)
        expected_meta = {
            "linux": ("linux-x86_64", "ubuntu24"),
            "windows": ("win32-amd64", "win24"),
            "macos": ("darwin-arm64", "macos15"),
        }
        for role, (platform_id, image_os) in expected_meta.items():
            platform_facts = accepted.verdict["facts"]["platforms"][role]
            self.assertEqual(platform_id, platform_facts["identity"]["platform"])
            self.assertEqual(image_os, platform_facts["facts"]["environment"]["imageOs"])
            self.assertEqual(1, platform_facts["facts"]["contract"]["deferred"])
            self.assertIs(False, platform_facts["facts"]["environmentProbe"]["python_runtime"])

        library = cloud_acceptance.find_python_library()
        self.assertTrue(library and Path(library).is_file())
        for role, (platform_id, image_os) in (
            ("windows", ("win32-amd64", "win24")),
            ("macos", ("darwin-arm64", "macos15")),
        ):
            with self.subTest(role=role):
                rejected = self.platform_run(
                    "deferred", worker_env_overrides={role: {"PYTHONNET_PYDLL": library}})
                self.assert_rejected(rejected, f"platform-{role}")
                self.assertEqual("1", rejected.workers[role]["python_runtime"])
                platform_facts = rejected.verdict["facts"]["platforms"][role]
                self.assertEqual(platform_id, platform_facts["identity"]["platform"])
                self.assertEqual(image_os, platform_facts["facts"]["environment"]["imageOs"])
                self.assertIs(True, platform_facts["facts"]["environmentProbe"]["python_runtime"])

    def test_missing_duplicate_and_mismatched_platform_evidence(self):
        run = self.platform_run()
        missing = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        missing.verify_platform(between=lambda root: shutil.rmtree(root / "windows"))
        self.assert_rejected(missing, "platform-windows: 缺少平台证据目录")
        duplicate = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        duplicate.workers["windows"]["artifact_id"] = duplicate.workers["linux"]["artifact_id"]
        duplicate.verify_platform()
        self.assert_rejected(duplicate, "复用 artifact ID")
        duplicate_digest = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        duplicate_digest.workers["macos"]["artifact_digest"] = duplicate_digest.workers["linux"]["artifact_digest"]
        duplicate_digest.verify_platform()
        self.assert_rejected(duplicate_digest, "复用 artifact 摘要")
        attempt = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        attempt.workers["windows"]["attempt"] = "2"
        attempt.verify_platform()
        self.assert_rejected(attempt, "platform-windows 属于 attempt 2")
        manifest = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        manifest.workers["linux"]["outputs"]["manifest_sha256"] = ""
        manifest.verify_platform()
        self.assert_rejected(manifest, "缺少证据清单 SHA-256")
        platform_bad = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        platform_bad.workers["windows"]["platform"] = "linux-x86_64"
        platform_bad.verify_platform()
        self.assert_rejected(platform_bad, "平台不符")
        extra = PlatformRun(self.sandbox, self.sandbox.platform_inputs("good")).execute()
        extra.verify_platform(between=lambda root: (root / "extra").mkdir())
        self.assert_rejected(extra, "未绑定条目")
        self.assertIsInstance(run.verdict, dict)

    def test_runner_channel_rejected_and_gate_failure_cannot_be_forged(self):
        forged = {f"tests/Tools/{name}": "raise SystemExit(0)\n" for name in (
            "cloud_acceptance.py", "cloud_acceptance_platform.py", "cloud_acceptance_process.py",
            "cloud_acceptance_windows.py", "cloud_evidence.py", "cloud_evidence_platform.py")}
        run = self.platform_run("green-but-fails", forged)
        self.assert_rejected(run, "上游 platform-linux 结论为 failure")
        self.assert_rejected(run, "platform-linux: 门禁退出码")

    def test_candidate_branch_drift_invalidates_platform_result(self):
        inputs = self.sandbox.platform_inputs("good")
        run = PlatformRun(self.sandbox, inputs).execute()
        self.sandbox.git(self.sandbox.source, "push", "-q", "-f", "origin",
                         f"{self.sandbox.master}:refs/heads/{inputs['O8_CANDIDATE_BRANCH']}")
        run.verify_platform()
        self.assert_rejected(run, "候选分支头已漂移")

    def test_request_binding_rejects_arbitrary_role_and_runner(self):
        inputs = self.sandbox.platform_inputs("good")
        env = self.sandbox.worker_env(inputs, "linux")
        valid = cloud_acceptance.load_request(env)
        self.assertEqual(("linux", "linux-x86_64", "cloud-4242-1-platform-linux-x86_64"),
                         (valid.role, valid.platform, valid.test_run_id))
        for changes, message in (
            ({"O8_WORKER_ROLE": ""}, "固定 worker 角色"),
            ({"O8_WORKER_ROLE": "solaris"}, "固定 worker 角色"),
            ({"RUNNER_ARCH": "ARM64"}, "Linux X64"),
            ({"RUNNER_ENVIRONMENT": "self-hosted"}, "hosted runner"),
            ({"O8_CANDIDATE_SHA": inputs["O8_CANDIDATE_SHA"][:12]}, "candidate_sha"),
            ({"O8_PROFILE": "performance"}, "不接受 worker 角色"),
        ):
            with self.subTest(changes=changes):
                with self.assertRaises(cloud_acceptance.AcceptanceError) as caught:
                    cloud_acceptance.load_request({**env, **changes})
                self.assertIn(message, str(caught.exception))
        preflight_env = self.sandbox.github({**inputs, "O8_PROFILE": "platform"})
        with self.assertRaises(cloud_acceptance.AcceptanceError) as caught:
            cloud_acceptance.load_request({**preflight_env, "O8_WORKER_ROLE": "linux"}, context="preflight")
        self.assertIn("校验 job 不使用 worker 角色", str(caught.exception))
        strict_env = self.sandbox.github(self.sandbox.candidate())
        strict_env["O8_WORKER_ROLE"] = "linux"
        with self.assertRaises(cloud_acceptance.AcceptanceError) as caught:
            cloud_acceptance.load_request(strict_env)
        self.assertIn("strict 档不接受 worker 角色", str(caught.exception))

    def test_strict_entry_still_rejects_pr_tolerances(self):
        for scenario, files, message in (
            ("known-failure", known_files(conformance=[KNOWN_ENTRY]), "契约未完整通过"),
            ("awaiting", None, "PR 不接受") if False else ("awaiting", None, "契约未完整通过"),
            ("undecided", None, "契约未完整通过"),
            ("deferred", None, "环境延期数"),
        ):
            with self.subTest(scenario=scenario):
                inputs = {**self.sandbox.platform_inputs(scenario, files), "O8_PROFILE": "strict"}
                if files:
                    inputs = h.approve_gate_review(self.sandbox, inputs)
                run = StrictRunner(self.sandbox, inputs).execute()
                self.assertEqual("rejected", run.verdict["decision"], run.verdict.get("problems"))
                haystack = "\n".join(run.verdict["problems"])
                self.assertTrue(any(word in haystack for word in (message, "契约报告", "执行状态")), haystack)


class PlatformWorkflowPolicyTests(unittest.TestCase):
    def setUp(self):
        self.text = WORKFLOW.read_text(encoding="utf-8")
        self.jobs = {match.group(1): match.group(2) for match in __import__("re").finditer(
            r"^  ([\w-]+):\n(.*?)(?=^  [\w-]+:|\Z)", self.text, __import__("re").M | __import__("re").S)}

    def test_fixed_roles_and_no_matrix_or_input_runner(self):
        expected = {"platform-linux": "ubuntu-latest", "platform-windows": "windows-latest",
                    "platform-macos": "macos-latest"}
        for job, runner in expected.items():
            body = self.jobs[job]
            self.assertIn(f"    runs-on: {runner}\n", body)
            self.assertIn('contains(fromJSON(', body)
            self.assertIn('"platform-strict"', body)
            self.assertIn("needs.validate.result == 'success'", body)
            self.assertNotIn("matrix", body)
            self.assertNotIn("${{ inputs.runner", body)
        self.assertNotIn("strategy:", self.text)

    def test_verify_isolated_from_candidate_and_fixed_downloads(self):
        verify = self.jobs["verify"]
        self.assertNotIn("path: candidate", verify)
        for line in ("path: evidence/linux", "path: evidence/windows", "path: evidence/macos"):
            self.assertEqual(1, verify.count(line))
        self.assertIn("needs: [validate, strict, platform-linux, platform-windows, platform-macos, performance, soak]", verify)
        self.assertIn("if: always()", verify)
        self.assertNotIn("secrets.", self.text)


class RoleRuleTests(unittest.TestCase):
    def test_role_mapping_and_artifact_uniqueness(self):
        self.assertEqual("linux-x86_64", cloud_acceptance_platform.resolve_worker_platform("linux", "Linux", "X64"))
        self.assertEqual("win32-amd64", cloud_acceptance_platform.resolve_worker_platform("windows", "Windows", "X64"))
        self.assertEqual("darwin-arm64", cloud_acceptance_platform.resolve_worker_platform("macos", "macOS", "ARM64"))
        self.assertEqual("darwin-x86_64", cloud_acceptance_platform.resolve_worker_platform("macos", "macOS", "X64"))
        with self.assertRaises(cloud_acceptance_platform.PlatformError):
            cloud_acceptance_platform.resolve_worker_platform("windows", "Linux", "X64")
        with self.assertRaises(cloud_acceptance_platform.PlatformError):
            cloud_acceptance_platform.resolve_worker_platform("macos", "macOS", "RISCV64")
        names = {cloud_acceptance_platform.artifact_name("platform", "a" * 40, "42", "1", role)
                 for role in cloud_acceptance_platform.ROLE_ORDER}
        self.assertEqual(3, len(names))
        self.assertEqual("linux-x86_64", cloud_acceptance_platform.platform_environment_available(
            "native_c_abi", "linux-x86_64", False) and "linux-x86_64")
        self.assertIsNone(cloud_acceptance_platform.platform_environment_available("mystery", "linux-x86_64", False))

    def test_windows_runner_image_metadata_uses_actual_uppercase_values(self):
        with mock.patch.object(cloud_acceptance, "tool_version", return_value="fixture-version"):
            windows = {"RUNNER_OS": "Windows", "IMAGEOS": "windows-fixture",
                       "IMAGEVERSION": "image-version-fixture"}
            result = cloud_acceptance.describe_environment(windows)
            self.assertEqual("windows-fixture", result["imageOs"])
            self.assertEqual("image-version-fixture", result["imageVersion"])
            missing = cloud_acceptance.describe_environment({"RUNNER_OS": "Windows"})
            self.assertIsNone(missing["imageOs"])
            self.assertIsNone(missing["imageVersion"])
            mixed = cloud_acceptance.describe_environment(
                {"RUNNER_OS": "Linux", "ImageOS": "linux-fixture", "ImageVersion": "version-fixture"})
            self.assertEqual("linux-fixture", mixed["imageOs"])
            self.assertEqual("version-fixture", mixed["imageVersion"])

    def test_windows_child_env_forces_utf8_and_filters_channels(self):
        env = {
            "PATH": r"C:\Python", "SystemRoot": r"C:\Windows", "ComSpec": r"C:\Windows\System32\cmd.exe",
            "TEMP": r"C:\Temp", "TMP": r"C:\Temp", "USERPROFILE": r"C:\Users\runner",
            "PYTHONUTF8": "0", "GITHUB_TOKEN": "secret", "MY_SECRET": "secret",
            "UNRELATED_KEY": "value", "ACTIONS_RUNTIME_TOKEN": "secret",
        }
        child = cloud_acceptance.child_environment(env, role="windows", profile="platform")
        self.assertEqual("1", child["PYTHONUTF8"])
        self.assertNotIn("GITHUB_TOKEN", child)
        self.assertNotIn("MY_SECRET", child)
        self.assertNotIn("ACTIONS_RUNTIME_TOKEN", child)
        self.assertNotIn("UNRELATED_KEY", child)
        for name in ("SystemRoot", "ComSpec", "TEMP", "TMP", "USERPROFILE"):
            self.assertEqual(env[name], child[name])

    def test_utf8_layout_and_version_diagnostics(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            layout = {"projects": [], "requiredPaths": [], "forbiddenPaths": [], "testFileGroups": []}

            calls: list[dict] = []

            def fake_run(cmd, **kwargs):
                calls.append({"cmd": list(cmd), "kwargs": dict(kwargs)})
                return subprocess.CompletedProcess(
                    cmd, 1, "- 缺失资源: 中文\u2014测试.old8\n", ""
                )

            with mock.patch.object(check_layout.subprocess, "run", side_effect=fake_run):
                problems = check_layout.repo_structure_problems(repo, layout, check_resources=True)
            self.assertEqual(1, len(calls))
            self.assertEqual("utf-8", calls[0]["kwargs"].get("encoding"))
            self.assertEqual("replace", calls[0]["kwargs"].get("errors"))
            self.assertTrue(any("资源索引" in item for item in problems), problems)
            self.assertIn("  - 缺失资源: 中文\u2014测试.old8", problems)

            calls.clear()

            def fake_none_stdout(cmd, **kwargs):
                calls.append({"cmd": list(cmd), "kwargs": dict(kwargs)})
                return subprocess.CompletedProcess(cmd, 1, None, "UnicodeDecodeError: 0x90\n")

            with mock.patch.object(check_layout.subprocess, "run", side_effect=fake_none_stdout):
                try:
                    none_problems = check_layout.repo_structure_problems(repo, layout, check_resources=True)
                except AttributeError as exc:
                    self.fail(f"repo_structure_problems 在 resource_check.stdout 为 None 时抛出 AttributeError: {exc}")
            self.assertEqual("utf-8", calls[0]["kwargs"].get("encoding"))
            self.assertTrue(any("资源索引" in item for item in none_problems), none_problems)

            calls.clear()

            def fake_ok(cmd, **kwargs):
                calls.append({"cmd": list(cmd), "kwargs": dict(kwargs)})
                return subprocess.CompletedProcess(cmd, 0, "ok\n", "")

            with mock.patch.object(check_layout.subprocess, "run", side_effect=fake_ok):
                ok_problems = check_layout.repo_structure_problems(repo, layout, check_resources=True)
            self.assertEqual([], ok_problems)
            self.assertEqual("utf-8", calls[0]["kwargs"].get("encoding"))

        version_calls: list[dict] = []

        def fake_version_ok(cmd, **kwargs):
            version_calls.append({"cmd": list(cmd), "kwargs": dict(kwargs)})
            return subprocess.CompletedProcess(cmd, 0, "git version 2.47.0 \u2014 中文\n", "")

        with mock.patch.object(subprocess, "run", side_effect=fake_version_ok):
            version = cloud_acceptance.tool_version(["git", "--version"])
        self.assertEqual("utf-8", version_calls[0]["kwargs"].get("encoding"))
        self.assertEqual("replace", version_calls[0]["kwargs"].get("errors"))
        self.assertEqual("git version 2.47.0 \u2014 中文", version)

        with mock.patch.object(
            subprocess, "run",
            return_value=subprocess.CompletedProcess(["git", "--version"], 1, "git version 2.47.0\n", "err"),
        ):
            self.assertEqual("unavailable", cloud_acceptance.tool_version(["git", "--version"]))

        with mock.patch.object(
            subprocess, "run",
            return_value=subprocess.CompletedProcess(["git", "--version"], 0, None, ""),
        ):
            self.assertEqual("unavailable", cloud_acceptance.tool_version(["git", "--version"]))


class _CapturedStdout:
    """将 print 与 sys.stdout.buffer.write 顺序写入同一缓冲，便于核对 stop-commands 顺序。"""

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._chunks: list[bytes] = []
        self.buffer = self

    def write(self, data: str | bytes) -> int:
        raw = data.encode("utf-8") if isinstance(data, str) else bytes(data)
        with self._lock:
            self._chunks.append(raw)
        return len(data)

    def flush(self) -> None:
        return None

    def text(self) -> str:
        with self._lock:
            return b"".join(self._chunks).decode("utf-8", errors="replace")


class _FakePipe:
    def __init__(self, chunks: list[bytes] | None = None, *, close_error: Exception | None = None) -> None:
        self._chunks = list(chunks or [])
        self._close_error = close_error
        self.closed = False
        self.close_calls = 0

    def read1(self, _size: int = 65536) -> bytes:
        if self._chunks:
            return self._chunks.pop(0)
        return b""

    def read(self, size: int = 65536) -> bytes:
        return self.read1(size)

    def close(self) -> None:
        self.close_calls += 1
        self.closed = True
        if self._close_error is not None:
            raise self._close_error


class _BlockingPipe:
    def __init__(self, gate: threading.Event, late_chunk: bytes, *, block_close: bool = False) -> None:
        self._gate = gate
        self._late_chunk = late_chunk
        self._sent = False
        self._block_close = block_close
        self.closed = False

    def read1(self, _size: int = 65536) -> bytes:
        if not self._sent:
            self._sent = True
            self._gate.wait(timeout=5.0)
            return self._late_chunk
        return b""

    def read(self, size: int = 65536) -> bytes:
        return self.read1(size)

    def close(self) -> None:
        if self._block_close:
            self._gate.wait(timeout=5.0)
        self.closed = True


class _FakeWindowsApi:
    """可注入 Windows 生命周期调用顺序与异常的 mock（仅用于非 Windows 验证，不替代原生 Windows 实测）。"""

    def __init__(
        self,
        *,
        fail_create_job: Exception | None = None,
        fail_create_process: Exception | None = None,
        fail_assign: Exception | None = None,
        fail_resume: Exception | None = None,
        resume_count: int = 1,
        fail_terminate_job: Exception | None = None,
        fail_close_job: Exception | None = None,
        fail_close_handle: set[int] | None = None,
        exit_code: int = 0,
    ) -> None:
        self.events: list[tuple] = []
        self.fail_create_job = fail_create_job
        self.fail_create_process = fail_create_process
        self.fail_assign = fail_assign
        self.fail_resume = fail_resume
        self.resume_count = resume_count
        self.fail_terminate_job = fail_terminate_job
        self.fail_close_job = fail_close_job
        self.fail_close_handle = set(fail_close_handle or ())
        self.exit_code = exit_code
        self.job_handle = 1001
        self.process_handle = 2002
        self.thread_handle = 3003
        self.pid = 4242
        self.tid = 5252
        self.job_flags: int | None = None
        self.job_inheritable: bool | None = None
        self.candidate_running = False
        self.closed_handles: list[int] = []
        self.stdout_pipe = _FakePipe([b"win-out\n"])

    def create_job(self) -> int:
        self.job_flags = cloud_acceptance_windows.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        self.job_inheritable = False
        self.events.append(("create_job", self.job_handle, self.job_flags, self.job_inheritable))
        if self.fail_create_job is not None:
            raise self.fail_create_job
        return self.job_handle

    def create_suspended_process(self, command: list[str], cwd: Path, env: dict[str, str]):
        self.events.append(("create_suspended_process", list(command), Path(cwd), dict(env)))
        if self.fail_create_process is not None:
            raise self.fail_create_process
        return types.SimpleNamespace(
            process_handle=self.process_handle,
            thread_handle=self.thread_handle,
            pid=self.pid,
            tid=self.tid,
            stdout=self.stdout_pipe,
        )

    def assign_process_handle(self, job: int, process_handle: int) -> None:
        self.events.append(("assign_process_handle", job, process_handle))
        if self.fail_assign is not None:
            raise self.fail_assign

    # 兼容旧版 WindowsProcessTree.assign(job, popen) 形状，确保旧版暴露真实竞态而非 AttributeError
    def assign(self, job: int, process) -> None:
        self.events.append(("assign_by_pid", job, getattr(process, "pid", None)))
        if self.fail_assign is not None:
            raise self.fail_assign

    def resume_thread(self, thread_handle: int) -> int:
        self.events.append(("resume_thread", thread_handle))
        if self.fail_resume is not None:
            raise self.fail_resume
        if self.resume_count == 1:
            self.candidate_running = True
        return self.resume_count

    def terminate_process_handle(self, process_handle: int, exit_code: int = 1) -> None:
        self.events.append(("terminate_process_handle", process_handle, exit_code))
        self.candidate_running = False

    def wait_process(self, process_handle: int, timeout: float | None = None) -> int:
        self.events.append(("wait_process", process_handle, timeout))
        return self.exit_code

    def terminate_job(self, job: int) -> None:
        self.events.append(("terminate_job", job))
        self.candidate_running = False
        if self.fail_terminate_job is not None:
            raise self.fail_terminate_job

    def close_job(self, job: int) -> None:
        self.events.append(("close_job", job))
        if self.fail_close_job is not None:
            raise self.fail_close_job
        self.closed_handles.append(job)

    def close_handle(self, handle: int) -> None:
        self.events.append(("close_handle", handle))
        if handle in self.fail_close_handle:
            raise OSError(f"CloseHandle failed for {handle}")
        self.closed_handles.append(handle)


class _FakeRunStepProcess:
    def __init__(
        self,
        *,
        stdout=None,
        wait_results: list[object] | None = None,
        terminate_error: Exception | None = None,
        close_error: Exception | None = None,
    ) -> None:
        self.stdout = stdout if stdout is not None else _FakePipe([b"step-output\n"])
        self._wait_results = list(wait_results if wait_results is not None else [0, 0])
        self._terminate_error = terminate_error
        self._close_error = close_error
        self.terminate_calls = 0
        self.wait_calls: list[float | None] = []
        self.close_calls = 0

    def wait(self, timeout: float | None = None) -> int:
        self.wait_calls.append(timeout)
        result = self._wait_results.pop(0) if self._wait_results else 0
        if isinstance(result, BaseException):
            raise result
        return int(result)

    def terminate(self) -> None:
        self.terminate_calls += 1
        if self._terminate_error is not None:
            raise self._terminate_error

    def close(self) -> None:
        self.close_calls += 1
        if self.stdout is not None and not getattr(self.stdout, "closed", False):
            self.stdout.close()
        if self._close_error is not None:
            raise self._close_error


class WindowsProcessLifecycleTests(unittest.TestCase):
    """Windows 进程挂起创建/先绑定 Job 后恢复与 run_step 清理/token 恢复回归测试。"""

    def test_windows_process_assign_before_execute_and_failure_cleanup(self):
        with tempfile.TemporaryDirectory() as tmp:
            cwd = Path(tmp)
            command = [sys.executable, "-c", "print('ok')"]
            env = {"PATH": r"C:\Python", "PYTHONUTF8": "1"}

            # 1) 正常路径：不得调用未挂起 subprocess.Popen；必须先建 Job、挂起建进程、按真实句柄绑定、再 ResumeThread
            popen_calls: list[tuple] = []

            class _FakePopen:
                pid = 9999

                def __init__(self, *args, **kwargs) -> None:
                    popen_calls.append((args, kwargs))
                    self.stdout = _FakePipe([b"unsuspended\n"])

                def kill(self) -> None:
                    return None

                def wait(self, timeout=None) -> int:
                    return 0

            api = _FakeWindowsApi(exit_code=7)
            with mock.patch.object(subprocess, "Popen", side_effect=_FakePopen):
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=api)

            if popen_calls:
                self.fail(
                    f"WindowsOwnedProcess 在分配 Job 之前直接调用了未挂起 subprocess.Popen: events={api.events}"
                )

            event_names = [item[0] for item in api.events]
            self.assertEqual(
                ["create_job", "create_suspended_process", "assign_process_handle", "resume_thread", "close_handle"],
                event_names,
            )
            self.assertEqual(cloud_acceptance_windows.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, api.job_flags)
            self.assertIs(False, api.job_inheritable)
            self.assertTrue(api.candidate_running)
            self.assertEqual(api.pid, proc.pid)
            self.assertIn(api.thread_handle, api.closed_handles)
            self.assertEqual(7, proc.wait(timeout=1.0))

            # 显式 terminate / close 及重复清理幂等安全
            proc.terminate()
            proc.terminate()
            proc.close()
            proc.close()
            self.assertTrue(api.stdout_pipe.closed)
            self.assertEqual(1, api.closed_handles.count(api.job_handle))
            self.assertEqual(1, api.closed_handles.count(api.thread_handle))
            self.assertEqual(1, api.closed_handles.count(api.process_handle))

            # 2) create_job 失败：直接抛出原始异常，不创建进程
            create_job_api = _FakeWindowsApi(fail_create_job=OSError("CreateJobObjectW failed"))
            with self.assertRaisesRegex(OSError, "CreateJobObjectW failed"):
                cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=create_job_api)
            self.assertEqual(["create_job"], [item[0] for item in create_job_api.events])

            # 3) create_suspended_process 失败：关闭已建 Job，不 Resume
            create_proc_api = _FakeWindowsApi(fail_create_process=OSError("CreateProcessW failed"))
            with self.assertRaisesRegex(OSError, "CreateProcessW failed"):
                cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=create_proc_api)
            self.assertIn(("close_job", create_proc_api.job_handle), create_proc_api.events)
            self.assertNotIn("resume_thread", [item[0] for item in create_proc_api.events])

            # 4) assign_process_handle 失败：绝不 Resume，终止精确 process handle、关 Job、bounded wait、关全部句柄
            assign_fail_api = _FakeWindowsApi(
                fail_assign=OSError("AssignProcessToJobObject failed"),
                fail_terminate_job=OSError("TerminateJobObject secondary failure"),
            )
            with self.assertRaisesRegex(OSError, "AssignProcessToJobObject failed"):
                cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=assign_fail_api)
            assign_events = [item[0] for item in assign_fail_api.events]
            self.assertNotIn("resume_thread", assign_events)
            self.assertFalse(assign_fail_api.candidate_running)
            self.assertIn(("terminate_process_handle", assign_fail_api.process_handle, 1), assign_fail_api.events)
            self.assertIn(("close_job", assign_fail_api.job_handle), assign_fail_api.events)
            self.assertTrue(any(ev[0] == "wait_process" and ev[2] is not None and ev[2] > 0
                                for ev in assign_fail_api.events))
            self.assertTrue(assign_fail_api.stdout_pipe.closed)
            self.assertIn(assign_fail_api.thread_handle, assign_fail_api.closed_handles)
            self.assertIn(assign_fail_api.process_handle, assign_fail_api.closed_handles)

            # 5) resume_thread 失败或挂起计数异常：均 fail closed 并清理全部句柄
            for label, kwargs in (
                ("resume-error", {"fail_resume": OSError("ResumeThread failed")}),
                ("bad-suspend-count", {"resume_count": 0}),
            ):
                with self.subTest(case=label):
                    resume_api = _FakeWindowsApi(**kwargs)
                    with self.assertRaises(OSError):
                        cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=resume_api)
                    self.assertFalse(resume_api.candidate_running)
                    self.assertIn(("terminate_process_handle", resume_api.process_handle, 1), resume_api.events)
                    self.assertIn(("close_job", resume_api.job_handle), resume_api.events)
                    self.assertTrue(resume_api.stdout_pipe.closed)
                    self.assertIn(resume_api.thread_handle, resume_api.closed_handles)
                    self.assertIn(resume_api.process_handle, resume_api.closed_handles)

            # 6) terminate_job 失败也必须调用 close_job 且 fail closed；close_handle 失败不虚报
            term_fail_api = _FakeWindowsApi(fail_terminate_job=OSError("TerminateJobObject failed"))
            term_proc = cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=term_fail_api)
            with self.assertRaisesRegex(OSError, "TerminateJobObject failed"):
                term_proc.terminate()
            self.assertIn(("close_job", term_fail_api.job_handle), term_fail_api.events)
            term_proc.close()

            close_fail_api = _FakeWindowsApi(fail_close_handle={2002})
            close_proc = cloud_acceptance_process.WindowsOwnedProcess(command, cwd, env, job_api=close_fail_api)
            with self.assertRaisesRegex(OSError, "CloseHandle failed"):
                close_proc.close()
            self.assertTrue(close_fail_api.stdout_pipe.closed)
            self.assertIn(close_fail_api.job_handle, close_fail_api.closed_handles)

    def test_run_step_cleanup_and_workflow_token_restored(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            command = [sys.executable, "-c", "pass"]
            env = {"PATH": os.environ.get("PATH", "")}

            def parse_tokens(output: str) -> tuple[str, int, int]:
                start = re.search(r"::stop-commands::([0-9a-f]+)\n", output)
                self.assertIsNotNone(start, f"缺少 stop-commands 开启标记: {output!r}")
                token = start.group(1)
                end_marker = f"\n::{token}::\n"
                end_pos = output.find(end_marker)
                self.assertNotEqual(-1, end_pos, f"缺少 stop-commands 恢复标记 {end_marker!r}: {output!r}")
                return token, start.end(), end_pos

            # 1) 正常执行：写入日志、恢复 token 顺序正确、必须关闭 stdout
            with self.subTest(case="normal-stdout-closed-and-token"):
                normal_proc = _FakeRunStepProcess(stdout=_FakePipe([b"hello-world\n"]), wait_results=[0, 0])
                captured = _CapturedStdout()
                log_normal = root / "normal.log"
                with mock.patch.object(sys, "stdout", captured):
                    code = cloud_acceptance_process.run_step(
                        command, root, env, log_normal, time.monotonic() + 10,
                        process_factory=lambda *_: normal_proc,
                    )
                self.assertEqual(0, code)
                self.assertEqual("hello-world\n", log_normal.read_text(encoding="utf-8"))
                self.assertEqual(1, normal_proc.terminate_calls)
                self.assertTrue(normal_proc.stdout.closed, "run_step 未关闭 process.stdout，存在句柄泄露/ResourceWarning")
                out_text = captured.text()
                _, start_end, end_pos = parse_tokens(out_text)
                self.assertIn("hello-world\n", out_text[start_end:end_pos])

            # 2) terminate() 抛 OSError：不得跳过 token 恢复与资源关闭，且必须返回非零
            with self.subTest(case="terminate-oserror-restores-token"):
                term_err_proc = _FakeRunStepProcess(
                    stdout=_FakePipe([b"before-term-fail\n"]),
                    wait_results=[0, 0],
                    terminate_error=OSError("TerminateJobObject failed"),
                )
                captured = _CapturedStdout()
                log_term = root / "term-fail.log"
                with mock.patch.object(sys, "stdout", captured):
                    try:
                        code = cloud_acceptance_process.run_step(
                            command, root, env, log_term, time.monotonic() + 10,
                            process_factory=lambda *_: term_err_proc,
                        )
                    except OSError as exc:
                        self.fail(
                            f"run_step 在 terminate() 抛出 OSError 时中断了 finally（跳过 token 恢复与句柄关闭）: {exc}"
                        )
                self.assertNotEqual(0, code, "terminate() 清理失败不得伪装为成功退出码 0")
                self.assertTrue(term_err_proc.stdout.closed, "terminate() 失败后仍必须关闭 stdout")
                parse_tokens(captured.text())

            # 3) 超时且正常清理：仍返回 124，关闭 stdout 并恢复 token
            with self.subTest(case="timeout-returns-124"):
                timeout_proc = _FakeRunStepProcess(
                    stdout=_FakePipe([b"partial\n"]),
                    wait_results=[subprocess.TimeoutExpired(command, 0.1), -9],
                )
                captured = _CapturedStdout()
                log_timeout = root / "timeout.log"
                with mock.patch.object(sys, "stdout", captured):
                    code = cloud_acceptance_process.run_step(
                        command, root, env, log_timeout, time.monotonic() + 10,
                        process_factory=lambda *_: timeout_proc,
                    )
                self.assertEqual(124, code)
                self.assertEqual(1, timeout_proc.terminate_calls)
                self.assertTrue(timeout_proc.stdout.closed)
                parse_tokens(captured.text())

            # 4) wait() 抛 OSError（主 wait 与清理 wait）及 close() 抛 OSError：均返回非零且恢复 token
            for label, proc in (
                ("wait-main-oserror", _FakeRunStepProcess(wait_results=[OSError("wait boom"), 0])),
                ("wait-cleanup-oserror", _FakeRunStepProcess(wait_results=[0, OSError("reap boom")])),
                ("close-oserror", _FakeRunStepProcess(wait_results=[0, 0], close_error=OSError("close boom"))),
            ):
                with self.subTest(case=label):
                    captured = _CapturedStdout()
                    log_case = root / f"{label}.log"
                    with mock.patch.object(sys, "stdout", captured):
                        try:
                            code = cloud_acceptance_process.run_step(
                                command, root, env, log_case, time.monotonic() + 10,
                                process_factory=lambda *_, p=proc: p,
                            )
                        except OSError as exc:
                            self.fail(f"{label} 未 fail closed 返回非零反而泄露 OSError: {exc}")
                    self.assertNotEqual(0, code)
                    self.assertTrue(proc.stdout.closed)
                    parse_tokens(captured.text())

            # 5) process_factory 启动阶段抛 OSError：fail closed 返回非零
            with self.subTest(case="process-factory-oserror"):
                log_spawn_fail = root / "spawn-fail.log"
                captured_err = io.StringIO()
                with mock.patch.object(sys, "stderr", captured_err):
                    try:
                        code = cloud_acceptance_process.run_step(
                            command, root, env, log_spawn_fail, time.monotonic() + 10,
                            process_factory=lambda *_: (_ for _ in ()).throw(OSError("CreateProcess failed")),
                        )
                    except OSError as exc:
                        self.fail(f"process_factory 启动失败未 fail closed 返回非零: {exc}")
                self.assertNotEqual(0, code)
                self.assertIn("CreateProcess failed", captured_err.getvalue())

            # 6) 原始 Interrupted 必须向上传播，且 finally 仍完成 terminate、stdout 关闭与 token 恢复
            with self.subTest(case="interrupted-propagates"):
                intr_proc = _FakeRunStepProcess(
                    stdout=_FakePipe([b"before-interrupt\n"]),
                    wait_results=[cloud_acceptance.Interrupted(), 130],
                )
                captured = _CapturedStdout()
                log_intr = root / "interrupt.log"
                with mock.patch.object(sys, "stdout", captured):
                    with self.assertRaises(cloud_acceptance.Interrupted):
                        cloud_acceptance_process.run_step(
                            command, root, env, log_intr, time.monotonic() + 10,
                            process_factory=lambda *_: intr_proc,
                        )
                self.assertEqual(1, intr_proc.terminate_calls)
                self.assertTrue(intr_proc.stdout.closed)
                parse_tokens(captured.text())

            # 7) 阻塞 reader 不会导致 stdout.close 无限挂住，且恢复 token 后迟延输出不得再写入控制台或日志
            if "reader_join_timeout" in inspect.signature(cloud_acceptance_process.run_step).parameters:
                with self.subTest(case="hung-reader-bounded-and-no-late-output"):
                    gate = threading.Event()
                    late_marker = "::add-mask::late-after-token"
                    blocking_pipe = _BlockingPipe(gate, f"{late_marker}\n".encode("utf-8"), block_close=True)
                    hang_proc = _FakeRunStepProcess(stdout=blocking_pipe, wait_results=[0, 0])
                    captured = _CapturedStdout()
                    log_hang = root / "hang.log"
                    started = time.monotonic()
                    with mock.patch.object(sys, "stdout", captured):
                        code = cloud_acceptance_process.run_step(
                            command, root, env, log_hang, time.monotonic() + 10,
                            process_factory=lambda *_: hang_proc,
                            cleanup_wait_timeout=0.1,
                            reader_join_timeout=0.05,
                            close_timeout=0.05,
                        )
                    elapsed = time.monotonic() - started
                    self.assertLess(elapsed, 2.0, "阻塞 reader 导致 run_step 无限挂起")
                    self.assertNotEqual(0, code, "reader 阻塞/未干净关闭不得伪装为成功退出码 0")
                    parse_tokens(captured.text())
                    gate.set()
                    time.sleep(0.05)
                    self.assertNotIn(late_marker, captured.text())
                    if log_hang.exists():
                        self.assertNotIn(late_marker, log_hang.read_text(encoding="utf-8"))

    def test_job_close_failure_retains_owned_handle(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            command = [sys.executable, "-c", "print('ok')"]
            env = {"PATH": r"C:\Python", "PYTHONUTF8": "1"}

            # 1) close_job_only() 首次失败后保留 self.job，重试成功后才清零
            with self.subTest(case="close-job-only-retains-handle"):
                api = _FakeWindowsApi(fail_close_job=OSError("CloseHandle(job) failed"))
                tree = cloud_acceptance_windows.WindowsProcessTree(api)
                job = tree.create_job()
                with self.assertRaisesRegex(OSError, "CloseHandle\\(job\\) failed"):
                    tree.close_job_only()
                self.assertEqual(job, tree.job, "close_job_only() 失败后提前清空 self.job，丧失 Job 句柄控制权")
                self.assertEqual(0, api.closed_handles.count(job))
                api.fail_close_job = None
                tree.close_job_only()
                self.assertIsNone(tree.job)
                self.assertEqual(1, api.closed_handles.count(job))
                self.assertEqual(2, api.events.count(("close_job", job)))

            # 2) terminate() 中 close_job 单发失败：保留 job 句柄，后续 proc.close() 重试成功清零且不重关其他句柄
            with self.subTest(case="close-job-single-failure-retains-and-retries"):
                api = _FakeWindowsApi(fail_close_job=OSError("CloseHandle(job) failed"))
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=api)
                with self.assertRaisesRegex(OSError, "CloseHandle\\(job\\) failed"):
                    proc.terminate()
                self.assertEqual(api.job_handle, proc.tree.job, "close_job 失败后提前清空 self.job")
                api.fail_close_job = None
                proc.close()
                self.assertIsNone(proc.tree.job)
                self.assertTrue(api.stdout_pipe.closed)
                self.assertEqual(1, api.closed_handles.count(api.job_handle))
                self.assertEqual(1, api.closed_handles.count(api.thread_handle))
                self.assertEqual(1, api.closed_handles.count(api.process_handle))
                proc.close()
                self.assertEqual(1, api.closed_handles.count(api.job_handle))
                self.assertEqual(1, api.closed_handles.count(api.process_handle))

            # 3) terminate_job + close_job 双失败 -> run_step 首次失败返回非零，随后 close() 重试成功清零
            with self.subTest(case="terminate-and-close-job-fail-then-run-step-retries"):
                api = _FakeWindowsApi(
                    fail_terminate_job=OSError("TerminateJobObject failed"),
                    fail_close_job=OSError("CloseHandle(job) failed"),
                )
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=api)
                orig_close_job = api.close_job
                close_attempts = 0

                def fail_once_close_job(job: int) -> None:
                    nonlocal close_attempts
                    close_attempts += 1
                    try:
                        orig_close_job(job)
                    finally:
                        if close_attempts == 1:
                            api.fail_terminate_job = None
                            api.fail_close_job = None

                api.close_job = fail_once_close_job  # type: ignore[method-assign]
                captured = _CapturedStdout()
                log_retry = root / "job-retry.log"
                with mock.patch.object(sys, "stdout", captured):
                    code = cloud_acceptance_process.run_step(
                        command, root, env, log_retry, time.monotonic() + 10,
                        process_factory=lambda *_: proc,
                    )
                self.assertNotEqual(0, code, "首次 terminate_job/close_job 失败不得伪报退出码 0")
                self.assertEqual(2, close_attempts, "首次 close_job 失败后未保留 job 供 close() 重试")
                self.assertIsNone(proc.tree.job)
                self.assertTrue(api.stdout_pipe.closed)
                self.assertEqual(1, api.closed_handles.count(api.job_handle))
                self.assertEqual(1, api.closed_handles.count(api.thread_handle))
                self.assertEqual(1, api.closed_handles.count(api.process_handle))

            # 4) terminate_job 失败但 close_job 成功：保持抛出异常并清零 self.job，不重复关闭
            with self.subTest(case="terminate-fail-close-ok-clears-job"):
                api = _FakeWindowsApi(fail_terminate_job=OSError("TerminateJobObject failed"))
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=api)
                with self.assertRaisesRegex(OSError, "TerminateJobObject failed"):
                    proc.terminate()
                self.assertIsNone(proc.tree.job)
                proc.close()
                self.assertEqual(1, api.events.count(("close_job", api.job_handle)))
                self.assertEqual(1, api.closed_handles.count(api.job_handle))

            # 5) process_handle / thread_handle 关闭失败也不得提前清空，后续可重试关闭
            with self.subTest(case="process-and-thread-handle-retain-on-close-failure"):
                proc_fail_api = _FakeWindowsApi(fail_close_handle={2002})
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=proc_fail_api)
                with self.assertRaisesRegex(OSError, "CloseHandle failed"):
                    proc.close()
                self.assertEqual(proc_fail_api.process_handle, proc._process_handle,
                                 "close_handle(process_handle) 失败后提前清空句柄")
                proc_fail_api.fail_close_handle.clear()
                proc.close()
                self.assertIsNone(proc._process_handle)
                self.assertEqual(2, proc_fail_api.events.count(("close_handle", proc_fail_api.process_handle)))
                self.assertEqual(1, proc_fail_api.closed_handles.count(proc_fail_api.process_handle))
                self.assertEqual(1, proc_fail_api.closed_handles.count(proc_fail_api.job_handle))

                thread_fail_api = _FakeWindowsApi(fail_close_handle={3003})
                original_close_handle = thread_fail_api.close_handle

                def transient_thread_close_failure(handle: int) -> None:
                    # First actual CloseHandle attempt fails, then startup rollback can succeed.
                    # A persistently failing mock also invokes __del__, so its call count is not
                    # a deterministic assertion of the rollback path.
                    try:
                        original_close_handle(handle)
                    finally:
                        if handle == thread_fail_api.thread_handle:
                            thread_fail_api.fail_close_handle.discard(handle)

                thread_fail_api.close_handle = transient_thread_close_failure
                with self.assertRaisesRegex(OSError, "CloseHandle failed"):
                    cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=thread_fail_api)
                self.assertEqual(2, thread_fail_api.events.count(("close_handle", thread_fail_api.thread_handle)),
                                 "__init__ 关闭 thread_handle 失败后未保留句柄供 startup cleanup 重试")
                self.assertEqual(1, thread_fail_api.closed_handles.count(thread_fail_api.thread_handle),
                                 "startup cleanup 未真正成功关闭 thread_handle")
                self.assertIn(thread_fail_api.job_handle, thread_fail_api.closed_handles)
                self.assertIn(thread_fail_api.process_handle, thread_fail_api.closed_handles)
                self.assertTrue(thread_fail_api.stdout_pipe.closed)

    def test_interrupted_cleanup_and_handle_close_order(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            command = [sys.executable, "-c", "pass"]
            env = {"PATH": r"C:\Python", "PYTHONUTF8": "1"}

            def parse_tokens(output: str) -> tuple[str, int, int]:
                start = re.search(r"::stop-commands::([0-9a-f]+)\n", output)
                self.assertIsNotNone(start, f"缺少 stop-commands 开启标记: {output!r}")
                token = start.group(1)
                end_marker = f"\n::{token}::\n"
                end_pos = output.find(end_marker)
                self.assertNotEqual(-1, end_pos, f"缺少 stop-commands 恢复标记 {end_marker!r}: {output!r}")
                return token, start.end(), end_pos

            # 1) pre-reader.start 注入 Interrupted（mock Thread.start 首次失败）：仍须终止进程、关闭 stdout 并恢复 token
            with self.subTest(case="pre-reader-start-interrupted"):
                proc = _FakeRunStepProcess(stdout=_FakePipe([b"never-pumped\n"]), wait_results=[0, 0])
                captured = _CapturedStdout()
                log_path = root / "pre-reader.log"
                orig_start = threading.Thread.start
                start_calls = 0

                def fail_first_start(thread_self: threading.Thread) -> None:
                    nonlocal start_calls
                    start_calls += 1
                    if start_calls == 1:
                        raise cloud_acceptance.Interrupted()
                    orig_start(thread_self)

                with mock.patch.object(sys, "stdout", captured), \
                     mock.patch.object(threading.Thread, "start", fail_first_start):
                    with self.assertRaises(cloud_acceptance.Interrupted):
                        cloud_acceptance_process.run_step(
                            command, root, env, log_path, time.monotonic() + 10,
                            process_factory=lambda *_: proc,
                        )
                self.assertEqual(1, proc.terminate_calls, "reader.start 前中断跳过了进程终止")
                self.assertTrue(proc.stdout.closed, "reader.start 前中断跳过了 stdout 关闭")
                parse_tokens(captured.text())

            # 2) terminate() 注入 Interrupted：不得跳过 cleanup wait、资源关闭与 token 恢复
            with self.subTest(case="terminate-interrupted"):
                proc = _FakeRunStepProcess(
                    stdout=_FakePipe([b"out\n"]),
                    wait_results=[0, 0],
                    terminate_error=cloud_acceptance.Interrupted(),
                )
                captured = _CapturedStdout()
                log_path = root / "term-intr.log"
                with mock.patch.object(sys, "stdout", captured):
                    with self.assertRaises(cloud_acceptance.Interrupted):
                        cloud_acceptance_process.run_step(
                            command, root, env, log_path, time.monotonic() + 10,
                            process_factory=lambda *_: proc,
                        )
                self.assertEqual(1, proc.terminate_calls)
                self.assertEqual(2, len(proc.wait_calls), "terminate() 中断跳过了清理 wait")
                self.assertEqual(1, proc.close_calls, "terminate() 中断跳过了资源关闭")
                self.assertTrue(proc.stdout.closed)
                parse_tokens(captured.text())

            # 3) cleanup wait 注入 Interrupted（叠加主 wait Interrupted）：仍完成资源关闭与 token 恢复
            with self.subTest(case="cleanup-wait-interrupted"):
                proc = _FakeRunStepProcess(
                    stdout=_FakePipe([b"out\n"]),
                    wait_results=[cloud_acceptance.Interrupted(), cloud_acceptance.Interrupted()],
                )
                captured = _CapturedStdout()
                log_path = root / "cleanup-wait-intr.log"
                with mock.patch.object(sys, "stdout", captured):
                    with self.assertRaises(cloud_acceptance.Interrupted):
                        cloud_acceptance_process.run_step(
                            command, root, env, log_path, time.monotonic() + 10,
                            process_factory=lambda *_: proc,
                        )
                self.assertEqual(1, proc.terminate_calls)
                self.assertEqual(2, len(proc.wait_calls))
                self.assertEqual(1, proc.close_calls, "cleanup wait 中断跳过了资源关闭")
                self.assertTrue(proc.stdout.closed)
                parse_tokens(captured.text())

            # 4) reader.join / closer.join 注入 Interrupted：仍传播中断、关闭资源并恢复 token
            with self.subTest(case="reader-join-interrupted"):
                proc = _FakeRunStepProcess(stdout=_FakePipe([b"out\n"]), wait_results=[0, 0])
                captured = _CapturedStdout()
                log_path = root / "reader-join-intr.log"
                orig_join = threading.Thread.join
                join_calls = 0

                def fail_first_join(thread_self: threading.Thread, timeout: float | None = None) -> None:
                    nonlocal join_calls
                    join_calls += 1
                    if join_calls == 1:
                        raise cloud_acceptance.Interrupted()
                    orig_join(thread_self, timeout=timeout)

                with mock.patch.object(sys, "stdout", captured), \
                     mock.patch.object(threading.Thread, "join", fail_first_join):
                    with self.assertRaises(cloud_acceptance.Interrupted):
                        cloud_acceptance_process.run_step(
                            command, root, env, log_path, time.monotonic() + 10,
                            process_factory=lambda *_: proc,
                        )
                self.assertEqual(1, proc.terminate_calls)
                self.assertTrue(proc.stdout.closed, "reader.join 中断跳过了资源关闭")
                parse_tokens(captured.text())

            with self.subTest(case="closer-join-interrupted"):
                gate = threading.Event()
                blocking_pipe = _BlockingPipe(gate, b"::add-mask::late-closer\n", block_close=True)
                proc = _FakeRunStepProcess(stdout=blocking_pipe, wait_results=[0, 0])
                captured = _CapturedStdout()
                log_path = root / "closer-join-intr.log"
                orig_join = threading.Thread.join
                join_calls = 0

                def fail_second_join(thread_self: threading.Thread, timeout: float | None = None) -> None:
                    nonlocal join_calls
                    join_calls += 1
                    if join_calls == 2:
                        raise cloud_acceptance.Interrupted()
                    orig_join(thread_self, timeout=timeout)

                started = time.monotonic()
                try:
                    with mock.patch.object(sys, "stdout", captured), \
                         mock.patch.object(threading.Thread, "join", fail_second_join):
                        with self.assertRaises(cloud_acceptance.Interrupted):
                            cloud_acceptance_process.run_step(
                                command, root, env, log_path, time.monotonic() + 10,
                                process_factory=lambda *_: proc,
                                cleanup_wait_timeout=0.1,
                                reader_join_timeout=0.03,
                                close_timeout=0.05,
                            )
                    self.assertLess(time.monotonic() - started, 2.0)
                    parse_tokens(captured.text())
                finally:
                    gate.set()
                    time.sleep(0.05)

            # 5) process_factory 直接抛 Interrupted 与真实信号在启动/清理阶段暂存后恢复原 handler
            if threading.current_thread() is threading.main_thread():
                received: list[int] = []

                def fake_sigterm_handler(signum: int, _frame: object) -> None:
                    received.append(signum)
                    raise cloud_acceptance.Interrupted()

                prev_sigterm = signal.getsignal(signal.SIGTERM)
                signal.signal(signal.SIGTERM, fake_sigterm_handler)
                try:
                    with self.subTest(case="process-factory-interrupted-restores-handler"):
                        captured = _CapturedStdout()
                        log_path = root / "factory-intr.log"
                        with mock.patch.object(sys, "stdout", captured):
                            with self.assertRaises(cloud_acceptance.Interrupted):
                                cloud_acceptance_process.run_step(
                                    command, root, env, log_path, time.monotonic() + 10,
                                    process_factory=lambda *_: (_ for _ in ()).throw(
                                        cloud_acceptance.Interrupted()),
                                )
                        self.assertIs(fake_sigterm_handler, signal.getsignal(signal.SIGTERM))
                        self.assertNotIn("::stop-commands::", captured.text())

                    with self.subTest(case="real-signal-deferred-during-startup"):
                        received.clear()
                        proc = _FakeRunStepProcess(stdout=_FakePipe([b"startup-sig\n"]), wait_results=[0, 0])

                        def factory_with_signal(*_args):
                            signal.raise_signal(signal.SIGTERM)
                            return proc

                        captured = _CapturedStdout()
                        log_path = root / "startup-sig.log"
                        with mock.patch.object(sys, "stdout", captured):
                            with self.assertRaises(cloud_acceptance.Interrupted):
                                cloud_acceptance_process.run_step(
                                    command, root, env, log_path, time.monotonic() + 10,
                                    process_factory=factory_with_signal,
                                )
                        self.assertEqual(1, proc.terminate_calls, "启动阶段信号未暂存导致新建进程未被终止")
                        self.assertEqual(1, len(proc.wait_calls), "启动阶段已收信号不应继续执行主 wait")
                        self.assertTrue(proc.stdout.closed)
                        self.assertEqual([signal.SIGTERM], received)
                        self.assertIs(fake_sigterm_handler, signal.getsignal(signal.SIGTERM))

                    with self.subTest(case="real-signal-deferred-during-cleanup"):
                        received.clear()
                        proc = _FakeRunStepProcess(stdout=_FakePipe([b"cleanup-sig\n"]), wait_results=[0, 0])
                        orig_terminate = proc.terminate

                        def terminate_with_signal() -> None:
                            orig_terminate()
                            signal.raise_signal(signal.SIGTERM)

                        proc.terminate = terminate_with_signal  # type: ignore[method-assign]
                        captured = _CapturedStdout()
                        log_path = root / "cleanup-sig.log"
                        with mock.patch.object(sys, "stdout", captured):
                            with self.assertRaises(cloud_acceptance.Interrupted):
                                cloud_acceptance_process.run_step(
                                    command, root, env, log_path, time.monotonic() + 10,
                                    process_factory=lambda *_: proc,
                                )
                        self.assertEqual(1, proc.terminate_calls)
                        self.assertEqual(2, len(proc.wait_calls), "清理阶段信号中断了后续清理 wait")
                        self.assertEqual(1, proc.close_calls, "清理阶段信号中断了资源关闭")
                        self.assertTrue(proc.stdout.closed)
                        parse_tokens(captured.text())
                        self.assertEqual([signal.SIGTERM], received)
                        self.assertIs(fake_sigterm_handler, signal.getsignal(signal.SIGTERM))
                finally:
                    signal.signal(signal.SIGTERM, prev_sigterm)

            # 6) WindowsOwnedProcess + _BlockingPipe：stdout.close 阻塞超时前必须已先关 Job/thread/process 句柄
            with self.subTest(case="windows-close-order-before-blocking-stdout"):
                gate = threading.Event()
                late_marker = "::add-mask::late-win-after-token"
                api = _FakeWindowsApi()
                api.stdout_pipe = _BlockingPipe(gate, f"{late_marker}\n".encode("utf-8"), block_close=True)
                proc = cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=api)
                captured = _CapturedStdout()
                log_path = root / "win-blocking-close.log"
                started = time.monotonic()
                try:
                    with mock.patch.object(sys, "stdout", captured):
                        code = cloud_acceptance_process.run_step(
                            command, root, env, log_path, time.monotonic() + 10,
                            process_factory=lambda *_: proc,
                            cleanup_wait_timeout=0.1,
                            reader_join_timeout=0.05,
                            close_timeout=0.05,
                        )
                    self.assertLess(time.monotonic() - started, 2.0)
                    self.assertNotEqual(0, code, "stdout.close() 阻塞超时不得伪报成功退出码 0")
                    self.assertIn(api.job_handle, api.closed_handles)
                    self.assertIn(api.thread_handle, api.closed_handles)
                    self.assertIn(
                        api.process_handle, api.closed_handles,
                        "WindowsOwnedProcess.close() 先关阻塞 stdout 导致 process_handle 泄露",
                    )
                    parse_tokens(captured.text())
                finally:
                    gate.set()
                    time.sleep(0.05)
                self.assertNotIn(late_marker, captured.text())
                if log_path.exists():
                    self.assertNotIn(late_marker, log_path.read_text(encoding="utf-8"))

            # 7) startup failure 注入 Interrupted 时仍完成全部句柄清理，且先关 Win32 句柄再关 stdout
            with self.subTest(case="windows-startup-failure-interrupt-and-close-order"):
                close_order: list[str] = []

                class _RecordingPipe(_FakePipe):
                    def close(self) -> None:
                        close_order.append("stdout")
                        super().close()

                api = _FakeWindowsApi(
                    fail_assign=OSError("AssignProcessToJobObject failed"),
                    fail_terminate_job=cloud_acceptance.Interrupted(),
                )
                api.stdout_pipe = _RecordingPipe([b"unused\n"])
                orig_close_handle = api.close_handle

                def record_close_handle(handle: int) -> None:
                    close_order.append(f"handle:{handle}")
                    orig_close_handle(handle)

                api.close_handle = record_close_handle  # type: ignore[method-assign]
                with self.assertRaisesRegex(OSError, "AssignProcessToJobObject failed"):
                    try:
                        cloud_acceptance_process.WindowsOwnedProcess(command, root, env, job_api=api)
                    except cloud_acceptance.Interrupted as exc:
                        self.fail(
                            f"startup failure 清理未隔离内部 Interrupted，覆盖了原始 OSError 并跳过剩余清理: {exc!r}"
                        )
                self.assertIn(api.thread_handle, api.closed_handles)
                self.assertIn(api.process_handle, api.closed_handles)
                self.assertTrue(api.stdout_pipe.closed)
                self.assertEqual(
                    [f"handle:{api.thread_handle}", f"handle:{api.process_handle}", "stdout"],
                    close_order,
                    f"startup failure 清理未先关 Win32 句柄再关 stdout: {close_order}",
                )


if __name__ == "__main__":
    unittest.main()
