#!/usr/bin/env python3
"""contract_rules.py 的回归测试：检测范围、绕过方式，以及清单与 Git 历史的约束。"""
from __future__ import annotations

import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import contract_rules as rules  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
DIRECT = "class A {{ void Run() {{ {0} }} }}"
CREATE = DIRECT.format("new LangInterpreter();")
LOOSE = DIRECT.format('ModeExpectation.ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR");')
STRICT = DIRECT.format('ModeExpectation.ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR", expectedLine: 2);')


def git(root: Path, *args: str) -> str:
    env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
    env |= {"GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
    return subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "-C", str(root), *args],
        capture_output=True, text=True, check=True, env=env).stdout.strip()


class MaskTests(unittest.TestCase):
    def test_keeps_length_and_interpolated_code(self):
        source = '''a // LangInterpreter
/* LangInterpreter */ b "LangInterpreter // x" @"C:\\" c '"' d \'\\\'\' e
$"{{LangInterpreter}} {Hole("}")} tail" f
$$"""{LangInterpreter} {{Deep($"{Inner}")}} " """ g'''
        masked = rules.mask_csharp(source)
        self.assertEqual(len(source), len(masked))
        self.assertEqual(source.count("\n"), masked.count("\n"))
        self.assertNotIn("LangInterpreter", masked)
        for kept in ("Hole(", "Deep(", "Inner", " b ", " c ", " d ", " e", " f", " g"):
            self.assertIn(kept, masked)


class ScanTests(unittest.TestCase):
    def test_direct_backend_forms(self):
        for body in (
            "new LangInterpreter();",
            "LangInterpreter i = new();",
            "Activator.CreateInstance(typeof(LangInterpreter));",
            "new Old8Lang.Bytecode.VM.VirtualMachine(file);",
            "new @VirtualMachine(file);",
            "host.CreateInterpreter();",
            "host\n  .CreateVirtualMachine(file);",
            "Old8Lang.Compiler.Compiler.Compile(ast, name, i);",
            "Compiler\n  . /* x */ Compile(ast);",
            "Func<object> f = Compiler.Compile;",
            "MigratedHostInspection.CreateVm(code);",
            'Log($"{new LangInterpreter().Build(code)}");',
        ):
            with self.subTest(body):
                self.assertGreater(rules.direct_backend_sites("Language/A.cs", DIRECT.format(body)), 0)
        for using in (
            "using I = Old8Lang.Interpreter.LangInterpreter;",
            "using VM = Old8Lang.Bytecode.VM.VirtualMachine;",
            "using C = Old8Lang.Compiler.Compiler;",
            "using static Old8Lang.Compiler.Compiler;",
        ):
            with self.subTest(using):
                self.assertGreater(rules.direct_backend_sites("Language/A.cs", using + "\nclass A;"), 0)

    def test_allows_harness_text_and_namespaces(self):
        for text in (
            "using Old8Lang.VirtualMachine;\nusing Old8Lang.Compiler;\nnamespace X.VirtualMachine;\nclass A;",
            DIRECT.format('ConformanceHarness.Verify(c); // new LangInterpreter()'),
            DIRECT.format('Detect("at Old8Lang.Bytecode.VM.VirtualMachine.Execute()");'),
            DIRECT.format('_ = """\n new LangInterpreter()\n """;'),
        ):
            with self.subTest(text):
                self.assertEqual(0, rules.direct_backend_sites("Language/A.cs", text))
        self.assertEqual(0, rules.direct_backend_sites(
            "Language/Migrated/A.cs", DIRECT.format("MigratedHostInspection.CreateVm(code);")))

    def test_error_expectations(self):
        good = (
            'ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR", expectedLine: 2)',
            'ExpectError(ExecutionStage.Execute, "TYPE_ERROR", null, null, 2)',
            "ExpectError(stage: s, expectedLine: Line(1, 2), errorCode: code)",
            'ExpectUnsupported(ExecutionStage.Compile, "Docs/X.md#a", "COMPILER_ERROR", expectedLine: 1)',
        )
        bad = (
            "ExpectError(ExecutionStage.Execute)",
            'ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR")',
            'ExpectError(ExecutionStage.Execute, exceptionTypeName: "Old8Exception", expectedLine: 2)',
            'ExpectError(ExecutionStage.Execute, errorCode: "", expectedLine: 2)',
            'ExpectError(ExecutionStage.Execute, errorCode: "  ", expectedLine: 2)',
            "ExpectError(ExecutionStage.Execute, errorCode: string.Empty, expectedLine: 2)",
            'ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR", expectedLine: null)',
            'ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR", expectedLine: 0)',
            'ExpectError(ExecutionStage.Execute, errorCode: "TYPE_ERROR", expectedLine: default(int?))',
            'ExpectError(ExecutionStage.Execute, "TYPE_ERROR", "expectedLine: 2")',
            'ExpectUnsupported(ExecutionStage.Compile, "Docs/X.md#a", messageContains: ["x"])',
        )
        for call in good:
            with self.subTest(call):
                self.assertEqual(0, rules.loose_error_sites(DIRECT.format(f"ModeExpectation.{call};")))
        for call in bad:
            with self.subTest(call):
                self.assertEqual(1, rules.loose_error_sites(DIRECT.format(f"ModeExpectation.{call};")))
        for body in (
            "var e = new ErrorExpectation { ExpectedStage = s };",
            "ModeExpectation e = new() { OutcomeKind = ExpectedOutcomeKind.Error };",
            "Func<ExecutionStage, ModeExpectation> f = ModeExpectation.ExpectError;",
        ):
            with self.subTest(body):
                self.assertEqual(1, rules.loose_error_sites(DIRECT.format(body)))

    def test_manifest_entries(self):
        def entry(entry_id: str, expectation: dict, **overrides) -> dict:
            return {"id": entry_id, "expectation": expectation, "modeOverrides": overrides}

        full = {"kind": "error", "errorCode": "E", "line": 1}
        document = {"entries": [
            entry("OK", {"kind": "success"}), entry("FULL", full),
            entry("NO-LINE", full | {"line": None}), entry("ZERO", full | {"line": 0}), entry("BOOL", full | {"line": True}),
            entry("NO-CODE", full | {"errorCode": " "}), entry("OVERRIDE", full, Il={"kind": "error", "errorCode": "E"}),
        ]}
        self.assertEqual(["NO-LINE", "ZERO", "BOOL", "NO-CODE", "OVERRIDE"], rules.loose_manifest_entries(document))


