#!/usr/bin/env python3
"""云端验收的离线回归：在临时 git 仓库中执行工作流里的真实 run 命令，并对合成证据做反向注入。

不访问网络：github.com 地址经 git insteadOf 指向临时裸仓库。不构建、不运行真实测试。
"""
from __future__ import annotations

import json
import os
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parents[1]
sys.path.append(str(TOOLS))

import cloud_acceptance  # noqa: E402
import cloud_evidence  # noqa: E402

WORKFLOW = REPO / ".github" / "workflows" / "cloud-acceptance.yml"
FAKE_GATE = TOOLS / "fixtures" / "cloud_acceptance" / "fake_gate.py"
SLUG = "example/Old8Lang"
TRX_NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"


def workflow_command(subcommand: str) -> str:
    """取出工作流中的 run 命令原文，避免测试与实际入口脱节。"""
    found = {line.split("run: ", 1)[1] for line in WORKFLOW.read_text(encoding="utf-8").splitlines()
             if re.match(rf"\s+run: .*cloud_acceptance\.py {subcommand}\b", line)}
    if len(found) != 1:
        raise AssertionError(f"工作流中应恰有一种 {subcommand} 命令: {sorted(found)}")
    return found.pop()


def baseline_document(gaps) -> str:
    return json.dumps({"description": "合成夹具覆盖缺口基线，只减不增。", "gaps": sorted(gaps)})


def ledger_document(registered: dict[str, list[str]], *, supplementary: dict | None = None,
                    retired: dict | None = None) -> str:
    return json.dumps({
        "description": "合成夹具维度台账。", "retired": retired or {},
        "supplementary": supplementary or {}, "registered": registered,
    })


DEFAULT_GAPS = ["API-A:normal", "SYN-B:normal"]
DEFAULT_REGISTERED = {"API-A": ["normal"], "SYN-A": ["normal"], "SYN-B": ["normal"]}


class Sandbox:
    """临时远端、受信任检出与 runner 环境。"""

    def __init__(self, root: Path, *, initial_gaps: list[str] | None = None):
        self.root = root
        self.remote, self.source = root / "remote.git", root / "source"
        self.serial = 0
        self.initial_gaps = list(DEFAULT_GAPS if initial_gaps is None else initial_gaps)
        (root / "bin").mkdir()
        (root / "bin" / "python").symlink_to(sys.executable)
        (root / "bin" / "dotnet").write_text("#!/bin/sh\necho 10.0.100\n", encoding="utf-8")
        (root / "bin" / "dotnet").chmod(0o755)
        (root / "gitconfig").write_text(
            f'[url "file://{self.remote}"]\n\tinsteadOf = https://github.com/{SLUG}.git\n'
            "[user]\n\tname = t\n\temail = t@example.invalid\n[init]\n\tdefaultBranch = master\n[commit]\n\tgpgSign = false\n",
            encoding="utf-8")
        self.env = {
            "PATH": f"{root / 'bin'}{os.pathsep}{os.environ['PATH']}", "HOME": str(root), "TMPDIR": str(root),
            "GIT_CONFIG_GLOBAL": str(root / "gitconfig"), "GIT_CONFIG_NOSYSTEM": "1", "PYTHONDONTWRITEBYTECODE": "1",
            **{key: os.environ[key] for key in ("LD_LIBRARY_PATH",) if key in os.environ},
        }
        self.git(root, "init", "-q", "--bare", str(self.remote))
        self.git(root, "init", "-q", str(self.source))
        self.git(self.source, "remote", "add", "origin", f"https://github.com/{SLUG}.git")
        tools = self.source / "tests" / "Tools"
        tools.mkdir(parents=True)
        for name in ("cloud_acceptance.py", "cloud_acceptance_platform.py", "cloud_acceptance_process.py",
                     "cloud_acceptance_windows.py", "cloud_evidence.py", "cloud_evidence_platform.py",
                     "reconcile_results.py", "cloud_acceptance_special.py", "cloud_samples.py"):
            shutil.copyfile(TOOLS / name, tools / name)
        for name in ("run_tests.py", "check_layout.py"):
            shutil.copyfile(FAKE_GATE, tools / name)
        self.write("tests/Catalog/known-defects.json",
                   '{"entries": [], "skippedEntries": [], "conformanceEntries": []}')
        self.write("tests/Catalog/syntax-catalog.json", json.dumps({"entries": [
            {"id": "SYN-A", "name": "fixture A", "applicableDimensions": ["normal"],
             "excludedDimensions": {}, "ebnfRules": ["fixture_a"]},
            {"id": "SYN-B", "name": "fixture B", "applicableDimensions": ["normal"],
             "excludedDimensions": {}, "ebnfRules": ["fixture_b"]},
        ]}))
        self.write("tests/Catalog/api-catalog.json", json.dumps({"entries": [
            {"id": "API-A", "name": "fixture API", "applicableDimensions": ["normal"], "excludedDimensions": {}},
        ]}))
        self.write("Docs/Old8Lang.ebnf", 'fixture_a = "a" ;\nfixture_b = "b" ;\n')
        self.write("tests/Catalog/coverage-gaps.json", baseline_document(self.initial_gaps))
        self.write("tests/Catalog/scenario-dimensions.json", ledger_document(DEFAULT_REGISTERED))
        self.write("tests/Old8Lang.Tests.Integration/Architecture/BoundaryTests.cs", "[Fact] public void First() {}")
        self.write(".gitignore", "/tests/artifacts/\nconformance-artifacts/\n__pycache__/\n")
        self.write("product/Scenario.cs", "good\n")
        self.stale_baseline = self.commit("root")
        self.anchor = self.stale_baseline
        self.anchor_gaps = len(self.initial_gaps)
        self.write("product/Code.cs", "master\n")
        self.write("global.json", "{}")
        self.master = self.commit("master")
        self.git(self.source, "push", "-q", "origin", "master")
        self.trusted = self.root / "workspace-trusted"
        self.git(root, "clone", "-q", f"https://github.com/{SLUG}.git", str(self.trusted))
        self.install_trusted_tools(self.trusted / "tests" / "Tools")

    def install_trusted_tools(self, tools: Path) -> None:
        """受信任检出在真实仓库本就含这些工具；合成仓库只补到 trusted，避免候选误执行历史校验。"""
        tools.mkdir(parents=True, exist_ok=True)
        for name in ("conformance_report.py", "scenario_coverage.py", "coverage_history.py", "member_history.py"):
            shutil.copyfile(TOOLS / name, tools / name)
        history_path = tools / "coverage_history.py"
        text = history_path.read_text(encoding="utf-8")
        text, anchor_count = re.subn(
            r'^ANCHOR = "[0-9a-f]{40}"$',
            f'ANCHOR = "{self.anchor}"',
            text, count=1, flags=re.M,
        )
        text, gaps_count = re.subn(
            r"^ANCHOR_GAPS = \d+$",
            f"ANCHOR_GAPS = {self.anchor_gaps}",
            text, count=1, flags=re.M,
        )
        if anchor_count != 1 or gaps_count != 1:
            raise AssertionError("无法为合成仓库写入受信任 coverage_history 锚点")
        history_path.write_text(text, encoding="utf-8")

    def git(self, cwd: Path, *args: str) -> str:
        return subprocess.run(["git", *args], cwd=cwd, env=self.env, check=True,
                              capture_output=True, text=True).stdout.strip()

    def write(self, relative: str, text: str) -> None:
        path = self.source / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def commit(self, message: str) -> str:
        self.git(self.source, "add", "-A")
        self.git(self.source, "commit", "-q", "--allow-empty", "-m", message)
        return self.git(self.source, "rev-parse", "HEAD")

    def candidate(self, scenario: str = "good", files: dict[str, str | None] | None = None) -> dict[str, str]:
        """推送一个候选分支并返回对应的工作流输入。"""
        self.serial += 1
        self.git(self.source, "checkout", "-q", "--detach", self.master)
        self.write("product/Scenario.cs", scenario + "\n")
        for relative, text in (files or {}).items():
            if text is None:
                (self.source / relative).unlink(missing_ok=True)
            else:
                self.write(relative, text)
        sha = self.commit(f"candidate {self.serial}")
        branch = f"acceptance/case-{self.serial}/{sha[:9]}"
        self.git(self.source, "push", "-q", "origin", f"HEAD:refs/heads/{branch}")
        return {"O8_CANDIDATE_BRANCH": branch, "O8_CANDIDATE_SHA": sha, "O8_BASELINE_SHA": self.master,
                "O8_PROFILE": "strict", "O8_GATE_REVIEW_DIGEST": ""}

    def github(self, inputs: dict[str, str], **overrides: str) -> dict[str, str]:
        return {
            **self.env, "GITHUB_SERVER_URL": "https://github.com", "GITHUB_REPOSITORY": SLUG,
            "GITHUB_EVENT_NAME": "workflow_dispatch", "GITHUB_REF": "refs/heads/master", "GITHUB_SHA": self.master,
            "GITHUB_WORKFLOW_REF": f"{SLUG}/.github/workflows/cloud-acceptance.yml@refs/heads/master",
            "GITHUB_RUN_ID": "4242", "GITHUB_RUN_ATTEMPT": "1", "RUNNER_ENVIRONMENT": "github-hosted",
            "RUNNER_OS": "Linux", "RUNNER_ARCH": "X64", "ImageOS": "ubuntu24", "ImageVersion": "synthetic",
            "ACTIONS_RUNTIME_TOKEN": "synthetic-token", "O8_WORKFLOW_SHA": self.master, **inputs, **overrides,
        }


