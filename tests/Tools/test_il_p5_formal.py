#!/usr/bin/env python3
"""正式配置、实际工具链、固定预期清单与一次性性能阶段的合成反例。

SDK、配置和命令全部虚构（版本号 98/99 不存在），不构成任何授权，也不代表任何验收结果。
"""
from __future__ import annotations

import argparse
import contextlib
import copy
import io
import json
import os
import sys
import unittest
from pathlib import Path
from unittest import mock

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_config as formal  # noqa: E402
import il_p5_perf as perf  # noqa: E402
import il_p5_receipt as receipt  # noqa: E402
import test_il_p5_evidence as evidence  # noqa: E402
import test_il_p5_tools as base  # noqa: E402
from il_p5_common import INVALID, PASS, PENDING, EvidenceError  # noqa: E402


class ConfigTests(evidence.FormalCase):
    def write(self, change) -> Path:
        data = copy.deepcopy(self.config_data())
        change(data)
        path = self.top / "changed.json"
        common.write_json(path, data)
        return path

    def test_undecided_configuration_blocks_before_any_intent(self):
        for config in (None, formal.TEMPLATE, self.top / "missing.json", self.write(lambda d: d.update(status="UNDECIDED"))):
            with self.subTest(str(config)), self.assertRaises(EvidenceError):
                self.execute("build", formal_config=config)
        self.assertEqual([], self.calls)
        self.assertFalse(self.out.exists())

    def test_template_contains_no_choice(self):
        def leaves(value):
            return [leaf for item in value.values() for leaf in leaves(item)] if isinstance(value, dict) else [value]
        data = common.load_json(formal.TEMPLATE)
        self.assertEqual("UNDECIDED", data.pop("status"))
        data.pop("schema")
        self.assertEqual({None}, set(leaves(data)))

    def test_every_field_is_mandatory_and_exact(self):
        formal.load(self.config)
        for label, change in (
                ("决定人", lambda d: d["decision"].update(by="")), ("依据", lambda d: d["decision"].update(reference=None)),
                ("版本", lambda d: d["sdk"].update(version="99")), ("SDK 摘要", lambda d: d["sdk"].update(sha256=None)),
                ("P0 提交", lambda d: d["p0"].update(commit=self.sha)), ("P0 策略", lambda d: d["p0"].update(strategy="patched")),
                ("工具", lambda d: d["tools"].pop("python3")), ("相对路径", lambda d: d["tools"]["dotnet"].update(path="dotnet")),
                ("包目录缺斜杠", lambda d: d["nuget"].update(packageRoot=self.packages.rstrip("/"))),
                ("变量缺斜杠", lambda d: d["environment"].update(NUGET_PACKAGES=self.packages.rstrip("/"))),
                ("变量指向别处", lambda d: d["environment"].update(NUGET_PACKAGES="/other/")),
                ("未允许的变量", lambda d: d["environment"].update(DOTNET_TieredPGO="0")), ("缺 PATH", lambda d: d["environment"].pop("PATH")),
                ("相对 PATH", lambda d: d["environment"].update(PATH=".:/bin")), ("多余字段", lambda d: d.update(note="x")),
                ("锁", lambda d: d.update(lock=None)), ("NuGet 摘要", lambda d: d["nuget"]["configFile"].update(sha256="0" * 64))):
            with self.subTest(label), self.assertRaises(EvidenceError):
                formal.load(self.write(change))

    def test_network_sources_are_refused(self):
        for text in ('<clear/><add key="n" value="https://api.nuget.org/v3/index.json"/>', f'<add key="l" value="{self.packages}"/>', "<clear/>"):
            self.nuget.write_text(f"<configuration><packageSources>{text}</packageSources></configuration>")
            with self.subTest(text), self.assertRaisesRegex(EvidenceError, "本机目录"):
                formal.load(self.write(lambda d: None))

    def test_known_unbuildable_p0_is_blocked_not_waived(self):
        with self.assertRaisesRegex(EvidenceError, "BLOCKED_P0.*CA1708"):
            formal.load(self.write(lambda d: d["sdk"].update(version="10.0.100")))

    def test_configuration_is_bound_to_one_run(self):
        config, candidate = formal.load(self.config), {"sha": self.sha, "tree": self.tree}
        config.bind(candidate, evidence.RUN, self.out, self.lock)
        for arguments in (({"sha": self.tree, "tree": self.tree}, evidence.RUN, self.out), (candidate, "other", self.out),
                          (candidate, evidence.RUN, self.top / "second"), (candidate, evidence.RUN, self.out, self.top / "other.lock")):
            with self.subTest(str(arguments[1:])), self.assertRaises(EvidenceError):
                config.bind(*arguments)

    def test_undecorated_nuget_variable_is_refused_everywhere(self):
        with self.assertRaisesRegex(EvidenceError, "斜杠"):
            common.child_environment({"NUGET_PACKAGES": "/packages"})
        self.assertEqual("/packages/", common.child_environment({"NUGET_PACKAGES": "/packages/"})[0]["NUGET_PACKAGES"])