class LedgerTests(unittest.TestCase):
    """临时仓库：锚点有 Old、Second 两个直接后端文件，其后合入的 Late 不属于存量。"""

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.temp = Path(temp.name).resolve()
        self.root = self.temp / "repo"
        self.root.mkdir()
        git(self.root, "init", "-q", "-b", "master")
        self.write("Language/Old.cs", CREATE + CREATE)
        self.write("Language/Second.cs", CREATE)
        self.write("Language/Loose.cs", LOOSE)
        self.manifest("LEGACY")
        self.anchor = self.commit("anchor")
        self.write("Language/Late.cs", CREATE)
        self.base = self.commit("base")
        self.write("Language/Late.cs", STRICT)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.commit("introduce ledger")

    def path(self, name: str) -> str:
        return f"{rules.SUITE}/{name}"

    def write(self, name: str, text: str) -> None:
        path = self.root / self.path(name)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def manifest(self, *loose: str) -> None:
        path = self.root / rules.MANIFEST
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps({"entries": [
            {"id": i, "expectation": {"kind": "error", "errorCode": "E"}} for i in loose]}), encoding="utf-8")

    def save(self, text: str | None = None) -> None:
        path = self.root / rules.LEDGER
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(rules.dump_ledger(self.ledger) if text is None else text, encoding="utf-8")

    def commit(self, message: str) -> str:
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "--allow-empty", "-m", message)
        return git(self.root, "rev-parse", "HEAD")

    def check(self, root: Path | None = None) -> list[str]:
        return rules.check(root or self.root, self.base, self.anchor)

    def assert_problem(self, needle: str) -> None:
        problems = self.check()
        self.assertTrue(any(needle in p for p in problems), problems)

    def test_unchanged_state_passes(self):
        self.assertEqual([], self.check())
        self.assertEqual(2, len(self.ledger["directBackends"]))
        self.assertEqual({self.path("Language/Loose.cs"), f"{rules.MANIFEST}#LEGACY"}, self.ledger["looseErrors"].keys())

    def test_new_violations_fail(self):
        for name, text in (
            ("Language/New.cs", CREATE), ("New.cs", CREATE), ("Language/Infrastructure/New.cs", CREATE),
            ("Language/New.cs", LOOSE), ("Language/Second.cs", CREATE + CREATE), ("Language/Loose.cs", LOOSE + LOOSE),
        ):
            with self.subTest(name=name):
                path = self.root / self.path(name)
                original = path.read_text(encoding="utf-8") if path.exists() else None
                self.write(name, text)
                self.assert_problem(f"{self.path(name)}: ")
                path.unlink() if original is None else self.write(name, original)
        self.assertEqual([], self.check())
        self.manifest("LEGACY", "NEW")
        self.assert_problem(f"{rules.MANIFEST}#NEW")

    def test_infrastructure_is_exempt_except_global_alias(self):
        self.write("Infrastructure/Adapter.cs", CREATE + LOOSE)
        self.assertEqual([], self.check())
        self.write("Infrastructure/Aliases.cs", "global using LI = Old8Lang.Interpreter.LangInterpreter;")
        self.assert_problem("global using")

    def test_registering_a_new_file_fails(self):
        self.write("Language/New.cs", CREATE + LOOSE)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.assert_problem(f"{self.path('Language/New.cs')} 登记 1 处，引入时为 0 处")
        # 先提交伪造的清单，再以它为依据，同样失败。
        self.commit("forged")
        self.commit("later")
        self.assert_problem(f"{self.path('Language/New.cs')} 登记 1 处，引入时为 0 处")

    def test_swapping_or_moving_an_entry_fails(self):
        self.write("Language/Old.cs", STRICT)
        self.write("Language/Moved.cs", CREATE + CREATE)
        self.ledger = rules.scan(self.root)[0]
        self.assertEqual(2, len(self.ledger["directBackends"]))
        self.save()
        self.assert_problem(f"{self.path('Language/Moved.cs')} 登记 2 处，引入时为 0 处")

    def test_file_added_after_anchor_is_not_legacy(self):
        self.write("Language/Late.cs", CREATE)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.assert_problem(f"{self.path('Language/Late.cs')} 登记 1 处，引入时为 0 处")

    def test_raising_a_count_fails(self):
        self.write("Language/Second.cs", CREATE + CREATE)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.assert_problem(f"{self.path('Language/Second.cs')} 登记 2 处，引入时为 1 处")

    def test_dropping_an_entry_or_the_ledger_fails(self):
        del self.ledger["directBackends"][self.path("Language/Second.cs")]
        self.save()
        self.assert_problem("存量上限 0")
        for text in ("", "{}", "[]", '{"directBackends": [], "looseErrors": {}}', '{"directBackends": {"a": true}, "looseErrors": {}}',
                     '{"directBackends": {"a": 1, "a": 1}, "looseErrors": {}}'):
            with self.subTest(text):
                self.save(text)
                self.assert_problem("按失败处理")
        (self.root / rules.LEDGER).unlink()
        self.assert_problem("按失败处理")

    def test_cleanup_must_shrink_and_cannot_return(self):
        self.write("Language/Old.cs", CREATE)
        self.write("Language/Second.cs", STRICT)
        self.assert_problem("[DEBT-STALE]")
        self.assertEqual([], rules.shrink(self.root))
        self.assertEqual([], self.check())
        self.commit("cleanup")

        self.write("Language/Second.cs", CREATE)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.assert_problem(f"{self.path('Language/Second.cs')} 登记 1 处，历史提交")

    def test_deleting_the_ledger_in_between_does_not_reset_history(self):
        self.write("Language/Second.cs", STRICT)
        rules.shrink(self.root)
        self.commit("cleanup")
        (self.root / rules.LEDGER).unlink()
        self.commit("drop ledger")
        self.write("Language/Second.cs", CREATE)
        self.ledger = rules.scan(self.root)[0]
        self.save()
        self.commit("restore larger ledger")
        self.assert_problem(f"{self.path('Language/Second.cs')} 登记 1 处，历史提交")

    def test_shrink_never_writes_with_new_violations(self):
        before = (self.root / rules.LEDGER).read_bytes()
        self.write("Language/Second.cs", STRICT)
        self.write("Language/New.cs", CREATE)
        self.assertTrue(rules.shrink(self.root))
        self.assertEqual(before, (self.root / rules.LEDGER).read_bytes())

    def test_unavailable_history_fails(self):
        shallow = self.temp / "shallow"
        git(self.temp, "clone", "-q", "--depth", "1", self.root.as_uri(), str(shallow))
        self.assertTrue(any("浅克隆" in p for p in self.check(shallow)))
        self.assertTrue(rules.check(self.root, "0" * 40, self.anchor))
        self.assertTrue(rules.check(self.root, self.base, "0" * 40))


