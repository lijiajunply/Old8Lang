#!/usr/bin/env python3
"""Windows-only 验收入口的离线回归：执行工作流中的真实 run 命令，核对边界与对原核验器的委托。

Windows 角色由合成 runner 环境模拟，不构成原生 Windows 验收；不访问网络，不构建，不运行真实测试。
"""
from __future__ import annotations

import contextlib
import io
import os
import re
import shutil
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parents[1]
for entry in (TOOLS, TOOLS / "fixtures" / "cloud_acceptance"):
    if str(entry) not in sys.path:
        sys.path.append(str(entry))

import cloud_acceptance as core  # noqa: E402
import cloud_acceptance_platform as rules  # noqa: E402
import cloud_acceptance_windows_only as windows_only  # noqa: E402
import cloud_evidence_platform  # noqa: E402
import platform_harness as h  # noqa: E402

SCRIPT = "cloud_acceptance_windows_only.py"
WORKFLOW = REPO / windows_only.WORKFLOW
ORIGINAL_WORKFLOW = ".github/workflows/cloud-acceptance.yml"
PREFIX = "O8_PLATFORM_WINDOWS_"


def workflow_command(subcommand: str) -> str:
    """取出新工作流中的 run 命令原文，避免测试与实际入口脱节。"""
    found = [line.split("run: ", 1)[1] for line in WORKFLOW.read_text(encoding="utf-8").splitlines()
             if re.match(rf"\s+run: .*{re.escape(SCRIPT)} {subcommand}(?:\s|$)", line)]
    if len(found) != 1:
        raise AssertionError(f"工作流中应恰有一条 {subcommand} 命令: {found}")
    return found[0]


def workflow_ref(path: str) -> str:
    return f"{h.SLUG}/{path}@refs/heads/master"


class WindowsSandbox(h.PlatformSandbox):
    def install_trusted_tools(self, tools: Path) -> None:
        super().install_trusted_tools(tools)
        shutil.copyfile(TOOLS / SCRIPT, tools / SCRIPT)

    def github(self, inputs: dict[str, str], **overrides: str) -> dict[str, str]:
        return super().github(inputs, **{"GITHUB_WORKFLOW_REF": workflow_ref(windows_only.WORKFLOW), **overrides})


class WindowsRun(h.PlatformRun):
    def verify_env(self) -> dict[str, str]:
        # 新工作流不传 strict 上游字段。
        legacy = ("O8_STRICT_", "O8_MANIFEST_", "O8_ARTIFACT_")
        return {key: value for key, value in super().verify_env().items() if not key.startswith(legacy)}