class ToolchainTests(evidence.FormalCase):
    def pin(self, directory: Path, version: str) -> None:
        directory.mkdir(parents=True, exist_ok=True)
        (directory / "global.json").write_text(json.dumps({"sdk": {"version": version}}))

    def test_version_comes_from_the_build_directory_not_the_caller(self):
        caller = self.top / "caller"
        self.pin(caller, self.OTHER_SDK)
        config, previous = formal.load(self.config), Path.cwd()
        os.chdir(caller)
        try:
            self.assertEqual(self.SDK, formal.require_toolchain(config, self.root)["sdkVersion"])
            self.assertEqual(self.OTHER_SDK, formal.observe(config, caller)["sdkVersion"])
        finally:
            os.chdir(previous)

    def test_a_different_sdk_blocks_the_build(self):
        self.pin(self.top, self.OTHER_SDK)
        with self.assertRaisesRegex(EvidenceError, "BLOCKED_TOOLCHAIN"):
            self.execute("build")
        self.assertEqual([], self.calls)
        self.assertFalse(self.out.exists())

    def test_same_version_from_an_unlisted_global_json_is_refused(self):
        self.pin(self.top, self.SDK)
        with self.assertRaisesRegex(EvidenceError, "globalJson"):
            self.execute("build")

    def test_tool_identity_is_observed_on_path(self):
        other = self.top / "other-tools"
        other.mkdir()
        (other / "dotnet").write_text("替代品")
        (other / "dotnet").chmod(0o755)
        data = self.config_data()
        data["environment"]["PATH"] = f"{other}:{self.tools}"
        common.write_json(self.config, data)
        with self.assertRaisesRegex(EvidenceError, "tools"):
            self.execute("build")
        common.write_json(self.config, self.config_data())
        (self.tools / "sdk" / self.SDK / "MSBuild.dll").write_text("被替换")
        with self.assertRaisesRegex(EvidenceError, "sdkSha256"):
            self.execute("build")
        self.assertEqual([], self.calls)

    def test_caller_environment_never_reaches_the_command(self):
        seen = []

        def call(command, cwd, env, stdin, stdout, stderr):
            seen.append(env)
            return self.fake_call(command, cwd, env, stdin, stdout, stderr)
        with mock.patch.object(common.subprocess, "call", call), \
                mock.patch.dict(os.environ, {"NUGET_PACKAGES": "/elsewhere", "DOTNET_ROLL_FORWARD": "Major"}):
            self.assertEqual(0, self.execute("build"))
        self.assertEqual(str(self.tools), seen[0]["PATH"])
        self.assertEqual(str(self.nuget), seen[0]["RestoreConfigFile"])
        self.assertFalse({"NUGET_PACKAGES", "DOTNET_ROLL_FORWARD"} & seen[0].keys())
        self.assertEqual(str(self.tools / "dotnet"), self.calls[0][0])

    def test_actual_package_root_must_end_with_a_slash(self):
        self.restored_root = self.packages.rstrip("/")
        self.assertEqual(2, self.execute("build"))
        with self.assertRaises(EvidenceError):
            self.execute("performance-strict")
        self.assertEqual(1, len(self.calls))

    def test_toolchain_change_after_the_build_is_refused(self):
        self.execute("build")
        self.pin(self.root.parent, self.OTHER_SDK)
        with self.assertRaisesRegex(EvidenceError, "BLOCKED_TOOLCHAIN"):
            self.execute("performance-strict")

    def test_records_cannot_be_moved_to_another_configuration(self):
        self.execute("build")
        data = self.config_data()
        data["decision"]["reference"] = "另一份决定"
        common.write_json(self.config, data)
        self.assertTrue(any("正式配置" in problem for problem in self.verifier().problems))
        with self.assertRaises(EvidenceError):
            self.execute("build")
        self.config = None
        self.assertTrue(any("NEEDS_DECISION" in problem for problem in self.verifier().problems))


