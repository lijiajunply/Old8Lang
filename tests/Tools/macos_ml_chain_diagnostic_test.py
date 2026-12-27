"""macOS ML 训练链诊断的合成夹具自测：不调用 dotnet、不访问网络，结果不是任何验收证据。"""
import contextlib
import copy
import io
import json
import os
import re
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import macos_ml_chain_diagnostic as diag  # noqa: E402

START, STAMP, FINISH = (f"2026-12-26T12:0{minute}:00+00:00" for minute in (0, 1, 5))
RUN = "ml-chain-1-1"
ML004 = "API-MOD-ML004-N1"
WORKFLOW = Path(__file__).resolve().parents[2] / diag.WORKFLOW


def mode_row(case_id, mode):
    spec = diag.CASES[case_id]
    return {
        "runId": RUN, "timestampUtc": STAMP, "caseId": case_id, "scenarioIds": list(spec["scenarioIds"]),
        "featureIds": [], "apiIds": list(spec["apiIds"]), "mode": mode, "modeOutcome": "Passed",
        "postconditionsPassed": True, "modePassed": True, "caseOutcome": "Passed", "executionStatus": "Succeeded",
        "actualStage": "Observe", "failureReasons": [], "crossModeDiscrepancies": [], "policy": "FullRegression",
        "catalogVersion": diag.CATALOG_VERSION, "durationMs": 100, "assertions": [
            {"assertionId": "cleanup", "status": "Passed", "stage": "Cleanup"},
            {"assertionId": "status", "status": "Passed", "stage": "Execute", "expected": "Succeeded", "actual": "Succeeded"},
            {"assertionId": "stdout", "status": "Passed", "stage": "Observe", "expected": spec["stdout"],
             "actual": spec["stdout"]},
        ],
    }


def all_rows():
    return [mode_row(case_id, mode) for case_id in diag.CASES for mode in diag.MODES]


def time_out(rows, case_id=ML004, mode="Interpreter", duration=60004):
    """按原适配器的真实形态把一个模式改为超时。"""
    for row in rows:
        if row["caseId"] != case_id:
            continue
        row["caseOutcome"] = "Failed"
        if row["mode"] == mode:
            row.update(modePassed=False, modeOutcome="Failed", executionStatus="Timeout", actualStage="Execute",
                       durationMs=duration, failureReasons=["预期成功，但实际状态为 Timeout"])
            row["assertions"][1].update(status="Failed", actual="Timeout")
            row["assertions"][2] = {"assertionId": "stdout", "status": "Blocked", "stage": "Execute"}
    return rows


def trx_tree(failed=()):
    n = diag.NAMESPACE
    root = ET.Element(n + "TestRun", id="fixture-run")
    ET.SubElement(root, n + "Times", start=STAMP, finish=STAMP)
    results = ET.SubElement(root, n + "Results")
    for index, case_id in enumerate(diag.CASES):
        ET.SubElement(results, n + "UnitTestResult", testId="unit", executionId=f"run-{index}",
                      testName=f'{diag.CLASS}.{diag.METHOD}(caseId: "{case_id}", caseDef: ConformanceCase {{ }})',
                      outcome="Failed" if case_id in failed else "Passed", duration="00:00:01.0000000",
                      startTime=STAMP, endTime=STAMP)
    unit = ET.SubElement(ET.SubElement(root, n + "TestDefinitions"), n + "UnitTest", id="unit",
                         storage=f"/work/candidate/{diag.OUTPUT}/{diag.ASSEMBLY}".lower())
    ET.SubElement(unit, n + "TestMethod", className=diag.CLASS, name=diag.METHOD)
    summary = ET.SubElement(root, n + "ResultSummary", outcome="Failed" if failed else "Completed")
    ET.SubElement(summary, n + "Counters", total="5", executed="5", passed=str(5 - len(failed)),
                  failed=str(len(failed)), error="0", timeout="0", aborted="0", notExecuted="0")
    return root


class FixtureTest(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name).resolve()

    def write(self, directory, rows, trx):
        (directory / "modes.jsonl").write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
        ET.ElementTree(trx).write(directory / "results.trx", encoding="utf-8")

    def evaluate(self, rows, trx, exit_code=0):
        self.write(self.root, rows, trx)
        return diag.evaluate(self.root, RUN, {"startedAt": START, "finishedAt": FINISH, "exitCode": exit_code})