class RepositoryTests(unittest.TestCase):
    def test_introduction_covers_exactly_the_25_legacy_files(self):
        """清单的上限来自 Git：P1 锚点中恰有 25 个文件直接创建后端。"""
        git_ = rules.coverage_history._git
        anchor = rules.coverage_history.ANCHOR
        names = git_(REPO, "ls-tree", "-r", "-z", "--name-only", anchor, "--", rules.SUITE).decode().split("\0")
        found = {
            name for name in names if name.endswith(".cs") and "/Infrastructure/" not in name
            and rules.direct_backend_sites(
                name.removeprefix(rules.SUITE + "/"), git_(REPO, "cat-file", "blob", f"{anchor}:{name}").decode())}
        self.assertEqual(25, len(found))
        ledger = rules.parse_ledger((REPO / rules.LEDGER).read_text(encoding="utf-8"))
        self.assertLessEqual(ledger["directBackends"].keys(), found)

    def test_layout_gate_runs_the_rules(self):
        """布局门禁是 dev_check、提交钩子和 CI 的共同入口，必须接入本规则。"""
        source = (REPO / "tests" / "Tools" / "check_layout.py").read_text(encoding="utf-8")
        self.assertIn("problems.extend(contract_rules.check(REPO))", source)


if __name__ == "__main__":
    unittest.main()