class Runner:
    """按工作流的依赖关系依次模拟 validate → strict → verify。"""

    def __init__(self, sandbox: Sandbox, inputs: dict[str, str], **overrides: str):
        self.sandbox = sandbox
        self.env = sandbox.github(inputs, **overrides)
        self.work = Path(tempfile.mkdtemp(dir=sandbox.root))
        self.outputs: dict[str, str] = {}

    def workspace(self, job: str) -> Path:
        path = self.work / job
        path.mkdir()
        # 每个 job 使用全新检出，并取得触发后的最新远端引用。
        self.sandbox.git(path, "clone", "-q", f"https://github.com/{SLUG}.git", "trusted")
        self.sandbox.git(path / "trusted", "checkout", "-q", "--detach", self.env["O8_WORKFLOW_SHA"])
        self.sandbox.install_trusted_tools(path / "trusted" / "tests" / "Tools")
        return path

    def command(self, cwd: Path, subcommand: str, **extra: str) -> subprocess.CompletedProcess:
        output = cwd / f"output-{subcommand}"
        output.touch()
        result = subprocess.run(["bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", workflow_command(subcommand)],
                                cwd=cwd, env={**self.env, "GITHUB_OUTPUT": str(output), **extra},
                                capture_output=True, text=True, timeout=120)
        self.outputs.update(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines())
        return result

    def checkout_candidate(self, cwd: Path) -> None:
        self.sandbox.git(cwd, "clone", "-q", f"https://github.com/{SLUG}.git", "candidate")
        self.sandbox.git(cwd / "candidate", "checkout", "-q", "--detach", self.outputs["candidate_sha"])

    def execute(self, between=None) -> "Runner":
        self.validate = self.command(self.workspace("validate"), "preflight")
        self.strict = None
        verify = self.workspace("verify")
        if self.validate.returncode == 0:
            strict = self.workspace("strict")
            self.checkout_candidate(strict)
            self.strict = self.command(strict, "run")
            self.salvage = self.command(strict, "collect")
            shutil.copytree(strict / "evidence", verify / "evidence", symlinks=True)
        if between:
            between(verify / "evidence")
        if self.strict is not None:
            self.sandbox.git(verify / "trusted", "fetch", "-q", "--prune", "origin")
        self.verify = self.command(
            verify, "verify", O8_VALIDATE_RESULT="success" if self.validate.returncode == 0 else "failure",
            O8_VALIDATE_ATTEMPT=self.outputs.get("attempt", ""),
            O8_STRICT_RESULT="skipped" if self.strict is None else "success" if self.strict.returncode == 0 else "failure",
            O8_STRICT_ATTEMPT="" if self.strict is None else "1",
            O8_MANIFEST_SHA256=self.outputs.get("manifest_sha256", ""),
            O8_ARTIFACT_ID="" if self.strict is None else "7", O8_ARTIFACT_NAME=self.outputs.get("artifact_name", ""),
            O8_ARTIFACT_DIGEST="" if self.strict is None else "a" * 64)
        self.verdict = json.loads((verify / "verdict.json").read_text(encoding="utf-8"))
        self.evidence = verify / "evidence"
        return self


class SandboxCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temporary.cleanup)
        cls.sandbox = Sandbox(Path(cls.temporary.name).resolve())

    def assert_rejected(self, run: Runner, message: str) -> None:
        self.assertEqual("rejected", run.verdict["decision"])
        self.assertEqual(1, run.verify.returncode)
        self.assertIn(message, "\n".join(run.verdict["problems"]) + run.validate.stderr)


class WorkflowRunTests(SandboxCase):
    """经由工作流 run 命令的端到端离线模拟。"""

    def test_good_candidate_is_accepted_with_traceable_identity(self):
        inputs = self.sandbox.candidate()
        run = Runner(self.sandbox, inputs).execute()
        self.assertEqual((0, 0, 0, 0), (run.validate.returncode, run.strict.returncode, run.salvage.returncode,
                                        run.verify.returncode), run.strict.stderr + run.verify.stdout + run.verify.stderr)
        verdict = run.verdict
        self.assertEqual("accepted", verdict["decision"])
        self.assertEqual((inputs["O8_CANDIDATE_SHA"], self.sandbox.master, "4242", "1"), tuple(
            verdict["identity"][key] for key in ("candidateSha", "baselineSha", "runId", "runAttempt")))
        self.assertEqual(14, verdict["facts"]["total"])
        self.assertIs(False, verdict["scope"]["authorizesMerge"])
        self.assertIn(f"{inputs['O8_CANDIDATE_SHA']}-4242-1", run.outputs["artifact_name"])

    def test_legacy_strict_wire_identity(self):
        inputs = self.sandbox.candidate()
        run = Runner(self.sandbox, inputs).execute()
        self.assertEqual((0, 0, 0, 0), (run.validate.returncode, run.strict.returncode, run.salvage.returncode,
                                        run.verify.returncode), run.strict.stderr + run.verify.stdout + run.verify.stderr)
        verdict = run.verdict
        self.assertEqual("accepted", verdict["decision"], verdict.get("problems"))
        self.assertEqual("linux-x64", verdict["identity"]["platform"])
        self.assertEqual("cloud-4242-1-strict-linux-x64", verdict["identity"]["testRunId"])
        expected_artifact = f"cloud-acceptance-strict-linux-x64-{inputs['O8_CANDIDATE_SHA']}-4242-1"
        self.assertEqual(expected_artifact, run.outputs["artifact_name"])
        self.assertEqual(expected_artifact, verdict["artifact"]["name"])
        self.assertIn("Cloud acceptance strict/linux-x64: accepted", run.verify.stdout)
        plan = json.loads((run.evidence / "run" / "run-plan.json").read_text(encoding="utf-8"))
        self.assertEqual("linux-x86_64", plan["platform"])

    def test_candidate_process_cannot_see_runner_channels(self):
        run = Runner(self.sandbox, self.sandbox.candidate()).execute()
        names = next(line for line in run.strict.stdout.splitlines() if line.startswith("ENV ")).split()
        self.assertEqual([], [name for name in names if name.startswith(("GITHUB_", "ACTIONS_", "O8_CANDIDATE"))])
        lines = run.strict.stdout.splitlines()
        injected = lines.index("::error::candidate output must not become a workflow command")
        stops = [index for index, line in enumerate(lines[:injected]) if line.startswith("::stop-commands::")]
        token = lines[stops[-1]].removeprefix("::stop-commands::")
        self.assertGreater(lines.index(f"::{token}::"), injected)

    def test_green_summary_cannot_override_real_exit_code(self):
        run = Runner(self.sandbox, self.sandbox.candidate("green-but-fails")).execute()
        self.assertEqual(1, run.strict.returncode)
        self.assertTrue((run.evidence / "run" / "Parser" / "results.trx").is_file())
        self.assert_rejected(run, "strict-gate 退出码")

    def test_layout_failure_short_circuits_and_keeps_log(self):
        run = Runner(self.sandbox, self.sandbox.candidate("layout-fails")).execute()
        self.assertEqual(2, run.strict.returncode)
        self.assertEqual(["layout.log"], sorted(path.name for path in (run.evidence / "logs").iterdir()))
        self.assert_rejected(run, "实际步骤 不符")

    def test_source_change_during_run_is_rejected(self):
        run = Runner(self.sandbox, self.sandbox.candidate("edits-source")).execute()
        self.assertEqual(2, run.strict.returncode)
        self.assert_rejected(run, "执行后检出 不符")

    def test_symlink_evidence_is_rejected(self):
        run = Runner(self.sandbox, self.sandbox.candidate("symlink")).execute()
        self.assertFalse((run.evidence / "run" / "link").exists())
        self.assert_rejected(run, "收集问题 不符")

    def test_branch_move_after_run_invalidates_result(self):
        inputs = self.sandbox.candidate()

        def move(_: Path) -> None:
            self.sandbox.git(self.sandbox.source, "push", "-q", "-f", "origin",
                             f"{self.sandbox.master}:refs/heads/{inputs['O8_CANDIDATE_BRANCH']}")

        self.assert_rejected(Runner(self.sandbox, inputs).execute(between=move), "候选分支头已漂移")

    def test_lost_and_tampered_artifacts_are_rejected(self):
        lost = Runner(self.sandbox, self.sandbox.candidate()).execute(between=shutil.rmtree)
        self.assert_rejected(lost, "缺少必需证据 manifest.json")

        def tamper(evidence: Path) -> None:
            with open(evidence / "run" / "Parser" / "console.log", "a", encoding="utf-8") as handle:
                handle.write("changed")

        self.assert_rejected(Runner(self.sandbox, self.sandbox.candidate()).execute(between=tamper), "文件摘要不符")

    def test_gate_change_requires_exact_review_digest(self):
        inputs = self.sandbox.candidate(files={"tests/RunSettings/default.runsettings": "<RunSettings />"})
        blocked = Runner(self.sandbox, inputs).execute()
        self.assertIsNone(blocked.strict)
        self.assert_rejected(blocked, "须独立审核")
        listing = subprocess.run(
            [sys.executable, str(TOOLS / "cloud_acceptance.py"), "gate-diff", "--repo", str(self.sandbox.source),
             "--baseline", self.sandbox.master, "--candidate", inputs["O8_CANDIDATE_SHA"]],
            env=self.sandbox.env, capture_output=True, text=True, check=True)
        review = json.loads(listing.stdout)
        self.assertEqual(["tests/RunSettings/default.runsettings"], [item["path"] for item in review["files"]])
        approved = Runner(self.sandbox, {**inputs, "O8_GATE_REVIEW_DIGEST": review["digest"]}).execute()
        self.assertEqual("accepted", approved.verdict["decision"], approved.verdict["problems"])
        self.assertEqual(review, approved.verdict["gateReview"])
        self.assert_rejected(Runner(self.sandbox, {**inputs, "O8_GATE_REVIEW_DIGEST": "0" * 64}).execute(), "须独立审核")

    def test_auto_loaded_build_configuration_requires_review(self):
        """MSBuild 自动加载的文件能改变测试筛选和编译门禁，未审核时不得启动 strict。"""
        response = "-p:VSTestTestCaseFilter=FullyQualifiedName!~Slow\n-p:TreatWarningsAsErrors=false\n"
        for path in ("Directory.Build.rsp", "Old8Lang.Core/Directory.Build.rsp",
                     "Old8Lang.Runtime/Old8Lang.Runtime.csproj.user"):
            with self.subTest(path=path):
                run = Runner(self.sandbox, self.sandbox.candidate(files={path: response})).execute()
                self.assertEqual(2, run.validate.returncode)
                self.assertIsNone(run.strict)
                self.assertIn(path, run.validate.stdout)
                self.assert_rejected(run, "须独立审核")

    def test_stale_baseline_is_reported(self):
        inputs = {**self.sandbox.candidate(), "O8_BASELINE_SHA": self.sandbox.stale_baseline}
        inputs["O8_GATE_REVIEW_DIGEST"] = cloud_acceptance.gate_changes(
            self.sandbox.source, self.sandbox.stale_baseline, inputs["O8_CANDIDATE_SHA"])["digest"]
        run = Runner(self.sandbox, inputs).execute()
        self.assertEqual("accepted", run.verdict["decision"], run.verdict["problems"])
        self.assertEqual({"commits": 1, "gateFiles": ["global.json"]}, run.verdict["baselineLag"])
        self.assertIn("基线落后 master 1 个提交", run.verify.stdout)

    def test_candidate_supplied_verifier_is_never_used(self):
        forged = {f"tests/Tools/{name}": "raise SystemExit(0)\n" for name in
                  ("cloud_acceptance.py", "cloud_evidence.py", "reconcile_results.py")}
        inputs = self.sandbox.candidate("green-but-fails", forged)
        digest = cloud_acceptance.gate_changes(self.sandbox.source, self.sandbox.master, inputs["O8_CANDIDATE_SHA"])["digest"]
        run = Runner(self.sandbox, {**inputs, "O8_GATE_REVIEW_DIGEST": digest}).execute()
        self.assert_rejected(run, "strict-gate 退出码")


