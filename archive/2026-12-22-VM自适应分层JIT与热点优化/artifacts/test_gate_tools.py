#!/usr/bin/env python3
"""门禁工具自检：用合成样本证明任何失败、缺口、版本不符和超时都不会得到退出码 0。

用法：python3 test_gate_tools.py [-v]    全程在临时目录进行，不启动 dotnet，也不读取真实样本。
"""
from __future__ import annotations

import contextlib
import copy
import io
import json
import math
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

import gate_identity  # noqa: E402
import gate_rules as rules  # noqa: E402
import gate_sampling  # noqa: E402
import gates  # noqa: E402
import isolated_recheck  # noqa: E402
import m4_end_to_end  # noqa: E402
import vm_policy_marker  # noqa: E402

ENVIRONMENT = {"cpu": "测试", "runtimes": ["10.0.0"], "power": {}, "variables": {}}
SPEED = {"baseline": 1.0, "eager-host": 1.0, "eager": 1.0, "off": 1.0, "observe": 1.0, "adaptive": 1.0, "tier2": 1.0}
FAKE_VM_PREFIX = "FAKE-VM-DLL\n"
ORIGINAL_VERIFY_SOURCE = gate_identity.verify_source_commit


def fake_read_actual_policy(path: Path) -> str:
    """合成测试替身：从假 VM DLL 文本读取策略标识，模拟真实 PE 元数据读取。"""
    text = path.read_text(encoding="utf-8")
    if not text.startswith(FAKE_VM_PREFIX):
        raise vm_policy_marker.MetadataError("不是测试用程序集")
    marker = text[len(FAKE_VM_PREFIX):].strip()
    if marker == rules.LEGACY_BASELINE_POLICY:
        return marker
    if marker not in rules.VM_POLICY_MARKERS:
        raise vm_policy_marker.MetadataError(f"默认策略 marker 非法：{marker!r}")
    return marker


# 各负载在 Eager 与候选中同样存在的既有分配；相对判据不要求它为零。
SOAK_BYTES = {"ArithmeticLoop_10": 512, "SmallCalls_10": 512, "ExceptionDense_1k": 1_284_512, "ReceiverPhases_9k": 840}
SOAK_FILES = {"": ("header", "rows"), "-segments": ("segment_header", "segments"), "-calls": ("call_header", "calls")}


def counters(mode: str, attempts: int = 0, delegates: int = 0) -> dict:
    return {"Mode": mode, "Attempts": attempts, "Successes": attempts, "Delegates": delegates}


