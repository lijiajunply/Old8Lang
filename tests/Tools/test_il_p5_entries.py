#!/usr/bin/env python3
"""IL 入口清单与 A8 不可比较项的合成反例。源码片段与运行数据均为虚构，不代表任何验收结果。"""
from __future__ import annotations

import copy
import sys
import unittest
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import il_p5_a8_audit as a8  # noqa: E402
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_entries as entries  # noqa: E402
import test_il_p5_tools as base  # noqa: E402
from il_p5_common import EvidenceError  # noqa: E402

SUITE = entries.SUITE
DIRECT = f"{SUITE}/DirectTests.cs"
CLI = f"{SUITE}/CliTests.cs"
SOURCES = {
    DIRECT: '''namespace N;

public class DirectTests
{
    #region 直接入口
    [Fact]
    public void Direct() => Run("x");

    private static (int Code, string Text) Run(string code)
    {
        Compiler.Compile(Parse(code), "x", null)();
        return (0, $"{{{code}}}");
    }
    #endregion

    [Theory]
    [InlineData("a")]
    public void Audited(string code)
    {
        MigratedConformanceBridge.Il(code);
    }

    [Fact]
    public void Mixed()
    {
        foreach (var mode in new[] { ExecutionMode.Vm, ExecutionMode.Il }) MigratedConformanceBridge.Run(mode, "");
    }

    [Fact]
    public void Plain() => Assert.Equal("Compiler.Compile(", "x"); // Compiler.Compile(
}
''',
    CLI: '''namespace N;

public class CliTests
{
    public static IReadOnlyList<CliContract> Cases { get; } =
    [
        new("API-CLI-001-C1", new CliStep(0, "-il", "a.old8") { ExactStdout = "1" }),
        new("API-CLI-001-C2", new CliStep(0, "sign", "a.o8pkg", "-c", "dev.pfx") { ExactStdout = "1" })
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Cli(string caseId, CliContract contract)
    {
        await contract.VerifyAsync();
    }
}
''',
}
COUNTS = {"N.DirectTests.Direct": 1, "N.DirectTests.Audited": 2, "N.DirectTests.Mixed": 1, "N.DirectTests.Plain": 1, "N.CliTests.Cli": 2}
EXPECTED = {"gitHead": "b", "artifactSha256": "c", "testMethods": {"Conformance": COUNTS}}


def scan(**changes: str) -> entries.Scan:
    return entries.Scan(SOURCES | {{"direct": DIRECT, "cli": CLI}.get(key, f"{SUITE}/{key}.cs"): text for key, text in changes.items()})


def run_data() -> dict:
    """一次虚构运行：审计记录、命令行证据和用例清单。"""
    plan = {"API-CLI-001-C1": ["step1.exit_code"], "API-CLI-001-C2": ["step1.exit_code"]}
    return {
        "counts": dict(COUNTS),
        "records": [{"testMethod": "N.DirectTests.Audited"}, {"testMethod": "N.DirectTests.Audited"}, {"testMethod": "N.DirectTests.Mixed"}],
        "evidence": [{"mode": "Cli", "caseId": case, "assertions": [{"assertionId": i} for i in ids]} for case, ids in plan.items()],
        "inventory": {"cases": [{"caseId": case, "modes": ["Cli"], "assertionIdsByMode": {"Cli": ids}} for case, ids in plan.items()]}}


def reconcile(current: entries.Scan | None = None, manifest: dict | None = None, **changes) -> dict:
    source = current or scan()
    data = run_data() | changes
    return entries.reconcile(entries.generate(source, EXPECTED), manifest or entries.generate(scan(), EXPECTED), set(source.tests()),
                             data["counts"], data["records"], data["evidence"], data["inventory"])


