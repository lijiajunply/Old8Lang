#!/usr/bin/env python3
"""tools/run_examples.py 与 tools/dev_check.py 分级自检的单元测试。"""
from __future__ import annotations

import contextlib
import io
import stat
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "tools"))
sys.path.insert(0, str(REPO / "tests" / "Tools"))

import dev_check  # noqa: E402
import run_examples  # noqa: E402
import run_tests  # noqa: E402


class RunExamplesTests(unittest.TestCase):
    def test_catalog_covers_all_docs_examples(self):
        self.assertEqual([], run_examples.check_catalog_coverage())

    def test_parse_modes_deduplicates_and_strips_dashes(self):
        self.assertEqual(["f", "vm", "il"], run_examples.parse_modes("-f, vm, il, f"))
        with self.assertRaises(ValueError):
            run_examples.parse_modes("f,unknown")

    def test_run_one_checks_expected_incompat_and_recovery(self):
        fake_dll = Path("/tmp/fake.dll")

        # 命中预期不兼容错误片段 -> EXPECTED_INCOMPAT
        with mock.patch("run_examples.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(
                args=[], returncode=1, stdout="", stderr="Mock.CreateMock 在 IL 模式不支持",
            )
            result = run_examples.run_one(fake_dll, "api-testing.old8", "api-testing-ok", "il", 30)
            self.assertEqual("EXPECTED_INCOMPAT", result.status)

        # 不兼容项突然通过 -> RECOVERED（提示清理标注）
        with mock.patch("run_examples.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(
                args=[], returncode=0, stdout="ok\napi-testing-ok\n", stderr="",
            )
            result = run_examples.run_one(fake_dll, "api-testing.old8", "api-testing-ok", "il", 30)
            self.assertEqual("RECOVERED", result.status)

        # 不兼容项以不同错误失败 -> FAIL
        with mock.patch("run_examples.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(
                args=[], returncode=1, stdout="", stderr="unexpected crash",
            )
            result = run_examples.run_one(fake_dll, "api-testing.old8", "api-testing-ok", "il", 30)
            self.assertEqual("FAIL", result.status)

        # 普通示例缺末尾标记即使退出 0 也判 FAIL
        with mock.patch("run_examples.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(
                args=[], returncode=0, stdout="hello\n", stderr="",
            )
            result = run_examples.run_one(fake_dll, "examples.old8", "examples-index-ok", "f", 30)
            self.assertEqual("FAIL", result.status)


