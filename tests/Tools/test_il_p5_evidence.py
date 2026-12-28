#!/usr/bin/env python3
"""构建身份、一次性收据、环境与布局守卫的合成反例。

程序集、仓库和命令输出都在临时目录中虚构；命令执行被替身取代，不会启动 dotnet，也不代表任何验收结果。
"""
from __future__ import annotations

import argparse
import contextlib
import io
import json
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import uuid
from pathlib import Path
from unittest import mock

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import il_p5_a8_audit as a8  # noqa: E402
import il_p5_acceptance as acceptance  # noqa: E402
import il_p5_build as build  # noqa: E402
import il_p5_common as common  # noqa: E402
import il_p5_config as formal  # noqa: E402
import il_p5_perf as perf  # noqa: E402
import il_p5_receipt as receipt  # noqa: E402
import test_il_p5_tools as base  # noqa: E402
from il_p5_common import FAIL, INVALID, NEEDS_DECISION, PASS, PENDING, EvidenceError  # noqa: E402

BUILD_LOG = "Build succeeded.\n    0 Warning(s)\n    0 Error(s)\n"
RUN = "synthetic"


def assembly(mvid: uuid.UUID, salt: bytes = b"", heap_sizes: int = 0) -> bytes:
    """只含 CLI 头、元数据根和 Module 表的最小 PE32 文件。"""
    row = struct.pack("<H", 0) + bytes(4 if heap_sizes & 1 else 2) + struct.pack("<I" if heap_sizes & 2 else "<H", 1) + bytes(8)
    tables = struct.pack("<IBBBBQQI", 0, 2, 0, heap_sizes, 1, 1, 0, 1) + row
    tables += bytes(-len(tables) % 4)
    names = [(b"#~\0\0", tables), (b"#GUID\0\0\0", mvid.bytes_le)]
    version = b"v4.0.30319\0\0"
    header = struct.pack("<IHHII", 0x424A5342, 1, 1, 0, len(version)) + version + struct.pack("<HH", 0, len(names))
    offset = len(header) + sum(8 + len(name) for name, _ in names)
    body = b""
    for name, data in names:
        header += struct.pack("<II", offset + len(body), len(data)) + name
        body += data
    metadata = header + body
    section = struct.pack("<IHHII", 72, 2, 5, 0x2000 + 72, len(metadata)).ljust(72, b"\0") + metadata + salt
    optional = struct.pack("<H", 0x10B).ljust(92, b"\0") + struct.pack("<I", 16) + bytes(14 * 8) + struct.pack("<II", 0x2000, 72) + bytes(8)
    coff = struct.pack("<HHIIIHH", 0x14C, 1, 0, 0, 0, len(optional), 0)
    sections = b".text\0\0\0" + struct.pack("<IIII", len(section), 0x2000, len(section), 0x200) + bytes(16)
    image = b"MZ".ljust(0x3C, b"\0") + struct.pack("<I", 0x40) + b"PE\0\0" + coff + optional + sections
    return image.ljust(0x200, b"\0") + section


def binaries(seed: str = "candidate") -> dict[str, dict]:
    """一份完整的虚构产物清单；同名程序集在各目录中相同。"""
    return {name: {"size": 1, "sha256": common.sha256_bytes(f"{seed}{Path(name).name}".encode()),
                   "mvid": uuid.uuid5(uuid.NAMESPACE_OID, f"{seed}{Path(name).name}").hex} for name in build.REQUIRED}


class BuildIdentityTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name).resolve()

    def write_outputs(self) -> None:
        for name in build.REQUIRED:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(assembly(uuid.uuid5(uuid.NAMESPACE_OID, path.name)))

    def test_mvid_is_read_from_metadata(self):
        identity = uuid.UUID("00112233-4455-4677-8899-aabbccddeeff")
        for heap_sizes in range(4):
            self.assertEqual(identity.hex, build.read_mvid(assembly(identity, heap_sizes=heap_sizes), "x"))

    def test_unreadable_mvid_is_an_error(self):
        good = assembly(uuid.uuid4())
        for data in (b"", b"MZ", good[:0x210], good.replace(b"BSJB", b"XXXX"), good.replace(b"#GUID", b"#HUID"),
                     assembly(uuid.UUID(int=0)), good.replace(b"PE\0\0", b"NE\0\0")):
            with self.subTest(len(data)), self.assertRaises(EvidenceError):
                build.read_mvid(data, "x")

    def test_snapshot_rejects_missing_or_conflicting_copies(self):
        self.write_outputs()
        files = build.snapshot(self.root)
        self.assertEqual([], build.snapshot_problems(files))
        target = self.root / build.TEST_COMPILER
        target.write_bytes(target.read_bytes() + b"old!")
        with self.assertRaisesRegex(EvidenceError, "同名程序集内容不同"):
            build.snapshot(self.root)
        target.unlink()
        with self.assertRaisesRegex(EvidenceError, "缺少程序集"):
            build.snapshot(self.root)
        target.symlink_to(self.root / build.APP_DIR / "Old8Lang.Compiler.dll")
        with self.assertRaisesRegex(EvidenceError, "符号链接"):
            build.snapshot(self.root)

    def test_snapshot_records_need_digest_and_mvid(self):
        self.assertEqual([], build.snapshot_problems(binaries()))
        self.assertTrue(build.snapshot_problems(None))
        for change in ({"mvid": None}, {"mvid": "0" * 32}, {"mvid": base.SHA}, {"sha256": ""}):
            files = binaries()
            files[build.TEST_COMPILER] |= change
            with self.subTest(change):
                self.assertTrue(build.snapshot_problems(files))

    def test_only_a_full_build_with_zero_warnings_counts(self):
        def problems(command: list[str], text: str) -> list[str]:
            return build.log_problems(command, json.dumps(command) + "\n" + text + "\nexit=0\n")
        self.assertEqual([], problems(build.BUILD_COMMAND, BUILD_LOG))
        for flag in ("--no-incremental", "-warnaserror"):
            self.assertIn(flag, build.BUILD_COMMAND)
            self.assertTrue(problems([part for part in build.BUILD_COMMAND if part != flag], BUILD_LOG))
        for text in ("", BUILD_LOG.replace("0 Warning", "1 Warning"), BUILD_LOG.replace("0 Error", "2 Error"), BUILD_LOG * 2,
                     "a.cs(1,1): warning CS0168: x\n" + BUILD_LOG):
            with self.subTest(text[:30]):
                self.assertTrue(problems(build.BUILD_COMMAND, text))

    def test_existing_outputs_block_the_build_and_are_not_removed(self):
        build.require_clean_outputs(self.root)
        for name in ("A/bin", "A/obj"):
            (self.root / name).mkdir(parents=True)
            with self.assertRaisesRegex(EvidenceError, "既有构建产物"):
                build.require_clean_outputs(self.root)
            self.assertTrue((self.root / name).is_dir())
            shutil.rmtree(self.root / name)


def git(root: Path, *args: str) -> str:
    command = ["git", "-C", str(root), "-c", "user.name=x", "-c", "user.email=x@example.invalid", "-c", "commit.gpgsign=false",
               "-c", "core.hooksPath=/dev/null", *args]
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout.strip()


class RepositoryCase(unittest.TestCase):
    """带一个提交的临时仓库；证据目录和导出目录在仓库之外。"""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.top = Path(temporary.name).resolve()
        self.root, self.out = self.top / "repo", self.top / "evidence"
        self.root.mkdir()
        git(self.root, "init", "-q")
        (self.root / ".gitignore").write_text("bin/\nobj/\ntests/artifacts/\nconformance-artifacts/\n")
        (self.root / "run.sh").write_text("x\n")
        (self.root / "run.sh").chmod(0o755)
        (self.root / "link").symlink_to("run.sh")
        (self.root / "d").mkdir()
        (self.root / "d" / "a.txt").write_text("a\n")
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "-m", "x")
        self.sha, self.tree = git(self.root, "rev-parse", "HEAD"), git(self.root, "rev-parse", "HEAD^{tree}")


