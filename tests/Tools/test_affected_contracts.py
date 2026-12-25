#!/usr/bin/env python3
"""affected_contracts.py 的回归测试：改动到特性的对应关系，以及以证据为准的判定。"""
from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))

import affected_contracts as affected  # noqa: E402
from test_contract_rules import git  # noqa: E402

SYNTAX, API = affected.CATALOGS
SUITE = affected.contract_rules.SUITE
FOUR_MODES = ["Interpreter", "Il", "Vm", "VmRoundTrip"]


def case(case_id: str, feature: str, suite: str = "S", **extra) -> dict:
    return {"caseId": case_id, "suite": suite, "featureIds": [feature], "apiIds": [],
            "scenarioIds": [f"{feature}:normal"], "modes": FOUR_MODES, **extra}


class AnalyzeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        git(self.root, "init", "-q", "-b", "master")
        self.syntax = {"entries": [
            {"id": "SYN-OP-001", "ebnfRules": ["add"], "applicableDimensions": ["normal"]},
            {"id": "SYN-OP-002", "ebnfRules": ["compare"], "applicableDimensions": ["normal"]}]}
        self.write(SYNTAX, json.dumps(self.syntax))
        self.write(API, json.dumps({"entries": [{"id": "API-GLB-001", "implFile": "Old8Lang.Runtime/Len.cs"}, {"id": "API-CLI-001", "callForm": "CliIntegration"}]}))
        self.write(affected.EBNF, "add = a, '+', b ;\ncompare = a, '<', b ;\n")
        self.write(affected.contract_rules.MANIFEST, json.dumps({"entries": [
            {"id": "FILE-1", "file": "one.old8", "resources": ["lib/util.old8"]}, {"id": "FILE-2", "file": "two.old8"}]}))
        self.write(affected.KNOWN_DEFECTS, json.dumps({"conformanceEntries": []}))
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "-m", "base")
        self.base = git(self.root, "rev-parse", "HEAD")

    def write(self, relative: str, text: str) -> None:
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def analyze(self) -> affected.Impact:
        return affected.analyze(self.root, self.base, affected.changed_files(self.root, self.base))

    def test_no_or_unrelated_change(self):
        self.write("Docs/README.md", "x")
        self.write("apps/Old8Lang.Ide/View.cs", "class View;")
        self.assertFalse(self.analyze())

    def test_contract_file_selects_its_class_and_features(self):
        self.write(f"{SUITE}/Language/AddTests.cs", 'class AddTests { string id = "SYN-OP-001:normal", bad = "SYN-XX-999"; }')
        self.assertEqual(
            affected.Impact({"SYN-OP-001"}, {"Old8Lang.Tests.Conformance.Language.AddTests"}), self.analyze())

    def test_app_selects_cli_contracts_and_replay(self):
        self.write("apps/Old8Lang.App/Commands/CheckCommand.cs", "class CheckCommand;")
        self.assertEqual(affected.Impact({"API-CLI-001"}, {affected.FILE_SUITE, affected.EXPORT_SUITE}), self.analyze())

    def test_committed_branch_changes_still_count(self):
        git(self.root, "checkout", "-q", "-b", "feature")
        self.syntax["entries"][1]["applicableDimensions"].append("negative")
        self.write(SYNTAX, json.dumps(self.syntax))
        git(self.root, "commit", "-qam", "change")
        self.assertEqual(self.base, affected.default_base(self.root))
        self.assertEqual({"SYN-OP-002"}, self.analyze().features)

    def test_ebnf_shared_file_and_implementation(self):
        self.write(affected.EBNF, "add = a, '+', b ;\n\ncompare = a, ( '<' | '>' ), b ;\n")
        self.write("tests/TestFiles/Conformance/lib/util.old8", "// x")
        self.write("Old8Lang.Runtime/Len.cs", "class Len;")
        self.write(affected.KNOWN_DEFECTS, json.dumps({"conformanceEntries": [{"caseId": "SYN-OP-001-N1"}]}))
        self.assertEqual(
            affected.Impact({"SYN-OP-002", "API-GLB-001"}, set(), {"FILE-1", "SYN-OP-001-N1"}), self.analyze())

    def test_matrix_features_ignore_notes_and_tests(self):
        self.syntax["entries"][0]["knownDefects"] = []
        self.write(SYNTAX, json.dumps(self.syntax))
        self.write(f"{SUITE}/Combinatorial/Snippets.cs", 'class Snippets { string id = "SYN-OP-002"; }')
        self.assertEqual(set(), affected.matrix_features(self.root, self.base))
        self.syntax["entries"][0]["applicableDimensions"].append("negative")
        self.syntax["entries"].append({"id": "SYN-OP-003", "ebnfRules": [], "applicableDimensions": ["normal"]})
        self.write(SYNTAX, json.dumps(self.syntax))
        self.write(affected.EBNF, "add = a, '+', b ;\ncompare = a, '>', b ;\n")
        self.assertEqual({"SYN-OP-001", "SYN-OP-002", "SYN-OP-003"}, affected.matrix_features(self.root, self.base))

    def test_unmappable_source_or_framework_selects_everything(self):
        for relative in ("Old8Lang.VirtualMachine/Engine.cs", "Old8Lang.Modules.Official/M.cs", "libs/Old8LangLib/X.cs",
                         "Directory.Build.props", f"{SUITE}/Infrastructure/X.cs", f"{SUITE}/ConformanceHarness.cs"):
            with self.subTest(relative):
                impact = affected.analyze(self.root, self.base, [relative])
                self.assertEqual([relative], impact.unmapped)
                inventory = {"cases": [case("A", "SYN-OP-001"), case("B", "SYN-OP-002")]}
                self.assertEqual(2, len(affected.select(inventory, impact)))