class Fixture:
    """一套全部达标的 G1–G7 数据；各用例只破坏其中一处。"""

    def __init__(self, root: Path) -> None:
        self.root = root
        self.baseline_source = root / "baseline-src"
        self.candidate_source = root / "candidate-src"
        self.baseline_source.mkdir()
        self.candidate_source.mkdir()
        self.builds = {}
        self.build("baseline", rules.LEGACY_BASELINE_POLICY, rules.G1_BASELINE_COMMIT, self.baseline_source,
                   "Old8Lang.Benchmarks.dll")
        self.build("candidate", "Eager", "c0", self.candidate_source, "Old8Lang.Benchmarks.dll")
        for label in ("Off", "Adaptive", "Eager"):
            self.build(label, label, "c0", self.candidate_source, "Old8Lang.App.dll", default_policy=label)
        self.arms = {name: {"build": "baseline" if name == "baseline" else "candidate",
                            "policy": "eager" if name == "baseline" else name} for name in SPEED}
        self.run = self.plan("m1-m3", ["baseline", "candidate"], self.arms, rules.SCENARIOS, 10, {
            "warmup": 5, "rounds": 21, "stableWarmupCalls": 0, "externalCpuLimit": 60.0})
        self.samples = [self.sample(name, arm, i) for name in rules.SCENARIOS for arm in SPEED for i in range(10)]
        self.m4_run = self.plan("m4", ["Off", "Adaptive", "Eager"], {
            a: {"build": a, "policy": a} for a in ("Off", "Adaptive", "Eager")}, list(rules.M4_LOADS), 15,
            {"externalCpuLimit": 60.0})
        self.m4 = [{"Load": load, "Format": suffix, "Policy": arm, "ProcessIndex": i, "Ms": 100 + i % 3, "ExitCode": 0,
                    "ResultOk": True, "RunId": self.m4_run["id"], "ExternalCpu": 20.0, "InputSha256": "s"}
                   for load in rules.M4_LOADS for suffix in rules.M4_FORMATS
                   for arm in ("Off", "Adaptive", "Eager") for i in range(15)]
        self.soak = {}
        for policy in (*rules.SOAK_REQUIRED, "eager"):
            for mode in rules.SOAK_MODES:
                run = self.plan("m5", ["candidate"], {policy: {"build": "candidate", "policy": policy}}, [mode], 1,
                                {"seconds": 1800, "samples": 60})
                self.soak[policy, mode] = {
                    "run": run, "receipt": {"RunId": run["id"], "Policy": policy, "Mode": mode, "ExitCode": 0},
                    "rows": [[30.0 * i + 0.1, 1000 * i, 10_000_000 * i, 5000, 1_600_000, 9000, 0, 5, 2 * i + 1, 2 * i,
                              0, 0, 0] for i in range(1, 61)],
                    "header": gates.SOAK_COLUMNS, "segment_header": gates.SOAK_SEGMENT_COLUMNS,
                    "call_header": gates.SOAK_CALL_COLUMNS,
                    # 每段 1000 轮平均分给 4 个负载，外加段末顶替缓存的 1 个虚拟机。
                    "segments": [[i, name, f"spec-{name}", rules.SOAK_POLICY_MARKERS[policy], 251, 0, 5020]
                                 for i in range(1, 61) for name in SOAK_BYTES],
                    "calls": [[i, name, call, size, 251]
                              for i in range(1, 61) for name, size in SOAK_BYTES.items() for call in range(1, 41)],
                    "manifest": {"RunId": run["id"], "Policy": policy, "Mode": mode,
                                 "PolicyMarker": rules.SOAK_POLICY_MARKERS[policy],
                                 "Machine": "h", "Runtime": "r",
                                 "Assemblies": dict(self.builds["candidate"]["dlls"])}}

    def build(self, label: str, policy: str, commit: str, source: Path, app_name: str,
              directory_name: str | None = None, default_policy: str | None = None,
              vm_bytes: bytes | None = None) -> dict:
        folder = self.root / "bin" / (directory_name or label)
        folder.mkdir(parents=True, exist_ok=True)
        dll = folder / app_name
        dll.write_text(f"{label}-{app_name}")
        vm_dll = folder / gate_identity.VM_DLL_NAME
        vm_dll.write_bytes(vm_bytes if vm_bytes is not None else f"{FAKE_VM_PREFIX}{policy}\n".encode())
        entry = {
            "dll": str(dll), "commit": commit, "source": str(source),
            "digests": {"implementation": "i0", "measurement": "m0"},
            "dlls": gate_identity.dll_hashes(dll), "vmDefaultPolicy": policy,
        }
        if default_policy is not None:
            entry["defaultPolicy"] = default_policy
        self.builds[label] = entry
        return entry

    def reregister(self, key: tuple[str, str], **changes: object) -> None:
        """改动登记内容并重算摘要，使回执与清单仍属于这次登记。"""
        soak = self.soak[key]
        run = {**{k: v for k, v in soak["run"].items() if k != "id"}, **changes}
        soak["run"] = {**run, "id": gate_sampling.run_id(run)}
        soak["receipt"]["RunId"] = soak["manifest"]["RunId"] = soak["run"]["id"]

    def plan(self, kind: str, labels: list[str], arms: dict, scenarios: list, processes: int, parameters: dict) -> dict:
        plan = {"kind": kind, "builds": {label: self.builds[label] for label in labels}, "arms": arms,
                "scenarios": scenarios, "processes": processes, "parameters": parameters, "environment": ENVIRONMENT}
        return {**plan, "id": gate_sampling.run_id(plan)}

    def sample(self, name: str, arm: str, index: int) -> dict:
        value = 1.0 + 0.001 * index
        if name in rules.COLD_SCENARIOS and arm in ("eager", "eager-host", "baseline"):
            first = 6 * value
        else:
            first = value
        stable = value * (0.5 if arm == "tier2" and name == "Polymorphic_1Types" else 1)
        mode = "Off" if arm == "off" else "Eager" if arm.startswith("eager") else "Adaptive"
        jit = None if arm == "baseline" else [counters(mode)] * 21
        row = {
            "Scenario": name, "Policy": arm, "ProcessIndex": index, "M1FirstMs": [first] * 21,
            "M1AllocatedBytes": [100] * 21, "M2StableMs": [stable] * 21, "M2AllocatedBytes": [512] * 21,
            "M2SequenceMs": [value] * 40, "M3ExecuteMs": [value] * 21, "M3ConstructAndExecuteMs": [value] * 21,
            "Expected": 45, "Result": 45, "M1Jit": jit, "M3Jit": jit, "M3ConstructJit": jit,
            "M2JitBefore": jit and jit[0], "M2JitAfter": jit and jit[0], "RunId": self.run["id"],
            "ExternalCpu": 20.0, "ExitCode": 0}
        if arm == "shared-osr":
            osr = 1 if name == "SingleLongLoop_1M" else 0
            row["Diagnostics"] = (
                f"Adaptive policy=shared-osr attempts=0 ok=0 compileMs=0 delegates=0 adopted=0 osr={osr} "
                f"[sumLoop:Tier1/1/0/None]")
        return row

    def enable_shared_osr(self) -> None:
        """补上显式 shared-osr arm、SharedOsr 专用 M4 构建与 shared-osr 长测。"""
        self.build("SharedOsr", "SharedOsr", "c0", self.candidate_source, "Old8Lang.App.dll",
                   default_policy="SharedOsr")
        self.arms["shared-osr"] = {"build": "candidate", "policy": "shared-osr"}
        self.run = self.plan("m1-m3", ["baseline", "candidate"], self.arms, rules.SCENARIOS, 10, self.run["parameters"])
        for row in self.samples:
            row["RunId"] = self.run["id"]
        self.samples += [self.sample(name, "shared-osr", i) for name in rules.SCENARIOS for i in range(10)]
        m4_arms = {arm: {"build": arm, "policy": arm} for arm in ("Off", "Adaptive", "Eager", "SharedOsr")}
        self.m4_run = self.plan("m4", ["Off", "Adaptive", "Eager", "SharedOsr"], m4_arms, list(rules.M4_LOADS), 15,
                                {"externalCpuLimit": 60.0})
        for row in self.m4:
            row["RunId"] = self.m4_run["id"]
        self.m4 += [{"Load": load, "Format": suffix, "Policy": "SharedOsr", "ProcessIndex": i, "Ms": 100 + i % 3,
                     "ExitCode": 0, "ResultOk": True, "RunId": self.m4_run["id"], "ExternalCpu": 20.0,
                     "InputSha256": "s"}
                    for load in rules.M4_LOADS for suffix in rules.M4_FORMATS for i in range(15)]
        for mode in rules.SOAK_MODES:
            run = self.plan("m5", ["candidate"], {"shared-osr": {"build": "candidate", "policy": "shared-osr"}}, [mode], 1,
                            {"seconds": 1800, "samples": 60})
            self.soak["shared-osr", mode] = {
                "run": run, "receipt": {"RunId": run["id"], "Policy": "shared-osr", "Mode": mode, "ExitCode": 0},
                "rows": [[30.0 * i + 0.1, 1000 * i, 10_000_000 * i, 5000, 1_600_000, 9000, 0, 5, 2 * i + 1, 2 * i,
                          0, 0, 0] for i in range(1, 61)],
                "header": gates.SOAK_COLUMNS, "segment_header": gates.SOAK_SEGMENT_COLUMNS,
                "call_header": gates.SOAK_CALL_COLUMNS,
                "segments": [[i, name, f"spec-{name}", rules.SOAK_POLICY_MARKERS["shared-osr"], 251, 0, 5020]
                             for i in range(1, 61) for name in SOAK_BYTES],
                "calls": [[i, name, call, size, 251]
                          for i in range(1, 61) for name, size in SOAK_BYTES.items() for call in range(1, 41)],
                "manifest": {"RunId": run["id"], "Policy": "shared-osr", "Mode": mode,
                             "PolicyMarker": rules.SOAK_POLICY_MARKERS["shared-osr"], "Machine": "h", "Runtime": "r",
                             "Assemblies": dict(self.builds["candidate"]["dlls"])}}

    def reidentify(self, plan_attr: str, rows: list[dict]) -> None:
        """改动登记内容后重算摘要，使样本仍属于这次登记。"""
        plan = {k: v for k, v in getattr(self, plan_attr).items() if k != "id"}
        plan = {**plan, "id": gate_sampling.run_id(plan)}
        setattr(self, plan_attr, plan)
        for row in rows:
            row["RunId"] = plan["id"]

    def sync_m4_builds(self) -> None:
        """把替换后的构建对象同步进 M4 登记并重算摘要。"""
        labels = list(self.m4_run["builds"])
        self.m4_run["builds"] = {label: self.builds[label] for label in labels}
        self.reidentify("m4_run", self.m4)

    def rows(self, name: str, arm: str) -> list[dict]:
        return [row for row in self.samples if row["Scenario"] == name and row["Policy"] == arm]

    def judge(self, selected: str = "G1,G2,G3,G4,G5,G6,G7", extra: list[str] | None = None) -> tuple[int, dict]:
        run, m4 = self.root / "run", self.root / "m4"
        for folder, plan, name, rows in ((run, self.run, "samples.json", self.samples),
                                         (m4, self.m4_run, "m4-samples.json", self.m4)):
            folder.mkdir(exist_ok=True)
            (folder / "run.json").write_text(json.dumps(plan))
            (folder / name).write_text(json.dumps(rows))
        arguments = ["gates.py", "--gates", selected, "--run", str(run), "--m4", str(m4), "--out",
                     str(self.root / "verdict.json"), *(extra or [])]
        for (policy, mode), soak in self.soak.items() if "G7" in selected else ():
            folder = self.root / f"soak-{policy}-{mode}"
            folder.mkdir(exist_ok=True)
            (folder / "run.json").write_text(json.dumps(soak["run"]))
            (folder / "receipt.json").write_text(json.dumps(soak["receipt"]))
            hashes = {}
            for suffix, (header, rows) in SOAK_FILES.items():
                target = folder / f"soak-{policy}-{mode}{suffix}.csv"
                target.unlink(missing_ok=True)
                if soak[rows] is not None:
                    target.write_text("\n".join(",".join(map(str, row)) for row in (soak[header], *soak[rows])) + "\n")
                    hashes[target.name] = gate_identity.sha256(target)
            manifest = folder / f"soak-{policy}-{mode}-manifest.json"
            manifest.unlink(missing_ok=True)
            if soak["manifest"] is not None:
                manifest.write_text(json.dumps({"Files": hashes, **soak["manifest"]}))
            arguments += ["--soak", str(folder)]
        with mock.patch.object(sys, "argv", arguments), contextlib.redirect_stdout(io.StringIO()):
            code = gates.main()
        return code, json.loads((self.root / "verdict.json").read_text())