class GateClassificationTests(unittest.TestCase):
    def test_everything_but_plain_product_files_needs_review(self):
        for path in ("Directory.Build.rsp", "MSBuild.rsp", "A/A.csproj.user", "A/A.ruleset", "A/A.projitems",
                     "dotnet-tools.json", "Directory.Packages.props", "NuGet.Config", "global.json", ".editorconfig",
                     "A/packages.lock.json", "A/unknown", "Old8Lang.Benchmarks/Benchmarks/CrossMode/Phase5WorkloadRunner.cs",
                     "Old8Lang.Benchmarks/Benchmarks/CrossMode/CrossModeScenarioCatalog.cs", "tests/A/New.cs", "Tests/A/New.cs", "tools/a.md", ".github/a.md"):
            with self.subTest(path=path):
                self.assertTrue(cloud_acceptance.is_gate_change(path, "000000", "100644"))
        for path in ("Old8Lang.Core/A.cs", "apps/Old8Lang.Ide/Main.axaml", "Docs/CHANGELOG.md"):
            with self.subTest(path=path):
                self.assertFalse(cloud_acceptance.is_gate_change(path, "100644", "100644"))
                for mode in ("120000", "160000"):
                    self.assertTrue(cloud_acceptance.is_gate_change(path, "100644", mode))