class EvidenceTests(FixtureTest):
    def test_complete_pass(self):
        verdict = self.evaluate(all_rows(), trx_tree())
        self.assertEqual([], verdict["diagnosticProblems"])
        self.assertEqual(15, len(verdict["modes"]))
        self.assertEqual([10_000] * 9 + [60_000] * 6, [mode["timeoutMs"] for mode in verdict["modes"]])

    def test_genuine_mode_timeout_is_preserved_as_failure(self):
        verdict = self.evaluate(time_out(all_rows()), trx_tree({ML004}), 1)
        self.assertIn(f"{ML004}/Interpreter: Timeout 60004ms（时限 60000ms）", verdict["diagnosticProblems"])
        self.assertIn(f"{ML004}: TRX Failed", verdict["diagnosticProblems"])
        mode = next(item for item in verdict["modes"] if (item["caseId"], item["mode"]) == (ML004, "Interpreter"))
        self.assertEqual(("Timeout", 60004), (mode["executionStatus"], mode["durationMs"]))

    def test_trx_only_failure_is_not_hidden(self):
        self.assertEqual([f"{ML004}: TRX Failed"],
                         self.evaluate(all_rows(), trx_tree({ML004}), 1)["diagnosticProblems"])

    def test_missing_duplicate_and_reordered_modes_rejected(self):
        rows = all_rows()
        for name, invalid in (("missing", rows[:-1]), ("case", rows[:-3]), ("duplicate", rows + rows[-1:]),
                              ("replaced", rows[:-1] + rows[-2:-1]), ("order", [rows[1], rows[0], *rows[2:]]),
                              ("empty", [])):
            with self.subTest(name), self.assertRaises(ValueError):
                self.evaluate(invalid, trx_tree())

    def test_wrong_identity_waiver_skip_and_stale_rows_rejected(self):
        for key, value in (
            ("runId", "other"), ("caseId", "API-MOD-272-boundary"), ("mode", "VmRoundTrip"), ("apiIds", []),
            ("scenarioIds", []), ("timestampUtc", "2026-12-26T11:00:00+00:00"), ("policy", "StagedGate"),
            ("knownDefectLink", "CMD-1"), ("awaitingDefect", "CMD-1"), ("openQuestion", "x"), ("catalogVersion", "x"),
            ("executionStatus", "SkippedEnvironment"), ("executionStatus", "Blocked"), ("durationMs", -1),
            ("durationMs", "100"),
        ):
            rows = all_rows()
            rows[0][key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                self.evaluate(rows, trx_tree())

    def test_self_contradicting_rows_rejected(self):
        def output(row):
            row["assertions"][2]["actual"] = "fake"

        def dropped(row):
            row["assertions"].pop()

        for name, change in (
            ("mode", lambda row: row.update(modePassed=False)), ("outcome", lambda row: row.update(modeOutcome="Failed")),
            ("case", lambda row: row.update(caseOutcome="Failed")), ("reasons", lambda row: row.update(failureReasons=["x"])),
            ("status", lambda row: row.update(executionStatus="Timeout")), ("output", output), ("dropped", dropped),
            ("discrepancy", lambda row: row.update(crossModeDiscrepancies=["x"])),
        ):
            rows = all_rows()
            change(rows[0])
            with self.subTest(name), self.assertRaises(ValueError):
                self.evaluate(rows, trx_tree())
        with self.assertRaisesRegex(ValueError, "未到时限"):
            self.evaluate(time_out(all_rows(), duration=500), trx_tree({ML004}), 1)

    def test_pass_over_limit_is_not_green(self):
        rows = all_rows()
        rows[0]["durationMs"] = 10_000
        self.assertEqual(1, len(self.evaluate(rows, trx_tree())["diagnosticProblems"]))

    def test_trx_jsonl_and_exit_code_must_agree(self):
        for rows, failed, code in ((time_out(all_rows()), (), 0), (all_rows(), (), 1), (all_rows(), {ML004}, 0),
                                   (all_rows(), {ML004}, 2)):
            with self.subTest(failed=failed, code=code), self.assertRaises(ValueError):
                self.evaluate(rows, trx_tree(failed), code)

    def test_invalid_trx_rejected(self):
        def find(root, name):
            return root.find(".//" + diag.NAMESPACE + name)

        def drop(root):
            results = find(root, "Results")
            results.remove(results[0])

        def duplicate(root):
            results = find(root, "Results")
            results[1].set("testName", results[0].get("testName"))

        for name, change in (
            ("missing", drop), ("duplicate", duplicate),
            ("extra", lambda root: find(root, "Results").append(copy.deepcopy(find(root, "UnitTestResult")))),
            ("wrong-case", lambda root: find(root, "UnitTestResult").set("testName", "Other.Test")),
            ("skipped", lambda root: find(root, "UnitTestResult").set("outcome", "NotExecuted")),
            ("execution", lambda root: find(root, "UnitTestResult").set("executionId", "run-1")),
            ("method", lambda root: find(root, "TestMethod").set("name", "Other")),
            ("assembly", lambda root: find(root, "UnitTest").set("storage", "/work/other.dll")),
            ("counter", lambda root: find(root, "Counters").set("passed", "4")),
            ("aborted", lambda root: find(root, "Counters").set("aborted", "1")),
            ("summary", lambda root: find(root, "ResultSummary").set("outcome", "Failed")),
            ("stale", lambda root: find(root, "Times").set("start", "2026-12-26T11:00:00+00:00")),
        ):
            root = trx_tree()
            change(root)
            with self.subTest(name), self.assertRaises(ValueError):
                self.evaluate(all_rows(), root)


class ExecuteTests(FixtureTest):
    """以合成阶段结果走完整 execute 流程，核对状态、退出码与证据保留。"""

    def run_execute(self, *, rows=None, failed=(), codes=None, timeout=None, gone=True, sdk=diag.REQUIRED_SDK,
                    states=None, raises=None, dlls=None):
        self.evidence = self.root / "evidence"
        self.ran = []
        codes = codes or {}

        def fake_phase(record, candidate, env, evidence, interval=2.0):
            name = record["name"]
            self.ran.append(name)
            (evidence / f"{name}.log").write_text("fixture", encoding="utf-8")
            record.update(startedAt=START, finishedAt=FINISH, exitCode=codes.get(name, 0), outerTimeout=name == timeout,
                          processGroupGone=gone)
            if name == "test":
                if raises:
                    (evidence / "modes.jsonl").write_text(json.dumps(all_rows()[0]) + "\n{broken", encoding="utf-8")
                    raise raises
                self.write(evidence, all_rows() if rows is None else rows, trx_tree(failed))

        worker = {"identity": {"runId": "1", "runAttempt": "1", "candidateSha": diag.CANDIDATE_SHA}, "childEnv": {},
                  "environment": {"imageOs": "macos26", "imageVersion": "fixture", "dotnet": sdk, "cpuCount": 3,
                                  "runnerArch": "ARM64"}}
        with mock.patch.object(diag, "bind_worker", return_value=worker), \
                mock.patch.object(diag, "candidate_state", side_effect=states or (lambda _: copy.deepcopy(diag.CLEAN_STATE))), \
                mock.patch.object(diag, "release_dlls", side_effect=dlls or (lambda _: {diag.ASSEMBLY: "0"})), \
                mock.patch.object(diag, "run_phase", side_effect=fake_phase), \
                mock.patch.dict(os.environ), contextlib.redirect_stdout(io.StringIO()):
            os.environ.pop("GITHUB_STEP_SUMMARY", None)
            code = diag.execute(self.root / "candidate", self.evidence)
        report = json.loads((self.evidence / "diagnostic.json").read_text(encoding="utf-8"))
        self.assertEqual((code, False, False, diag.STATE),
                         (report["exitCode"], report["authorizesMerge"], report["platformAcceptance"], report["scope"]))
        manifest = json.loads((self.evidence / "manifest.json").read_text(encoding="utf-8"))
        self.assertEqual({path.name for path in self.evidence.iterdir()} - {"manifest.json"},
                         {item["path"] for item in manifest["files"]})
        return code, report

    def test_pass_runs_each_phase_once(self):
        code, report = self.run_execute()
        self.assertEqual((0, "DIAGNOSTIC_PASS"), (code, report["status"]))
        self.assertEqual(["restore", "build", "test"], self.ran)
        self.assertEqual({"imageVersion": False, "cpuCount": True, "runnerArch": True}, report["matchesReference"])
        self.assertIn("mlTrainerStepTiming", report["unavailable"])

    def test_genuine_failure_keeps_raw_evidence(self):
        code, report = self.run_execute(rows=time_out(all_rows()), failed={ML004}, codes={"test": 1})
        self.assertEqual((1, "DIAGNOSTIC_FAILED"), (code, report["status"]))
        self.assertTrue((self.evidence / "results.trx").is_file())
        self.assertEqual(15, len(report["modes"]))

    def test_incomplete_evidence_is_blocked_and_described(self):
        code, report = self.run_execute(rows=all_rows()[:12])
        self.assertEqual((2, "DIAGNOSTIC_BLOCKED"), (code, report["status"]))
        self.assertEqual([f"API-MOD-ML005-N1/{mode}" for mode in diag.MODES], report["partialEvidence"]["missing"])

    def test_outer_timeout_stops_later_phases(self):
        code, report = self.run_execute(timeout="build", codes={"build": 124})
        self.assertEqual((124, "DIAGNOSTIC_TIMEOUT"), (code, report["status"]))
        self.assertEqual(["restore", "build"], self.ran)

    def test_interruption_preserves_partial_rows(self):
        code, report = self.run_execute(raises=diag.core.Interrupted())
        self.assertEqual((130, "DIAGNOSTIC_INTERRUPTED"), (code, report["status"]))
        self.assertEqual((1, 1, 14), (len(report["partialEvidence"]["modes"]),
                                      report["partialEvidence"]["unreadableLines"],
                                      len(report["partialEvidence"]["missing"])))

    def test_build_failure_wrong_sdk_and_leftover_process_block(self):
        for name, options, ran in (
            ("build", {"codes": {"build": 1}}, ["restore", "build"]), ("sdk", {"sdk": "11.0.102"}, []),
            ("process", {"gone": False}, ["restore"]),
        ):
            with self.subTest(name):
                self.root = self.root / name
                self.root.mkdir()
                code, report = self.run_execute(**options)
                self.assertEqual((2, "DIAGNOSTIC_BLOCKED", ran), (code, report["status"], self.ran))

    def test_changed_checkout_or_binaries_block(self):
        dirty = {**diag.CLEAN_STATE, "changes": ["M x"]}
        for name, options in (("before", {"states": [dirty, dirty]}), ("after", {"states": [diag.CLEAN_STATE, dirty]}),
                              ("dll", {"dlls": [{diag.ASSEMBLY: "0"}, {diag.ASSEMBLY: "1"}]})):
            with self.subTest(name):
                self.root = self.root / name
                self.root.mkdir()
                code, report = self.run_execute(**options)
                self.assertEqual((2, "DIAGNOSTIC_BLOCKED"), (code, report["status"]))

    def test_existing_or_nested_evidence_refused_untouched(self):
        existing = self.root / "evidence"
        existing.mkdir()
        with self.assertRaises(ValueError):
            diag.execute(self.root / "candidate", existing)
        self.assertEqual([], list(existing.iterdir()))
        with self.assertRaises(ValueError):
            diag.execute(self.root, self.root / "nested")


class PhaseTests(FixtureTest):
    """用当前 Python 解释器作为受控子进程，验证外层时限、退出码与进程组回收。"""

    def run_script(self, script, limit):
        record = {"name": "probe", "command": [sys.executable, "-c", script], "limitSeconds": limit, "exitCode": None}
        # run_step 直接写 sys.stdout.buffer，故用带 buffer 的文本流承接。
        with contextlib.redirect_stdout(io.TextIOWrapper(io.BytesIO(), encoding="utf-8")):
            diag.run_phase(record, self.root, dict(os.environ), self.root, 0.05)
        return record

    def test_exit_code_log_and_samples(self):
        record = self.run_script("print('hello'); raise SystemExit(3)", 30)
        self.assertEqual((3, False, True), (record["exitCode"], record["outerTimeout"], record["processGroupGone"]))
        self.assertIn("hello", (self.root / "probe.log").read_text(encoding="utf-8"))
        self.assertIsNotNone(record["logSha256"])

    def test_outer_timeout_reaps_owned_group_and_keeps_output(self):
        script = ("import subprocess,sys,time; subprocess.Popen([sys.executable,'-c','import time; time.sleep(60)']);"
                  "print('partial', flush=True); time.sleep(60)")
        record = self.run_script(script, 2)
        self.assertEqual((124, True, True), (record["exitCode"], record["outerTimeout"], record["processGroupGone"]))
        self.assertIn("partial", (self.root / "probe.log").read_text(encoding="utf-8"))

    def test_child_exit_124_is_not_outer_timeout(self):
        self.assertFalse(self.run_script("raise SystemExit(124)", 30)["outerTimeout"])

    def test_ps_parsing_keeps_only_owned_group(self):
        text = "  10  10  2048   0:01.50 /usr/bin/dotnet\n  11  10  1024 1-02:03:04 test host\n  12  99  4096   9:00.00 other\n"
        self.assertEqual([(10, "dotnet", 2048, 1.5), (11, "test host", 1024, 93784.0)],
                         [(p["pid"], p["name"], p["rssKiB"], p["cpuSeconds"]) for p in diag.parse_ps(text, 10)])


class IdentityTests(unittest.TestCase):
    ENV = {"O8_CANDIDATE_BRANCH": diag.CANDIDATE_BRANCH, "O8_CANDIDATE_SHA": diag.CANDIDATE_SHA,
           "O8_BASELINE_SHA": diag.BASELINE_SHA, "O8_GATE_REVIEW_DIGEST": diag.GATE_DIGEST, "O8_PROFILE": "platform",
           "GITHUB_RUN_ATTEMPT": "1"}

    def test_only_pinned_identity_and_first_attempt(self):
        diag.check_pinned(self.ENV)
        for name in self.ENV:
            for value in ("", "2"):
                with self.subTest(name=name, value=value), self.assertRaises(ValueError):
                    diag.check_pinned({**self.ENV, name: value})

    def test_workflow_path_is_bound_only_temporarily(self):
        original = diag.core.WORKFLOW
        with self.assertRaises(RuntimeError), diag.bound_workflow():
            self.assertEqual(diag.WORKFLOW, diag.core.WORKFLOW)
            raise RuntimeError
        self.assertEqual(original, diag.core.WORKFLOW)

    def test_environment_requires_actual_sdk_and_image(self):
        good = {"imageOs": "macos26", "imageVersion": "x", "dotnet": diag.REQUIRED_SDK}
        diag.check_environment(good)
        for key, value in (("dotnet", "10.0.100"), ("imageOs", None), ("imageVersion", None)):
            with self.subTest(key), self.assertRaises(ValueError):
                diag.check_environment({**good, key: value})

    def test_runtime_overrides_are_recognised(self):
        for name in ("DOTNET_PROCESSOR_COUNT", "DOTNET_ThreadPool_ForceMinWorkerThreads", "COMPlus_x", "DOTNET_gcServer"):
            self.assertIsNotNone(diag.FORBIDDEN_RUNTIME_RE.match(name), name)
        self.assertIsNone(diag.FORBIDDEN_RUNTIME_RE.match("DOTNET_ROOT"))

    def test_workflow_matches_pinned_values_and_stays_read_only(self):
        text = WORKFLOW.read_text(encoding="utf-8")
        for name, value in self.ENV.items():
            if name != "GITHUB_RUN_ATTEMPT":
                self.assertIn(f"  {name}: {value}\n", text)
        self.assertIn(f"          ref: {diag.CANDIDATE_SHA}\n", text)
        self.assertIn("permissions:\n  contents: read\n", text)
        self.assertEqual(text.count("uses: actions/checkout@v4"), text.count("persist-credentials: false"))
        self.assertIn(diag.REQUIRED_SDK, text)
        self.assertEqual(["ubuntu-latest", "macos-latest"], re.findall(r"runs-on: (\S+)", text))
        self.assertIn("        if: always()\n        uses: actions/upload-artifact@v4\n", text)
        for forbidden in ("secrets.", "inputs", "continue-on-error", "write", "|| true"):
            self.assertNotIn(forbidden, text)
        for command in re.findall(r"^\s+run: (.*)$", text, re.M):
            self.assertRegex(command, r"^python -I trusted/tests/Tools/")
            self.assertNotIn("${{", command)


if __name__ == "__main__":
    unittest.main()