class EntryManifestTests(unittest.TestCase):
    def rejects(self, result: dict, fragment: str) -> None:
        self.assertTrue(any(fragment in problem for problem in result["rejected"]), (fragment, result["rejected"]))

    def test_scan_finds_real_entries_and_ignores_text(self):
        manifest = entries.generate(scan(), EXPECTED)
        self.assertEqual({"N.DirectTests.Direct": {"kinds": ["direct_compile"], "rows": 1},
                          "N.CliTests.Cli": {"kinds": ["cli_contract"], "rows": 2}}, manifest["directTests"])
        self.assertEqual({f"{DIRECT}#DirectTests.Run": {"direct_compile": 1}, f"{CLI}#CliTests.Cli": {"cli_contract": 1}}, manifest["sites"])
        self.assertEqual({"N.DirectTests.Audited": 2}, manifest["auditedTests"])
        self.assertEqual(["N.DirectTests.Audited", "N.DirectTests.Mixed"], manifest["boundaryTests"])
        self.assertEqual({"API-CLI-001-C1": True, "API-CLI-001-C2": False},
                         {case: entry["il"] for case, entry in manifest["cli"]["cases"].items()})

    def test_only_certain_audited_receivers_hide_a_same_named_member(self):
        """同一方法里既有审计边界的 Run，也可能真正调用本类的 Run；后者绝不能漏记。"""
        audited = "MigratedConformanceBridge.Run(mode, \"\")"

        def direct(body: str, prefix: str = "", extra: str = "") -> bool:
            source = prefix + SOURCES[DIRECT].replace(f"{audited};", f"{{\n{body}\n}}").replace("    #region 直接入口", f"    {extra}")
            source = source.replace("    #endregion\n", "")
            return "N.DirectTests.Mixed" in entries.generate(scan(direct=source), EXPECTED)["directTests"]
        for body in (f"{audited};", "MigratedConformanceBridge . Run<int>(mode, \"\");", f"var x = ok ? {audited} : null;",
                     f"{audited}; Log(\"Run(\"); // Run(mode)", f"{audited}; /* this.Run(mode) */"):
            with self.subTest(hidden=body):
                self.assertFalse(direct(body))
        for body in (f"{audited}; Run(\"x\");", f"{audited}; this.Run(\"x\");", f"{audited}; DirectTests.Run(\"x\");",
                     f"Run(\"x\"); {audited};", "MigratedConformanceBridge.Run(mode, Run(\"x\").Text);", f"{audited}.Run(\"x\");",
                     f"{audited}; Func<string, object> f = Run;", f"{audited}; Log($\"{{Run(\"x\")}}\");",
                     # 接收者不确定时保守登记。
                     "Infrastructure.MigratedConformanceBridge.Run(mode, \"\");", "global::MigratedConformanceBridge.Run(mode, \"\");",
                     "this.MigratedConformanceBridge.Run(mode, \"\");", "@MigratedConformanceBridge.Run(mode, \"\");",
                     "UnknownBridge.Run(mode, \"\");", "ConformanceRunner.Default.Run(mode);", "GetBridge().Run(mode, \"\");",
                     f"var MigratedConformanceBridge = this; {audited};", f"Use(MigratedConformanceBridge => {audited});",
                     f"var (MigratedConformanceBridge, other) = Pair(); {audited};",
                     f"if (this is {{ Self: var MigratedConformanceBridge }}) {audited};"):
            with self.subTest(kept=body):
                self.assertTrue(direct(body))
        self.assertTrue(direct(f"{audited};", prefix="using MigratedConformanceBridge = N.DirectTests;\n"))
        self.assertTrue(direct(f"{audited};", extra="private DirectTests MigratedConformanceBridge { get; }"))

    def test_method_groups_are_entries(self):
        for body in ("Func<object, string, object, Action> f = Compiler.Compile;", "var all = items.Select(Compiler.Compile);",
                     "Use(Old8Lang.Compiler.Compiler.Compile);", "Use(Compiler . @Compile);"):
            with self.subTest(body):
                added = f"namespace N;\npublic class NewTests\n{{\n    [Fact]\n    public void Added() {{ {body} }}\n}}\n"
                current = entries.generate(scan(New=added), EXPECTED)
                self.assertEqual(["direct_compile"], current["directTests"]["N.NewTests.Added"]["kinds"])
                self.rejects(reconcile(scan(New=added)), "未登记的 IL 入口")

    def test_pattern_variables_shadow_the_audited_type(self):
        """任何模式匹配都可能声明同名变量；此时 Bridge.Run 可能就是本类的 Run，必须登记。"""
        audited, name = "MigratedConformanceBridge.Run(mode, \"\")", "MigratedConformanceBridge"
        for body in (f"if (this is DirectTests {name} && ok) {audited};", f"if (this is {{ Self: DirectTests {name} }}) {audited};",
                     f"switch (x) {{ case DirectTests {name}: {audited}; break; }}",
                     f"switch (x) {{ case DirectTests {name} when ok: {audited}; break; }}",
                     f"_ = x switch {{ DirectTests {name} => {audited}, _ => null }};", f"if (x is [DirectTests {name}, ..]) {audited};",
                     f"foreach (DirectTests {name} in all) {audited};", f"if (Get(out DirectTests {name})) {audited};",
                     f"void Local(DirectTests {name}) {{ {audited}; }}", f"var q = from DirectTests {name} in all select {audited};"):
            with self.subTest(body):
                source = SOURCES[DIRECT].replace(f"{audited};", f"{{\n{body}\n}}")
                self.assertIn("N.DirectTests.Mixed", entries.generate(scan(direct=source), EXPECTED)["directTests"])

    def test_plain_type_uses_do_not_shadow(self):
        for body in ("ConformanceRunner runner = null;", "ConformanceRunner? runner = null;", "var runner = new ConformanceRunner();",
                     "Use(typeof(MigratedConformanceBridge));"):
            with self.subTest(body):
                source = SOURCES[DIRECT].replace("MigratedConformanceBridge.Run(mode, \"\");",
                                                 f"{{\n{body}\nMigratedConformanceBridge.Run(mode, \"\");\n}}")
                self.assertNotIn("N.DirectTests.Mixed", entries.generate(scan(direct=source), EXPECTED)["directTests"])

    def test_audited_call_still_counts_as_boundary(self):
        manifest = entries.generate(scan(), EXPECTED)
        self.assertNotIn("N.DirectTests.Mixed", manifest["directTests"])
        self.assertIn("N.DirectTests.Mixed", manifest["boundaryTests"])

    def test_uncompared_entries_are_pending_and_never_silent(self):
        result = reconcile()
        self.assertEqual([], result["rejected"])
        self.assertEqual({"direct_entry": ["N.CliTests.Cli|cli_contract|2", "N.DirectTests.Direct|direct_compile|1"],
                          "cli_contract": ["API-CLI-001-C1"]}, result["pending"])

    def test_every_new_way_to_reach_the_compiler_is_rejected(self):
        for body in ("Compiler.Compile(ast, \"y\", null)();", "PersistedIlCompiler.CompileToDll(code, null, null);",
                     "RoslynIlCompiler.CompileInMemory(ast)();", "Process.Start(\"dotnet\");", "ProcessRunner.RunAsync(\"dotnet\");",
                     "Assembly.LoadFrom(path);", "typeof(Old8Lang.Compiler.Compiler).GetMethods();", "contract.VerifyAsync();"):
            with self.subTest(body):
                added = f"namespace N;\npublic class NewTests\n{{\n    [Fact]\n    public void Added() {{ {body} }}\n}}\n"
                self.rejects(reconcile(scan(New=added)), "未登记的 IL 入口")
        alias = "using Hidden = Old8Lang.Compiler.Compiler;\n" + SOURCES[DIRECT]
        self.rejects(reconcile(scan(direct=alias)), "未登记的 IL 入口")
        twice = SOURCES[DIRECT].replace("return (0,", "Compiler.Compile(null, \"z\", null); return (0,")
        self.rejects(reconcile(scan(direct=twice)), "入口数量或类别变化")

    def test_removed_or_unreachable_entries_are_rejected(self):
        self.rejects(reconcile(scan(direct=SOURCES[DIRECT].replace("Compiler.Compile(Parse(code), \"x\", null)();", ""))), "清单中的入口已不存在")
        orphan = "namespace N;\ninternal static class Orphan { internal static void Go() => Compiler.Compile(null, null, null); }\n"
        self.rejects(reconcile(scan(Orphan=orphan)), "无法对应到任何测试方法")

    def test_manifest_cannot_be_weakened(self):
        for change in (lambda m: m["directTests"].clear(), lambda m: m["sites"].popitem(), lambda m: m["auditedTests"].clear(),
                       lambda m: m["cli"]["cases"]["API-CLI-001-C1"].update(il=False), lambda m: m["boundary"].update(count=0),
                       lambda m: m["directTests"]["N.DirectTests.Direct"].update(rows=0), lambda m: m.update(baseCommit="other")):
            manifest = copy.deepcopy(entries.generate(scan(), EXPECTED))
            change(manifest)
            self.assertNotEqual([], reconcile(manifest=manifest)["rejected"])

    def test_trx_counts_must_match_exactly(self):
        for changes, fragment in (({"N.DirectTests.Direct": 0}, "测试数量不符"), ({"N.DirectTests.Direct": 2}, "测试数量不符"),
                                  ({"N.DirectTests.Audited": 1}, "测试数量减少"), ({"N.DirectTests.Unknown": 1}, "不在源码中")):
            with self.subTest(changes):
                self.rejects(reconcile(counts=COUNTS | changes), fragment)

    def test_audit_records_must_cover_the_test_rows(self):
        records = run_data()["records"]
        self.rejects(reconcile(records=records[1:]), "审计记录少于测试数据行")
        self.rejects(reconcile(records=[*records, {"testMethod": "N.Foreign.Test"}]), "不在本轮 TRX 中")
        hidden = reconcile(records=[*records[1:], {"testMethod": None}])
        self.assertEqual([], hidden["rejected"])
        self.assertTrue({"unattributed", "record_shortfall"} <= hidden["pending"].keys())
        self.assertEqual(["N.DirectTests.Mixed"], reconcile(records=records[:2])["pending"]["unobserved_entry"])

    def test_cli_contracts_must_run_exactly_once_as_planned(self):
        rows = run_data()["evidence"]
        self.rejects(reconcile(evidence=rows[1:]), "执行 0 次")
        self.rejects(reconcile(evidence=[*rows, rows[0]]), "执行 2 次")
        self.rejects(reconcile(evidence=[*rows, rows[0] | {"caseId": "API-CLI-009-C1"}]), "未登记的命令行契约")
        self.rejects(reconcile(evidence=[rows[0] | {"assertions": []}, rows[1]]), "步骤与计划不符")

    def test_unparsable_sources_are_not_skipped(self):
        with self.assertRaises(EvidenceError):
            scan(Broken="namespace N;\npublic class Broken { void Go() { ")
        with self.assertRaises(EvidenceError):
            entries.cli_cases(SOURCES | {f"{SUITE}/Copy.cs": SOURCES[CLI]})


