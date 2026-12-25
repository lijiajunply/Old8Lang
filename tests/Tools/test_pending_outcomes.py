#!/usr/bin/env python3
"""等待 VM 清洁基线、待裁定、历史用例与豁免：都不能被当成覆盖，严格档都不接受。"""
from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

import conformance_report
import scenario_coverage as coverage

MODES = ["Interpreter", "Il", "Vm", "VmRoundTrip"]


def row(mode: str, outcome: str, **extra) -> dict:
    status = "Failed" if outcome == "KnownFailure" else "Passed"
    return {"caseId": "A", "mode": mode, "modeOutcome": outcome, "runId": "r", "catalogVersion": "v", "postconditionsPassed": True,
            "modePassed": True, "assertions": [{"assertionId": "stdout", "status": status}], "featureIds": ["SYN-OP-001"]} | extra


def outcomes(*values: str) -> list[dict]:
    return [row(mode, value, **({"awaitingDefect": "CMD-900"} if value == "AwaitingBaseline" else {})) for mode, value in zip(MODES, values)]


class PendingOutcomeTests(unittest.TestCase):
    catalog = {"entries": [{"id": "SYN-OP-001", "name": "加法", "applicableDimensions": ["normal"], "excludedDimensions": {}}]}
    inventory = {"cases": [{"caseId": "A", "modes": MODES, "scenarioIds": ["SYN-OP-001:normal"]}]}

    def reconcile(self, rows: list[dict], strict: bool = False) -> list[str]:
        return conformance_report.reconcile_evidence(rows, {("A", m): ["stdout"] for m in MODES}, "r", "v", strict)[0]

    def status(self, *values: str) -> str:
        result = coverage.compute(self.catalog, {"entries": []}, self.inventory, outcomes(*values), set(), "r")
        return result["entries"][0]["scenarios"][0]["status"]

    def test_status(self):
        for values, expected in (
            (["Passed"] * 4, coverage.COVERED),
            (["Passed", "Passed", "AwaitingBaseline", "AwaitingBaseline"], coverage.GAP),
            (["Passed", "KnownFailure", "Passed", "AwaitingBaseline"], coverage.GAP),
            (["Passed", "KnownFailure", "Passed", "Passed"], coverage.DEFECT_ONLY),
            (["Undecided"] * 4, coverage.UNDECIDED),
            (["Undecided", "Undecided", "AwaitingBaseline", "AwaitingBaseline"], coverage.GAP),
            (["Passed", "Failed", "AwaitingBaseline", "AwaitingBaseline"], coverage.GAP),
        ):
            self.assertEqual(expected, self.status(*values), values)

    def test_accepted_by_default_and_rejected_in_strict(self):
        for values in (["Passed", "Passed", "AwaitingBaseline", "AwaitingBaseline"], ["Undecided"] * 4):
            self.assertEqual([], self.reconcile(outcomes(*values)))
            self.assertTrue(self.reconcile(outcomes(*values), strict=True))

    def test_only_vm_modes_may_wait_and_must_name_the_defect(self):
        errors = self.reconcile(outcomes("AwaitingBaseline", "Passed", "Passed", "Passed"))
        self.assertIn("只有 VM 与字节码往返可以等待清洁基线", "\n".join(errors))
        rows = outcomes("Passed", "Passed", "Passed", "AwaitingBaseline")
        del rows[3]["awaitingDefect"]
        self.assertTrue(self.reconcile(rows))

    def test_exemption_with_passing_case_must_be_removed(self):
        catalog = {"entries": [self.catalog["entries"][0] | {"excludedDimensions": {"normal": "该维度在语义上并不存在。"}}]}
        result = coverage.compute(catalog, {"entries": []}, self.inventory, outcomes(*["Passed"] * 4), set(), "r")
        self.assertEqual(1, len(coverage.disproved_exemptions(result, catalog)))
        self.assertEqual([], coverage.disproved_exemptions(result, self.catalog))

    def test_cli_evidence_covers_only_cli_scenarios(self):
        api = {"entries": [{"id": "API-CLI-001", "callForm": "CliIntegration"}, {"id": "API-GLB-001", "callForm": "GlobalFunction"}]}
        for scenario, modes, valid in (
            ("API-CLI-001:exit_code", ["Cli"], True),
            ("SYN-FN-007:static_check_export", ["Cli"], True),
            ("API-CLI-001:exit_code", MODES, False),
            ("SYN-FN-007:static_check_export", MODES, False),
            ("API-GLB-001:normal", MODES, True),
            ("API-GLB-001:normal", ["Cli"], False),
            ("API-GLB-001:normal", [*MODES, "Cli"], False),
            ("API-CLI-001:exit_code", [*MODES, "Cli"], False),
        ):
            inventory = {"cases": [{"caseId": "A", "modes": modes, "scenarioIds": [scenario]}]}
            self.assertEqual(valid, not coverage.validate_cli_cases(api, inventory), (scenario, modes))

    def test_migrated_files_must_be_registered(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "Language" / "Migrated" / "Errors"
            root.mkdir(parents=True)
            (root / "ATests.cs").write_text("class ATests\n{\n    [Fact]\n    public void F() { }\n}\n", encoding="utf-8")
            (root / "Helper.cs").write_text("class Helper;", encoding="utf-8")
            check = lambda files: coverage.validate_migrated({"files": files}, Path(temp), {"SYN-OP-001"})  # noqa: E731
            self.assertEqual([], check({"Errors/ATests.cs": {"features": ["SYN-OP-001"]}}))
            self.assertIn("未登记特性", check({})[0])
            self.assertEqual(2, len(check({"Errors/ATests.cs": {"features": ["SYN-OP-404"]}, "Gone.cs": {"features": ["SYN-OP-001"]}})))


class TrxCaseIdRecoveryTests(unittest.TestCase):
    def test_real_structure_and_fail_closed_probe(self):
        self.assertEqual([], conformance_report.run_trx_probe())


if __name__ == "__main__":
    unittest.main()