class GateToolTests(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.data = Fixture(Path(folder.name))
        for module in (gate_identity, gates, m4_end_to_end):
            patcher = mock.patch.object(module, "read_actual_policy", side_effect=fake_read_actual_policy)
            patcher.start()
            self.addCleanup(patcher.stop)
        source_patcher = mock.patch.object(gate_identity, "verify_source_commit", return_value=[])
        source_patcher.start()
        self.addCleanup(source_patcher.stop)

    def expect(self, code: int, selected: str = "G1,G2,G3,G4,G5,G6,G7", extra: list[str] | None = None) -> dict:
        actual, verdict = self.data.judge(selected, extra)
        self.assertEqual(actual, code, (verdict["gates"], verdict["invalid"][:3], verdict["mismatches"][:3]))
        self.assertEqual(verdict["exit"], code)
        return verdict

    def scale(self, name: str, arm: str, field: str, factor: float, indexes: range = range(10)) -> None:
        for row in self.data.rows(name, arm):
            if row["ProcessIndex"] in indexes:
                row[field] = [v * factor for v in row[field]]

    # 覆盖范围 ------------------------------------------------------------
    def test_complete_data_passes_and_covers_every_declared_item(self) -> None:
        verdict = self.expect(0)
        self.assertEqual(set(verdict["gates"].values()), {rules.PASS})
        self.assertEqual(verdict["exceeded"]["G1"], "0/84")
        self.assertEqual(verdict["exceeded"]["G4 M3"], "0/21")
        self.assertEqual(verdict["exceeded"]["G4 M3c"], "0/21")
        self.assertEqual(verdict["exceeded"]["G4 M4"], "0/8")
        self.assertEqual(verdict["compileCounts"]["ArithmeticLoop_10"]["baseline"]["M1Jit"], "不适用")

    def test_partial_run_is_labelled_and_others_marked_not_executed(self) -> None:
        verdict = self.expect(0, "G1")
        self.assertEqual(verdict["scope"], "仅 G1")
        self.assertEqual(verdict["gates"]["G4"], "未执行")

    # 不通过与证据不足 ------------------------------------------------------
    def test_gate_failure_returns_one(self) -> None:
        self.scale("FunctionFanOut_12x600", "eager-host", "M2StableMs", 1.10)
        verdict = self.expect(1)
        self.assertEqual(verdict["gates"]["G1"], rules.FAIL)

    def test_failure_of_any_m3_scenario_and_m4_item_is_reported(self) -> None:
        self.scale("CollectionList_10k", "adaptive", "M3ExecuteMs", 1.5)
        for row in self.data.m4:
            if (row["Load"], row["Format"], row["Policy"]) == ("循环 5 万次", ".o8c", "Adaptive"):
                row["Ms"] *= 1.2
        verdict = self.expect(1)
        self.assertEqual((verdict["exceeded"]["G4 M3"], verdict["exceeded"]["G4 M4"]), ("1/21", "1/8"))

    def test_point_estimate_within_limit_but_wide_interval_is_insufficient(self) -> None:
        self.scale("FunctionFanOut_12x600", "eager-host", "M2StableMs", 1.30, range(4))
        verdict = self.expect(2, "G1")
        item = next(i for i in verdict["items"] if i["status"] != rules.PASS)
        self.assertFalse(item["exceeded"])
        self.assertEqual(item["status"], rules.INSUFFICIENT)

    def test_failure_outranks_insufficient(self) -> None:
        self.scale("FunctionFanOut_12x600", "eager-host", "M2StableMs", 1.30, range(4))
        self.scale("ArithmeticLoop_50k", "eager-host", "M2StableMs", 1.30)
        self.expect(1, "G1")

    def test_cold_script_compiling_fails_even_when_fast(self) -> None:
        self.data.rows("SmallCalls_40", "adaptive")[3]["M1Jit"] = [counters("Adaptive")] * 20 + [counters("Adaptive", 1)]
        self.assertEqual(self.expect(1)["gates"]["G3"], rules.FAIL)

    def test_observe_allocation_and_repeated_compilation_fail(self) -> None:
        for row in self.data.rows("ExceptionDense_1k", "observe"):
            row["M2AllocatedBytes"] = [600] * 21
        self.data.rows("ReceiverPhases_9k", "tier2")[0]["M2JitAfter"] = counters("Adaptive", 2)
        verdict = self.expect(1)
        self.assertEqual((verdict["gates"]["G2"], verdict["gates"]["G6"]), (rules.FAIL, rules.FAIL))

    def test_soak_retention_and_allocation_growth_fail(self) -> None:
        self.data.soak["tier2", "fixed"]["rows"][30][6] = 1
        rows = self.data.soak["adaptive", "rotating"]["rows"]
        for index, row in enumerate(rows):
            row[2] += max(0, index - 30) * 100_000
        verdict = self.expect(1)
        failed = {i["name"] for i in verdict["items"] if i["status"] == rules.FAIL}
        self.assertEqual(failed, {"M5 tier2/fixed 滞留虚拟机", "M5 adaptive/rotating 每轮分配"})

    def failed(self, verdict: dict) -> set[str]:
        return {i["name"] for i in verdict["items"] if i["status"] == rules.FAIL}

    def test_soak_host_leak_fails_even_when_every_vm_is_collected(self) -> None:
        # 宿主对象、模块目录、DSL 目录任一滞留，且只在一个采样点出现，都不通过。
        for column in ("alive_hosts", "alive_catalogs", "alive_dsl"):
            with self.subTest(column=column):
                row = self.data.soak["adaptive", "fixed"]["rows"][40]
                row[gates.SOAK_COLUMNS.index(column)] = 1
                self.assertEqual(self.failed(self.expect(1, "G7")), {"M5 adaptive/fixed 滞留宿主"})
                row[gates.SOAK_COLUMNS.index(column)] = 0

    def split(self, key: tuple[str, str], scenario: str, call: int, *values: tuple[int, int], sample: int = 30) -> None:
        """把某一段某负载第 call 次调用的记录换成给定的 (字节, 次数)。"""
        calls = self.data.soak[key]["calls"]
        index = next(i for i, c in enumerate(calls) if c[:3] == [sample, scenario, call])
        calls[index:index + 1] = [[sample, scenario, call, size, count] for size, count in values]

    def test_allocation_shared_with_eager_passes_and_is_reported(self) -> None:
        verdict = self.expect(0, "G7")
        items = [i for i in verdict["items"] if i["name"].endswith("逐次新增分配")]
        self.assertEqual(len(items), 16)
        self.assertEqual({i["status"] for i in items}, {rules.PASS})
        self.assertTrue(any("1284512～1284512 B，Eager 1284512～1284512 B" in i["detail"] for i in items))

    def test_single_added_allocation_fails_even_when_other_calls_save_more(self) -> None:
        # 120 万次热调用中一次多 24 B；同段同序号另一次少 24 B，总量与平均完全不变。
        self.split(("tier2", "rotating"), "SmallCalls_10", 33, (488, 1), (512, 249), (536, 1))
        verdict = self.expect(1, "G7")
        self.assertEqual(self.failed(verdict), {"M5 tier2/rotating SmallCalls_10 逐次新增分配"})
        detail = next(i["detail"] for i in verdict["items"] if i["status"] == rules.FAIL)
        self.assertIn("中 1 次多于对照", detail)
        self.assertIn("第 30 段第 33 次调用，536 B，对照 512 B", detail)

    def test_eager_outlier_or_other_position_does_not_excuse_added_allocation(self) -> None:
        # Eager 在同一序号偶发 536 B、在其他序号与其他负载更大，都不能放行候选的 536 B。
        self.split(("eager", "fixed"), "SmallCalls_10", 33, (512, 250), (536, 1), sample=7)
        self.split(("eager", "fixed"), "SmallCalls_10", 34, (900, 251))
        self.split(("adaptive", "fixed"), "SmallCalls_10", 33, (512, 250), (536, 1))
        self.assertEqual(self.failed(self.expect(1, "G7")), {"M5 adaptive/fixed SmallCalls_10 逐次新增分配"})

    def test_reference_is_matched_by_mode_and_call_position(self) -> None:
        # Eager 的某一序号恒为 900 B：同模式同序号的候选可到 900 B，其他模式或序号不行。
        for call in self.data.soak["eager", "fixed"]["calls"]:
            if call[1:3] == ["SmallCalls_10", 33]:
                call[3] = 900
        self.split(("adaptive", "fixed"), "SmallCalls_10", 33, (900, 251))
        self.expect(0, "G7")
        self.split(("adaptive", "rotating"), "SmallCalls_10", 33, (900, 251))
        self.split(("tier2", "fixed"), "SmallCalls_10", 34, (900, 251))
        self.assertEqual(self.failed(self.expect(1, "G7")),
                         {f"M5 {name} SmallCalls_10 逐次新增分配" for name in ("adaptive/rotating", "tier2/fixed")})

    def test_warm_call_allocation_is_not_judged(self) -> None:
        self.split(("adaptive", "fixed"), "ReceiverPhases_9k", 20, (128_872, 251))
        self.expect(0, "G7")
        self.split(("adaptive", "fixed"), "ReceiverPhases_9k", 21, (128_872, 251))
        self.expect(1, "G7")

    def test_eager_lifecycle_stays_reference_only(self) -> None:
        self.data.soak["eager", "fixed"]["rows"][40][gates.SOAK_COLUMNS.index("alive_hosts")] = 1
        verdict = self.expect(0, "G7")
        self.assertEqual({(i["gate"], i["name"]) for i in verdict["items"] if i["status"] == rules.FAIL},
                         {("参考", "M5 eager/fixed 滞留宿主")})

    # 显式 G4 arm（shared-osr） --------------------------------------------
    def test_g4_arm_default_and_shared_osr_definitions(self) -> None:
        self.assertEqual(rules.comparisons("G4")[0][2], "adaptive")
        self.assertNotIn("shared-osr", rules.required_arms(["G4"]))
        self.assertEqual(rules.soak_required(), rules.SOAK_REQUIRED)
        g4 = rules.comparisons("G4", "shared-osr")
        self.assertEqual({rule[2] for rule in g4}, {"shared-osr"})
        self.assertEqual({rule[3] for rule in g4}, {"eager"})
        self.assertEqual(len(g4), 3 + 1 + 21 * 2)
        self.assertEqual(len([r for r in rules.comparisons("G3", "shared-osr") if r[2] == "shared-osr"]), 6)
        self.assertEqual(len([r for r in rules.comparisons("G3", "shared-osr") if r[2] == "adaptive"]), 6)
        self.assertEqual(rules.soak_required("shared-osr"), (*rules.SOAK_REQUIRED, "shared-osr"))

    def test_shared_osr_explicit_arm_covers_g3_g4_g7(self) -> None:
        self.data.enable_shared_osr()
        verdict = self.expect(0, "G3,G4,G7", ["--g4-arm", "shared-osr"])
        self.assertEqual({gate: verdict["gates"][gate] for gate in ("G3", "G4", "G7")},
                         {"G3": rules.PASS, "G4": rules.PASS, "G7": rules.PASS})
        self.assertEqual((verdict["exceeded"]["G4 M1"], verdict["exceeded"]["G4 M2"]), ("0/1", "0/3"))
        self.assertEqual((verdict["exceeded"]["G4 M3"], verdict["exceeded"]["G4 M3c"]), ("0/21", "0/21"))
        self.assertEqual(verdict["exceeded"]["G4 M4"], "0/8")
        names = {i["name"] for i in verdict["items"]}
        self.assertIn("ArithmeticLoop_10 首次执行零编译", names)
        self.assertIn("ArithmeticLoop_10 shared-osr 首次执行零编译", names)
        self.assertTrue(any("SharedOsr/Eager" in name for name in names))
        self.assertTrue(any(name.startswith("M5 shared-osr/fixed ") and name.endswith("逐次新增分配")
                            for name in names))
        self.assertTrue(any(name.startswith("M5 shared-osr/rotating ") and name.endswith("逐次新增分配")
                            for name in names))

    def test_shared_osr_missing_data_or_actual_markers_is_nonzero(self) -> None:
        self.data.enable_shared_osr()
        full = list(self.data.samples)
        self.data.samples = [r for r in full if not (r["Scenario"] == "SingleLongLoop_1M" and r["Policy"] == "shared-osr")]
        self.expect(3, "G4", ["--g4-arm", "shared-osr"])
        self.data.samples = full
        target = next(r for r in self.data.samples
                      if r["Scenario"] == "SingleLongLoop_1M" and r["Policy"] == "shared-osr")
        original = target["Diagnostics"]
        for replacement in (
                None, "Adaptive attempts=0 ok=0 compileMs=0 delegates=0 adopted=0 osr=0 []",
                "Adaptive policy=adaptive attempts=0 ok=0 compileMs=0 delegates=0 adopted=0 osr=1 []"):
            target["Diagnostics"] = replacement
            self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        target["Diagnostics"] = original
        target["M2JitAfter"] = counters("Eager")
        self.expect(4, "G4", ["--g4-arm", "shared-osr"])

    def test_shared_osr_cannot_be_disguised_as_adaptive(self) -> None:
        self.data.enable_shared_osr()
        self.data.run["arms"]["shared-osr"]["policy"] = "adaptive"
        self.data.reidentify("run", self.data.samples)
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertTrue(any("shared-osr" in message for message in verdict["mismatches"]))
        self.data.run["arms"]["shared-osr"]["policy"] = "shared-osr"
        self.data.reidentify("run", self.data.samples)
        for row in self.data.samples:
            if row["Policy"] == "shared-osr":
                row["Policy"] = "adaptive"
        self.expect(3, "G4", ["--g4-arm", "shared-osr"])

    def test_shared_osr_over_threshold_and_g3_zero_compile_fail(self) -> None:
        self.data.enable_shared_osr()
        self.scale("SingleLongLoop_1M", "shared-osr", "M1FirstMs", 1.20)
        verdict = self.expect(1, "G4", ["--g4-arm", "shared-osr"])
        self.assertEqual(verdict["gates"]["G4"], rules.FAIL)
        self.assertEqual(verdict["exceeded"]["G4 M1"], "1/1")
        for row in self.data.m4:
            if (row["Load"], row["Format"], row["Policy"]) == ("循环 5 万次", ".o8c", "SharedOsr"):
                row["Ms"] *= 1.20
        verdict = self.expect(1, "G4", ["--g4-arm", "shared-osr"])
        self.assertEqual(verdict["exceeded"]["G4 M4"], "1/8")
        self.data.rows("SmallCalls_40", "shared-osr")[0]["M1Jit"] = [counters("Adaptive")] * 20 + \
            [counters("Adaptive", 1)]
        verdict = self.expect(1, "G3", ["--g4-arm", "shared-osr"])
        self.assertEqual(verdict["gates"]["G3"], rules.FAIL)

    def test_shared_osr_g3_threshold_is_original_rule(self) -> None:
        self.data.enable_shared_osr()
        self.scale("ArithmeticLoop_10", "shared-osr", "M1FirstMs", 1.20)
        verdict = self.expect(1, "G3", ["--g4-arm", "shared-osr"])
        self.assertEqual(verdict["gates"]["G3"], rules.FAIL)

    def test_shared_osr_g7_added_soak_failure_is_nonzero(self) -> None:
        self.data.enable_shared_osr()
        self.split(("shared-osr", "fixed"), "SmallCalls_10", 33, (512, 250), (536, 1))
        verdict = self.expect(1, "G7", ["--g4-arm", "shared-osr"])
        self.assertEqual(self.failed(verdict), {"M5 shared-osr/fixed SmallCalls_10 逐次新增分配"})

    def test_shared_osr_g7_missing_required_soak_is_invalid(self) -> None:
        self.data.enable_shared_osr()
        for key in (("shared-osr", "rotating"), ("tier2", "rotating")):
            with self.subTest(key=key):
                saved = self.data.soak.pop(key)
                self.expect(3, "G7", ["--g4-arm", "shared-osr"])
                self.data.soak[key] = saved

    def test_shared_osr_soak_wrong_actual_mode_is_mismatch(self) -> None:
        self.data.enable_shared_osr()
        for row in self.data.soak["shared-osr", "fixed"]["segments"]:
            row[3] = "adaptive"
        self.expect(4, "G7", ["--g4-arm", "shared-osr"])
        self.data.soak["shared-osr", "fixed"]["segments"] = [
            [*row[:3], "shared-osr", *row[4:]] for row in self.data.soak["shared-osr", "fixed"]["segments"]]
        self.data.soak["shared-osr", "fixed"]["manifest"]["PolicyMarker"] = "adaptive"
        self.expect(4, "G7", ["--g4-arm", "shared-osr"])

    def test_shared_osr_m4_requires_distinct_registered_build(self) -> None:
        self.data.enable_shared_osr()
        shared = copy.deepcopy(self.data.builds["SharedOsr"])
        self.data.builds["SharedOsr"].pop("defaultPolicy")
        self.data.reidentify("m4_run", self.data.m4)
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertTrue(any("默认策略" in message for message in verdict["mismatches"]))
        self.data.builds["SharedOsr"].update(shared)
        self.data.reidentify("m4_run", self.data.m4)
        self.data.builds["SharedOsr"]["dll"] = self.data.builds["Adaptive"]["dll"]
        self.data.builds["SharedOsr"]["dlls"] = dict(self.data.builds["Adaptive"]["dlls"])
        self.data.reidentify("m4_run", self.data.m4)
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertTrue(any("DLL 身份" in message for message in verdict["mismatches"]))
        self.data.builds["SharedOsr"].update(shared)
        self.data.reidentify("m4_run", self.data.m4)
        for row in self.data.m4:
            if row["Policy"] == "SharedOsr":
                row["Policy"] = "Adaptive"
        self.expect(3, "G4", ["--g4-arm", "shared-osr"])

    def test_m4_fake_default_policy_labels_and_off_claimed_as_shared_osr_rejected(self) -> None:
        self.data.enable_shared_osr()
        pristine = copy.deepcopy(self.data.builds)
        for claimed in ("Off", "Adaptive", "Eager"):
            with self.subTest(claimed=claimed):
                # 拿另一份真实 DLL 改挂 SharedOsr 标签并自报 SharedOsr：实物读取与哈希身份都必须拒绝。
                forged = copy.deepcopy(pristine[claimed])
                forged["defaultPolicy"] = "SharedOsr"
                self.data.builds["SharedOsr"] = forged
                self.data.sync_m4_builds()
                verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
                messages = "\n".join(verdict["mismatches"])
                self.assertIn("实际默认策略", messages)
                self.data.builds = copy.deepcopy(pristine)
                self.data.sync_m4_builds()
        # 不同目录、独立哈希、真实标记为 Adaptive 的假 SharedOsr 产物同样拒绝。
        self.data.build("SharedOsr", "Adaptive", "c0", self.data.candidate_source, "Old8Lang.App.dll",
                        directory_name="FakeSharedOsr", default_policy="SharedOsr")
        self.data.builds["SharedOsr"]["vmDefaultPolicy"] = "Adaptive"
        self.data.sync_m4_builds()
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertTrue(any("实际默认策略" in message or "vmDefaultPolicy" in message
                            for message in verdict["mismatches"]))
        # 同一真实 DLL 复制到不同目录（同哈希）也不能冒充另一策略。
        self.data.builds = copy.deepcopy(pristine)
        self.data.build("SharedOsr", "Eager", "c0", self.data.candidate_source, "Old8Lang.App.dll",
                        directory_name="CopiedEager", default_policy="SharedOsr",
                        vm_bytes=Path(pristine["Eager"]["dll"]).with_name(gate_identity.VM_DLL_NAME).read_bytes())
        self.data.builds["SharedOsr"]["vmDefaultPolicy"] = "Eager"
        self.data.sync_m4_builds()
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertIn("Old8Lang.VirtualMachine.dll 摘要", "\n".join(verdict["mismatches"]))

    def test_missing_vm_dll_and_fake_marker_metadata_rejected(self) -> None:
        self.data.enable_shared_osr()
        vm_dll = Path(self.data.builds["SharedOsr"]["dll"]).with_name(gate_identity.VM_DLL_NAME)
        original = vm_dll.read_bytes()
        vm_dll.unlink()
        verdict = self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        self.assertIn("缺少 Old8Lang.VirtualMachine.dll", "\n".join(verdict["mismatches"]))
        vm_dll.write_bytes(original)
        vm_dll.write_text(f"{FAKE_VM_PREFIX}\n")
        self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        vm_dll.write_text(f"{FAKE_VM_PREFIX}NotAPolicy\n")
        self.expect(4, "G4", ["--g4-arm", "shared-osr"])
        vm_dll.write_bytes(original)
        self.expect(0, "G3,G4,G7", ["--g4-arm", "shared-osr"])

    def test_missing_vm_dll_and_same_hash_identity_in_m4_collect(self) -> None:
        self.data.enable_shared_osr()
        builds, out = self.data.root / "builds.json", self.data.root / "collect-m4"
        builds.write_text(json.dumps(self.data.builds))
        vm_dll = Path(self.data.builds["SharedOsr"]["dll"]).with_name(gate_identity.VM_DLL_NAME)
        saved = vm_dll.read_bytes()
        vm_dll.unlink()
        with mock.patch.object(gate_sampling, "environment", return_value=ENVIRONMENT), \
                contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()), \
                mock.patch.object(sys, "argv", [
                    "x", "--builds", str(builds), "--out", str(out), "--runs", "1",
                    "--arms", "Off,Adaptive,Eager,SharedOsr"]):
            self.assertEqual(m4_end_to_end.main(), 4)
        vm_dll.write_bytes(saved)
        self.assertTrue(gate_identity.same_build_identity(
            {"dll": "a", "dlls": {gate_identity.VM_DLL_NAME: "h"}},
            {"dll": "b", "dlls": {gate_identity.VM_DLL_NAME: "h"}}))
        self.assertTrue(gate_identity.same_build_identity(
            {"dll": "a", "dlls": {}}, {"dll": "b", "dlls": {gate_identity.VM_DLL_NAME: "h"}}))

    # 数据无效 ------------------------------------------------------------
    def test_soak_old_format_or_missing_evidence_is_invalid(self) -> None:
        for key in (("adaptive", "rotating"), ("eager", "rotating")):
            self.check_unusable_evidence(self.data.soak[key])

    def check_unusable_evidence(self, soak: dict) -> None:
        original = copy.deepcopy(soak)
        for name, change in {
            "旧主表": {"header": gates.SOAK_COLUMNS[:8], "rows": [row[:8] for row in original["rows"]]},
            "列名不同": {"header": [*gates.SOAK_COLUMNS[:-1], "alive_plugins"]},
            "列序不同": {"call_header": gates.SOAK_CALL_COLUMNS[::-1]},
            "没有采样段文件": {"segments": None},
            "没有逐次分配文件": {"calls": None},
            "逐次分配文件为空": {"calls": []},
            "缺一个序号": {"calls": original["calls"][:-1]},
            "重复一行": {"calls": [*original["calls"], original["calls"][-1]]},
            "截断行": {"calls": [*original["calls"][:-1], original["calls"][-1][:3]]},
            "没有完成清单": {"manifest": None},
        }.items():
            with self.subTest(name):
                soak.update(copy.deepcopy(change))
                self.assertEqual(self.expect(3, "G7")["gates"]["G7"], rules.INVALID)
                soak.update(copy.deepcopy(original))
        self.expect(0, "G7")

    def test_soak_inconsistent_evidence_is_invalid(self) -> None:
        soak = self.data.soak["tier2", "fixed"]
        for table, column, value in (
                ("rows", "hosts_created", 3), ("rows", "hosts_checked", 0), ("rows", "alive_hosts", "nan"),
                ("rows", "alive_hosts", -1), ("rows", "alive_catalogs", 0.5), ("rows", "alive_dsl", 10_000),
                ("segments", "vms", 250), ("segments", "vms", 0), ("segments", "scenario", "Other"),
                ("segments", "spec", ""), ("segments", "spec", "changed"), ("segments", "hot_compiles", 1),
                ("segments", "hot_delegates", ""), ("calls", "scenario", "Other"), ("calls", "call", 41),
                ("calls", "bytes", -24), ("calls", "bytes", "nan"), ("calls", "bytes", ""), ("calls", "count", 250),
                ("calls", "count", 252), ("calls", "count", 0)):
            with self.subTest(table=table, column=column, value=value):
                columns = {"rows": gates.SOAK_COLUMNS, "segments": gates.SOAK_SEGMENT_COLUMNS,
                           "calls": gates.SOAK_CALL_COLUMNS}[table]
                row = soak[table][20]
                original, row[columns.index(column)] = row[columns.index(column)], value
                self.assertEqual(self.expect(3, "G7")["gates"]["G7"], rules.INVALID)
                row[columns.index(column)] = original

    def test_soak_without_any_compiled_hot_call_is_invalid(self) -> None:
        for row in self.data.soak["tier2", "fixed"]["segments"][:4]:
            row[-1] = 0
        self.expect(3, "G7")

    def test_missing_short_or_interrupted_eager_reference_invalidates_candidates(self) -> None:
        eager = self.data.soak["eager", "fixed"]
        rows = eager["rows"]
        for change in ({"rows": rows[:59]}, {"rows": [[row[0] / 2, *row[1:]] for row in rows]},
                       {"receipt": {**eager["receipt"], "ExitCode": None}}, None):
            with self.subTest(change=change and list(change)):
                original = dict(eager)
                if change is None:
                    del self.data.soak["eager", "fixed"]
                else:
                    eager.update(change)
                verdict = self.expect(3, "G7")
                invalid = {i["name"] for i in verdict["items"] if i["gate"] == "G7" and i["status"] == rules.INVALID}
                self.assertEqual(invalid, {f"M5 {policy}/fixed 逐次新增分配" for policy in rules.SOAK_REQUIRED})
                eager.update(original)

    def test_missing_scenario_policy_or_process(self) -> None:
        full = self.data.samples
        for missing in (lambda r: r["Scenario"] == "ReceiverPhases_9k", lambda r: r["Policy"] == "baseline",
                        lambda r: (r["Scenario"], r["Policy"], r["ProcessIndex"]) == ("SmallCalls_10", "eager-host", 9)):
            with self.subTest():
                self.data.samples = [row for row in full if not missing(row)]
                self.expect(3, "G1")

    def test_duplicate_sample(self) -> None:
        self.data.samples.append(copy.deepcopy(self.data.samples[0]))
        self.expect(3, "G1")

    def test_illegal_numbers(self) -> None:
        for value in (None, math.nan, math.inf, "1.0", 0, -1.0, True):
            with self.subTest(value=value):
                data = self.data.rows("ArithmeticLoop_10", "eager-host")[0]
                original, data["M2StableMs"] = data["M2StableMs"], [value] + [1.0] * 20
                self.expect(3, "G1")
                data["M2StableMs"] = original

    def test_too_few_rounds_or_processes(self) -> None:
        self.data.rows("ArithmeticLoop_10", "baseline")[0]["M1FirstMs"].pop()
        self.expect(3, "G1")

    def test_registered_process_count_below_minimum(self) -> None:
        plan = self.data.plan("m1-m3", ["baseline", "candidate"], self.data.arms, rules.SCENARIOS, 5,
                              self.data.run["parameters"])
        self.data.run = plan
        self.data.samples = [{**r, "RunId": plan["id"]} for r in self.data.samples if r["ProcessIndex"] < 5]
        self.expect(3, "G1")

    def test_wrong_result_and_failed_process(self) -> None:
        row = self.data.rows("ArithmeticLoop_10", "eager-host")[0]
        row["Result"] = 46
        verdict = self.expect(3, "G1")
        self.assertIn(("语义", rules.FAIL), {(i["gate"], i["status"]) for i in verdict["items"]})
        row["Result"], row["ExitCode"] = 45, 134
        self.expect(3, "G1")

    def test_missing_counters_and_fabricated_baseline_zero(self) -> None:
        row = self.data.rows("ArithmeticLoop_10", "eager-host")[0]
        original, row["M3Jit"] = row["M3Jit"], None
        self.expect(3, "G1")
        row["M3Jit"] = original
        self.data.rows("ArithmeticLoop_10", "baseline")[0]["M1Jit"] = [counters("Eager")] * 21
        self.expect(3, "G1")

    def test_external_load_over_limit(self) -> None:
        self.data.rows("ArithmeticLoop_10", "baseline")[0]["ExternalCpu"] = 61
        self.expect(3, "G1")

    def test_m4_gap_and_wrong_output(self) -> None:
        full = self.data.m4
        self.data.m4 = [r for r in full if (r["Load"], r["Format"]) != ("短脚本 10 次循环", ".o8c")]
        self.expect(3)
        self.data.m4 = [r for r in full if r["ProcessIndex"] != 14 or r["Policy"] != "Eager"]
        self.expect(3)
        self.data.m4 = [{**full[15], "ResultOk": False} if i == 15 else r for i, r in enumerate(full)]
        self.expect(3)

    def test_soak_interrupted_short_or_missing(self) -> None:
        soak = self.data.soak["tier2", "rotating"]
        rows = soak["rows"]
        soak["rows"], soak["receipt"]["ExitCode"] = rows[:12], None
        self.expect(3)
        soak["rows"], soak["receipt"]["ExitCode"] = rows[:59], 0
        self.expect(3)
        soak["rows"] = [[row[0] / 2, *row[1:]] for row in rows]
        self.expect(3)
        del self.data.soak["tier2", "rotating"]
        self.expect(3)

    def test_empty_or_unregistered_samples(self) -> None:
        self.data.samples = []
        self.expect(3, "G1")
        folder = self.data.root / "legacy"
        folder.mkdir()
        (folder / "samples.json").write_text("[]")
        with mock.patch.object(sys, "argv", ["gates.py", "--gates", "G1", "--run", str(folder)]), \
                contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(gates.main(), 3)

    # 身份不符 ------------------------------------------------------------
    def test_changed_dll(self) -> None:
        Path(self.data.builds["candidate"]["dll"]).write_text("rebuilt")
        self.expect(4, "G1")

    def test_soak_reference_must_be_a_matching_real_eager_run(self) -> None:
        pristine = copy.deepcopy(self.data.soak)
        key = ("eager", "rotating")

        def column(table: str, index: int, value: object):
            def change() -> None:
                for row in self.data.soak[key][table]:
                    row[index] = value if index != 2 else f"{value}-{row[1]}"
            return change

        def manifest(**values: object):
            return lambda: self.data.soak[key]["manifest"].update(values)

        other = copy.deepcopy(self.data.builds["candidate"])
        other["digests"]["implementation"] = "i1"
        for name, change in {
            "实际不是 Eager": column("segments", 3, "adaptive"),
            "负载或调用规格不同": column("segments", 2, "other"),
            "清单属于另一次采样": manifest(RunId="other"),
            "清单策略不同": manifest(Policy="adaptive"),
            "清单模式不同": manifest(Mode="fixed"),
            "另一台机器": manifest(Machine="other"),
            "机器标识缺失": manifest(Machine=""),
            "运行时不同": manifest(Runtime="other"),
            "执行的程序集不同": manifest(Assemblies={"Old8Lang.Benchmarks.dll": "0"}),
            "证据写完后被改动": manifest(Files={}),
            "登记的策略不同": lambda: self.data.reregister(key, arms={"adaptive": {"build": "candidate", "policy": "adaptive"}}),
            "登记名与策略不同": lambda: self.data.reregister(key, arms={"eager": {"build": "candidate", "policy": "adaptive"}}),
            "登记的模式不同": lambda: self.data.reregister(key, scenarios=["fixed"]),
            "采样参数不同": lambda: self.data.reregister(key, parameters={"seconds": 3600, "samples": 60}),
            "构建不同": lambda: self.data.reregister(key, builds={"candidate": other}),
            "环境不同": lambda: self.data.reregister(key, environment={**ENVIRONMENT, "cpu": "其他"}),
        }.items():
            with self.subTest(name):
                change()
                verdict = self.expect(4, "G7")
                self.assertNotIn(rules.PASS, {i["status"] for i in verdict["items"]
                                             if i["name"].endswith("/rotating 逐次新增分配")})
                self.data.soak = copy.deepcopy(pristine)

    def test_candidate_result_cannot_stand_in_for_eager(self) -> None:
        # 把候选长测改名充当 Eager：回执改了策略，登记、清单与实际编译模式都对不上。
        fake = copy.deepcopy(self.data.soak["adaptive", "fixed"])
        fake["receipt"]["Policy"] = "eager"
        self.data.soak["eager", "fixed"] = fake
        self.expect(4, "G7")

    def test_mixed_run_outranks_everything(self) -> None:
        self.data.rows("ArithmeticLoop_10", "eager-host")[0]["RunId"] = "other"
        self.data.samples.pop()
        self.scale("FunctionFanOut_12x600", "eager-host", "M2StableMs", 1.5)
        self.expect(4)

    def test_edited_registration(self) -> None:
        self.data.run["processes"] = 9
        self.expect(4, "G1")

    def test_source_digest_or_commit_differs_from_worktree(self) -> None:
        for current in ({"commit": "c0", "digests": {"implementation": "changed", "measurement": "m0"}},
                        {"commit": "c1", "digests": {"implementation": "i0", "measurement": "m0"}}):
            with mock.patch.object(gates, "source_identity", return_value=current):
                self.expect(4, "G1", ["--root", str(self.data.root)])
        same = {"commit": "c0", "digests": {"implementation": "i0", "measurement": "m0"}}
        with mock.patch.object(gates, "source_identity", return_value=same):
            self.expect(0, "G1", ["--root", str(self.data.root)])

    def test_wrong_default_policy_and_attribution_parameters(self) -> None:
        row = self.data.rows("ArithmeticLoop_10", "eager-host")[0]
        original, row["M2JitAfter"] = row["M2JitAfter"], counters("Adaptive")
        self.expect(4, "G1")
        row["M2JitAfter"] = original
        plan = self.data.plan("m1-m3", ["baseline", "candidate"], self.data.arms, rules.SCENARIOS, 10,
                              {**self.data.run["parameters"], "stableWarmupCalls": 300})
        self.data.run = plan
        self.data.samples = [{**r, "RunId": plan["id"]} for r in self.data.samples]
        self.expect(4, "G1")

    def test_environment_differs_between_runs(self) -> None:
        plan = {k: v for k, v in self.data.m4_run.items() if k != "id"} | {"environment": {**ENVIRONMENT, "cpu": "其他"}}
        plan["id"] = gate_sampling.run_id(plan)
        self.data.m4_run = plan
        self.data.m4 = [{**r, "RunId": plan["id"]} for r in self.data.m4]
        self.expect(4)

    def test_resume_rejects_other_builds_parameters_and_unregistered_samples(self) -> None:
        out = self.data.root / "resume"
        plan = {k: v for k, v in self.data.run.items() if k not in ("id", "environment")}
        with mock.patch.object(gate_sampling, "environment", return_value=ENVIRONMENT), \
                contextlib.redirect_stderr(io.StringIO()):
            first = gate_sampling.open_run(out, plan)
            self.assertEqual(gate_sampling.open_run(out, plan), first)
            for changed in ({"processes": 11}, {"parameters": {}}):
                with self.assertRaises(SystemExit) as stopped:
                    gate_sampling.open_run(out, {**plan, **changed})
                self.assertEqual(stopped.exception.code, 4)
            legacy = self.data.root / "old"
            legacy.mkdir()
            (legacy / "samples.json").write_text("[]")
            with self.assertRaises(SystemExit) as stopped:
                gate_sampling.open_run(legacy, plan)
            self.assertEqual(stopped.exception.code, 4)
            Path(self.data.builds["baseline"]["dll"]).write_text("rebuilt")
            with self.assertRaises(SystemExit) as stopped:
                gate_sampling.open_run(self.data.root / "fresh", plan)
            self.assertEqual(stopped.exception.code, 4)

    # 采样过程 ------------------------------------------------------------
    def collect(self, module: object, arguments: list[str], loads: list[float], **patches: object) -> tuple[int, Path]:
        """以替身进程和给定的外部负载序列运行采样脚本，返回退出码与输出目录。"""
        builds, out = self.data.root / "builds.json", self.data.root / f"collect-{module.__name__}"
        builds.write_text(json.dumps(self.data.builds))
        sequence = iter(loads)
        with mock.patch.object(gate_sampling, "environment", return_value=ENVIRONMENT), \
                mock.patch.object(gate_sampling, "external_cpu", side_effect=lambda _: next(sequence, 10.0)), \
                mock.patch.multiple(module, **patches), contextlib.redirect_stdout(io.StringIO()), \
                contextlib.redirect_stderr(io.StringIO()), \
                mock.patch.object(sys, "argv", ["x", "--builds", str(builds), "--out", str(out), *arguments]):
            try:
                return module.main(), out
            except SystemExit as stopped:
                return stopped.code, out

    def test_sampler_rotates_order_and_keeps_discarded_samples(self) -> None:
        arguments = ["--processes", "2", "--arms", "baseline,eager-host", "--filter", "SmallCalls_10"]
        # 首次放行时空闲，采样期间升到 90，应作废并重测。
        code, out = self.collect(isolated_recheck, arguments, [10.0, 90.0],
                                 measure=lambda dll, name, policy, index, _: (0, {"Scenario": name}, ""))
        self.assertEqual(code, 0)
        rows = json.loads((out / "samples.json").read_text())
        self.assertEqual([r["Policy"] for r in rows], ["baseline", "eager-host", "eager-host", "baseline"])
        self.assertTrue(all(r["RunId"] and r["ExternalCpu"] <= 60 for r in rows))
        self.assertEqual([r["Reason"] for r in json.loads((out / "discarded.json").read_text())], ["外部负载超限"])

    def test_sampler_stops_on_child_failure_timeout_or_busy_machine(self) -> None:
        arguments = ["--processes", "1", "--arms", "baseline", "--filter", "SmallCalls_10"]
        for child, expected in ((134, 3), (124, 124)):
            code, out = self.collect(isolated_recheck, arguments, [], measure=lambda *_: (child, None, "失败"))
            self.assertEqual(code, expected)
            self.assertFalse((out / "samples.json").exists())
        busy = self.collect(isolated_recheck, [*arguments, "--max-wait", "0"], [90.0], measure=lambda *_: (0, {}, ""))
        self.assertEqual(busy[0], 3)

    def test_m4_sampler_stops_on_wrong_output(self) -> None:
        def compiled(command: list[str], **_: object) -> subprocess.CompletedProcess:
            Path(command[-1]).write_text("image")
            return subprocess.CompletedProcess(command, 0, "", "")

        wrong = {"Ms": 1.0, "ExitCode": 0, "ResultOk": False, "Error": "RESULT=1"}
        with mock.patch.object(subprocess, "run", side_effect=compiled):
            code, out = self.collect(m4_end_to_end, ["--runs", "1"], [], launch=lambda *_: wrong)
        self.assertEqual(code, 3)
        self.assertFalse((out / "m4-samples.json").exists())

    def test_m4_sampler_requires_real_shared_osr_registration_and_records_policy(self) -> None:
        self.data.enable_shared_osr()
        self.data.builds["SharedOsr"].pop("defaultPolicy")
        code, out = self.collect(m4_end_to_end, ["--runs", "1", "--arms", "Off,Adaptive,Eager,SharedOsr"], [],
                                 launch=lambda *_: None)
        self.assertEqual(code, 4)
        self.assertFalse((out / "m4-samples.json").exists())
        self.data.builds["SharedOsr"]["defaultPolicy"] = "SharedOsr"

        def compiled(command: list[str], **_: object) -> subprocess.CompletedProcess:
            Path(command[-1]).write_text("image")
            return subprocess.CompletedProcess(command, 0, "", "")

        with mock.patch.object(subprocess, "run", side_effect=compiled):
            code, out = self.collect(m4_end_to_end, ["--runs", "1", "--arms", "Off,Adaptive,Eager,SharedOsr"], [],
                                     launch=lambda *_: {"Ms": 1.0, "ExitCode": 0, "ResultOk": True})
        self.assertEqual(code, 0)
        run = json.loads((out / "run.json").read_text())
        self.assertEqual(run["arms"]["SharedOsr"], {"build": "SharedOsr", "policy": "SharedOsr"})
        rows = json.loads((out / "m4-samples.json").read_text())
        self.assertEqual({row["Policy"] for row in rows}, {"Off", "Adaptive", "Eager", "SharedOsr"})

    def test_register_requires_physical_policy_marker_and_commit_match(self) -> None:
        def register(label: str, dll: str, extra: list[str], commit: str = "c0",
                     project_commit: str | None = None) -> tuple[int, Path]:
            builds = self.data.root / f"builds-{len(list(self.data.root.glob('builds-*.json')))}.json"
            builds.unlink(missing_ok=True)
            identity = {
                "root": str(self.data.root), "commit": project_commit or commit,
                "digests": {"implementation": "i0", "measurement": "m0"}, "counts": {}}
            arguments = ["gate_identity.py", "register", "--builds", str(builds), "--label", label,
                         "--dll", dll, "--root", str(self.data.root), "--commit", commit, *extra]
            with mock.patch.object(gate_identity, "source_identity", return_value=identity), \
                    contextlib.redirect_stdout(io.StringIO()), \
                    contextlib.redirect_stderr(io.StringIO()), \
                    mock.patch.object(sys, "argv", arguments):
                code = gate_identity.main()
            return code, builds

        candidate = self.data.builds["candidate"]["dll"]
        code, builds = register("candidate", candidate, [])
        self.assertEqual(code, 0)
        entry = json.loads(builds.read_text())["candidate"]
        self.assertEqual(entry["vmDefaultPolicy"], "Eager")
        self.assertEqual(register("candidate", candidate, ["--default-policy", "SharedOsr"])[0], 4)
        self.assertEqual(register("candidate", candidate, [], commit="c1", project_commit="c0")[0], 4)
        self.assertEqual(register("candidate", candidate, [], commit="c0", project_commit="c1")[0], 4)
        self.data.build("SharedOsr", "Off", "c0", self.data.candidate_source, "Old8Lang.App.dll",
                        directory_name="OffAsShared", default_policy="SharedOsr")
        fake_shared = self.data.builds["SharedOsr"]["dll"]
        self.assertEqual(register("SharedOsr", fake_shared, ["--default-policy", "SharedOsr"])[0], 4)
        self.data.build("SharedOsr2", "SharedOsr", "c0", self.data.candidate_source, "Old8Lang.App.dll",
                        directory_name="RealSharedOsr", default_policy="SharedOsr")
        real_shared = self.data.builds["SharedOsr2"]["dll"]
        self.assertEqual(register("SharedOsr", real_shared, ["--default-policy", "SharedOsr"])[0], 0)
        baseline = self.data.builds["baseline"]["dll"]
        self.assertEqual(register("baseline", baseline, [], commit="c0")[0], 4)
        self.assertEqual(register("baseline", baseline, [], commit=rules.G1_BASELINE_COMMIT,
                                  project_commit=rules.G1_BASELINE_COMMIT)[0], 0)
        missing = self.data.root / "missing-vm"
        missing.mkdir()
        dll = missing / "Old8Lang.App.dll"
        dll.write_text("app")
        self.assertEqual(register("Eager", str(dll), ["--default-policy", "Eager"])[0], 4)
        empty = self.data.root / "empty-marker"
        empty.mkdir()
        dll = empty / "Old8Lang.App.dll"
        dll.write_text("app")
        (empty / gate_identity.VM_DLL_NAME).write_text(f"{FAKE_VM_PREFIX}\n")
        self.assertEqual(register("Eager", str(dll), ["--default-policy", "Eager"])[0], 4)

    def test_verify_source_commit_rejects_product_changes_and_missing_commit(self) -> None:
        root = self.data.root / "baseline-git"
        root.mkdir()
        subprocess.run(["git", "init", "-q", str(root)], check=True)
        subprocess.run(["git", "-C", str(root), "config", "user.email", "test@example.com"], check=True)
        subprocess.run(["git", "-C", str(root), "config", "user.name", "Test"], check=True)
        product = root / "Old8Lang.VirtualMachine" / "Foo.cs"
        product.parent.mkdir()
        product.write_text("old")
        measurement = root / "Old8Lang.Benchmarks" / "Harness.cs"
        measurement.parent.mkdir()
        measurement.write_text("old")
        subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
        subprocess.run(["git", "-C", str(root), "commit", "-q", "-m", "base"], check=True)
        head = subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip()
        self.assertEqual(ORIGINAL_VERIFY_SOURCE(root, head), [])
        measurement.write_text("new")
        self.assertEqual(ORIGINAL_VERIFY_SOURCE(root, head), [])
        product.write_text("changed")
        problems = ORIGINAL_VERIFY_SOURCE(root, head)
        self.assertTrue(any("Old8Lang.VirtualMachine/Foo.cs" in item for item in problems))
        self.assertTrue(ORIGINAL_VERIFY_SOURCE(root, "0" * 40))
        self.assertTrue(ORIGINAL_VERIFY_SOURCE(root, None))

    def test_vm_policy_marker_parser_rejects_non_pe_and_reads_no_marker_from_non_assembly(self) -> None:
        fake = self.data.root / "fake.dll"
        fake.write_text(f"{FAKE_VM_PREFIX}SharedOsr\n")
        with self.assertRaises(vm_policy_marker.MetadataError):
            vm_policy_marker.inspect_assembly(fake)
        with self.assertRaises(vm_policy_marker.MetadataError):
            vm_policy_marker.inspect_assembly(self.data.root / "does-not-exist.dll")

    # 外层执行 ------------------------------------------------------------
    def steps(self, steps: list[dict]) -> tuple[int, dict]:
        plan, out = self.data.root / "steps.json", self.data.root / "steps"
        plan.write_text(json.dumps(steps))
        code = subprocess.run([sys.executable, str(HERE / "run_steps.py"), "--plan", str(plan), "--out", str(out)],
                              capture_output=True).returncode
        return code, json.loads((out / "steps-result.json").read_text())

    def test_steps_keep_first_failure_and_time_out_separately(self) -> None:
        def step(name: str, code: str, timeout: int = 20, **extra: object) -> dict:
            return {"name": name, "timeout": timeout, "command": [sys.executable, "-c", code], **extra}

        code, result = self.steps([
            step("ok", "pass"), step("slow", "import time; time.sleep(60)", 1), step("bad", "raise SystemExit(3)"),
            step("after", "print('仍会执行')"), step("blocked", "pass", requires=["bad"])])
        self.assertEqual(code, 124)
        self.assertEqual([s["code"] for s in result["steps"]], [0, 124, 3, 0, None])
        self.assertEqual(result["steps"][-1]["status"], "未执行")

    def test_blocked_step_alone_is_not_success(self) -> None:
        self.assertEqual(self.steps([{"name": "a", "timeout": 5, "command": ["true"], "requires": ["missing"]}])[0], 3)

    # 统计口径 ------------------------------------------------------------
    def test_interval_uses_exact_order_statistics(self) -> None:
        self.assertEqual(rules.median_interval([float(i) for i in range(1, 11)])[:2], (2.0, 9.0))
        self.assertEqual(rules.median_interval([float(i) for i in range(1, 21)])[:2], (6.0, 15.0))
        self.assertLess(rules.median_interval([1.0] * 5)[2], 0.95)

    def test_small_reference_uses_absolute_allowance(self) -> None:
        self.assertAlmostEqual(rules.allowed_ratio(0.001, 0.05), 6.0)
        self.assertEqual(rules.allowed_ratio(0.05, 0.05), 1.05)
        self.assertEqual(rules.allowed_ratio(0.001, -0.5), 0.5)

    def test_exit_priority(self) -> None:
        statuses = [rules.INVALID, rules.FAIL, rules.INSUFFICIENT, rules.PASS]
        self.assertEqual(rules.exit_code(statuses, ["x"]), 4)
        self.assertEqual([rules.exit_code(statuses[i:], []) for i in range(4)], [3, 1, 2, 0])
        self.assertEqual(rules.exit_code([], []), 3)


if __name__ == "__main__":
    unittest.main()
