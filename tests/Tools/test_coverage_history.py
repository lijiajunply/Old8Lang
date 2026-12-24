#!/usr/bin/env python3
"""coverage_history.py 的回归测试：在临时 Git 仓库中验证历史不变量、失败即拒绝与 CI 接线。"""
from __future__ import annotations

import copy
import dataclasses
import json
import os
import re
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import coverage_history as history  # noqa: E402
import scenario_coverage as coverage  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
REASON = "原维度拆分为两个更具体的名称，要求不变"


def git(root: Path, *args: str) -> str:
    env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
    env |= {"GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
    return subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "-C", str(root), *args],
        capture_output=True, text=True, check=True, env=env).stdout.strip()


def entry(entry_id: str, dimensions: list[str], **extra) -> dict:
    return {"id": entry_id, "applicableDimensions": dimensions, "excludedDimensions": {}, **extra}


class HistoryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name).resolve()
        self.root = self.base / "repo"
        self.root.mkdir()
        git(self.root, "init", "-q", "-b", "master")
        self.data = {
            "syntax": {"entries": [
                entry("SYN-A", ["normal", "negative", "scope"], ebnfRules=["ruleA", "shared"]),
                entry("SYN-B", ["normal", "odd"], ebnfRules=["shared"]),
            ]},
            "api": {"entries": [
                entry("API-A", ["normal", "boundary"], implClass="AlphaFunction", implFile="src/Alpha.cs", name="Alpha"),
            ]},
            "ledger": {"description": "", "retired": {}, "supplementary": {}, "registered": {
                "SYN-A": ["negative", "normal", "scope"], "SYN-B": ["normal", "odd"], "API-A": ["boundary", "normal"]}},
            "gaps": {"gaps": ["API-A:boundary", "SYN-A:negative", "SYN-A:scope"]},
        }
        self.data["syntax"]["entries"][1]["excludedDimensions"]["odd"] = "该形态在语义上不存在，没有可执行写法"
        self.write_source("Alpha")
        (self.root / "README").write_text("before", encoding="utf-8")
        git(self.root, "add", "README")
        git(self.root, "commit", "-q", "-m", "before anchor")
        self.anchor = self.commit("anchor")
        self.rules = {"ruleA", "shared"}
        self.statuses: dict[str, str] = {}

    # ---- 辅助

    def write_source(self, name: str) -> None:
        path = self.root / "src" / "Alpha.cs"
        path.parent.mkdir(exist_ok=True)
        path.write_text(f'class AlphaFunction {{ string Name => "{name}"; }}', encoding="utf-8")

    def write(self) -> None:
        for key, relative in history.FILES.items():
            path = self.root / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(self.data[key], ensure_ascii=False), encoding="utf-8")

    def commit(self, message: str) -> str:
        self.write()
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "--allow-empty", "-m", message)
        return git(self.root, "rev-parse", "HEAD")

    def load(self, root: Path | None = None):
        return history.load_history(root or self.root, self.anchor, 3)

    def check(self) -> list[str]:
        """以内存中的当前数据（不必提交）与历史比较。"""
        d = self.data
        return history.validate(
            self.load(), set(d["gaps"]["gaps"]), d["syntax"], d["api"], d["ledger"], self.rules, self.root, self.statuses)

    def entry(self, entry_id: str) -> dict:
        return next(e for k in ("syntax", "api") for e in self.data[k]["entries"] if e["id"] == entry_id)

    def drop(self, scenario_id: str) -> None:
        entry_id, dimension = scenario_id.split(":")
        self.entry(entry_id)["applicableDimensions"].remove(dimension)
        self.data["gaps"]["gaps"].remove(scenario_id)

    def add(self, scenario_id: str, status: str = coverage.COVERED) -> None:
        entry_id, dimension = scenario_id.split(":")
        self.entry(entry_id)["applicableDimensions"].append(dimension)
        self.data["ledger"]["registered"][entry_id].append(dimension)
        self.statuses[scenario_id] = status

    def add_api(self, entry_id: str, **implementation) -> None:
        self.data["api"]["entries"].append(entry(entry_id, ["normal"], **implementation))
        self.data["ledger"]["registered"][entry_id] = ["normal"]

    def retire_entry(self, *entry_ids: str) -> None:
        """只改数据文件：删除整个入口及其缺口，并登记为特性移除。"""
        for key in ("syntax", "api"):
            self.data[key]["entries"] = [e for e in self.data[key]["entries"] if e["id"] not in entry_ids]
        self.data["gaps"]["gaps"] = [g for g in self.data["gaps"]["gaps"] if g.split(":")[0] not in entry_ids]
        for entry_id in entry_ids:
            for dimension in self.data["ledger"]["registered"][entry_id]:
                self.data["ledger"]["retired"][f"{entry_id}:{dimension}"] = {
                    "kind": "feature_removed", "reason": "该写法已从语言中删除，解析器不再接受"}

    def assert_blocked(self, *needles: str) -> None:
        errors = self.check()
        for needle in needles:
            self.assertTrue(any(needle in e for e in errors), f"缺少 {needle!r}，实际 {errors}")

    def assert_history_error(self, needle: str, root: Path | None = None, anchor: str | None = None) -> None:
        with self.assertRaises(history.HistoryError) as caught:
            history.load_history(root or self.root, anchor or self.anchor, 3)
        self.assertIn(needle, str(caught.exception))

    # ---- 历史不可用：一律失败

    def test_not_a_repository(self):
        plain = self.base / "plain"
        plain.mkdir()
        self.assert_history_error("不是可用的 Git 工作树", plain)

    def test_subdirectory_of_another_repository(self):
        self.assert_history_error("不是 Git 工作树的根目录", self.root / "src")

    def test_shallow_clone(self):
        self.commit("later")
        shallow = self.base / "shallow"
        git(self.base, "clone", "-q", "--depth", "1", self.root.as_uri(), str(shallow))
        self.assert_history_error("浅克隆", shallow)

    def test_missing_anchor(self):
        self.assert_history_error("找不到锚点提交", anchor="0" * 40)

    def test_head_without_anchor(self):
        # 压缩合并后锚点对象仍在，但不再是 HEAD 的祖先。
        git(self.root, "checkout", "-q", "-b", "squashed", f"{self.anchor}~1")
        self.commit("squashed copy")
        self.assert_history_error("HEAD 不包含锚点提交")

    def test_file_deleted_or_corrupt_in_history(self):
        git(self.root, "rm", "-q", history.FILES["gaps"])
        git(self.root, "commit", "-q", "-m", "delete baseline")
        self.assert_history_error(f"缺少 {history.FILES['gaps']}")
        self.data["gaps"] = {"gaps": 3}
        self.commit("corrupt baseline")
        git(self.root, "reset", "-q", "--soft", self.anchor)
        git(self.root, "commit", "-q", "-m", "corrupt only")
        self.assert_history_error("无法解析")

    def test_unexpected_anchor_size(self):
        with self.assertRaises(history.HistoryError):
            history.load_history(self.root, self.anchor, 4)

    def test_replace_refs_are_ignored(self):
        self.data["gaps"]["gaps"].append("SYN-A:forged")
        forged = self.commit("forged")
        git(self.root, "reset", "-q", "--hard", self.anchor)
        git(self.root, "replace", self.anchor, forged)
        self.assertEqual(3, len(self.load()[0].gaps))

    def test_real_repository_anchor_is_valid(self):
        states = history.load_history(REPO)
        self.assertEqual(history.ANCHOR, states[0].commit)
        self.assertEqual(history.ANCHOR_GAPS, len(states[0].gaps))

    # ---- 绕过方式：必须拦截

    def test_baseline_growth(self):
        self.add("SYN-A:fresh", coverage.GAP)
        self.data["gaps"]["gaps"].append("SYN-A:fresh")
        self.assert_blocked("缺口基线只减不增，SYN-A:fresh")

    def test_baseline_growth_is_blocked_even_if_committed_first(self):
        # 先把缺口移出并提交，再加回来：锚点中有它，但之后的历史中已经没有。
        self.data["gaps"]["gaps"].remove("SYN-A:scope")
        self.commit("shrink")
        self.data["gaps"]["gaps"].append("SYN-A:scope")
        self.commit("grow back")
        self.assert_blocked("缺口基线只减不增，SYN-A:scope")

    def test_dimension_erased_everywhere(self):
        self.drop("SYN-A:scope")
        self.data["ledger"]["registered"]["SYN-A"].remove("scope")
        self.assert_blocked("维度台账只增不减，SYN-A:scope")

    def test_registered_after_anchor_cannot_be_erased(self):
        self.add("SYN-A:later")
        self.commit("register")
        self.entry("SYN-A")["applicableDimensions"].remove("later")
        self.data["ledger"]["registered"]["SYN-A"].remove("later")
        self.assert_blocked("维度台账只增不减，SYN-A:later")

    def test_new_exemption(self):
        for reason in ("", "x", "由其他用例覆盖", "这一维度在语义上确实不存在，无法构造"):
            with self.subTest(reason=reason):
                self.entry("SYN-A")["excludedDimensions"] = {"scope": reason}
                self.assert_blocked("豁免只减不增，SYN-A:scope")

    def test_rewritten_exemption_reason(self):
        self.entry("SYN-B")["excludedDimensions"]["odd"] = "该场景由共享入口的其他用例覆盖"
        self.assert_blocked("豁免理由无效: SYN-B:odd")
        self.entry("SYN-B")["excludedDimensions"]["odd"] = "语言没有这种写法，解析阶段即报错"
        self.assertEqual([], self.check())

    def test_blank_reason_is_rejected_without_history(self):
        self.entry("SYN-B")["excludedDimensions"]["odd"] = " "
        errors = coverage.validate_catalogs(self.data["syntax"], self.data["api"], None)
        self.assertTrue(any("SYN-B:odd 的豁免理由为空或过短" in e for e in errors), errors)

    def test_retired_needs_verifiable_evidence(self):
        self.drop("SYN-A:scope")
        # 原有维度即使有通过的用例，也不能拿来充当替代。
        self.statuses = {"SYN-A:normal": coverage.COVERED, "SYN-B:normal": coverage.COVERED}
        invalid = [
            "", "由其他用例覆盖", "共享入口已经覆盖，不需要单独的用例",
            {"kind": "not_applicable", "reason": REASON},
            {"kind": "replaced", "reason": REASON},
            {"kind": "replaced", "by": [], "reason": REASON},
            {"kind": "replaced", "by": ["SYN-A:normal"], "reason": ""},
            {"kind": "replaced", "by": ["SYN-A:normal"], "reason": "该维度由 normal 用例覆盖即可"},
            {"kind": "replaced", "by": ["SYN-A:normal"], "reason": REASON},
            {"kind": "replaced", "by": ["SYN-A:absent"], "reason": REASON},
            {"kind": "replaced", "by": ["SYN-B:normal"], "reason": REASON},
            {"kind": "feature_removed", "reason": "该写法已从语言中删除，解析器不再接受"},
        ]
        for record in invalid:
            with self.subTest(record=record):
                self.data["ledger"]["retired"] = {"SYN-A:scope": record}
                self.assert_blocked("撤销记录无效: SYN-A:scope")

    def test_replacement_must_be_covered_and_used_once(self):
        self.add("SYN-A:split", coverage.GAP)
        self.drop("SYN-A:scope")
        record = {"kind": "replaced", "by": ["SYN-A:split"], "reason": REASON}
        self.data["ledger"]["retired"] = {"SYN-A:scope": record}
        self.assert_blocked("替代维度没有通过的用例")
        self.statuses["SYN-A:split"] = coverage.COVERED
        self.drop("SYN-A:negative")
        self.data["ledger"]["retired"]["SYN-A:negative"] = copy.deepcopy(record)
        self.assert_blocked("已用于替代 SYN-A:negative")

    def test_retired_record_is_immutable(self):
        self.test_legitimate_replacement()
        self.commit("retire")
        self.data["ledger"]["retired"]["SYN-A:scope"]["reason"] += "（改写）"
        self.assert_blocked("撤销记录不得修改或删除: SYN-A:scope")
        self.data["ledger"]["retired"] = {}
        self.assert_blocked("撤销记录不得修改或删除: SYN-A:scope")

    def test_removed_feature_must_be_gone(self):
        reason = "该写法已从语言中删除，解析器不再接受"
        self.data["syntax"]["entries"] = [self.entry("SYN-B")]
        self.data["api"]["entries"] = []
        self.data["gaps"]["gaps"] = []
        self.data["ledger"]["retired"] = {
            s: {"kind": "feature_removed", "reason": reason}
            for s in ("SYN-A:normal", "SYN-A:negative", "SYN-A:scope", "API-A:normal", "API-A:boundary")}
        self.assert_blocked("SYN-A:scope（EBNF 仍有规则 ruleA）", "API-A:boundary（实现仍在 src/Alpha.cs）")
        # 语法规则与实现都删除后放行。
        self.rules = {"shared"}
        (self.root / "src" / "Alpha.cs").unlink()
        self.assertEqual([], self.check())

    def test_unlocated_implementation_is_not_treated_as_removed(self):
        # 包装类不含入口名、struct、复合类名都要能定位；登记的文件或类在历史中找不到时一律拦截。
        source = self.root / "src" / "Wrappers.cs"
        source.write_text(
            "class WrapIndexOfMethod : ListIndexOfMethod { }\npublic readonly record struct ClockValue(long Ticks);", encoding="utf-8")
        self.add_api("API-WRAP", implClass="WrapIndexOfMethod", implFile="src/Wrappers.cs", name="IndexOf")
        self.add_api("API-STRUCT", implClass="ClockValue / TimeValues", implFile="src/Wrappers.cs", name="ClockValue")
        self.add_api("API-STALE", implClass="WrapIndexOfMethod", implFile="src/Missing.cs", name="IndexOf")
        self.add_api("API-FOLDER", implClass="WrapIndexOfMethod", implFile="src/", name="IndexOf")
        self.add_api("API-NOFILE", implClass="WrapIndexOfMethod", name="IndexOf")
        self.add_api("API-NOCLASS", implClass="AbsentMethod", implFile="src/Wrappers.cs", name="IndexOf")
        self.commit("register")
        self.retire_entry("API-WRAP", "API-STRUCT", "API-STALE", "API-FOLDER", "API-NOFILE", "API-NOCLASS")
        unlocated = (
            "API-STALE:normal（实现文件 src/Missing.cs 不在历史提交", "API-FOLDER:normal（实现文件 src/ 不在历史提交",
            "API-NOFILE:normal（实现文件 未登记 不在历史提交", "API-NOCLASS:normal（src/Wrappers.cs 未声明 AbsentMethod")
        self.assert_blocked(
            "API-WRAP:normal（实现仍在 src/Wrappers.cs）", "API-STRUCT:normal（实现仍在 src/Wrappers.cs）", *unlocated)
        # 源码真正删除后，能定位的放行，不能定位的仍然拦截。
        source.unlink()
        self.assert_blocked(*unlocated)
        self.assertEqual(len(unlocated), len(self.check()))

    def test_registration_rewritten_before_removal(self):
        # 第一次提交把专属规则转给别的入口、把实现改成不存在的名称，第二次再删除入口。
        self.entry("SYN-A")["ebnfRules"] = ["shared", "ghostRule"]
        self.entry("SYN-B")["ebnfRules"] = ["shared", "ruleA"]
        self.entry("API-A").update(implClass="GhostFunction", implFile="src/Ghost.cs", ebnfRules=["ghostRule"])
        self.commit("rewrite registration")
        self.retire_entry("SYN-A", "API-A")
        self.assert_blocked("SYN-A:scope（EBNF 仍有规则 ruleA）", "API-A:boundary（实现仍在 src/Alpha.cs）")
        self.commit("remove entries")
        self.assert_blocked("SYN-A:scope（EBNF 仍有规则 ruleA）", "API-A:boundary（实现仍在 src/Alpha.cs）")

    def test_exclusive_rule_added_before_removal(self):
        # 只有共享规则或没有规则的入口，先追加一条不存在的专属规则再删除，仍无法证明已移除。
        self.data["syntax"]["entries"].append(entry("SYN-EMPTY", ["normal"], ebnfRules=[]))
        self.data["ledger"]["registered"]["SYN-EMPTY"] = ["normal"]
        self.commit("register")
        self.entry("SYN-B")["ebnfRules"].append("ghostRule")
        self.entry("SYN-EMPTY")["ebnfRules"].append("otherGhostRule")
        self.commit("add ghost rules")
        self.retire_entry("SYN-B", "SYN-EMPTY")
        blocked = [f"{s}（最早的登记没有专属 EBNF 规则" for s in ("SYN-B:normal", "SYN-B:odd", "SYN-EMPTY:normal")]
        self.assert_blocked(*blocked)
        self.commit("remove entries")
        self.assert_blocked(*blocked)

    def test_renamed_implementation_is_still_present(self):
        (self.root / "src" / "Alpha.cs").unlink()
        (self.root / "src" / "Beta.cs").write_text('class BetaFunction { string Name => "Alpha"; }', encoding="utf-8")
        self.entry("API-A").update(implClass="BetaFunction", implFile="src/Beta.cs")
        self.commit("rename implementation")
        self.retire_entry("API-A")
        self.assert_blocked("API-A:boundary（实现仍在 src/Beta.cs）")

    def test_real_catalog_entries_cannot_be_retired(self):
        # 仍在清单中的入口都有实现或规则，只改数据文件不能把它们登记为已移除。
        states = history.load_history(REPO)
        rules = coverage.ebnf_rules((REPO / "Docs" / "Old8Lang.ebnf").read_text(encoding="utf-8"))
        ids = [e["id"] for key in ("syntax", "api")
               for e in json.loads((REPO / history.FILES[key]).read_text(encoding="utf-8"))["entries"]]
        self.assertTrue(ids)
        self.assertEqual([], [i for i in ids if history._still_present(states, i, rules, REPO) is None])
        # 假设其后有提交把每个语法入口的规则都换成不存在的专属规则，结论不变。
        syntax = {i: e for i, e in states[-1].entries.items() if "ebnfRules" in e}
        self.assertTrue(syntax)
        forged = {i: {**e, "ebnfRules": [f"ghost_{i}"]} for i, e in syntax.items()}
        states.append(dataclasses.replace(states[-1], commit="f" * 40, entries={**states[-1].entries, **forged}))
        self.assertEqual([], [i for i in syntax if history._still_present(states, i, rules, REPO) is None])

    # ---- 合法变更：不得误报

    def test_method_removed_from_shared_class(self):
        source = self.root / "src" / "MathLib.cs"
        source.write_text("static class MathLib { void Keep() { } void Drop() { } }", encoding="utf-8")
        self.add_api("API-KEEP", implClass="MathLib", implFile="src/MathLib.cs", name="Keep")
        self.add_api("API-DROP", implClass="MathLib", implFile="src/MathLib.cs", name="Drop")
        self.commit("register")
        self.retire_entry("API-DROP")
        self.assert_blocked("API-DROP:normal（实现仍在 src/MathLib.cs）")
        source.write_text("static class MathLib { void Keep() { } }", encoding="utf-8")
        self.assertEqual([], self.check())

    def test_unchanged(self):
        self.assertEqual([], self.check())

    def test_shrinking_and_new_covered_dimension(self):
        self.data["gaps"]["gaps"].remove("SYN-A:scope")
        self.add("SYN-A:added")
        self.data["syntax"]["entries"].append(entry("SYN-C", ["normal"], ebnfRules=["ruleC"]))
        self.data["ledger"]["registered"]["SYN-C"] = ["normal"]
        self.assertEqual([], self.check())

    def test_exemption_removed(self):
        self.entry("SYN-B")["excludedDimensions"] = {}
        self.assertEqual([], self.check())

    def test_legitimate_replacement(self):
        self.drop("SYN-A:scope")
        self.add("SYN-A:scope_block")
        self.add("SYN-A:scope_function")
        self.data["ledger"]["retired"] = {
            "SYN-A:scope": {"kind": "replaced", "by": ["SYN-A:scope_block", "SYN-A:scope_function"], "reason": REASON}}
        self.assertEqual([], self.check())

    def test_parallel_branches_merge(self):
        # 两个分支各补一个缺口，另有一个早于锚点的旧分支合入。
        git(self.root, "checkout", "-q", "-b", "old", f"{self.anchor}~1")
        (self.root / "OLD").write_text("old", encoding="utf-8")
        git(self.root, "add", "OLD")
        git(self.root, "commit", "-q", "-m", "old work")
        git(self.root, "checkout", "-q", "master")
        original = copy.deepcopy(self.data)
        git(self.root, "checkout", "-q", "-b", "left")
        self.data["gaps"]["gaps"].remove("SYN-A:scope")
        self.commit("left")
        git(self.root, "checkout", "-q", "-b", "right", self.anchor)
        self.data = copy.deepcopy(original)
        self.data["gaps"]["gaps"].remove("SYN-A:negative")
        self.commit("right")
        git(self.root, "merge", "-q", "-s", "ours", "--no-commit", "left", "old")
        self.data["gaps"]["gaps"] = ["API-A:boundary"]
        self.commit("merge")
        self.assertEqual([], self.check())
        # 合并时保留任一侧已移除的缺口，同样属于基线增长。
        self.data["gaps"]["gaps"] = ["API-A:boundary", "SYN-A:scope"]
        self.assert_blocked("缺口基线只减不增，SYN-A:scope")