class RequestTests(SandboxCase):
    """非法、错配或不可信的请求在执行候选前即被拒绝。"""

    def assert_blocked(self, message: str, inputs: dict[str, str], **overrides: str) -> None:
        run = Runner(self.sandbox, inputs, **overrides)
        result = run.command(run.workspace("validate"), "preflight")
        self.assertEqual(2, result.returncode, result.stdout)
        self.assertIn(message, result.stderr)
        self.assertEqual({}, run.outputs)

    def test_malformed_inputs(self):
        good = self.sandbox.candidate()
        sha = good["O8_CANDIDATE_SHA"]
        marker = self.sandbox.root / "injected"
        for name, value, message in [
            ("O8_CANDIDATE_SHA", sha[:12], "candidate_sha"),
            ("O8_CANDIDATE_SHA", sha.upper() if sha.upper() != sha else "A" * 40, "candidate_sha"),
            ("O8_CANDIDATE_SHA", sha + "\n", "candidate_sha"),
            ("O8_BASELINE_SHA", "master", "baseline_sha"),
            ("O8_BASELINE_SHA", sha, "不能相同"),
            ("O8_CANDIDATE_BRANCH", "master", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", f"feature/x/{sha[:9]}", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", f"acceptance/../{sha[:9]}", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", f"acceptance/x.lock/{sha[:9]}", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", f"acceptance/$(touch {marker})/{sha[:9]}", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", f"acceptance/x/{sha[:9]}; touch {marker}", "候选分支必须形如"),
            ("O8_CANDIDATE_BRANCH", "acceptance/x/0000000", "短 SHA"),
            ("O8_PROFILE", "unsupported", "不支持的云端验收档位"),
            ("O8_TIMEOUT_PROBE", "yes", "timeout_probe 必须是 true/false"),
            ("O8_TIMEOUT_PROBE", "true", "timeout_probe 仅允许 default"),
            ("O8_GATE_REVIEW_DIGEST", "yes", "gate_review_digest"),
            ("O8_GATE_REVIEW_DIGEST", "0" * 64, "不应提供"),
        ]:
            with self.subTest(name=name, value=value):
                self.assert_blocked(message, {**good, name: value})
        self.assertFalse(marker.exists())

    def test_native_timeout_probe_is_default_only_and_binds_identity(self):
        inputs = self.sandbox.candidate()
        for profile in ("strict", "platform", "platform-strict", "performance", "soak", "full"):
            env = self.sandbox.github({**inputs, "O8_PROFILE": profile, "O8_TIMEOUT_PROBE": "true"})
            with self.subTest(profile=profile), self.assertRaisesRegex(cloud_acceptance.AcceptanceError, "仅允许 default"):
                cloud_acceptance.load_request(env, context="preflight")
        request = cloud_acceptance.load_request(self.sandbox.github(
            {**inputs, "O8_PROFILE": "default", "O8_TIMEOUT_PROBE": "true"}), context="preflight")
        self.assertEqual(True, request.identity()["timeoutProbe"])
        normal = cloud_acceptance.load_request(self.sandbox.github(inputs), context="preflight")
        self.assertNotIn("timeoutProbe", normal.identity())

    def test_untrusted_trigger(self):
        good = self.sandbox.candidate()
        branch_workflow = f"{SLUG}/.github/workflows/cloud-acceptance.yml@refs/heads/{good['O8_CANDIDATE_BRANCH']}"
        for name, value, message in [
            ("GITHUB_EVENT_NAME", "pull_request_target", "只允许 workflow_dispatch"),
            ("GITHUB_REF", f"refs/heads/{good['O8_CANDIDATE_BRANCH']}", "必须从 master"),
            ("GITHUB_WORKFLOW_REF", branch_workflow, "工作流来源"),
            ("GITHUB_SHA", good["O8_CANDIDATE_SHA"], "工作流 SHA"),
            ("RUNNER_ENVIRONMENT", "self-hosted", "hosted runner"),
            ("RUNNER_ARCH", "ARM64", "Linux x64"),
        ]:
            with self.subTest(name=name):
                self.assert_blocked(message, good, **{name: value})

    def test_branch_head_and_history(self):
        good, other, unmerged = (self.sandbox.candidate() for _ in range(3))
        self.assert_blocked("漂移或不存在", {**good, "O8_CANDIDATE_BRANCH": f"acceptance/none/{good['O8_CANDIDATE_SHA'][:9]}"})
        self.sandbox.git(self.sandbox.source, "push", "-q", "-f", "origin",
                         f"{self.sandbox.master}:refs/heads/{good['O8_CANDIDATE_BRANCH']}")
        self.assert_blocked("漂移或不存在", good)
        self.assert_blocked("基线不在 master 历史中", {**other, "O8_BASELINE_SHA": unmerged["O8_CANDIDATE_SHA"]})
        self.assert_blocked("不是仓库中的提交", {**other, "O8_BASELINE_SHA": "1" * 40})
        self.sandbox.git(self.sandbox.source, "checkout", "-q", "--detach", self.sandbox.stale_baseline)
        sha = self.sandbox.commit("diverged")
        branch = f"acceptance/diverged/{sha[:9]}"
        self.sandbox.git(self.sandbox.source, "push", "-q", "origin", f"HEAD:refs/heads/{branch}")
        self.assert_blocked("基线不是候选的祖先", {**other, "O8_CANDIDATE_BRANCH": branch, "O8_CANDIDATE_SHA": sha})


class InterruptionTests(SandboxCase):
    def start(self) -> tuple[Runner, Path, subprocess.Popen]:
        run = Runner(self.sandbox, self.sandbox.candidate("hangs"))
        self.assertEqual(0, run.command(run.workspace("validate"), "preflight").returncode)
        strict = run.workspace("strict")
        run.checkout_candidate(strict)
        process = subprocess.Popen(["bash", "-c", "exec " + workflow_command("run")], cwd=strict, env=run.env,
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        deadline = time.monotonic() + 60
        while not list((strict / "candidate" / "tests").glob("artifacts/*/run-plan.json")):
            self.assertIsNone(process.poll(), "合成门禁提前退出")
            self.assertLess(time.monotonic(), deadline)
            time.sleep(0.05)
        return run, strict, process

    def test_cancel_and_kill_keep_unacceptable_evidence(self):
        for sent, code, status in ((signal.SIGINT, 130, "complete"), (signal.SIGKILL, -signal.SIGKILL, "salvaged")):
            with self.subTest(signal=sent):
                run, strict, process = self.start()
                process.send_signal(sent)
                self.assertEqual(code, process.wait(timeout=60))
                self.assertEqual(0, run.command(strict, "collect").returncode)
                manifest = json.loads((strict / "evidence" / "manifest.json").read_text(encoding="utf-8"))
                self.assertEqual(status, manifest["status"])
                self.assertIn("run/run-plan.json", [item["path"] for item in manifest["files"]])
                request = cloud_acceptance.load_request(run.env)
                problems, _ = cloud_evidence.verify_evidence(
                    strict / "evidence", request, {"required": False, "digest": "", "files": []},
                    cloud_acceptance.sha256_file(strict / "evidence" / "manifest.json"), strict / "trusted")
                self.assertTrue(any("执行状态 不符" in item for item in problems), problems)

    def test_timeout_is_a_real_failure(self):
        log = self.sandbox.root / "timeout.log"
        code = cloud_acceptance.run_step([sys.executable, "-c", "print('partial', flush=True); import time; time.sleep(60)"],
                                         self.sandbox.root, self.sandbox.env, log, time.monotonic() + 2)
        self.assertEqual(124, code)
        self.assertEqual("partial\n", log.read_text(encoding="utf-8"))


class EvidenceMutationTests(SandboxCase):
    """每次只破坏一处并重新封装清单，确认由对应的内容检查拦截，而不是靠哈希。"""

    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.run_result = Runner(cls.sandbox, cls.sandbox.candidate()).execute()
        cls.request = cloud_acceptance.load_request(cls.run_result.env)
        cls.trusted = cls.run_result.work / "verify" / "trusted"

    def verify(self, mutate) -> list[str]:
        with tempfile.TemporaryDirectory(dir=self.sandbox.root) as directory:
            evidence = Path(directory) / "evidence"
            shutil.copytree(self.run_result.evidence, evidence)
            mutate(evidence)
            manifest = json.loads((evidence / "manifest.json").read_text(encoding="utf-8"))
            manifest["files"] = [
                {"path": path.relative_to(evidence).as_posix(), "size": path.stat().st_size,
                 "sha256": cloud_acceptance.sha256_file(path)}
                for path in sorted(evidence.rglob("*")) if path.is_file() and path.name != "manifest.json"]
            cloud_acceptance.write_json(evidence / "manifest.json", manifest)
            return cloud_evidence.verify_evidence(
                evidence, self.request, {"required": False, "digest": "", "files": []},
                cloud_acceptance.sha256_file(evidence / "manifest.json"), self.trusted)[0]

    def assert_detected(self, message: str, mutate) -> None:
        with self.subTest(message=message):
            problems = self.verify(mutate)
            self.assertTrue(any(message in item for item in problems), f"未检出 {message}: {problems}")

    @staticmethod
    def edit(relative: str, change):
        def mutate(evidence: Path) -> None:
            path = evidence / relative
            payload = json.loads(path.read_text(encoding="utf-8"))
            change(payload)
            path.write_text(json.dumps(payload), encoding="utf-8")
        return mutate

    @staticmethod
    def replace(relative: str, old: str, new: str, count: int = -1):
        def mutate(evidence: Path) -> None:
            path = evidence / relative
            text = path.read_text(encoding="utf-8")
            if old not in text:
                raise AssertionError(f"反例未命中 {relative}: {old}")
            path.write_text(text.replace(old, new, count), encoding="utf-8")
        return mutate

    def test_resealed_original_is_accepted(self):
        self.assertEqual([], self.verify(lambda _: None))

    def test_missing_required_evidence(self):
        for relative, message in [
            ("context.json", "缺少必需证据 context.json"), ("execution.json", "缺少必需证据 execution.json"),
            ("logs/strict-gate.log", "strict-gate 日志缺失"), ("run/run-plan.json", "缺少必需证据 run/run-plan.json"),
            ("run/summary.json", "缺少必需证据 run/summary.json"), ("run/Backends/results.trx", "Backends 缺少 TRX"),
            ("run/Runtime/console.log", "Runtime 缺少控制台日志"), ("run/inventory.json", "缺少必需证据 run/inventory.json"),
            (f"run/evidence/{self.request.test_run_id}.jsonl", "契约证据文件"),
            ("conformance/coverage.json", "缺少必需证据 conformance/coverage.json"),
            ("conformance/unrun.md", "契约报告缺失"),
        ]:
            self.assert_detected(message, lambda evidence, name=relative: (evidence / name).unlink())

    def test_mismatched_identity(self):
        other = "f" * 40
        for field in ("candidateSha", "baselineSha", "workflowSha", "runId", "runAttempt", "candidateBranch", "platform"):
            self.assert_detected(f"身份 {field} 不符", self.edit(
                "context.json", lambda value, key=field: value["identity"].update({key: other})))
        self.assert_detected("门禁审核记录", self.edit("context.json", lambda v: v["gateReview"].update(required=True)))
        self.assert_detected("执行前检出", self.edit("execution.json", lambda v: v["checkoutBefore"].update(head=other)))
        self.assert_detected("计划 gitHead", self.edit("run/run-plan.json", lambda v: v.update(gitHead=other)))
        self.assert_detected("计划 gitStatus", self.edit("run/run-plan.json", lambda v: v.update(gitStatus=[" M x"])))
        self.assert_detected("计划 catalogVersion", self.edit("run/run-plan.json", lambda v: v.update(catalogVersion="0" * 16)))
        self.assert_detected("summary runId", self.edit("run/summary.json", lambda v: v.update(runId="old")))
        self.assert_detected("inventory runId", self.edit("run/inventory.json", lambda v: v.update(runId="old")))
        self.assert_detected("契约报告 runId", self.edit("conformance/coverage.json", lambda v: v.update(runId="old")))

    def test_weakened_execution(self):
        self.assert_detected("strict-gate 退出码", self.edit("execution.json", lambda v: v["steps"][-1].update(exitCode=1)))
        self.assert_detected("strict-gate 退出码", self.edit("execution.json", lambda v: v["steps"][-1].update(exitCode=False)))
        self.assert_detected("strict-gate 命令", self.edit(
            "execution.json", lambda v: v["steps"][-1]["command"].append("--skip-conformance-report")))
        self.assert_detected("实际步骤", self.edit("execution.json", lambda v: v["steps"].pop(0)))
        self.assert_detected("执行状态", self.edit("execution.json", lambda v: v.update(status="running")))
        self.assert_detected("计划 gate", self.edit("run/run-plan.json", lambda v: v.update(gate="pr")))
        self.assert_detected("计划 projects", self.edit("run/run-plan.json", lambda v: v["projects"].pop()))
        self.assert_detected("契约报告 strict", self.edit("conformance/coverage.json", lambda v: v.update(strict=False)))
        self.assert_detected("契约报告 errors", self.edit("conformance/coverage.json", lambda v: v["errors"].append("x")))
        self.assert_detected("契约报告 环境延期数", self.edit(
            "conformance/coverage.json", lambda v: v["environmentDeferred"].update(count=1)))

    def test_unqualified_or_duplicate_trx(self):
        parser = "run/Parser/results.trx"
        for outcome in ("Failed", "NotExecuted", "Inconclusive", "Timeout"):
            self.assert_detected("Parser 含非通过结果", self.replace(parser, 'outcome="Passed"', f'outcome="{outcome}"', 1))
        self.assert_detected("Parser TRX Counters", self.replace(parser, 'total="2"', 'total="9"'))
        self.assert_detected("Parser TRX 结论", self.replace(parser, 'outcome="Completed"', 'outcome="Failed"'))
        self.assert_detected("DTD", self.replace(parser, "<TestRun ", "<!DOCTYPE x><TestRun ", 1))
        self.assert_detected("时间窗", self.replace(parser, '<Times start="2', '<Times start="1', 1))
        self.assert_detected("Architecture 必跑测试未执行", self.replace(
            "run/Integration/results.trx", "Architecture.BoundaryTests", "Other.BoundaryTests"))

        def borrow(evidence: Path) -> None:
            shutil.copyfile(evidence / parser, evidence / "run" / "Runtime" / "results.trx")

        self.assert_detected("Runtime TRX 来自其他程序集", borrow)

        def disguise(evidence: Path) -> None:
            borrow(evidence)
            self.replace("run/Runtime/results.trx", "tests.parser", "tests.runtime")(evidence)
            self.replace("run/Runtime/results.trx", "Tests.Parser", "Tests.Runtime")(evidence)

        self.assert_detected("Runtime executionId 缺失或重复", disguise)
        self.assert_detected("Runtime TRX 运行 ID 缺失或重复", disguise)

        def empty(evidence: Path) -> None:
            (evidence / parser).write_text(
                f'<TestRun id="e" xmlns="{TRX_NS}"><Times start="2026-01-01T00:00:00+00:00" finish="2026-01-01T00:00:00+00:00" />'
                '<ResultSummary outcome="Completed"><Counters total="0" executed="0" passed="0" failed="0" notExecuted="0" />'
                "</ResultSummary></TestRun>", encoding="utf-8")

        self.assert_detected("Parser 零发现", empty)

    def test_summary_tampering(self):
        self.assert_detected("Parser summary total", self.edit(
            "run/summary.json", lambda v: v["projects"]["Parser"].update(total=99)))
        self.assert_detected("Parser summary exitCode", self.edit(
            "run/summary.json", lambda v: v["projects"]["Parser"].update(exitCode=1)))
        self.assert_detected("summary skippedFailures", self.edit(
            "run/summary.json", lambda v: v["skippedFailures"].append("Parser: x")))
        self.assert_detected("summary 项目", self.edit("run/summary.json", lambda v: v["projects"].pop("Backends")))
        self.assert_detected("受信任对账未通过", self.edit("run/summary.json", lambda v: v["projects"].pop("Backends")))
        self.assert_detected("JSON 含重复键", self.replace("run/summary.json", '"failures": []', '"failures": ["x"], "failures": []'))

    def test_contract_evidence(self):
        rows = f"run/evidence/{self.request.test_run_id}.jsonl"

        def lines(change):
            def mutate(evidence: Path) -> None:
                path = evidence / rows
                path.write_text("".join(change(path.read_text(encoding="utf-8").splitlines(keepends=True))), encoding="utf-8")
            return mutate

        self.assert_detected("缺少契约执行记录: ('SYN-A', 'Interpreter')", lines(lambda items: items[1:]))
        self.assert_detected("重复证据", lines(lambda items: [*items, items[0]]))
        self.assert_detected("契约未完整通过", self.replace(rows, '"modeOutcome": "Passed"', '"modeOutcome": "Blocked"', 1))
        self.assert_detected("契约未完整通过", self.replace(rows, '"status": "Passed"', '"status": "Failed"', 1))
        self.assert_detected("契约断言与计划不符", self.replace(rows, '"assertionId": "stdout"', '"assertionId": "other"', 1))
        self.assert_detected("来自其他运行", self.replace(rows, self.request.test_run_id, "old", 1))

        def stale_catalog(evidence: Path) -> None:
            version = json.loads((evidence / "run/inventory.json").read_text(encoding="utf-8"))["catalogVersion"]
            for relative in ("run/inventory.json", rows, "conformance/coverage.json"):
                self.replace(relative, version, "0" * 16)(evidence)

        # 三处同步改写，内部一致但与候选提交中的清单不符。
        self.assert_detected("inventory catalogVersion", stale_catalog)
        self.assert_detected("三端契约缺少 Vm", self.edit("run/inventory.json", lambda v: v["cases"][0]["modes"].remove("Vm")))
        self.assert_detected("计划用例没有 TRX 通过行", self.replace("run/Conformance/results.trx", "SYN-A", "SYN-B"))


class UpstreamTests(unittest.TestCase):
    GOOD = {"GITHUB_RUN_ATTEMPT": "2", "O8_VALIDATE_RESULT": "success", "O8_STRICT_RESULT": "success",
            "O8_VALIDATE_ATTEMPT": "2", "O8_STRICT_ATTEMPT": "2", "O8_ARTIFACT_ID": "7", "O8_ARTIFACT_DIGEST": "a" * 64}

    def test_only_success_from_same_attempt_passes(self):
        self.assertEqual([], cloud_evidence.check_upstream(self.GOOD))
        for name in ("O8_VALIDATE_RESULT", "O8_STRICT_RESULT"):
            for value in ("failure", "cancelled", "skipped", ""):
                with self.subTest(name=name, value=value):
                    self.assertEqual(1, len(cloud_evidence.check_upstream({**self.GOOD, name: value})))
        for name in ("O8_VALIDATE_ATTEMPT", "O8_STRICT_ATTEMPT"):
            self.assertIn("请重跑全部 job", cloud_evidence.check_upstream({**self.GOOD, name: "1"})[0])
        self.assertEqual(2, len(cloud_evidence.check_upstream({**self.GOOD, "O8_ARTIFACT_ID": "", "O8_ARTIFACT_DIGEST": ""})))


class WorkflowPolicyTests(unittest.TestCase):
    """工作流的安全边界；仅检查文本，不能代替 GitHub 实际解析与运行。"""

    def setUp(self):
        self.text = WORKFLOW.read_text(encoding="utf-8")
        self.code = "\n".join(line for line in self.text.splitlines() if not line.lstrip().startswith("#"))
        self.jobs = {match.group(1): match.group(2) for match in re.finditer(
            r"^  ([\w-]+):\n(.*?)(?=^  [\w-]+:|\Z)", self.code, re.M | re.S)}

    def test_trigger_permissions_and_runner(self):
        triggers = re.search(r"^on:\n(.*?)^\S", self.code, re.M | re.S).group(1)
        self.assertEqual(["workflow_dispatch"], re.findall(r"^  (\S+):", triggers, re.M))
        self.assertIn("          - strict\n          - platform\n", self.code)
        self.assertEqual(["permissions:\n  contents: read"], re.findall(r"permissions:(?:\n +\S.*)+", self.code))
        runners = set(re.findall(r"runs-on: (.+)", self.code))
        self.assertEqual({"ubuntu-latest", "windows-latest", "macos-latest"}, runners)
        self.assertNotRegex(self.code, r"runs-on: \$\{\{")
        self.assertNotRegex(self.code, r"secrets\.|github\.token|GITHUB_TOKEN|id-token|environment:")

    def test_timeout_probe_changes_only_linux_job_budget(self):
        self.assertRegex(self.code, r"timeout_probe:\n(?:        .+\n)*?        type: boolean\n        required: false\n        default: false")
        self.assertIn("timeout-minutes: ${{ inputs.timeout_probe && 1 || 110 }}", self.jobs["platform-linux"])
        for name in ("strict", "platform-windows", "platform-macos"):
            self.assertIn("timeout-minutes: 110", self.jobs[name])

    def test_checkouts_and_actions(self):
        checkouts = re.findall(
            r"uses: actions/checkout@v4\n(?:\s+if: .+\n)?\s+with:\n((?:          .+\n)+)", self.text)
        self.assertEqual(16, len(checkouts))
        self.assertEqual(16, self.text.count("actions/checkout@"))
        for block in checkouts:
            self.assertRegex(block, r"^\s+fetch-depth: 0\n")
            self.assertIn("persist-credentials: false", block)
        self.assertEqual({"actions/checkout@v4", "actions/setup-python@v5", "actions/setup-dotnet@v4",
                          "actions/upload-artifact@v4", "actions/download-artifact@v4"},
                         set(re.findall(r"uses: (\S+)", self.code)))
        for name, job in self.jobs.items():
            if name in {"validate", "verify"}:
                self.assertNotIn("path: candidate", job)
        for name in ("strict", "platform-linux", "platform-windows", "platform-macos"):
            self.assertIn("ref: ${{ needs.validate.outputs.candidate_sha }}", self.jobs[name])
        verify = self.jobs["verify"]
        self.assertEqual(1, verify.count("path: evidence/linux"))
        self.assertEqual(1, verify.count("path: evidence/windows"))
        self.assertEqual(1, verify.count("path: evidence/macos"))

    def test_commands_use_trusted_scripts_without_expressions(self):
        commands = re.findall(r"^\s+run: (.+)$", self.code, re.M)
        diagnostic = "python -I trusted/tests/Tools/macos_sdca_diagnostic.py --candidate candidate --platform-evidence evidence --evidence sdca-diagnostic"
        self.assertEqual(1, commands.count(diagnostic))
        commands.remove(diagnostic)
        self.assertEqual(18, len(commands))
        for command in commands:
            if command == "|":
                continue
            self.assertRegex(command, r"^python -I trusted/tests/Tools/(?:test_)?cloud_acceptance")
            self.assertNotIn("${{", command)
        platform = re.search(r"name: Self-test trusted platform verifier\n\s+run: (.+)", self.code)
        self.assertIsNotNone(platform)
        self.assertEqual("python -I trusted/tests/Tools/cloud_acceptance_platform_test.py", platform.group(1))

    def test_optional_sdca_is_diagnostic_only(self):
        self.assertRegex(self.code, r"(?m)^      macos_sdca_diagnostic:\n(?:        .+\n)*?        type: boolean\n        required: false\n        default: false$")
        macos = self.jobs["platform-macos"]
        diagnostic = "      - name: Optional isolated macOS SDCA diagnostic"
        upload = "      - name: Upload optional SDCA diagnostic evidence"
        self.assertGreater(macos.index(diagnostic), macos.index("      - name: Upload platform evidence"))
        self.assertGreater(macos.index(upload), macos.index(diagnostic))
        optional = macos[macos.index(diagnostic):]
        self.assertEqual(2, optional.count("if: ${{ always() && !cancelled() && inputs.macos_sdca_diagnostic }}"))
        self.assertEqual(2, optional.count("continue-on-error: ${{ inputs.macos_sdca_diagnostic }}"))
        self.assertIn("timeout-minutes: 8", optional)
        self.assertIn("path: sdca-diagnostic", optional)
        self.assertNotIn("path: evidence", optional)
        self.assertNotIn("id: gate", optional)
        for key in ("strict", "platform-linux", "platform-windows", "verify", "validate"):
            self.assertNotIn("macos_sdca_diagnostic.py", self.jobs[key])
            self.assertNotIn("sdca-diagnostic", self.jobs[key])
        self.assertNotIn("continue-on-error:", macos[macos.index("      - name: Run candidate platform gate"):
                                                       macos.index("      - name: Preserve evidence after interruption")])

    def test_trusted_selftest_paths_exist(self):
        paths = re.findall(r"python -I (trusted/tests/Tools/[\w.-]+\.py)", self.code)
        self.assertTrue(paths)
        self.assertIn("trusted/tests/Tools/cloud_acceptance_platform_test.py", paths)
        for path in paths:
            with self.subTest(path=path):
                self.assertTrue((REPO / path.removeprefix("trusted/")).is_file(),
                                f"工作流引用的受信任脚本不存在: {path}")

    def test_verification_always_runs_after_required_jobs(self):
        verify = self.jobs["verify"]
        self.assertIn("needs: [validate, strict, platform-linux, platform-windows, platform-macos, performance, soak]\n    if: always()", verify)
        self.assertNotIn("path: candidate", verify)
        self.assertEqual(6, self.code.count("continue-on-error: true"))
        strict = self.jobs["strict"]
        self.assertTrue(strict.startswith("    needs: validate\n"))
        self.assertNotRegex(strict, r"\n    if:")
        for name in ("platform-linux", "platform-windows", "platform-macos"):
            job = self.jobs[name]
            self.assertIn("needs.validate.result == 'success'", job)
            self.assertIn('contains(fromJSON(', job)
            self.assertNotIn("matrix", job)
            self.assertIn("include-hidden-files: true", job)
            self.assertIn("if: always()", job)


if __name__ == "__main__":
    unittest.main()
