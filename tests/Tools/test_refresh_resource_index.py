#!/usr/bin/env python3
"""refresh_resource_index.py 的状态保留与幂等回归测试。"""
from __future__ import annotations

import contextlib
import importlib.util
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "refresh_resource_index.py"


def load_module():
    spec = importlib.util.spec_from_file_location("refresh_resource_index_under_test", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class RefreshResourceIndexTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.module = load_module()
        self.testfiles = self.root / "tests" / "TestFiles"
        self.testfiles.mkdir(parents=True)
        self.module.REPO = self.root
        self.module.TESTFILES = self.testfiles
        self.module.INDEX = self.testfiles / "resource-index.json"

    def tearDown(self):
        self._tmp.cleanup()

    def write(self, relative: str, text: str) -> Path:
        path = self.testfiles / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")
        return path

    def run_tool(self, *args: str) -> int:
        argv = sys.argv
        sys.argv = [str(SCRIPT), *args]
        try:
            with contextlib.redirect_stdout(io.StringIO()):
                return self.module.main()
        finally:
            sys.argv = argv

    def index(self) -> dict:
        return json.loads(self.module.INDEX.read_text(encoding="utf-8"))

    def entries(self) -> dict:
        return {entry["targetPath"]: entry for entry in self.index()["entries"]}

    def seed_previous_index(self) -> None:
        self.write("Backends/Compiler/keep_new.old8", "PrintLine(1)\n")
        self.write("Backends/Compiler/keep_migrated.old8", "PrintLine(2)\n")
        self.assertEqual(self.run_tool(), 0)
        index = self.index()
        for entry in index["entries"]:
            if entry["targetPath"].endswith("keep_migrated.old8"):
                entry["reviewState"] = "Migrated"
                entry["oldPath"] = "tests/TestFiles/SyntaxTests/Old.old8"
        index["summary"]["migrated"] = 1
        index["summary"]["new"] = 1
        self.module.INDEX.write_text(json.dumps(index, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")

    def test_refresh_preserves_review_state_and_updates_changed_content(self):
        self.seed_previous_index()
        self.write("Backends/Compiler/keep_new.old8", "PrintLine(9)\nerror\n")
        self.write("Backends/Compiler/added.old8", "PrintLine(3)\n")

        self.assertEqual(self.run_tool(), 0)

        entries = self.entries()
        keep_new = entries["tests/TestFiles/Backends/Compiler/keep_new.old8"]
        self.assertEqual(keep_new["reviewState"], "New")
        self.assertIsNone(keep_new["oldPath"])
        self.assertTrue(keep_new["expectsError"])
        self.assertEqual(keep_new["lastLine"], "error")
        self.assertEqual(keep_new["bytes"], len("PrintLine(9)\nerror\n".encode()))
        self.assertNotEqual(keep_new["sha256"], "")

        keep_migrated = entries["tests/TestFiles/Backends/Compiler/keep_migrated.old8"]
        self.assertEqual(keep_migrated["reviewState"], "Migrated")
        self.assertEqual(keep_migrated["oldPath"], "tests/TestFiles/SyntaxTests/Old.old8")

        added = entries["tests/TestFiles/Backends/Compiler/added.old8"]
        self.assertEqual(added["reviewState"], "New")
        self.assertIsNone(added["oldPath"])

    def test_second_refresh_is_idempotent(self):
        self.seed_previous_index()
        self.write("Backends/Compiler/added.old8", "PrintLine(3)\n")
        self.assertEqual(self.run_tool(), 0)
        first = self.module.INDEX.read_text(encoding="utf-8")
        self.assertEqual(self.run_tool(), 0)
        second = self.module.INDEX.read_text(encoding="utf-8")
        self.assertEqual(first, second)
        self.assertEqual(self.entries()["tests/TestFiles/Backends/Compiler/keep_new.old8"]["reviewState"], "New")
        self.assertEqual(self.entries()["tests/TestFiles/Backends/Compiler/keep_migrated.old8"]["reviewState"], "Migrated")

    def test_removed_resource_is_dropped_and_recorded(self):
        self.seed_previous_index()
        (self.testfiles / "Backends/Compiler/keep_new.old8").unlink()

        self.assertEqual(self.run_tool(), 0)

        entries = self.entries()
        self.assertNotIn("tests/TestFiles/Backends/Compiler/keep_new.old8", entries)
        self.assertIn("tests/TestFiles/Backends/Compiler/keep_migrated.old8", entries)
        self.assertEqual(self.index()["summary"]["removedTargets"], ["tests/TestFiles/Backends/Compiler/keep_new.old8"])

        self.assertEqual(self.run_tool(), 0)
        stable = self.module.INDEX.read_text(encoding="utf-8")
        self.assertEqual(self.index()["summary"]["removedTargets"], [])
        self.assertEqual(self.run_tool(), 0)
        self.assertEqual(self.module.INDEX.read_text(encoding="utf-8"), stable)

    def test_generated_package_dlls_are_ignored_before_and_after_generation(self):
        self.seed_previous_index()
        dll = self.write(
            "Integration/Projects/PackageIntegrationTest/packages/OldLib/dll/Old8LangLib.dll",
            "generated",
        )
        self.assertEqual(self.run_tool(), 0)
        self.assertNotIn(
            "tests/TestFiles/Integration/Projects/PackageIntegrationTest/packages/OldLib/dll/Old8LangLib.dll",
            self.entries(),
        )
        self.assertEqual(self.run_tool("--check"), 0)
        dll.write_text("rebuilt with different bytes", encoding="utf-8")
        self.assertEqual(self.run_tool("--check"), 0)
        dll.unlink()
        self.assertEqual(self.run_tool("--check"), 0)

    def test_check_validates_registered_content(self):
        self.seed_previous_index()
        self.assertEqual(self.run_tool("--check"), 0)
        self.write("Backends/Compiler/keep_new.old8", "PrintLine(99)\n")
        self.assertEqual(self.run_tool("--check"), 2)


if __name__ == "__main__":
    unittest.main()
