#!/usr/bin/env python3
"""性能/长稳核验反例；合成证据只用于测试，不作为云端验收结果。"""
from __future__ import annotations

import copy
import csv
import json
import os
import signal
import sys
import tempfile
import unittest
from dataclasses import replace
from datetime import datetime, timedelta, timezone
from pathlib import Path
from unittest import mock

TOOLS = Path(__file__).resolve().parent
sys.path.append(str(TOOLS))
import cloud_acceptance as cloud  # noqa: E402
import cloud_acceptance_special as special  # noqa: E402
import cloud_samples as samples  # noqa: E402

A, B = "a" * 40, "b" * 40


def report(sha=A, elapsed=10.):
    rows = [{"ElapsedMs": elapsed, "AllocatedBytes": 32, "Gen0": 0, "Gen1": 0, "Gen2": 0}
            for _ in range(samples.ROUNDS)]
    metric = {"Backend": "IL", "Phase": "HotExecute", "Supported": True, "ErrorMessage": None,
              "SampleCount": samples.ROUNDS, "Samples": rows}
    return {"Environment": {"GitCommit": sha, "GitStatusShort": "", "Configuration": "Release",
                            "GeneratedAtUtc": datetime.now(timezone.utc).isoformat()},
            "WarmupIterations": samples.WARMUP, "MeasureIterations": samples.ROUNDS,
            "HasFailures": False, "FailedMetricCount": 0,
            "Scenarios": [{"Name": "fixture", "Category": "fixture", "OperationsCount": 100,
                           "OperationUnit": "iters", "ExpectedResult": 100, "CompilePhases": [],
                           "ExecutePhases": [metric]}]}


def paired(sha=A, elapsed=10.):
    return [(side, report(A if side == "A" else sha, 10. if side == "A" else elapsed))
            for side in samples.ORDER]


class PerformanceSamplesTests(unittest.TestCase):
    def test_native_clean_marker_is_accepted_and_other_status_is_rejected(self):
        for status in ("", "(clean)"):
            document = report()
            document["Environment"]["GitStatusShort"] = status
            self.assertEqual(1, len(samples.metrics(document, A)))
        for status in ("unknown", " M product.cs", "?? generated.cs", "(clean)\n M product.cs", " (clean) ", None):
            document = report()
            document["Environment"]["GitStatusShort"] = status
            with self.subTest(status=status), self.assertRaisesRegex(ValueError, "工作树有改动"):
                samples.metrics(document, A)

    def test_calibration_then_comparison_uses_raw_samples(self):
        aa = samples.compare(paired(), A, A)
        self.assertEqual("accepted", aa["decision"])
        ab = samples.compare(paired(B, 10.2), A, B, aa)
        metric = ab["metrics"]["fixture/IL/HotExecute"]
        self.assertAlmostEqual(.02, metric["medianDelta"])
        self.assertEqual(10.2, metric["B"][0]["p95Ms"])
        self.assertEqual(32, metric["B"][0]["allocatedBytes"])
        self.assertEqual({"Gen0": 0, "Gen1": 0, "Gen2": 0}, metric["B"][0]["gc"])

    def test_regression_noise_and_borderline_are_not_accepted(self):
        aa = samples.compare(paired(), A, A)
        self.assertEqual("rejected", samples.compare(paired(B, 12), A, B, aa)["decision"])
        self.assertEqual("local-review", samples.compare(paired(A, 10.8), A, A)["decision"])
        self.assertEqual("local-review", samples.compare(paired(B, 11), A, B, aa)["decision"])

    def test_missing_order_sha_metrics_or_samples_rejected(self):
        mutations = []
        bad = paired(); bad.pop(); mutations.append(bad)
        bad = paired(); bad[0] = ("B", bad[0][1]); mutations.append(bad)
        bad = paired(); bad[0][1]["Environment"]["GitCommit"] = B; mutations.append(bad)
        bad = paired(); bad[0][1]["Scenarios"] = []; mutations.append(bad)
        bad = paired(); bad[0][1]["Scenarios"][0]["ExecutePhases"][0]["Samples"].pop(); mutations.append(bad)
        bad = paired(); bad[0][1]["HasFailures"] = True; mutations.append(bad)
        for field, value in (("OperationsCount", 101), ("ExpectedResult", 101),
                             ("Category", "different"), ("OperationUnit", "different")):
            bad = paired(); bad[0][1]["Scenarios"][0][field] = value; mutations.append(bad)
        for value in mutations:
            with self.subTest(value=value), self.assertRaises(ValueError):
                samples.compare(value, A, A)

    def test_invalid_numeric_values_rejected(self):
        for value in (True, float("nan"), float("inf"), -1, 0):
            bad = paired()
            bad[0][1]["Scenarios"][0]["ExecutePhases"][0]["Samples"][0]["ElapsedMs"] = value
            with self.subTest(value=value), self.assertRaises(ValueError):
                samples.compare(bad, A, A)

    def test_p95_and_allocation_regressions_cannot_hide_behind_median(self):
        aa = samples.compare(paired(), A, A)
        for field in ("ElapsedMs", "AllocatedBytes"):
            reports = paired(B)
            for side, document in reports:
                if side == "B":
                    rows = document["Scenarios"][0]["ExecutePhases"][0]["Samples"]
                    for row in (rows[-2:] if field == "ElapsedMs" else rows):
                        row[field] *= 2
            result = samples.compare(reports, A, B, aa)
            self.assertEqual("rejected", result["decision"])
            self.assertEqual(0, result["metrics"]["fixture/IL/HotExecute"]["medianDelta"])

    def test_calibration_and_comparison_workload_must_match(self):
        calibration = samples.compare(paired(), A, A)
        reports = paired(B)
        for _, document in reports:
            document["Scenarios"][0]["OperationsCount"] = 200
        with self.assertRaisesRegex(ValueError, "A/A 与 A/B"):
            samples.compare(reports, A, B, calibration)