class WiringTests(unittest.TestCase):
    """门禁必须真正被测试脚本与 CI 调用。"""

    def test_runner_invokes_history_and_self_test(self):
        text = (REPO / "tests" / "Tools" / "run_tests.py").read_text(encoding="utf-8")
        self.assertIn('for script in ("coverage_history.py", "test_coverage_history.py"):', text)
        command = text[text.index("report_cmd = ["):text.index("report = subprocess.run(report_cmd")]
        self.assertIn('"--self-test"', command)

    def test_workflows_use_full_history(self):
        gated = 0
        for path in sorted((REPO / ".github" / "workflows").glob("*.yml")):
            text = path.read_text(encoding="utf-8")
            jobs = re.split(r"^  (?=[\w-]+:\s*$)", text[text.index("\njobs:") + 1:], flags=re.M)
            for job in jobs:
                runs = [line for line in job.splitlines() if "run_tests.py" in line and "--profile default" in line]
                if not runs:
                    continue
                gated += 1
                self.assertRegex(job, r"actions/checkout@\S+\n\s+with:\n\s+fetch-depth: 0\b", f"{path.name} 须取完整历史")
                self.assertFalse(any("--skip-conformance-report" in line or "--project " in line for line in runs), path.name)
        self.assertGreaterEqual(gated, 3)


if __name__ == "__main__":
    unittest.main()