class WindowsOnlyTests(unittest.TestCase):
    """共用一次正常运行；各反例在其副本上由全新受信任检出重新核验。"""

    @classmethod
    def setUpClass(cls):
        temporary = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temporary.cleanup)
        for name, value in (("ROLES", ("windows",)), ("workflow_command", workflow_command)):
            patcher = mock.patch.object(h, name, value)
            patcher.start()
            cls.addClassCleanup(patcher.stop)
        cls.sandbox = WindowsSandbox(Path(temporary.name).resolve())
        cls.inputs = cls.sandbox.platform_inputs()
        cls.good = WindowsRun(cls.sandbox, cls.inputs).execute().verify_platform()

    def request(self):
        with windows_only.bound_workflow():
            return core.load_request(self.good.base_env(), context="verify")

    def assert_rejected(self, result, verdict: dict, message: str) -> None:
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual("rejected", verdict["decision"])
        self.assertIs(False, verdict["scope"]["authorizesMerge"])
        self.assertIn(message, "\n".join(verdict["problems"]))

    def test_good_windows_run_has_distinct_scoped_verdict(self):
        run, verdict = self.good, self.good.verdict
        worker = run.workers["windows"]
        self.assertEqual((0, 0, 0, 0), (run.validate.returncode, worker["context"].returncode,
                                        worker["gate"].returncode, worker["collect"].returncode),
                         run.validate.stderr)
        self.assertEqual(0, run.verify.returncode, run.verify.stdout + run.verify.stderr)
        self.assertEqual(("windows-only", "windows-only-accepted", []),
                         (verdict["acceptance"], verdict["decision"], verdict["problems"]))
        identity = verdict["identity"]
        self.assertEqual((windows_only.WORKFLOW, self.sandbox.master, self.inputs["O8_CANDIDATE_SHA"], ["windows"]),
                         (identity["workflow"], identity["workflowSha"], identity["candidateSha"], identity["platforms"]))
        self.assertNotIn("profile", identity)
        windows = verdict["windows"]
        self.assertEqual((windows_only.WORKFLOW, "win32-amd64", "windows"), tuple(
            windows["identity"][key] for key in ("workflow", "platform", "platformRole")))
        self.assertEqual(set(cloud_evidence_platform.PROJECTS), set(windows["facts"]["projects"]))
        self.assertEqual(14, windows["facts"]["total"])
        self.assertIs(False, verdict["scope"]["authorizesMerge"])
        self.assertLessEqual({"Linux", "macOS", "strict 门禁", "性能", "长稳", "合并后的提交"},
                             set(verdict["scope"]["notCovered"]))

    def test_evidence_root_and_content_mismatches_are_rejected(self):
        def tamper(root: Path) -> None:
            with open(root / "windows" / "run" / "Parser" / "console.log", "a", encoding="utf-8") as handle:
                handle.write("changed")

        for label, mutate, reseal, message in (
            ("missing", lambda root: shutil.rmtree(root / "windows"), False, "缺少平台证据目录"),
            ("extra", lambda root: (root / "linux").mkdir(), False, "未绑定条目"),
            ("digest", tamper, False, "文件摘要不符"),
            ("project", lambda root: (root / "windows" / "run" / "Integration" / "results.trx").unlink(), True,
             "Integration 缺少 TRX"),
        ):
            with self.subTest(case=label):
                self.assert_rejected(*self.good.mutated_verify(mutate, reseal=reseal), message)

    def test_mismatched_bindings_are_rejected(self):
        for changes, message in (
            ({PREFIX + "ARTIFACT_NAME": "other"}, "artifact 名称不符"),
            ({PREFIX + "MANIFEST_SHA256": "0" * 64}, "清单 SHA-256 不符"),
            ({PREFIX + "PYTHON_RUNTIME": "1"}, "环境探测 不符"),
            ({PREFIX + "RUNNER_ARCH": "ARM64"}, "RUNNER_ARCH 不符"),
            ({"GITHUB_SHA": "0" * 40}, "工作流 SHA 与触发提交不一致"),
            ({"O8_CANDIDATE_SHA": "0" * 40}, "短 SHA"),
            ({"O8_GATE_REVIEW_DIGEST": "0" * 64}, "不应提供 gate_review_digest"),
            ({"O8_PROFILE": "strict"}, "固定使用 platform"),
        ):
            with self.subTest(changes=changes):
                result, verdict = self.good.mutated_verify(
                    lambda _: None, reseal=False, env_mutator=lambda env: env.update(changes))
                self.assert_rejected(result, verdict, message)

    def test_candidate_gate_failure_is_rejected(self):
        run = WindowsRun(self.sandbox, self.sandbox.platform_inputs("green-but-fails")).execute().verify_platform()
        self.assertNotEqual(0, run.workers["windows"]["gate"].returncode)
        self.assert_rejected(run.verify, run.verdict, "platform-windows 结论为 failure")
        self.assertIn("门禁退出码", "\n".join(run.verdict["problems"]))

    def test_branch_drift_is_rejected(self):
        inputs = self.sandbox.platform_inputs()
        run = WindowsRun(self.sandbox, inputs).execute()
        self.sandbox.git(self.sandbox.source, "push", "-q", "-f", "origin",
                         f"{self.sandbox.master}:refs/heads/{inputs['O8_CANDIDATE_BRANCH']}")
        run.verify_platform()
        self.assert_rejected(run.verify, run.verdict, "候选分支头已漂移")

    def test_upstream_fields_are_all_required(self):
        good = self.good.verify_env()
        self.assertEqual([], windows_only.check_upstream(good))
        self.assertEqual([], windows_only.check_upstream(
            {**good, PREFIX + "ARTIFACT_DIGEST": "sha256:" + good[PREFIX + "ARTIFACT_DIGEST"]}))
        cases = [
            ("O8_VALIDATE_RESULT", "failure"), ("O8_VALIDATE_RESULT", ""), ("O8_VALIDATE_ATTEMPT", "2"),
            ("O8_VALIDATE_ATTEMPT", ""), ("GITHUB_RUN_ATTEMPT", "2"), ("GITHUB_RUN_ATTEMPT", ""),
            (PREFIX + "RESULT", "failure"), (PREFIX + "RESULT", "cancelled"), (PREFIX + "RESULT", "skipped"),
            (PREFIX + "ATTEMPT", "2"), (PREFIX + "RUNNER_OS", "Linux"), (PREFIX + "RUNNER_ARCH", "ARM64"),
            (PREFIX + "PLATFORM", "linux-x86_64"), (PREFIX + "PYTHON_RUNTIME", "2"),
            (PREFIX + "ARTIFACT_ID", "0"), (PREFIX + "ARTIFACT_DIGEST", "a" * 63),
            (PREFIX + "MANIFEST_SHA256", "a" * 63),
            ("O8_PLATFORM_LINUX_RESULT", "success"), ("O8_PLATFORM_MACOS_RESULT", "success"),
            ("O8_STRICT_RESULT", "success"),
        ]
        # artifact 名称须结合请求核对，由 verify_evidence 负责。
        cases += [(PREFIX + field, "") for field in rules.ENV_FIELDS if field != "ARTIFACT_NAME"]
        for name, value in cases:
            with self.subTest(name=name, value=value):
                self.assertNotEqual([], windows_only.check_upstream({**good, name: value}))

    def test_content_verification_is_delegated_to_platform_verifier(self):
        request, env, review = self.request(), self.good.verify_env(), {"required": False}
        shared = object()
        with windows_only.bound_workflow(), \
                mock.patch.object(cloud_evidence_platform, "load_shared_candidate_data", return_value=shared) as load, \
                mock.patch.object(cloud_evidence_platform, "PlatformVerifier") as verifier:
            verifier.return_value.run.return_value = (["fixture"], {"total": 1})
            problems, facts = windows_only.verify_evidence(self.good.evidence, request, review, env, REPO)
            verifier.return_value.run.assert_called_once_with()
            verifier.return_value.run.side_effect = RuntimeError("fixture")
            failed, _ = windows_only.verify_evidence(self.good.evidence, request, review, env, REPO)
        self.assertEqual(["platform-windows: fixture"], problems)
        self.assertEqual({"total": 1}, facts["facts"])
        self.assertEqual(["platform-windows: 核验异常: RuntimeError: fixture"], failed)
        load.assert_called_with(REPO, request.baseline, request.candidate)
        self.assertEqual(mock.call(
            self.good.evidence / "windows", request.for_worker("windows", "Windows", "X64"), review,
            env[PREFIX + "MANIFEST_SHA256"], REPO, env=env, role="windows",
            python_runtime_available=False, shared_data=shared), verifier.call_args_list[0])

    def test_each_entry_accepts_only_its_own_workflow_path(self):
        env = self.good.base_env()
        original = {**env, "GITHUB_WORKFLOW_REF": workflow_ref(ORIGINAL_WORKFLOW)}
        self.assertEqual(ORIGINAL_WORKFLOW, core.WORKFLOW)
        core.load_request(original, context="preflight")
        with self.assertRaisesRegex(core.AcceptanceError, "工作流来源"):
            core.load_request(env, context="preflight")
        with windows_only.bound_workflow():
            core.load_request(env, context="preflight")
            with self.assertRaisesRegex(core.AcceptanceError, "工作流来源"):
                core.load_request(original, context="preflight")
        self.assertEqual(ORIGINAL_WORKFLOW, core.WORKFLOW)
        self.assertEqual(("linux", "windows", "macos"), rules.ROLE_ORDER)

    def test_worker_commands_require_windows_x64_role(self):
        good = self.sandbox.worker_env(self.inputs, "windows")
        for changes, message in (
            ({"O8_WORKER_ROLE": "linux", "RUNNER_OS": "Linux"}, "固定 windows worker"),
            ({"O8_WORKER_ROLE": ""}, "固定 windows worker"),
            ({"O8_PROFILE": "strict"}, "固定使用 platform"),
            ({"RUNNER_ARCH": "ARM64"}, "Windows X64"),
            ({"RUNNER_OS": "Linux"}, "Windows runner"),
            ({"RUNNER_ENVIRONMENT": "self-hosted"}, "hosted runner"),
        ):
            with self.subTest(changes=changes):
                stderr = io.StringIO()
                with mock.patch.dict(os.environ, {**good, **changes}, clear=True), contextlib.redirect_stderr(stderr):
                    self.assertEqual(2, windows_only.main(["worker-context"]))
                self.assertIn(message, stderr.getvalue())
                self.assertEqual(ORIGINAL_WORKFLOW, core.WORKFLOW)