class DevCheckHelperTests(unittest.TestCase):
    def test_parse_projects(self):
        self.assertEqual(["Parser", "Backends"], dev_check.parse_projects(["Parser,Backends", "Parser"]))
        with self.assertRaises(ValueError):
            dev_check.parse_projects(["NotAProject"])

    def test_codegen_check_reports_missing_dll(self):
        with tempfile.TemporaryDirectory() as tmp:
            with mock.patch("dev_check.subprocess.run") as run_mock:
                stderr = io.StringIO()
                with contextlib.redirect_stderr(stderr):
                    rc = dev_check.run_codegen_check("Debug", repo=Path(tmp))
                self.assertNotEqual(0, rc)
                self.assertIn("Old8Lang.CodeGen.dll", stderr.getvalue())
                self.assertIn("Old8Lang.slnx", stderr.getvalue())
                run_mock.assert_not_called()

    def test_codegen_check_invokes_built_dll_with_check_flag(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            dll = repo / "Old8Lang.CodeGen" / "bin" / "Debug" / "net10.0" / "Old8Lang.CodeGen.dll"
            dll.parent.mkdir(parents=True)
            dll.write_bytes(b"")
            with mock.patch("dev_check.subprocess.run") as run_mock:
                run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=0)
                with contextlib.redirect_stdout(io.StringIO()):
                    rc = dev_check.run_codegen_check("Debug", repo=repo)
                self.assertEqual(0, rc)
                command = run_mock.call_args.args[0]
                self.assertEqual(
                    [
                        "dotnet",
                        "Old8Lang.CodeGen/bin/Debug/net10.0/Old8Lang.CodeGen.dll",
                        "--check",
                        "--config",
                        "Old8Lang.CodeGen/visitor-codegen.json",
                    ],
                    command,
                )
            with mock.patch("dev_check.subprocess.run") as run_mock:
                run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=1)
                with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                    rc = dev_check.run_codegen_check("Debug", repo=repo)
                self.assertEqual(1, rc)

    def test_hooks_hint_only_when_not_ci_and_not_configured(self):
        with mock.patch("dev_check.hooks_configured", return_value=False) as configured:
            stderr = io.StringIO()
            with contextlib.redirect_stderr(stderr):
                dev_check.maybe_hint_hooks(environ={})
            self.assertIn("--install-hooks", stderr.getvalue())
            configured.assert_called_once()

            stderr = io.StringIO()
            with contextlib.redirect_stderr(stderr):
                dev_check.maybe_hint_hooks(environ={"CI": "true"})
            self.assertEqual("", stderr.getvalue())

        with mock.patch("dev_check.hooks_configured", return_value=True):
            stderr = io.StringIO()
            with contextlib.redirect_stderr(stderr):
                dev_check.maybe_hint_hooks(environ={})
            self.assertEqual("", stderr.getvalue())

    def test_hooks_configured_reads_git_config(self):
        with mock.patch("dev_check.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=0, stdout=".githooks\n")
            self.assertTrue(dev_check.hooks_configured())
            self.assertEqual(["git", "config", "--get", "core.hooksPath"], run_mock.call_args.args[0])
        with mock.patch("dev_check.subprocess.run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=1, stdout="")
            self.assertFalse(dev_check.hooks_configured())

    def test_install_hooks_sets_hooks_path_and_exec_bits(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            hooks_dir = repo / ".githooks"
            hooks_dir.mkdir()
            hooks = {}
            for name in ("pre-commit", "commit-msg"):
                hook = hooks_dir / name
                hook.write_text("#!/bin/sh\n", encoding="utf-8")
                hook.chmod(0o644)
                hooks[name] = hook
            with mock.patch("dev_check.subprocess.run") as run_mock:
                run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=0)
                with contextlib.redirect_stdout(io.StringIO()):
                    rc = dev_check.install_hooks(repo=repo)
                self.assertEqual(0, rc)
                self.assertEqual(["git", "config", "core.hooksPath", ".githooks"], run_mock.call_args.args[0])
            for hook in hooks.values():
                mode = hook.stat().st_mode
                self.assertTrue(mode & stat.S_IXUSR)
                self.assertTrue(mode & stat.S_IXGRP)
                self.assertTrue(mode & stat.S_IXOTH)


class RunTestsCodeGenTests(unittest.TestCase):
    def test_codegen_check_invokes_built_dll_with_check_flag(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            dll = repo / "Old8Lang.CodeGen" / "bin" / "Release" / "net10.0" / "Old8Lang.CodeGen.dll"
            dll.parent.mkdir(parents=True)
            dll.write_bytes(b"")
            with mock.patch("run_tests.subprocess.run") as run_mock:
                run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=0)
                rc = run_tests.run_codegen_check("Release", repo=repo)
                self.assertEqual(0, rc)
                command = run_mock.call_args.args[0]
                self.assertEqual(
                    [
                        "dotnet",
                        "Old8Lang.CodeGen/bin/Release/net10.0/Old8Lang.CodeGen.dll",
                        "--check",
                        "--config",
                        "Old8Lang.CodeGen/visitor-codegen.json",
                    ],
                    command,
                )

    def test_codegen_check_blocks_on_drift(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            dll = repo / "Old8Lang.CodeGen" / "bin" / "Release" / "net10.0" / "Old8Lang.CodeGen.dll"
            dll.parent.mkdir(parents=True)
            dll.write_bytes(b"")
            with mock.patch("run_tests.subprocess.run") as run_mock:
                run_mock.return_value = subprocess.CompletedProcess(args=[], returncode=1)
                stderr = io.StringIO()
                with contextlib.redirect_stderr(stderr):
                    rc = run_tests.run_codegen_check("Release", repo=repo)
                self.assertEqual(1, rc)
                self.assertIn("漂移", stderr.getvalue())

    def test_codegen_check_reports_missing_dll(self):
        with tempfile.TemporaryDirectory() as tmp:
            with mock.patch("run_tests.subprocess.run") as run_mock:
                stderr = io.StringIO()
                with contextlib.redirect_stderr(stderr):
                    rc = run_tests.run_codegen_check("Release", repo=Path(tmp))
                self.assertEqual(2, rc)
                self.assertIn("Old8Lang.CodeGen.dll", stderr.getvalue())
                self.assertIn("Old8Lang.slnx", stderr.getvalue())
                run_mock.assert_not_called()


if __name__ == "__main__":
    unittest.main()