class JudgeTests(unittest.TestCase):
    def rows(self, case_id: str, *outcomes: str) -> list[dict]:
        return [{"runId": "r", "caseId": case_id, "mode": m, "modeOutcome": o} for m, o in zip(FOUR_MODES, outcomes)]

    def test_requires_complete_evidence(self):
        cases = [case(i, "SYN-OP-001") for i in ("OK", "KNOWN", "WAIT", "OPEN", "FAILED", "BLOCKED", "PARTIAL", "NONE", "STALE")]
        rows = [
            *self.rows("OK", *["Passed"] * 4), *self.rows("KNOWN", "Passed", "Passed", "KnownFailure", "KnownFailure"),
            *self.rows("WAIT", "KnownFailure", "Passed", "AwaitingBaseline", "AwaitingBaseline"),
            *self.rows("OPEN", *["Undecided"] * 4),
            *self.rows("FAILED", "Passed", "Failed", "Passed", "Passed"),
            *self.rows("BLOCKED", "Failed", "Blocked", "Blocked", "Blocked"), *self.rows("PARTIAL", "Passed"),
            *({**row, "runId": "old"} for row in self.rows("STALE", *["Passed"] * 4)),
        ]
        problems, accepted = affected.judge(cases, rows, "r")
        self.assertEqual(["FAILED: 未通过", "BLOCKED: 未通过", "PARTIAL: 没有执行证据", "NONE: 没有执行证据",
                          "STALE: 没有执行证据"], problems)
        self.assertEqual({"已知缺陷": ["KNOWN"], "等待 VM 清洁基线": ["WAIT"], "待裁定": ["OPEN"], "缺少环境，未执行": []}, accepted)

    def test_missing_environment_is_listed_not_passed(self):
        cases = [case("PY", "SYN-OP-001", environmentDependencies=["python_runtime"])]
        with mock.patch.object(affected.conformance_report, "environment_available", return_value=False):
            problems, accepted = affected.judge(cases, [], "r")
        self.assertEqual(([], ["PY"]), (problems, accepted["缺少环境，未执行"]))
        with mock.patch.object(affected.conformance_report, "environment_available", return_value=True):
            problems, accepted = affected.judge(cases, [], "r")
        self.assertEqual((["PY: 没有执行证据"], []), (problems, accepted["缺少环境，未执行"]))

    def test_uncovered_dimension(self):
        catalog = {"entries": [
            {"id": "SYN-OP-001", "applicableDimensions": ["normal", "negative", "gap", "none"], "excludedDimensions": {"none": "x"}},
            {"id": "SYN-OP-002", "applicableDimensions": ["normal"]}]}
        inventory = {"cases": [case("A", "SYN-OP-001")]}
        self.assertEqual(
            ["SYN-OP-001:negative"], affected.uncovered({"SYN-OP-001"}, inventory, [catalog], {"SYN-OP-001:gap"}))


if __name__ == "__main__":
    unittest.main()