class WindowsWorkflowPolicyTests(unittest.TestCase):
    def setUp(self):
        self.text = WORKFLOW.read_text(encoding="utf-8")
        self.jobs = self.parse_jobs(self.text)

    @staticmethod
    def parse_jobs(text: str) -> dict[str, str]:
        return dict(re.findall(r"^  ([\w-]+):\n(.*?)(?=^  [\w-]+:|\Z)", text.split("\njobs:\n", 1)[1], re.M | re.S))

    @staticmethod
    def steps(body: str) -> str:
        """去掉 job 之后的注释，只保留 steps 内容。"""
        lines = body.split("    steps:\n", 1)[1].splitlines()
        return "\n".join(line for line in lines if line.strip() and not line.lstrip().startswith("#"))

    def test_trigger_permissions_and_fixed_jobs(self):
        self.assertIn("name: Cloud acceptance Windows-only\n", self.text)
        self.assertEqual(["workflow_dispatch"], re.findall(
            r"^  ([\w-]+):", self.text.split("\non:\n", 1)[1].split("\npermissions:", 1)[0], re.M))
        self.assertIn("\npermissions:\n  contents: read\n\n", self.text)
        self.assertEqual(1, self.text.count("permissions:"))
        self.assertNotIn("secrets", self.text)
        self.assertNotIn("strategy:", self.text)
        self.assertIn("\n  O8_PROFILE: platform\n", self.text)
        self.assertEqual({"validate": "ubuntu-latest", "platform-windows": "windows-latest", "verify": "ubuntu-latest"},
                         {job: re.search(r"^    runs-on: (.+)$", body, re.M).group(1)
                          for job, body in self.jobs.items()})

    def test_checkouts_are_pinned_without_credentials(self):
        checkouts = self.text.count("uses: actions/checkout@v4")
        self.assertEqual(4, checkouts)
        self.assertEqual(checkouts, self.text.count("persist-credentials: false"))
        self.assertEqual(3, self.text.count("ref: ${{ github.workflow_sha }}\n          path: trusted\n"))
        self.assertEqual(1, self.text.count(
            "ref: ${{ needs.validate.outputs.candidate_sha }}\n          path: candidate\n"))
        self.assertNotIn("path: candidate", self.jobs["validate"] + self.jobs["verify"])

    def test_commands_use_existing_trusted_scripts_without_expressions(self):
        commands = re.findall(r"^ +run: (.+)$", self.text, re.M)
        self.assertEqual(8, len(commands))
        for command in commands:
            with self.subTest(command=command):
                self.assertNotIn("${{", command)
                match = re.match(r"python -I trusted/(tests/Tools/\w+\.py)(?: |$)", command)
                self.assertIsNotNone(match)
                self.assertTrue((REPO / match.group(1)).is_file())
        for name in ("test_cloud_acceptance.py", "cloud_acceptance_platform_test.py", Path(__file__).name):
            self.assertIn(f"run: python -I trusted/tests/Tools/{name}\n", self.jobs["validate"])

    def test_worker_matches_original_windows_worker(self):
        original = self.parse_jobs((REPO / ORIGINAL_WORKFLOW).read_text(encoding="utf-8"))["platform-windows"]
        current = self.jobs["platform-windows"]
        self.assertEqual(self.steps(original).replace("cloud_acceptance.py", SCRIPT), self.steps(current))
        for pattern in (r"^    timeout-minutes: [0-9]+$", r"^    env:\n(?:      .+\n)+", r"^    outputs:\n(?:      .+\n)+"):
            with self.subTest(pattern=pattern):
                self.assertEqual(re.search(pattern, original, re.M).group(), re.search(pattern, current, re.M).group())
        self.assertIn("    if: needs.validate.result == 'success'\n", current)

    def test_verify_receives_every_binding(self):
        verify = self.jobs["verify"]
        self.assertIn("    needs: [validate, platform-windows]\n    if: always()\n", verify)
        self.assertEqual(1, verify.count("uses: actions/download-artifact@v4"))
        self.assertIn("name: ${{ needs.validate.outputs.artifact_name_platform_windows }}\n"
                      "          path: evidence/windows\n", verify)
        expected = {"O8_VALIDATE_RESULT": "needs.validate.result",
                    "O8_VALIDATE_ATTEMPT": "needs.validate.outputs.attempt"}
        for field in rules.ENV_FIELDS:
            source = "result" if field == "RESULT" else f"outputs.{field.lower()}"
            expected[PREFIX + field] = f"needs.platform-windows.{source}"
        self.assertEqual(expected, dict(re.findall(r"^          (O8_\w+): \$\{\{ (\S+) \}\}$", verify, re.M)))
        self.assertIn("name: cloud-acceptance-windows-only-verdict-"
                      "${{ github.run_id }}-${{ github.run_attempt }}\n", verify)


if __name__ == "__main__":
    unittest.main()