class AuditVerdictTests(unittest.TestCase):
    def test_accepted_exclusions_never_become_pass(self):
        accepted = {"schema": a8.ACCEPTED_SCHEMA, "candidateSha": base.SHA, "decision": {"by": "任意", "reference": "任意"},
                    "entries": [{"caseId": a8.SIDE_EFFECT_CASE, "reason": "external_side_effect_count"}]}
        result = a8.apply_accepted(base.reconcile(base.corpus()), accepted, base.SHA)
        self.assertEqual("ACCEPTED_WITH_EXCLUSIONS", a8.verdict(result))
        self.assertEqual("INCOMPLETE", a8.verdict(result | {"pending": {"direct_entry": ["x"]}}))
        self.assertEqual("REJECTED", a8.verdict(result | {"rejected": ["x"]}))
        self.assertEqual("PASS", a8.verdict({"rejected": [], "pending": {}}))

    def test_direct_and_cli_entries_cannot_be_accepted_away(self):
        result = {"rejected": [], "pending": {"direct_entry": ["N.T|direct_compile|1"], "cli_contract": ["API-CLI-001-C1"]}}
        for reason in ("direct_entry", "cli_contract", "direct_compile", "ambient_dynamic"):
            accepted = {"schema": a8.ACCEPTED_SCHEMA, "candidateSha": base.SHA, "decision": {"by": "x", "reference": "x"},
                        "entries": [{"caseId": "N.T", "reason": reason}]}
            with self.subTest(reason), self.assertRaises(EvidenceError):
                a8.apply_accepted(result, accepted, base.SHA)

    @staticmethod
    def full(record: dict, **changes) -> dict:
        return record | {"testMethod": "N.T.M", "typedStderr": "", "dynamicStderr": "", "cleanupSucceeded": True} | changes

    def test_unstable_records_keep_all_four_texts(self):
        texts = {side: base.text("Succeeded", side) for side in ("typed", "dynamic", "typedRepeat", "dynamicRepeat")}
        fields = {f"{side}Text": value for side, value in texts.items()}
        fields |= {f"{side}Digest": common.sha256_bytes(value.encode()) for side, value in texts.items()}
        good = self.full(base.record(1, "CASE-1", "nondeterministic", **fields))
        self.assertEqual(([], {}), a8.content_problems([good]))
        for side in texts:
            for value in (None, "其他内容"):
                with self.subTest(side=side, value=value):
                    self.assertTrue(a8.content_problems([good | {f"{side}Text": value}])[0])

    def test_stderr_cleanup_and_test_method_are_mandatory(self):
        good = self.full(base.record(1, "CASE-1"))
        self.assertEqual(([], {}), a8.content_problems([good]))
        for changes in ({"typedStderr": "x"}, {"dynamicStderr": None}, {"cleanupSucceeded": None}, {"testMethod": 1}):
            with self.subTest(changes):
                self.assertTrue(a8.content_problems([good | changes])[0])
        self.assertTrue(a8.content_problems([base.record(1, "CASE-1")])[0])
        volatile = self.full(base.record(1, "CASE-1"), typedStderr="时间: 2026-12-28 15:00:00.001 请求: 11111111-2222-3333-4444-555555555555",
                                      dynamicStderr="时间: 2026-12-28 15:00:01.999 请求: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")
        self.assertTrue(a8.content_problems([volatile])[0])
        for key in ("typedStderr", "dynamicStderr"):
            volatile[key] = volatile[key].replace("时间: ", "\x1b[34m时间:\x1b[0m ").replace(" 请求: ", "\n\x1b[34m请求ID:\x1b[0m ")
        self.assertEqual(([], {}), a8.content_problems([volatile]))
        self.assertTrue(a8.content_problems([volatile | {"stderrSame": False}])[0])
        self.assertEqual({"cleanup": ["CASE-1#1"]}, a8.content_problems([good | {"cleanupSucceeded": False}])[1])

    def test_d1_approval_does_not_cover_globals_or_files(self):
        record = base.corpus()[2]
        self.assertTrue(a8.is_approved(record))
        for old, new in (("globals=", "globals=x=1"), ("files=", "files=a=1")):
            text = record["dynamicText"].replace(old, new)
            changed = record | {"dynamicText": text, "dynamicDigest": common.sha256_bytes(text.encode())}
            with self.subTest(new), self.assertRaises(EvidenceError):
                a8.is_approved(changed)

    def test_audit_must_come_from_the_recorded_build(self):
        root = Path("/synthetic")
        files = {build.TEST_ASSEMBLY: {"mvid": "3" * 32}, build.TEST_COMPILER: {"mvid": "4" * 32}}
        good = {"testModule": "3" * 32, "compilerModule": "4" * 32, "testAssembly": str(root / build.TEST_ASSEMBLY),
                "compilerAssembly": str(root / build.TEST_COMPILER)}
        self.assertEqual([], build.audit_problems([good], files, root))
        for changes in ({"compilerModule": "5" * 32}, {"testModule": None}, {"compilerAssembly": ""},
                        {"compilerAssembly": str(root / build.APP_DIR / "Old8Lang.Compiler.dll")}):
            with self.subTest(changes):
                self.assertEqual(1, len(build.audit_problems([good, good | changes], files, root)))


if __name__ == "__main__":
    unittest.main()