class SourceExportTests(RepositoryCase):
    def mismatches(self, **options) -> list[str]:
        return common.source_mismatches(self.top / "p0", self.root, self.sha, **options)

    def test_export_matches_every_blob_link_and_mode(self):
        self.assertEqual(4, build.export_source(self.root, self.sha, self.top / "p0")["files"])
        self.assertEqual([], self.mismatches(ignore_outputs=False))
        with self.assertRaisesRegex(EvidenceError, "已存在"):
            build.export_source(self.root, self.sha, self.top / "p0")
        with self.assertRaisesRegex(EvidenceError, "git 仓库内"):
            build.export_source(self.root, self.sha, self.root / "p0")

    def test_source_drift_is_detected(self):
        p0 = self.top / "p0"

        def retarget():
            (p0 / "link").unlink()
            (p0 / "link").symlink_to("d/a.txt")
        for change, fragment in ((lambda: (p0 / "d" / "a.txt").write_text("b\n"), "内容不同"), (lambda: (p0 / "link").unlink(), "缺少 link"),
                                 (retarget, "内容不同 link"), (lambda: (p0 / "run.sh").chmod(0o644), "可执行位不同"),
                                 (lambda: (p0 / "Directory.Build.props").write_text("x"), "多出"), (lambda: (p0 / "bin").mkdir() or
                                  (p0 / "bin" / "old.dll").write_text("x"), "多出 bin/old.dll")):
            with self.subTest(fragment):
                shutil.rmtree(p0, ignore_errors=True)
                build.export_source(self.root, self.sha, p0)
                change()
                self.assertTrue(any(fragment in problem for problem in self.mismatches(ignore_outputs=False)))
        self.assertEqual([], self.mismatches())  # 构建之后才允许忽略 bin/obj

    def test_paths_and_links_must_stay_inside(self):
        for name in ("../x", "/x", "a/../x", ".git/config", "a//b"):
            self.assertFalse(common.is_inside(name))
        self.assertTrue(common.link_stays_inside("a/b/link", "../../c"))
        for target in ("../../../c", "/etc", ".."):
            self.assertFalse(common.link_stays_inside("a/link" if target != ".." else "link", target))