def soak_rows():
    return [{"ElapsedSec": second, "Phase": "Final" if second == 1800 else "Warmup" if second <= 120 else "Steady",
             "VmIterations": second * 20, "IlIterations": second * 20, "MpmcBatches": second,
             "ManagedHeapMB": 20, "ForcedLiveMB": 10 if second % 300 == 0 else "", "WorkingSetMB": 100,
             "Gen0": second // 100, "Gen1": 0, "Gen2": second // 300, "TotalAllocMB": second,
             "ActiveThreads": 0, "ThreadPayloads": 0, "ActiveChannels": 0, "ActiveResources": 0}
            for second in range(0, 1801, 60)]


class SoakSamplesTests(unittest.TestCase):
    def evaluate(self, rows):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "samples.csv"
            with path.open("w", newline="", encoding="utf-8") as stream:
                writer = csv.DictWriter(stream, list(rows[0]))
                writer.writeheader(); writer.writerows(rows)
            return samples.evaluate_soak(path)

    def test_original_thirty_minutes_and_thresholds(self):
        result = self.evaluate(soak_rows())
        self.assertEqual({"decision": "accepted", "durationSeconds": 1800., "samples": 31,
                          "liveGrowthMb": 0., "allowedGrowthMb": 5., "resourceGrowth": 0.}, result)

    def test_short_missing_stalled_or_nonfinite_samples_rejected(self):
        bad = soak_rows(); bad[-1]["ElapsedSec"] = 1799
        missing = soak_rows(); del missing[3:8]
        stalled = soak_rows(); stalled[4].update({key: stalled[3][key] for key in
                                               ("VmIterations", "IlIterations", "MpmcBatches")})
        nan = soak_rows(); nan[5]["ManagedHeapMB"] = "nan"
        for rows in (bad, missing, stalled, nan):
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                self.evaluate(rows)

    def test_memory_growth_and_resource_retention_fail(self):
        rows = soak_rows()
        for row in rows[16:]:
            if row["ForcedLiveMB"] != "": row["ForcedLiveMB"] = 30
        self.assertEqual("rejected", self.evaluate(rows)["decision"])

    def test_resource_retention_fails(self):
        rows = soak_rows(); rows[-1]["ActiveResources"] = 17
        self.assertEqual("rejected", self.evaluate(rows)["decision"])

    def test_final_gc_snapshot_can_reuse_last_steady_workload(self):
        rows = soak_rows()
        final = dict(rows[-1])
        rows[-1]["Phase"] = "Steady"
        rows.append(final)
        result = self.evaluate(rows)
        self.assertEqual("accepted", result["decision"])
        self.assertEqual(32, result["samples"])


