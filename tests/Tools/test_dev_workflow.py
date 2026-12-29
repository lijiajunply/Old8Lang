#!/usr/bin/env python3
"""tools/run_examples.py 与 tools/dev_check.py 分级自检的单元测试。"""
from __future__ import annotations

import subprocess
import sys
import unittest
from pathlib import Path
from unittest import mock

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "tools"))
sys.path.insert(0, str(REPO / "tests" / "Tools"))

import dev_check  # noqa: E402
import run_examples  # noqa: E402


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


if __name__ == "__main__":
    unittest.main()