class FormalCase(RepositoryCase):
    """虚构的工具链、正式配置与替身命令；没有测试方法，供本文件和 test_il_p5_formal.py 共用。"""

    SDK, OTHER_SDK = "99.0.100", "98.0.100"

    def setUp(self):
        super().setUp()
        self.lock, self.tools = self.top / "shared.lock", self.top / "tools"
        self.lock.touch()
        for version in (self.SDK, self.OTHER_SDK):
            for name in formal.SDK_FILES:
                path = self.tools / "sdk" / version / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(f"{version} {name}")
        for name in ("dotnet", "python3"):
            (self.tools / name).write_text(name)
            (self.tools / name).chmod(0o755)
        self.packages = f"{self.top}/packages/"
        Path(self.packages).mkdir()
        self.nuget = self.top / "offline.config"
        self.nuget.write_text(f'<configuration><packageSources><clear/><add key="local" value="{self.packages}"/></packageSources></configuration>')
        self.expected = self.top / "expected.json"
        common.write_json(self.expected, {"schema": a8.EXPECTED_SCHEMA, "gitHead": acceptance.BASE_COMMIT, "runId": "1",
                                          "artifactSha256": "0", "ilCaseIds": ["x"], "notExecutedInBase": [], "testMethods": {}})
        self.files, self.calls, self.log, self.restored_root = binaries(), [], BUILD_LOG, self.packages
        idle = {"busyPercent": 1.0}
        for target, name, value in (
                (common, "admit", lambda: idle), (common, "busy_sample", lambda: idle), (common, "host_identity", lambda: {"h": 1}),
                (build, "snapshot", self.snapshot), (formal, "query", self.query), (common.subprocess, "call", self.fake_call),
                (common, "EXPECTED_SHA256", common.sha256_file(self.expected)), (common, "EXPECTED_ARTIFACT", "0")):
            patcher = mock.patch.object(target, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.config = self.top / "formal.json"
        common.write_json(self.config, self.config_data())

    def config_data(self) -> dict:
        def file(path: Path) -> dict:
            return {"path": str(path), "sha256": common.sha256_file(path)}
        sdk = self.tools / "sdk" / self.SDK
        digest = common.sha256_bytes("".join(f"{name}\0{common.sha256_file(sdk / name)}\n" for name in formal.SDK_FILES).encode())
        return {"schema": formal.SCHEMA, "status": "DECIDED", "decision": {"by": "合成", "reference": "合成", "date": "合成"},
                "candidate": {"sha": self.sha, "tree": self.tree}, "evidence": {"runId": RUN, "directory": str(self.out)},
                "lock": str(self.lock), "sdk": {"version": self.SDK, "sha256": digest, "globalJson": None},
                "p0": {"commit": build.P0_COMMIT, "strategy": formal.P0_STRATEGY},
                "tools": {name: file(self.tools / name) for name in ("dotnet", "python3")},
                "nuget": {"configFile": file(self.nuget), "packageRoot": self.packages},
                "environment": {"PATH": str(self.tools), "HOME": str(self.top)}}

    def snapshot(self, _root: Path) -> dict:
        return self.files

    def query(self, _dotnet: str, argument: str, cwd: Path, _environment: dict) -> str:
        """模拟 dotnet：由工作目录向上最近的 global.json 决定版本，没有时取最高版本。"""
        if argument == "--version":
            found = formal.nearest_global_json(cwd)
            return json.loads(Path(found["path"]).read_text())["sdk"]["version"] if found else self.SDK
        if argument == "--list-sdks":
            return "\n".join(f"{version} [{self.tools / 'sdk'}]" for version in (self.OTHER_SDK, self.SDK))
        return "Microsoft.NETCore.App 99.0.0"

    def fake_call(self, command, cwd, env, stdin, stdout, stderr) -> int:
        self.calls.append(command)
        if command[1:] == build.BUILD_COMMAND[1:]:
            stdout.write(self.log.encode())
            self.write_restore(Path(cwd))
        elif "--profile" in command:
            directory = Path(cwd) / "tests" / "artifacts" / command[command.index("--run-id") + 1]
            directory.mkdir(parents=True)
            (directory / "summary.json").write_text("{}\n")
            stdout.write(b"{}\n")
        return 0

    def write_restore(self, root: Path) -> None:
        directory = root / "A" / "obj"
        directory.mkdir(parents=True)
        (directory / "A.csproj.nuget.g.props").write_text(f"<NuGetPackageRoot Condition=\"x\">{self.restored_root}</NuGetPackageRoot>")
        common.write_json(directory / "project.assets.json", {"packageFolders": {self.restored_root: {}}, "project": {"restore": {
            "configFilePaths": [str(self.nuget)], "sources": {self.packages: {}}}}})

    def execute(self, step: str, **changes) -> int:
        values = {"run_id": RUN, "out": self.out, "root": self.root, "candidate_sha": self.sha, "candidate_tree": self.tree,
                  "step": step, "lock": self.lock, "execute": True, "formal_config": self.config} | changes
        with contextlib.redirect_stdout(io.StringIO()):
            return acceptance.execute(argparse.Namespace(**values))

    def verifier(self) -> acceptance.Verifier:
        verifier = acceptance.Verifier(argparse.Namespace(
            out=self.out, root=self.root, candidate_sha=self.sha, candidate_tree=self.tree, run_id=RUN, expected=self.expected,
            perf_out=None, a8_accepted=None, formal_config=self.config))
        verifier.inspect()
        return verifier


class ReceiptTests(FormalCase):
    """用替身命令走完真实的 exec 与 verify 流程。"""

    def run_file(self, name: str = "summary.json") -> Path:
        return self.root / "tests" / "artifacts" / f"{RUN}-performance" / name

    def test_no_build_steps_require_the_recorded_build(self):
        with self.assertRaisesRegex(EvidenceError, "尚未执行 build"):
            self.execute("performance-strict")
        self.assertEqual(0, self.execute("build"))
        original, self.files = self.files, binaries("stale")
        with self.assertRaisesRegex(EvidenceError, "不是正式构建的产物"):
            self.execute("performance-strict")
        self.files = original
        self.assertEqual(0, self.execute("performance-strict"))
        self.assertIsNotNone(self.verifier().frozen("performance-strict"))
        self.files = binaries("stale")
        self.assertIn("候选目录中的产物不是正式构建的产物", self.verifier().problems)

    def test_build_refuses_reused_outputs_and_warnings(self):
        (self.root / "bin").mkdir()
        with self.assertRaisesRegex(EvidenceError, "既有构建产物"):
            self.execute("build")
        self.assertEqual([], self.calls)
        (self.root / "bin").rmdir()
        self.log = "a.cs(1,1): warning CS0168: x\n" + BUILD_LOG
        self.execute("build")
        with self.assertRaisesRegex(EvidenceError, "构建结果不可用"):
            self.execute("performance-strict")

    def test_recorded_step_is_never_executed_twice(self):
        self.execute("build")
        before = receipt.receipt_path(self.out, "build").read_bytes()
        self.assertEqual(0, self.execute("build"))
        self.assertEqual(1, len(self.calls))
        self.assertEqual(before, receipt.receipt_path(self.out, "build").read_bytes())
        with self.assertRaisesRegex(EvidenceError, "其他候选或运行标识"):
            self.execute("build", run_id="other")

    def test_unfinished_step_stays_unknown(self):
        self.execute("build")
        with mock.patch.object(receipt, "freeze", side_effect=EvidenceError("中断")), self.assertRaises(EvidenceError):
            self.execute("performance-strict")
        calls = len(self.calls)
        for step in ("performance-strict", "dev-check"):
            with self.subTest(step), self.assertRaisesRegex(EvidenceError, "UNKNOWN"):
                self.execute(step)
        self.assertEqual(calls, len(self.calls))
        self.assertTrue(any("UNKNOWN" in problem for problem in self.verifier().problems))

    def test_reused_run_directory_is_refused(self):
        self.execute("build")
        for create in (lambda path: path.mkdir(parents=True), lambda path: path.symlink_to(self.top)):
            directory = self.run_file().parent
            directory.parent.mkdir(parents=True, exist_ok=True)
            create(directory)
            with self.assertRaisesRegex(EvidenceError, "输出已存在"):
                self.execute("performance-strict")
            directory.unlink() if directory.is_symlink() else directory.rmdir()
        self.assertEqual(1, len(self.calls))

    def test_any_change_to_frozen_evidence_is_invalid(self):
        self.execute("build")
        self.execute("performance-strict")
        summary, extra = self.run_file(), self.run_file("extra.trx")
        for change, undo, fragment in (
                (lambda: summary.write_text("{} \n"), lambda: summary.write_text("{}\n"), "被改动"),
                (lambda: summary.write_text("[]\n"), lambda: summary.write_text("{}\n"), "被改动"),
                (lambda: extra.write_text("x"), extra.unlink, "多出文件"),
                (summary.unlink, lambda: summary.write_text("{}\n"), "消失")):
            with self.subTest(fragment):
                change()
                with self.assertRaisesRegex(EvidenceError, fragment):
                    self.verifier().frozen("performance-strict")
                undo()
        self.assertIsNotNone(self.verifier().frozen("performance-strict"))
        extra.symlink_to(summary)
        with self.assertRaisesRegex(EvidenceError, "链接"):
            self.verifier().frozen("performance-strict")

    def test_receipt_chain_detects_edits_order_and_foreign_files(self):
        self.execute("build")
        self.execute("performance-strict")
        self.assertEqual([], self.verifier().problems)
        (self.out / "notes.txt").write_text("x")
        self.assertTrue(any("来历不明" in problem for problem in self.verifier().problems))
        (self.out / "notes.txt").unlink()
        path = receipt.receipt_path(self.out, "build")
        original = path.read_bytes()
        path.chmod(0o644)
        for change in ({"end": 1e12}, {"note": "edited"}, {"runId": "other"}, {"exitCode": 1}):
            with self.subTest(change):
                path.write_text(json.dumps(json.loads(original) | change))
                self.assertNotEqual([], self.verifier().problems)
        path.write_bytes(original)
        path = receipt.receipt_path(self.out, "performance-strict")
        path.chmod(0o644)
        path.write_text(json.dumps(json.loads(path.read_text()) | {"start": 1.0}))
        self.assertTrue(any("应为 build" in problem for problem in self.verifier().problems))

    def test_products_changed_during_a_step_make_it_invalid(self):
        self.execute("build")
        good, changed = self.files, binaries("changed")
        with mock.patch.object(build, "snapshot", side_effect=[good, changed]):
            self.execute("performance-strict")
        with self.assertRaisesRegex(EvidenceError, "执行前后的产物"):
            self.verifier().frozen("performance-strict")

    def test_dev_check_needs_a_directory_without_debug_outputs(self):
        self.execute("build")
        (self.root / "bin" / "Debug").mkdir(parents=True)
        with self.assertRaisesRegex(EvidenceError, "Debug 产物"):
            self.execute("dev-check")
        self.assertEqual(1, len(self.calls))

    def test_evidence_directory_must_be_outside_the_repository(self):
        with self.assertRaisesRegex(EvidenceError, "候选仓库内"):
            self.execute("build", out=self.root / "evidence")

    def test_summary_must_match_the_console_log(self):
        self.assertEqual([], receipt.summary_problems('x\n{"a": 1}\nexit=0', '{"a": 1}\n'))
        for text in ("", '{"a": 2}'):
            self.assertTrue(receipt.summary_problems('{"a": 1}', text))

    def test_main_gates_are_separate_from_sub_items(self):
        result = self.verifier().verify()
        self.assertEqual({f"A{i}" for i in range(1, 10)}, set(result["mainGates"]))
        self.assertEqual({PENDING}, {result["mainGates"][f"A{i}"] for i in range(1, 9)})
        self.assertEqual(PENDING, result["toolSelfTest"]["status"])
        self.assertNotEqual(PASS, result["overall"])

    def test_accepted_differential_does_not_pass_the_gate(self):
        for verdict, status in (("ACCEPTED_WITH_EXCLUSIONS", NEEDS_DECISION), ("INCOMPLETE", NEEDS_DECISION), ("未知", NEEDS_DECISION),
                                ("REJECTED", FAIL), ("PASS", PASS)):
            verifier = self.verifier()
            verifier.build = {"binaries": self.files}
            self.out.mkdir(exist_ok=True)
            report = {"verdict": verdict, "statistics": {}, "pending": {}, "rejected": []}
            with self.subTest(verdict), mock.patch.object(a8, "verify", return_value=report), \
                    mock.patch.object(verifier, "checked_run", return_value=({}, {})):
                self.assertEqual(status, verifier.differential()[0])


class EnvironmentTests(unittest.TestCase):
    def test_external_settings_are_removed_and_only_named(self):
        source = {"PATH": "/bin", "HOME": "/h", "DOTNET_TieredCompilation": "0", "COMPlus_GCgen0size": "1", "O8_TEST_IL_DIFF": "1",
                  "MSBUILDDEBUGENGINE": "1", "SECRET_TOKEN": "秘密", "DOTNET_ROOT": "/dotnet"}
        environment, record = common.child_environment(source)
        self.assertEqual({"PATH", "HOME", "DOTNET_ROOT", *common.FIXED}, set(environment))
        self.assertEqual(["COMPlus_GCgen0size", "DOTNET_TieredCompilation", "MSBUILDDEBUGENGINE", "O8_TEST_IL_DIFF"], record["removed"])
        self.assertNotIn("秘密", json.dumps(record, ensure_ascii=False))
        self.assertNotIn("SECRET_TOKEN", json.dumps(record))
        self.assertEqual([], common.environment_problems(record, {}))

    def test_step_variables_are_whitelisted(self):
        extra = {"O8_TEST_IL_DIFF": "1"}
        environment, record = common.child_environment({"O8_TEST_IL_DIFF": "0"}, extra)
        self.assertEqual("1", environment["O8_TEST_IL_DIFF"])
        self.assertEqual([], common.environment_problems(record, extra))
        self.assertTrue(common.environment_problems(record, {}))
        with self.assertRaises(EvidenceError):
            common.child_environment({}, {"DOTNET_TieredPGO": "0"})

    def test_polluted_or_missing_records_are_rejected(self):
        record = common.child_environment({"PATH": "/bin"})[1]
        for value in (None, {}, {"set": record["set"]}, record | {"set": record["set"] | {"DOTNET_gcServer": "1"}},
                      record | {"set": record["set"] | {"CI": "false"}}):
            with self.subTest(str(value)[:40]):
                self.assertTrue(common.environment_problems(value, {}))


class PerformanceProvenanceTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.out = Path(temporary.name) / "perf"

    def save(self, manifest: dict) -> None:
        common.write_json(self.out / "manifest.json", manifest)

    def measure(self, change=lambda manifest: None) -> None:
        """在原有合成测量上补齐来源信息并冻结；change 在冻结之前生效，模拟来源本身有问题。"""
        shutil.rmtree(self.out, ignore_errors=True)
        self.out.mkdir()
        manifest = base.PerformanceTests.build(self)
        files = {side: binaries(side) for side in ("p0", "candidate")}
        environment = common.child_environment({"PATH": "/bin"})[1]
        log = self.out / f"{perf.P0_BUILD_LABEL}.log"
        log.write_text(json.dumps(build.BUILD_COMMAND) + "\n" + BUILD_LOG + "\nexit=0\n")
        manifest |= {"runId": RUN, "p0OutputsBefore": [], "identities": files, "candidateBuildSha256": "0" * 64,
                     "builds": [{"label": perf.P0_BUILD_LABEL, "side": "p0", "command": build.BUILD_COMMAND, "cwd": "p0", "log": log.name,
                                 "sha256": common.sha256_file(log), "exitCode": 0, "start": 1.0, "end": 2.0,
                                 "effectiveEnvironment": environment}]}
        manifest |= {key: {side: perf.pick(items) for side, items in files.items()} for key in ("binariesBefore", "binariesAfter")}
        for step in manifest["steps"]:
            step |= {"loadAfter": {"busyPercent": 5.0}, "effectiveEnvironment": environment}
        change(manifest)
        self.save(manifest)
        receipt.create(self.out / perf.RECEIPT, {
            "schema": perf.SCHEMA, "candidate": manifest["candidate"], "runId": RUN,
            "files": {path.name: common.sha256_file(path) for path in self.out.iterdir()}})

    def gates(self) -> set[str]:
        return set(perf.evaluate_frozen(self.out, base.SHA, base.TREE)["gates"].values())

    def test_complete_provenance_keeps_the_original_verdict(self):
        self.assertEqual({PENDING}, self.gates())
        self.measure()
        self.assertEqual({PASS}, self.gates(), perf.evaluate_frozen(self.out, base.SHA, base.TREE)["problems"])

    def test_untrustworthy_p0_or_products_are_invalid(self):
        def same_compiler(manifest):
            for name in perf.BINARIES:
                manifest["identities"]["p0"][name]["mvid"] = manifest["identities"]["candidate"][name]["mvid"]
        for label, change in (
                ("没有构建", lambda m: m.update(builds=[])), ("旧产物", lambda m: m.update(p0OutputsBefore=["A/bin"])),
                ("增量构建", lambda m: m["builds"][0].update(command=["dotnet", "build"])),
                ("构建晚于测量", lambda m: m["builds"][0].update(end=1e9)), ("其他目录", lambda m: m["builds"][0].update(cwd="candidate")),
                ("相同编译器", same_compiler), ("缺少 MVID", lambda m: m["identities"]["p0"][perf.BINARIES[1]].pop("mvid")),
                ("清单不符", lambda m: m["identities"].update(p0=binaries("other"))),
                ("环境污染", lambda m: m["steps"][3].update(effectiveEnvironment={"set": {"DOTNET_TieredPGO": "0"}, "removed": []})),
                ("缺少负载", lambda m: m["steps"][0].pop("loadAfter")), ("缺少来源", lambda m: m.pop("identities"))):
            with self.subTest(label):
                self.measure(change)
                self.assertEqual({INVALID}, self.gates())

    def test_files_changed_after_freezing_are_invalid(self):
        for change in (lambda: (self.out / "extra.log").write_text("x"), lambda: (self.out / "steady-0.log").unlink(),
                       lambda: (self.out / "manifest.json").write_text((self.out / "manifest.json").read_text() + " "),
                       lambda: (self.out / perf.RECEIPT).unlink()):
            self.measure()
            change()
            self.assertEqual({INVALID}, self.gates())


class LayoutTests(unittest.TestCase):
    def test_size_limits(self):
        baseline = {"large": 874, "growth": 800}
        self.assertEqual([], acceptance.size_problems({"new": 600, "large": 874, "growth": 800, "small": 500}, baseline))
        self.assertEqual(3, len(acceptance.size_problems({"new": 601, "large": 875, "growth": 801}, baseline)))

        self.assertEqual(1, len(acceptance.size_problems({"medium": 736}, {"medium": 700})))
        self.assertEqual(1, len(acceptance.size_problems({"large": 810}, baseline, {"large": 809})))

    def test_unknown_status_cannot_be_summarised(self):
        self.assertEqual(NEEDS_DECISION, perf.worst([PASS, NEEDS_DECISION]))
        with self.assertRaises(EvidenceError):
            perf.worst([PASS, "ACCEPTED_WITH_EXCLUSIONS"])

    def test_strict_counts_are_compared_but_never_waived(self):
        errors = ["严格档不允许 KnownFailure: X [Il] (f:1)"] * 434 + ["严格档不接受等待清洁基线的模式: Y [Vm] (f:2)"] * 396
        errors += ["严格档不接受待裁定用例: Z [Il] (f:3)"] * 10 + ["严格档存在 25 个覆盖缺口"]
        status, detail = acceptance.classify_strict(errors, 1)
        self.assertEqual((FAIL, "数量与基线相同"), (status, detail[1]))
        status, detail = acceptance.classify_strict(errors[1:], 1)
        self.assertEqual(FAIL, status)
        self.assertIn("433", detail[1])


if __name__ == "__main__":
    unittest.main()
