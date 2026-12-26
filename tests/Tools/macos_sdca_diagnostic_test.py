"""Independent parser/policy unit tests; synthetic mutation only, never acceptance evidence."""
import copy
import json
import pathlib
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import macos_sdca_diagnostic as diag

START = "2026-12-26T12:00:00+00:00"
FINISH = "2026-12-26T12:05:00+00:00"
STAMP = "2026-12-26T12:01:00+00:00"
RUN = "sdca-test-fixture"

def row(mode):
    return {
        "caseId": diag.CASE, "runId": RUN, "timestampUtc": STAMP, "scenarioIds": ["API-MOD-272:boundary"],
        "apiIds": ["API-MOD-272"], "mode": mode, "catalogVersion": "catalog", "policy": "FullRegression",
        "modePassed": True, "modeOutcome": "Passed", "caseOutcome": "Passed", "executionStatus": "Succeeded",
        "actualStage": "Observe", "postconditionsPassed": True, "failureReasons": [], "crossModeDiscrepancies": [],
        "durationMs": 100, "assertions": [
            {"assertionId": "cleanup", "status": "Passed", "stage": "Cleanup"},
            {"assertionId": "status", "status": "Passed", "stage": "Execute", "expected": "Succeeded", "actual": "Succeeded"},
            {"assertionId": "stdout", "status": "Passed", "stage": "Observe", "expected": diag.STDOUT, "actual": diag.STDOUT},
        ],
    }

def trx():
    n = diag.NAMESPACE
    root = ET.Element(n + "TestRun", id="fixture-run")
    ET.SubElement(root, n + "Times", start=STAMP, finish=STAMP)
    defs = ET.SubElement(root, n + "TestDefinitions")
    definition = ET.SubElement(defs, n + "UnitTest", id="fixture-test", storage="Old8Lang.SdcaDiagnostic.dll")
    ET.SubElement(definition, n + "TestMethod", className="Old8Lang.SdcaDiagnostic.OriginalSdcaCase", name="OriginalSdcaBoundary")
    results = ET.SubElement(root, n + "Results")
    ET.SubElement(results, n + "UnitTestResult", testId="fixture-test", outcome="Passed")
    summary = ET.SubElement(root, n + "ResultSummary", outcome="Completed")
    ET.SubElement(summary, n + "Counters", total="1", executed="1", passed="1", failed="0")
    return root

class PolicyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.d = pathlib.Path(self.tmp.name).resolve()
        self.rows = [row(m) for m in sorted(diag.MODES)]

    def tearDown(self):
        self.tmp.cleanup()

    def inspect(self, rows):
        path = self.d / "modes.jsonl"
        path.write_text("\n".join(json.dumps(r) for r in rows))
        return diag.inspect_jsonl(path, RUN, START, FINISH)

    def test_accept_only_complete(self):
        self.assertTrue(diag.verdict(self.inspect(self.rows), {"outcome": "Passed"}, 0)[0])

    def test_missing_duplicate_stale_waiver_wrong_case_and_run(self):
        for invalid in (self.rows[:3], self.rows[:3] + self.rows[:1], self.rows + self.rows[:1]):
            with self.subTest(count=len(invalid)), self.assertRaises(ValueError):
                self.inspect(invalid)
        for key, value in (("runId", "old"), ("caseId", "other"), ("timestampUtc", "2026-12-26T11:00:00+00:00"),
                           ("knownDefectLink", "skip"), ("awaitingDefect", "skip"), ("policy", "StagedGate")):
            rows = copy.deepcopy(self.rows)
            rows[0][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.inspect(rows)

    def test_actual_timeout_wrong_output_cleanup_and_exit_fail(self):
        for key, value in (("executionStatus", "Timeout"), ("durationMs", 60000), ("postconditionsPassed", False),
                           ("actualStage", "Execute"), ("modePassed", False), ("crossModeDiscrepancies", ["mismatch"])):
            rows = copy.deepcopy(self.rows)
            rows[0][key] = value
            with self.subTest(key=key):
                self.assertFalse(diag.verdict(self.inspect(rows), {"outcome": "Passed"}, 0)[0])
        rows = copy.deepcopy(self.rows)
        rows[0]["assertions"][2]["actual"] = "fake"
        self.assertFalse(diag.verdict(self.inspect(rows), {"outcome": "Passed"}, 0)[0])
        rows = copy.deepcopy(self.rows)
        rows[0]["assertions"].pop()
        self.assertFalse(diag.verdict(self.inspect(rows), {"outcome": "Passed"}, 0)[0])
        self.assertFalse(diag.verdict(self.inspect(self.rows), {"outcome": "Failed"}, 1)[0])
        self.assertFalse(diag.verdict(self.inspect(self.rows), {"outcome": "Passed"}, 1)[0])

    def test_reject_root_and_ancestor_aliases_before_manifest_read(self):
        real = self.d / "real" / "artifact"
        real.mkdir(parents=True)
        (real / "manifest.json").write_text("{}")
        root_link = self.d / "root-link"
        root_link.symlink_to(real, target_is_directory=True)
        ancestor_link = self.d / "ancestor-link"
        ancestor_link.symlink_to(real.parent, target_is_directory=True)
        self.assertEqual(real, diag.canonical_artifact_root(real))
        for link in (root_link, ancestor_link / "artifact"):
            with self.subTest(link=link), self.assertRaisesRegex(ValueError, "symlink"):
                diag.verify_existing(link, diag.sha(real / "manifest.json"), "candidate")
        with self.assertRaisesRegex(ValueError, "parent traversal"):
            diag.canonical_artifact_root(real / ".." / "artifact")

    def test_compile_diagnostics_fail_closed(self):
        path = self.d / "compile.log"
        path.write_bytes(b"")
        diag.require_clean_compilation(path)
        for message in ("\n", " \t", "warning CS1701: mismatched reference", "警告 CS1701: 引用不匹配", "unexpected compiler output"):
            path.write_text(message)
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, "emitted diagnostics"):
                diag.require_clean_compilation(path)

    def test_trx_exact_row_and_counters(self):
        path = self.d / "target.trx"
        for mutate in (
            lambda root: root.find(".//" + diag.NAMESPACE + "Counters").set("total", "0"),
            lambda root: root.find(".//" + diag.NAMESPACE + "UnitTest").set("storage", "Other.dll"),
            lambda root: root.find(".//" + diag.NAMESPACE + "UnitTestResult").set("outcome", "NotExecuted"),
            lambda root: root.find(".//" + diag.NAMESPACE + "Times").set("start", "2026-12-26T11:00:00+00:00"),
            lambda root: root.find(".//" + diag.NAMESPACE + "TestMethod").set("name", "Wrong"),
        ):
            root = trx()
            mutate(root)
            ET.ElementTree(root).write(path, encoding="utf-8")
            with self.assertRaises(ValueError):
                diag.inspect_trx(path, START, FINISH)
        ET.ElementTree(trx()).write(path, encoding="utf-8")
        self.assertEqual(diag.inspect_trx(path, START, FINISH)["outcome"], "Passed")

if __name__ == "__main__":
    unittest.main()