def concurrency_report():
    lines = []
    for mode in ("Strong_40k", "Weak_10kPerWorker"):
        for workers in (1, 2, 4, 8):
            total = 40000 if mode == "Strong_40k" else workers * 10000
            lines.append(f"| {mode} | {workers}P+{workers}C | {total:,} | 10 | 12 | 13 | 1000 | 320 | 0.1 | PASS ({total}/{total}) |")
    for workers in (1, 2, 4):
        total = workers * 2000
        lines.append(f"| ResourceManager.Channel | {workers}P+{workers}C | {total:,} | 10 | 12 | 13 | 1000 | PASS ({total}/{total}) |")
    return "\n".join(lines)


class ConcurrencyEvidenceTests(unittest.TestCase):
    def test_complete_original_eleven_groups(self):
        result = samples.evaluate_concurrency(concurrency_report())
        self.assertEqual(11, len(result))
        self.assertEqual(40000, result["Strong_40k/8"]["messages"])
        self.assertEqual(8000, result["ResourceManager.Channel/4"]["messages"])

    def test_header_only_missing_duplicate_wrong_worker_or_integrity_rejected(self):
        original = concurrency_report()
        for text in ("header only: no measurements", original.split("\n", 1)[1], original + "\n" + original,
                     original.replace("8P+8C", "8P+4C"), original.replace("PASS (40000/40000)", "PASS (39999/40000)")):
            with self.subTest(text=text), self.assertRaises(ValueError):
                samples.evaluate_concurrency(text)

    def test_lifecycle_trx_old_or_missing_times_rejected(self):
        now = datetime.now(timezone.utc)
        old = "2000-01-01T00:00:00+00:00"
        for times in ("", f'<Times creation="{old}" queuing="{old}" start="{old}" finish="{old}"/>'):
            payload = ('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                       + times + '</TestRun>').encode()
            with self.subTest(times=times), self.assertRaises(ValueError):
                special.fresh_trx(payload, (now, now + timedelta(seconds=1)), "生命周期")

    def test_soak_report_requires_fresh_start_time_and_explicit_pass(self):
        now = datetime.now(timezone.utc).isoformat()
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            cloud.write_json(directory / "execution.json", {"steps": [
                {"name": "soak", "startedAt": now, "finishedAt": now}]})
            path = directory / "soak.md"
            valid = f'- 启动时间 (UTC): `{now}`\n- 结论: **PASS**\n'
            path.write_text(valid)
            special.check_soak_report(directory, path)
            for text in ("", valid.replace(now, "2000-01-01T00:00:00+00:00"),
                         valid.replace("**PASS**", "unknown"), valid + valid):
                path.write_text(text)
                with self.subTest(text=text), self.assertRaises(ValueError):
                    special.check_soak_report(directory, path)


class SpecialRunFailureTests(unittest.TestCase):
    def run_special(self, stage, step_code, analysis_error, make_artifacts=False):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        request = cloud.Request("example/repo", "71", "1", "c" * 40,
                                "acceptance/cloud/bbbbbbb", B, A, stage, "")
        review = {"files": [], "digest": "0" * 64}
        evidence = root / "evidence"
        if make_artifacts:
            artifacts = root / "candidate" / "tests" / "artifacts" / f"{request.test_run_id}-performance"
            artifacts.mkdir(parents=True)
            (artifacts / "fixture.txt").write_text("fixture\n")
        calls = []

        def checkout_state(path):
            return {"head": B if path.name == "candidate" else A, "shallow": False, "trackedChanges": []}

        args = type("Args", (), {
            "stage": stage, "candidate": str(root / "candidate"), "baseline_a": str(root / "a"),
            "baseline_aa": str(root / "aa"), "evidence": str(evidence), "timeout_minutes": 30})()
        original_read_text = Path.read_text

        def read_text(path, *args, **kwargs):
            if str(path) == "/proc/cpuinfo":
                return "model name\t: Fixture CPU\n"
            return original_read_text(path, *args, **kwargs)

        def copy_tree(source, target, problems):
            calls.append(source)
            if source.is_symlink() or not source.is_dir():
                problems.append(f"缺少产物目录: {target.name}")
                return
            target.mkdir(parents=True, exist_ok=True)
            (target / "fixture.txt").write_text("fixture\n")

        originals = {signum: signal.getsignal(signum) for signum in (signal.SIGINT, signal.SIGTERM)}
        try:
            with mock.patch.dict(os.environ, {}, clear=True), \
                 mock.patch.object(Path, "read_text", read_text), \
                 mock.patch.object(special.cloud, "resolve", return_value=(request, review)), \
                 mock.patch.object(special.cloud, "child_environment", return_value={"PATH": "/bin"}), \
                 mock.patch.object(special.cloud, "python_library", return_value="/tmp/libpython.so"), \
                 mock.patch.object(special.cloud, "describe_environment", return_value={"runnerOs": "Linux"}), \
                 mock.patch.object(special.cloud, "checkout_state", side_effect=checkout_state), \
                 mock.patch.object(special.cloud, "run_step", return_value=step_code), \
                 mock.patch.object(special.cloud, "copy_tree", side_effect=copy_tree), \
                 mock.patch.object(special, "performance_result", side_effect=analysis_error):
                code = special.run(args)
        finally:
            for signum, handler in originals.items():
                signal.signal(signum, handler)
        return code, evidence, calls

    def test_analysis_exception_is_recorded_as_error_terminal_state(self):
        code, evidence, calls = self.run_special(
            "performance", 0, ValueError("fixture analysis failure"), make_artifacts=True)
        self.assertEqual(2, code)
        execution = json.loads((evidence / "execution.json").read_text())
        self.assertEqual("error", execution["status"])
        self.assertEqual(2, execution["exitCode"])
        self.assertIn("ValueError: fixture analysis failure", execution["error"])
        manifest = json.loads((evidence / "manifest.json").read_text())
        self.assertEqual("complete", manifest["status"])
        self.assertIn("execution.json", {item["path"] for item in manifest["files"]})
        self.assertEqual(1, len(calls))
        self.assertTrue((evidence / "performance-tests" / "fixture.txt").is_file())

    def test_timeout_and_step_failure_keep_their_status(self):
        code, evidence, calls = self.run_special("performance", 124, RuntimeError("unused"))
        self.assertEqual(124, code)
        execution = json.loads((evidence / "execution.json").read_text())
        self.assertEqual("timeout", execution["status"])
        self.assertEqual(124, execution["exitCode"])
        self.assertEqual([], calls)
        self.assertFalse((evidence / "performance-tests").exists())
        code, evidence, calls = self.run_special("performance", 1, RuntimeError("unused"))
        self.assertEqual(1, code)
        execution = json.loads((evidence / "execution.json").read_text())
        self.assertEqual("finished", execution["status"])
        self.assertEqual(1, execution["exitCode"])
        self.assertEqual([], calls)
        self.assertFalse((evidence / "performance-tests").exists())


class SpecialEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.evidence = self.root / "performance"
        self.evidence.mkdir()
        self.request = cloud.Request("example/repo", "71", "1", "c" * 40,
                                     "acceptance/cloud/bbbbbbb", B, A, "performance", "")
        self.review = {"files": [], "digest": "0" * 64}
        environment = {"runnerOs": "Linux", "runnerArch": "X64", "runnerEnvironment": "github-hosted",
                       **{key: "fixture" for key in ("imageOs", "imageVersion", "machine", "python", "dotnet", "git", "kernel", "cpuModel")}}
        now = datetime.now(timezone.utc)
        cloud.write_json(self.evidence / "context.json", {
            "identity": special.identity(self.request, "performance"), "gateReview": self.review,
            "environment": environment, "childEnvironment": ["PATH"], "createdAt": now.isoformat()})
        state = {"candidate": {"head": B, "shallow": False, "trackedChanges": []},
                 **{key: {"head": A, "shallow": False, "trackedChanges": []} for key in ("a", "aa")}}
        steps = []
        for index, (name, checkout, command) in enumerate(special.plan(
                "performance", self.evidence, Path("candidate"), Path("a"), Path("aa"), self.request.test_run_id)):
            steps.append({"name": name, "checkout": str(checkout), "command": command,
                          "startedAt": (now + timedelta(seconds=index)).isoformat(),
                          "finishedAt": (now + timedelta(seconds=index + 1)).isoformat(), "exitCode": 0})
            (self.evidence / "logs").mkdir(exist_ok=True)
            (self.evidence / "logs" / f"{name}.log").write_text("fixture log\n")
        cloud.write_json(self.evidence / "execution.json", {"status": "finished", "exitCode": 0,
                         "checkoutBefore": state, "checkoutAfter": state, "steps": steps})
        for group in ("aa", "ab"):
            for index, side in enumerate(samples.ORDER):
                path = self.evidence / group / str(index)
                path.mkdir(parents=True)
                document = report(B if group == "ab" and side == "B" else A)
                document["Environment"]["GeneratedAtUtc"] = next(
                    step["startedAt"] for step in steps if step["name"] == f"{group}-{index}-{side}")
                cloud.write_json(path / "sample.json", document)
        directory = self.evidence / "performance-tests"
        directory.mkdir()
        cloud.write_json(directory / "run-plan.json", {
            "runId": self.request.test_run_id + "-performance", "profile": "performance", "gate": "strict",
            "platform": "linux-x86_64", "projectId": "All", "configuration": "Release", "gitHead": B,
            "gitStatus": [], "projects": special.base.PROJECTS, "runsettings": "tests/RunSettings/performance.runsettings"})
        cloud.write_json(directory / "summary.json", {
            "runId": self.request.test_run_id + "-performance", "profile": "performance", "gate": "strict",
            "platform": "linux-x86_64", "emptyProjects": [], "knownFailures": [], "knownDefectRecovered": [],
            "failures": [], "skippedFailures": [], "infrastructureErrors": [], "projects": {
                project: {"status": "Completed", "exitCode": 0, "total": 1, "passed": 1, "failed": 0, "skipped": 0}
                for project in special.base.PROJECTS}})
        for project in special.base.PROJECTS:
            path = directory / project
            path.mkdir()
            (path / "results.trx").write_text(
                f'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                f'<Times creation="{now.isoformat()}" queuing="{now.isoformat()}" start="{now.isoformat()}" finish="{now.isoformat()}"/><Results>'
                f'<UnitTestResult testId="{project}" executionId="{project}" testName="{project}.Fixture" outcome="Passed"/>'
                '</Results><ResultSummary outcome="Completed"><Counters total="1" executed="1" passed="1" failed="0" notExecuted="0"/></ResultSummary></TestRun>')
        cloud.write_json(self.evidence / "analysis.json", special.performance_result(self.evidence, self.request))
        self.env = {"O8_SPECIAL_PERFORMANCE_RESULT": "success", "O8_SPECIAL_PERFORMANCE_ATTEMPT": "1",
                    "O8_SPECIAL_PERFORMANCE_ARTIFACT_ID": "71", "O8_SPECIAL_PERFORMANCE_ARTIFACT_DIGEST": "1" * 64,
                    "O8_SPECIAL_PERFORMANCE_ARTIFACT_NAME": special.artifact_name(self.request, "performance")}
        self.reseal()

    def reseal(self):
        with mock.patch.dict(os.environ, {}, clear=True):
            special.seal(self.evidence)
        self.env["O8_SPECIAL_PERFORMANCE_MANIFEST_SHA256"] = cloud.sha256_file(self.evidence / "manifest.json")

    def verify(self):
        return special.verify_stage(self.evidence, self.request, self.review, "performance", self.env)

    def test_complete_synthetic_evidence_is_accepted(self):
        errors, facts = self.verify()
        self.assertEqual([], errors)
        self.assertEqual("accepted", facts["analysis"]["decision"])

    def test_error_terminal_state_is_rejected(self):
        execution = special.read(self.evidence / "execution.json")
        execution.update(status="error", exitCode=2, error="ValueError: fixture")
        cloud.write_json(self.evidence / "execution.json", execution)
        self.reseal()
        problems = " ".join(self.verify()[0])
        self.assertIn("专项状态", problems)
        self.assertIn("专项退出码", problems)

    def test_upstream_failure_cancel_skip_and_attempt_mismatch_rejected(self):
        for value in ("failure", "cancelled", "skipped", ""):
            self.env["O8_SPECIAL_PERFORMANCE_RESULT"] = value
            self.assertIn("RESULT", " ".join(self.verify()[0]))
        self.env["O8_SPECIAL_PERFORMANCE_RESULT"] = "success"
        self.env["O8_SPECIAL_PERFORMANCE_ATTEMPT"] = "2"
        self.assertIn("ATTEMPT", " ".join(self.verify()[0]))

    def test_resealed_forged_analysis_or_sha_is_rejected(self):
        cloud.write_json(self.evidence / "analysis.json", {"decision": "accepted"})
        self.reseal()
        self.assertIn("专项复算", " ".join(self.verify()[0]))
        context = special.read(self.evidence / "context.json")
        context["identity"]["candidateSha"] = A
        cloud.write_json(self.evidence / "context.json", context)
        self.reseal()
        self.assertIn("专项身份", " ".join(self.verify()[0]))

    def test_missing_sample_changed_command_and_manifest_tampering_rejected(self):
        (self.evidence / "aa" / "0" / "sample.json").unlink()
        self.reseal()
        self.assertIn("原始性能报告", " ".join(self.verify()[0]))
        execution = special.read(self.evidence / "execution.json")
        execution["steps"][0]["command"] = ["true"]
        cloud.write_json(self.evidence / "execution.json", execution)
        self.reseal()
        self.assertIn("命令", " ".join(self.verify()[0]))
        (self.evidence / "logs" / "build-a.log").write_text("tampered")
        self.assertIn("文件摘要", " ".join(self.verify()[0]))

    def test_performance_gate_skip_wrong_profile_and_forged_counts_rejected(self):
        path = self.evidence / "performance-tests" / "run-plan.json"
        document = special.read(path)
        document["profile"] = "default"
        cloud.write_json(path, document)
        self.reseal()
        self.assertIn("性能用例 profile", " ".join(self.verify()[0]))
        document["profile"] = "performance"
        cloud.write_json(path, document)
        path = self.evidence / "performance-tests" / "Parser" / "results.trx"
        original = path.read_text()
        path.write_text(original.replace('outcome="Passed"', 'outcome="NotExecuted"'))
        self.reseal()
        self.assertIn("失败或跳过", " ".join(self.verify()[0]))
        path.write_text(original)
        path = self.evidence / "performance-tests" / "summary.json"
        document = special.read(path)
        document["projects"]["Parser"]["total"] = 2
        cloud.write_json(path, document)
        self.reseal()
        self.assertIn("对账失败", " ".join(self.verify()[0]))

    def test_old_raw_performance_report_and_trx_rejected_after_resealing(self):
        path = self.evidence / "aa" / "0" / "sample.json"
        original = path.read_bytes()
        document = special.read(path)
        document["Environment"]["GeneratedAtUtc"] = "2000-01-01T00:00:00+00:00"
        cloud.write_json(path, document)
        self.reseal()
        self.assertIn("不在实际执行时间窗", " ".join(self.verify()[0]))
        path.write_bytes(original)
        path = self.evidence / "performance-tests" / "Parser" / "results.trx"
        text = path.read_text()
        import re
        text = re.sub(r'(creation|queuing|start|finish)="[^"]+"', r'\1="2000-01-01T00:00:00+00:00"', text)
        path.write_text(text)
        self.reseal()
        self.assertIn("不在实际执行时间窗", " ".join(self.verify()[0]))

    def test_nonzero_testhost_exit_and_trx_counters_rejected(self):
        path = self.evidence / "performance-tests" / "summary.json"
        document = special.read(path)
        document["projects"]["Parser"]["exitCode"] = 1
        cloud.write_json(path, document)
        self.reseal()
        self.assertIn("非零退出", " ".join(self.verify()[0]))
        document["projects"]["Parser"]["exitCode"] = 0
        cloud.write_json(path, document)
        path = self.evidence / "performance-tests" / "Parser" / "results.trx"
        original = path.read_text()
        path.write_text(original.replace('total="1"', 'total="2"'))
        self.reseal()
        self.assertIn("Counters", " ".join(self.verify()[0]))
        path.write_text(original.replace('outcome="Completed"', 'outcome="Failed"'))
        self.reseal()
        self.assertIn("总结非 Completed", " ".join(self.verify()[0]))


if __name__ == "__main__":
    unittest.main()