class ExpectedLedgerTests(evidence.FormalCase):
    def test_ledger_is_pinned_by_digest_artifact_and_base(self):
        self.assertEqual([], common.expected_problems(self.expected))
        original = common.load_json(self.expected)
        for change in ({"testMethods": {"Parser": {}}}, {"ilCaseIds": ["y"]}, {"artifactSha256": "1"}, {"gitHead": self.sha}):
            with self.subTest(change):
                common.write_json(self.expected, original | change)
                self.assertTrue(common.expected_problems(self.expected))
                with self.assertRaises(EvidenceError):
                    common.load_expected(self.expected)
                # 即使摘要常量也被换掉，artifact 与基线仍须一致。
                if change.keys() & {"artifactSha256", "gitHead"}:
                    with mock.patch.object(common, "EXPECTED_SHA256", common.sha256_file(self.expected)):
                        self.assertTrue(common.expected_problems(self.expected))

    def test_shrunken_ledger_invalidates_recorded_results(self):
        self.execute("build")
        self.execute("performance-strict")
        self.assertEqual([], self.verifier().problems)
        common.write_json(self.expected, common.load_json(self.expected) | {"testMethods": {"Backends": {}}})
        verifier = self.verifier()
        with self.assertRaisesRegex(EvidenceError, "预期清单"):
            verifier.frozen("performance-strict")
        self.assertFalse(verifier.verify()["provenance"]["expectedManifestTrusted"])


class PerformancePhaseTests(evidence.FormalCase):
    """P0 由临时仓库自己的提交代替；测量输出为合成表格。"""

    def setUp(self):
        super().setUp()
        for target, name, value in ((build, "P0_COMMIT", self.sha), (perf, "P0_COMMIT", self.sha), (perf, "COLD_SOURCE", "run.sh")):
            patcher = mock.patch.object(target, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        common.write_json(self.config, self.config_data())
        self.p0, self.slow = self.top / "p0", False
        self.execute("build")

    def snapshot(self, root: Path) -> dict:
        return evidence.binaries("p0") if Path(root).name == "p0" else self.files

    def fake_call(self, command, cwd, env, stdin, stdout, stderr) -> int:
        if "--il-steady" in command:
            self.calls.append(command)
            only = command[-1] if command[-1] in perf.PAIRED else None
            stdout.write(base.table({"ArithmeticLoop_50k": {"typed": 9.0}} if self.slow else None, only).encode())
            return 0
        if "--no-cache" in command:
            self.calls.append(command)
            stdout.write(b"1\nB4_OK\nIL Compile Time : 500.0ms\n")
            return 0
        return super().fake_call(command, cwd, env, stdin, stdout, stderr)

    def measure(self, **changes) -> int:
        if not self.p0.exists():
            build.export_source(self.root, self.sha, self.p0)
        values = {"acceptance_out": self.out, "candidate_root": self.root, "p0_root": self.p0, "candidate_sha": self.sha,
                  "candidate_tree": self.tree, "run_id": evidence.RUN, "lock": self.lock, "execute": True, "formal_config": self.config}
        with contextlib.redirect_stdout(io.StringIO()):
            return perf.run(argparse.Namespace(**values | changes))

    def gates(self) -> set[str]:
        measured = self.verifier().measured()
        return set(measured["gates"].values())

    def test_one_complete_phase_is_judged_and_never_repeated(self):
        self.assertEqual({PENDING}, self.gates())
        self.assertEqual(0, self.measure())
        self.assertEqual({PASS}, self.gates(), self.verifier().measured()["problems"])
        calls = len(self.calls)
        with self.assertRaisesRegex(EvidenceError, "不能重测"):
            self.measure()
        self.assertEqual(calls, len(self.calls))

    def test_a_bad_result_cannot_be_replaced_by_a_better_one(self):
        self.slow = True
        self.assertEqual(1, self.measure())
        original = {path.name: path.read_bytes() for path in (self.out / perf.DIRECTORY).iterdir()}
        self.slow = False
        self.p0 = self.top / "second" / "p0"
        with self.assertRaisesRegex(EvidenceError, "不能重测"):
            self.measure()
        with self.assertRaisesRegex(EvidenceError, "换目录"):
            self.measure(acceptance_out=self.top / "second-evidence")
        self.assertEqual(original, {path.name: path.read_bytes() for path in (self.out / perf.DIRECTORY).iterdir()})
        self.assertEqual("FAIL", self.verifier().measured()["gates"]["A1"])

    def test_failed_phase_is_recorded_and_visible_without_arguments(self):
        self.log = "a.cs(1,1): warning CA1708: x\n" + evidence.BUILD_LOG
        self.assertEqual(2, self.measure())
        self.assertEqual("BLOCKED", receipt.load(self.out, perf.PHASE)["outcome"])
        self.assertEqual({INVALID}, self.gates())
        self.log = evidence.BUILD_LOG
        with self.assertRaisesRegex(EvidenceError, "不能重测"):
            self.measure()

    def test_interrupted_phase_stays_unknown(self):
        with mock.patch.object(receipt, "freeze", side_effect=EvidenceError("中断")), self.assertRaises(EvidenceError):
            self.measure()
        with self.assertRaisesRegex(EvidenceError, "UNKNOWN"):
            self.measure()
        self.assertEqual({INVALID}, self.gates())

    def test_foreign_or_edited_measurements_are_invalid(self):
        self.measure()
        extra = self.out / perf.DIRECTORY / "better.log"
        extra.write_text("x")
        self.assertEqual({INVALID}, self.gates())
        extra.unlink()
        self.assertEqual({PASS}, self.gates())
        verifier = self.verifier()
        verifier.args.perf_out = self.top / "elsewhere"
        self.assertEqual({INVALID}, set(verifier.measured()["gates"].values()))

    def test_directory_without_an_intent_is_invalid(self):
        (self.out / perf.DIRECTORY).mkdir()
        self.assertEqual({INVALID}, self.gates())
        with self.assertRaisesRegex(EvidenceError, "已存在"):
            self.measure()

    def test_p0_with_another_sdk_is_refused_before_the_intent(self):
        self.p0 = self.top / "elsewhere" / "p0"
        self.p0.parent.mkdir()
        (self.p0.parent / "global.json").write_text(json.dumps({"sdk": {"version": self.OTHER_SDK}}))
        with self.assertRaisesRegex(EvidenceError, "BLOCKED_TOOLCHAIN"):
            self.measure()
        self.assertEqual("NEW", receipt.state(self.out, perf.PHASE))
        self.assertEqual(1, len(self.calls))

    def test_p0_with_another_package_cache_is_blocked(self):
        self.restored_root = "/other/packages/"
        self.assertEqual(2, self.measure())
        self.assertEqual({INVALID}, self.gates())
        self.assertEqual(2, len(self.calls))

    def test_recorded_p0_environment_is_compared_with_the_candidate(self):
        self.measure()
        verifier = self.verifier()
        candidate, run = verifier.candidate, evidence.RUN
        manifest = common.load_json(self.out / perf.DIRECTORY / "manifest.json")
        for label, change in (
                ("PATH", lambda m: m["builds"][0]["effectiveEnvironment"].update(pathSha256="0" * 64)),
                ("NuGet 变量", lambda m: m["steps"][0]["effectiveEnvironment"]["set"].update(NUGET_PACKAGES="/other/")),
                ("工具", lambda m: m["builds"][0]["executed"].__setitem__(0, "dotnet")),
                ("P0 SDK", lambda m: m["toolchains"]["before"]["p0"].update(sdkVersion=self.OTHER_SDK)),
                ("P0 目录", lambda m: m["builds"][0].update(cwd="/elsewhere")),
                ("缓存", lambda m: m["p0Restore"].update(packageRoots=["/other/"]))):
            changed = copy.deepcopy(manifest)
            change(changed)
            load = common.load_json
            with self.subTest(label), mock.patch.object(
                    common, "load_json", lambda path, value=changed: value if path.name == "manifest.json" else load(path)):
                self.assertTrue(perf.formal_problems(self.out, verifier.config, candidate, run, verifier.build))


if __name__ == "__main__":
    unittest.main()
