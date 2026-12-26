#!/usr/bin/env python3
"""coverage_history.py 的回归测试：在临时 Git 仓库中验证历史不变量、失败即拒绝与 CI 接线。"""
from __future__ import annotations

import copy
import dataclasses
import json
import os
import re
import stat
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


class HistoryRepository(unittest.TestCase):
    """临时仓库与登记数据的共用准备，不含测试。"""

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


class HistoryTests(HistoryRepository):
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

    def test_fixed_commit_history_does_not_follow_head(self):
        # 固定提交模式只读 Git 对象：HEAD 指向无锚点分支且工作树脏时，结果只由显式 head 决定。
        self.data["gaps"]["gaps"].remove("SYN-A:scope")
        target = self.commit("shrink at target")
        target_data = copy.deepcopy(self.data)
        self.retire_entry("API-A")
        (self.root / "src" / "Alpha.cs").unlink()
        removed_commit = self.commit("remove api at commit")
        removed_data = copy.deepcopy(self.data)

        # 切到不包含锚点的分支并破坏工作树文件。
        git(self.root, "checkout", "-q", "-b", "unrelated", f"{self.anchor}~1")
        (self.root / "UNRELATED").write_text("x", encoding="utf-8")
        git(self.root, "add", "UNRELATED")
        git(self.root, "commit", "-q", "-m", "unrelated head")
        (self.root / history.FILES["gaps"]).parent.mkdir(parents=True, exist_ok=True)
        (self.root / history.FILES["gaps"]).write_text("{corrupt", encoding="utf-8")
        (self.root / "src" / "Alpha.cs").unlink(missing_ok=True)

        states = history.load_history(self.root, self.anchor, 3, head=target)
        self.assertEqual(target, states[-1].commit)
        self.assertEqual(frozenset({"API-A:boundary", "SYN-A:negative"}), states[-1].gaps)

        # 工作树已删 src/Alpha.cs，但固定提交 target 中实现仍在，必须拒绝按 feature_removed 撤销。
        forged = copy.deepcopy(target_data)
        forged["api"]["entries"] = []
        forged["gaps"]["gaps"] = [g for g in forged["gaps"]["gaps"] if not g.startswith("API-A:")]
        forged["ledger"]["retired"]["API-A:normal"] = {
            "kind": "feature_removed", "reason": "该写法已从语言中删除，解析器不再接受"}
        forged["ledger"]["retired"]["API-A:boundary"] = {
            "kind": "feature_removed", "reason": "该写法已从语言中删除，解析器不再接受"}
        errors = history.validate(
            states, set(forged["gaps"]["gaps"]), forged["syntax"], forged["api"], forged["ledger"],
            self.rules, self.root, self.statuses, head=target)
        self.assertTrue(any("实现仍在 src/Alpha.cs" in item for item in errors), errors)

        # 反向验证：工作树重新放回 src/Alpha.cs，固定提交 removed_commit 已删除实现，仍应通过。
        self.write_source("Alpha")
        removed_states = history.load_history(self.root, self.anchor, 3, head=removed_commit)
        self.assertEqual(
            [],
            history.validate(
                removed_states, set(removed_data["gaps"]["gaps"]), removed_data["syntax"],
                removed_data["api"], removed_data["ledger"], self.rules, self.root, self.statuses,
                head=removed_commit),
        )

        # 缺失提交或不包含锚点的提交必须拒绝。
        with self.assertRaisesRegex(history.HistoryError, "找不到目标提交"):
            history.load_history(self.root, self.anchor, 3, head="1" * 40)
        with self.assertRaisesRegex(history.HistoryError, "不包含锚点提交"):
            history.load_history(self.root, self.anchor, 3, head=f"{self.anchor}~1")

    def test_fixed_commit_rewritten_exemption_reason(self):
        # 已提交候选（或基线后的中间提交）改写豁免理由为禁止措辞时，固定 head 校验不能自我放行。
        self.entry("SYN-B")["excludedDimensions"]["odd"] = "该场景由共享入口的其他用例覆盖"
        bad_commit = self.commit("rewrite exemption reason")
        states = history.load_history(self.root, self.anchor, 3, head=bad_commit)
        errors = history.validate(
            states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
            self.data["ledger"], self.rules, self.root, self.statuses, head=bad_commit)
        self.assertTrue(any("豁免理由无效: SYN-B:odd" in e for e in errors), errors)

        # 中间提交改写后，后续提交保持该改写，同样必须拒绝。
        (self.root / "README").write_text("after bad rewrite", encoding="utf-8")
        later_commit = self.commit("touch readme after bad rewrite")
        later_states = history.load_history(self.root, self.anchor, 3, head=later_commit)
        later_errors = history.validate(
            later_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
            self.data["ledger"], self.rules, self.root, self.statuses, head=later_commit)
        self.assertTrue(any("豁免理由无效: SYN-B:odd" in e for e in later_errors), later_errors)

        # 改写为合法理由并提交时应放行。
        self.entry("SYN-B")["excludedDimensions"]["odd"] = "语言没有这种写法，解析阶段即报错"
        good_commit = self.commit("valid rewritten exemption reason")
        good_states = history.load_history(self.root, self.anchor, 3, head=good_commit)
        self.assertEqual(
            [],
            history.validate(
                good_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
                self.data["ledger"], self.rules, self.root, self.statuses, head=good_commit),
        )

        # 锚点即存在且全历史未改动的存量豁免理由（即便命中 ELSEWHERE_PATTERN）继续沿用，不得误杀。
        git(self.root, "checkout", "-q", "-b", "legacy-unchanged", f"{self.anchor}~1")
        self.write_source("Alpha")
        self.entry("SYN-B")["excludedDimensions"]["odd"] = "该场景由共享入口的其他用例覆盖"
        legacy_anchor = self.commit("legacy anchor")
        (self.root / "README").write_text("legacy follow-up", encoding="utf-8")
        legacy_head = self.commit("legacy unchanged commit")
        legacy_states = history.load_history(self.root, legacy_anchor, 3, head=legacy_head)
        self.assertEqual(
            [],
            history.validate(
                legacy_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
                self.data["ledger"], self.rules, self.root, self.statuses, head=legacy_head),
        )

    def test_intermediate_history_rejects_nonregular_catalog(self):
        # 锚点与最终候选提交之间的中间提交将 coverage-gaps.json 替换为 120000 符号链接（内容恰为合法 JSON），
        # 最终候选提交恢复为普通文件；加载历史必须 fail-closed。
        payload = json.dumps(self.data["gaps"], ensure_ascii=False)
        env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        oid = subprocess.run(
            ["git", "-C", str(self.root), "hash-object", "-w", "--stdin"],
            input=payload, text=True, capture_output=True, check=True, env=env,
        ).stdout.strip()
        git(self.root, "update-index", "--cacheinfo", f"120000,{oid},{history.FILES['gaps']}")
        git(self.root, "commit", "-q", "-m", "symlink catalog in intermediate commit")
        git(self.root, "checkout", "-q", self.anchor, "--", history.FILES["gaps"])
        final_commit = self.commit("restore regular catalog")

        with self.assertRaises(history.HistoryError) as caught:
            history.load_history(self.root, self.anchor, 3, head=final_commit)
        self.assertIn("不是普通文件", str(caught.exception))

    def test_intermediate_history_rejects_malformed_catalog(self):
        # 中间提交写入畸形容器/元素类型或重复 JSON 键，最终候选提交恢复合法文件，仍须 fail-closed。
        bad_ledger_retired = copy.deepcopy(self.data["ledger"])
        bad_ledger_retired["retired"] = []
        bad_syntax_excluded = copy.deepcopy(self.data["syntax"])
        bad_syntax_excluded["entries"][1]["excludedDimensions"] = {"odd": 123}
        cases = [
            ("gaps-dict", "gaps", json.dumps({"gaps": {"API-A:boundary": 1, "SYN-A:negative": 1, "SYN-A:scope": 1}})),
            ("gaps-duplicate-item", "gaps", json.dumps({"gaps": ["API-A:boundary", "API-A:boundary", "SYN-A:negative", "SYN-A:scope"]})),
            ("gaps-duplicate-key", "gaps", '{"gaps": ["API-A:boundary"], "gaps": ["API-A:boundary", "SYN-A:negative", "SYN-A:scope"]}'),
            ("retired-list", "ledger", json.dumps(bad_ledger_retired, ensure_ascii=False)),
            ("entries-dict", "api", json.dumps({"entries": {}})),
            ("excluded-nonstring", "syntax", json.dumps(bad_syntax_excluded, ensure_ascii=False)),
        ]
        for label, key, raw_text in cases:
            with self.subTest(case=label):
                git(self.root, "checkout", "-q", "--detach", self.anchor)
                (self.root / history.FILES[key]).write_text(raw_text, encoding="utf-8")
                git(self.root, "add", history.FILES[key])
                git(self.root, "commit", "-q", "-m", f"malformed {label}")
                final_commit = self.commit(f"restore after {label}")
                with self.assertRaises(history.HistoryError) as caught:
                    history.load_history(self.root, self.anchor, 3, head=final_commit)
                self.assertIn("无法解析", str(caught.exception))

    def test_fixed_commit_checks_explicit_implementation_file(self):
        # 固定 head 检查显式 implFile 时，即使文件位于 SOURCE_EXCLUDES 或后缀非 .cs/.old8，也须与工作树直接检查等价。
        excluded_path = self.root / "tests" / "HelperImpl.cs"
        excluded_path.parent.mkdir(parents=True, exist_ok=True)
        excluded_path.write_text("class HelperImpl { void Run() { } }\n", encoding="utf-8")
        non_cs_path = self.root / "src" / "HelperImpl.inc"
        non_cs_path.write_text("class IncHelperImpl { void Exec() { } }\n", encoding="utf-8")
        self.add_api("API-EXCLUDED", implClass="HelperImpl", implFile="tests/HelperImpl.cs", name="Run")
        self.add_api("API-INC", implClass="IncHelperImpl", implFile="src/HelperImpl.inc", name="Exec")
        self.commit("register outside-snapshot implementations")

        # 只删除清单并登记 feature_removed，但两个实现文件仍在固定提交中。
        self.retire_entry("API-EXCLUDED", "API-INC")
        still_present = self.commit("retire without removing files")
        states = history.load_history(self.root, self.anchor, 3, head=still_present)
        errors = history.validate(
            states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
            self.data["ledger"], self.rules, self.root, self.statuses, head=still_present)
        self.assertTrue(any("API-EXCLUDED:normal" in e and "实现仍在 tests/HelperImpl.cs" in e for e in errors), errors)
        self.assertTrue(any("API-INC:normal" in e and "实现仍在 src/HelperImpl.inc" in e for e in errors), errors)

        # 删除两个原文件但把 HelperImpl 移到其他 .cs 源文件：已删除的 API-INC 放行，搬迁的 API-EXCLUDED 仍须拦截。
        excluded_path.unlink()
        non_cs_path.unlink()
        moved_path = self.root / "src" / "MovedHelper.cs"
        moved_path.write_text("class HelperImpl { void Run() { } }\n", encoding="utf-8")
        moved_commit = self.commit("remove inc and move excluded impl")
        moved_states = history.load_history(self.root, self.anchor, 3, head=moved_commit)
        moved_errors = history.validate(
            moved_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
            self.data["ledger"], self.rules, self.root, self.statuses, head=moved_commit)
        self.assertTrue(any("API-EXCLUDED:normal" in e and "实现仍在 src/MovedHelper.cs" in e for e in moved_errors), moved_errors)
        self.assertFalse(any("API-INC:normal" in e for e in moved_errors), moved_errors)

        # 目标提交中 implFile 为非常规文件（120000 符号链接）时必须 fail-closed。
        env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        oid = subprocess.run(
            ["git", "-C", str(self.root), "hash-object", "-w", "--stdin"],
            input="src/Alpha.cs", text=True, capture_output=True, check=True, env=env,
        ).stdout.strip()
        git(self.root, "rm", "-q", "src/MovedHelper.cs")
        git(self.root, "update-index", "--add", "--cacheinfo", f"120000,{oid},tests/HelperImpl.cs")
        git(self.root, "commit", "-q", "-m", "replace implFile with symlink")
        symlink_commit = git(self.root, "rev-parse", "HEAD")
        symlink_states = history.load_history(self.root, self.anchor, 3, head=symlink_commit)
        symlink_errors = history.validate(
            symlink_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
            self.data["ledger"], self.rules, self.root, self.statuses, head=symlink_commit)
        self.assertTrue(any("API-EXCLUDED:normal" in e and "不是普通文件" in e for e in symlink_errors), symlink_errors)

        # 真正彻底删除后应放行。
        git(self.root, "rm", "-q", "--cached", "tests/HelperImpl.cs")
        clean_commit = self.commit("remove symlink and finish cleanup")
        clean_states = history.load_history(self.root, self.anchor, 3, head=clean_commit)
        self.assertEqual(
            [],
            history.validate(
                clean_states, set(self.data["gaps"]["gaps"]), self.data["syntax"], self.data["api"],
                self.data["ledger"], self.rules, self.root, self.statuses, head=clean_commit),
        )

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


VECTOR = """namespace Lib;

/// <summary>Other.ToArray 不属于 Vec。</summary>
public class Vec
{
    // ToArray 只在 Other 上
    public double Dot(Vec other) => 0;
    public override string ToString() => $"({Dot(this):F2}, {(true ? "a" : "b")})";
}

public class Other
{
    public double[] ToArray() => [];
}
"""
REGISTRY = """registry.Register(new StandardLibraryModuleDescriptor("Vector", "Lib",
[
    StandardLibraryTypeExport.NormalClass(typeof(Vec)),
    StandardLibraryTypeExport.NormalClass(typeof(Other))
]));
"""


class NeverExistedTests(HistoryRepository):
    """never_existed：只有锚点即标记、且每个历史版本都确证不存在的成员才能撤销。"""

    def setUp(self):
        super().setUp()
        self.put("lib/Vec.cs", VECTOR)
        self.put("app/Modules.cs", REGISTRY)
        self.add_member("API-FAKE", "Vec", "ToArray", phantom=True)
        self.add_member("API-REAL", "Other", "ToArray")
        self.add_member("API-LIAR", "Other", "ToArray", phantom=True)
        self.add_member("API-OBJECT", "Vec", "GetHashCode", phantom=True)
        self.add_member("API-CROSSED", "Vec", "ToArray", phantom=True, receiverOrModule="Vector.Other")
        self.anchor = self.commit("anchor")

    def put(self, relative: str, text: str) -> None:
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def add_member(self, entry_id: str, owner: str, name: str, **extra) -> None:
        self.add_api(entry_id, **{
            "callForm": "ModuleClassMethod", "receiverOrModule": f"Vector.{owner}", "name": name, "aliases": [],
            "implClass": owner, "implFile": "lib/Vec.cs", **extra})

    def retire(self, entry_id: str = "API-FAKE", member: str = "Vector.Vec.ToArray") -> None:
        self.retire_entry(entry_id)
        for record in (r for s, r in self.data["ledger"]["retired"].items() if s.startswith(f"{entry_id}:")):
            record.update(kind="never_existed", member=member, reason="清单按成员名并集生成而误收，该类从未声明此成员")

    def refused(self, needle: str, entry_id: str = "API-FAKE") -> None:
        errors = self.check()
        self.assertTrue(any(f"撤销记录无效: {entry_id}:normal" in e and needle in e for e in errors), f"缺少 {needle!r}，实际 {errors}")

    # ---- 放行

    def test_absent_member_is_accepted(self):
        self.commit("unrelated")
        self.retire()
        self.assertEqual([], self.check())
        self.commit("retire")
        self.assertEqual([], self.check())

    def test_resolvable_base_without_member_is_accepted(self):
        self.put("lib/Vec.cs", VECTOR.replace("class Vec\n", "class Vec : VecBase\n"))
        self.put("lib/VecBase.cs", "namespace Lib { public abstract class VecBase { public int Size; } }")
        self.commit("base")
        self.retire()
        self.assertEqual([], self.check())

    # ---- 资格：只看锚点

    def test_flag_added_after_anchor(self):
        self.entry("API-REAL")["phantom"] = True
        self.commit("forge flag")
        self.retire("API-REAL", "Vector.Other.ToArray")
        self.refused("没有 phantom 标记", "API-REAL")

    def test_entry_added_after_anchor(self):
        self.add_member("API-LATE", "Vec", "Missing", phantom=True)
        self.commit("late entry")
        self.retire("API-LATE", "Vector.Vec.Missing")
        self.refused("没有 phantom 标记", "API-LATE")

    def test_existing_member_despite_anchor_flag(self):
        self.retire("API-LIAR", "Vector.Other.ToArray")
        self.refused("清单仍以 API-REAL 登记该成员", "API-LIAR")
        self.retire_entry("API-REAL", "API-CROSSED")
        self.refused("Other 中出现 ToArray", "API-LIAR")

    def test_object_member(self):
        self.retire("API-OBJECT", "Vector.Vec.GetHashCode")
        self.refused("继承自 object", "API-OBJECT")

    def test_receiver_mismatch(self):
        self.retire(member="Vector.Other.ToArray")
        self.refused("member 须为锚点登记的 Vector.Vec.ToArray")
        self.retire("API-CROSSED", "Vector.Other.ToArray")
        self.refused("与实现类 Vec 不符", "API-CROSSED")

    def test_registration_rewritten(self):
        self.entry("API-FAKE")["implClass"] = "Ghost"
        self.commit("rewrite")
        self.retire()
        self.refused("被改写")

    def test_still_in_catalog(self):
        self.retire()
        self.add_member("API-COPY", "Vec", "ToArray")
        self.refused("清单仍以 API-COPY 登记该成员")
        self.data["api"]["entries"][-1]["id"] = "API-FAKE"
        self.refused("仍在清单中")

    # ---- 历史与工作树

    def test_member_present_only_in_between(self):
        self.put("lib/Vec.cs", VECTOR.replace("double Dot(", "double ToArray() => 0; public double Dot("))
        middle = self.commit("add member")
        self.put("lib/Vec.cs", VECTOR)
        self.commit("remove member")
        self.retire()
        self.refused(f"历史提交 {middle[:9]}：lib/Vec.cs 的 Vec 中出现 ToArray")

    def test_member_on_branch_forked_before_anchor(self):
        git(self.root, "checkout", "-q", "-b", "old", f"{self.anchor}~1")
        self.put("lib/Vec.cs", VECTOR.replace("double Dot(", "double ToArray() => 0; public double Dot("))
        self.put("app/Modules.cs", REGISTRY)
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "-m", "old branch")
        git(self.root, "checkout", "-q", "master")
        git(self.root, "merge", "-q", "-s", "ours", "-m", "merge", "old")
        self.retire()
        self.refused("Vec 中出现 ToArray")

    def test_member_in_worktree_only(self):
        self.retire()
        self.put("lib/Vec.cs", VECTOR.replace("double Dot(", "double @toarray() => 0; public double Dot("))
        self.refused("当前工作树：lib/Vec.cs 的 Vec 中出现 ToArray")

    def test_class_renamed_or_missing(self):
        self.put("lib/Vec.cs", VECTOR.replace("class Vec\n", "class Vector\n"))
        self.retire()
        self.refused("当前工作树：类型 Vec 没有声明")
        self.commit("rename")
        self.put("lib/Vec.cs", VECTOR)
        self.commit("rename back")
        self.refused("类型 Vec 没有声明")

    def test_class_moved(self):
        self.retire()
        (self.root / "lib" / "Vec.cs").rename(self.root / "lib" / "Moved.cs")
        self.refused("不在登记的 lib/Vec.cs")

    def test_shallow_clone_is_refused_directly(self):
        self.commit("later")
        shallow = self.base / "shallow-direct"
        git(self.base, "clone", "-q", "--depth", "1", self.root.as_uri(), str(shallow))
        with self.assertRaisesRegex(history.HistoryError, "浅克隆"):
            history._source_history(shallow, self.anchor, git(shallow, "rev-parse", "HEAD"))

    def test_missing_history_object(self):
        blob = git(self.root, "rev-parse", f"{self.anchor}:lib/Vec.cs")
        self.put("lib/Vec.cs", VECTOR + "// later\n")
        self.commit("later")
        self.retire()
        # Only the exact loose object of this test's temporary repository.
        self.assertRegex(blob, r"^[0-9a-f]{40}$")
        objects = self.root / ".git" / "objects"
        target = objects / blob[:2] / blob[2:]
        self.assertEqual(target.resolve(strict=True), target)
        self.assertTrue(target.is_relative_to(self.base.resolve(strict=True)))
        mode = target.lstat().st_mode
        self.assertTrue(stat.S_ISREG(mode))
        # Explicitly exercise a read-only loose object on every platform.
        # Windows rejects unlink of such files; POSIX permits it via the directory.
        target.chmod(mode & ~(stat.S_IWUSR | stat.S_IWGRP | stat.S_IWOTH))
        mode = target.lstat().st_mode
        self.assertFalse(mode & stat.S_IWUSR)
        if not mode & stat.S_IWUSR:
            target.chmod(mode | stat.S_IWUSR)
        self.assertTrue(target.lstat().st_mode & stat.S_IWUSR)
        target.unlink()
        self.assertFalse(target.exists())
        self.refused("无法核对源码历史")

    # ---- 源码无法确定

    def test_uncertain_sources(self):
        base = VECTOR.replace("class Vec\n", "class Vec : VecBase\n")
        cases = {
            "基类提供成员": ({"lib/Vec.cs": base, "lib/VecBase.cs": "public class VecBase { public int[] ToArray() => []; }"}, "VecBase 中出现 ToArray"),
            "隔层基类提供成员": ({"lib/Vec.cs": base, "lib/VecBase.cs": "public class VecBase : Root { }",
                         "lib/Root.cs": "public class Root { public int[] ToArray() => []; }"}, "Root 中出现 ToArray"),
            "基类在仓库外": ({"lib/Vec.cs": base}, "类型 VecBase 没有声明"),
            "泛型基类": ({"lib/Vec.cs": VECTOR.replace("class Vec\n", "class Vec : List<int>\n")}, "不是简单形式"),
            "partial": ({"lib/Vec.cs": VECTOR.replace("class Vec\n", "partial class Vec\n")}, "无法核对的修饰"),
            "特性标注": ({"lib/Vec.cs": VECTOR.replace("public class Vec\n", "[Export] public class Vec\n")}, "无法核对的修饰"),
            "重复声明": ({"lib/Copy.cs": "namespace Two; public class Vec { }"}, "有 2 处声明"),
            "嵌套类型": ({"lib/Vec.cs": VECTOR.replace("public class Vec\n", "public class Outer { public class Vec\n") + "}"}, "不是顶层类型"),
            "条件编译": ({"lib/Vec.cs": "#if EXTRA\n#endif\n" + VECTOR}, "条件编译指令"),
            "花括号不配对": ({"lib/Vec.cs": VECTOR + "}"}, "花括号不配对"),
            "字符串未结束": ({"lib/Vec.cs": VECTOR + 'class T { string S = "x; }'}, "字符串没有结束"),
            "转义标识符": ({"lib/Vec.cs": VECTOR.replace("double Dot(", "int \\u0054oArray; public double Dot(")}, "转义字符"),
            "按名称提供": ({"lib/Vec.cs": VECTOR.replace("double Dot(", 'object Get(string n) => n == "ToArray" ? 1 : 0; double Dot(')}, "Vec 中出现 ToArray"),
            "插值中的代码": ({"lib/Vec.cs": VECTOR.replace("{Dot(this):F2}", "{ToArray()}")}, "Vec 中出现 ToArray"),
            "动态成员": ({"lib/Vec.cs": VECTOR.replace("double Dot(", "object this[string name] => name; public double Dot(")}, "可能动态提供成员"),
            "C# 扩展": ({"lib/Ext.cs": "static class Ext { public static int[] ToArray(this Vec v) => []; }"}, "另有对 Vec 的引用"),
            "同文件扩展": ({"lib/Vec.cs": VECTOR + "static class Ext { public static int[] ToArray(this Vec v) => []; }"}, "另有对 Vec 的引用"),
            "同文件额外绑定": ({"lib/Vec.cs": VECTOR + 'static class E { static void R() => Bind(typeof(Vec), "ToArray", 1); }'}, "另有对 Vec 的引用"),
            "同文件别名扩展": ({"lib/Vec.cs": VECTOR.replace("namespace Lib;", "using V2 = Lib.Vec;\nnamespace Lib;")
                         + "static class Ext { public static int[] ToArray(this V2 v) => []; }"}, "另有对 Vec 的引用"),
            "同文件以文字注册": ({"lib/Vec.cs": VECTOR + 'static class E { static void R() => Bind("Lib.Vec", "ToArray"); }'}, "另有对 Vec 的引用"),
            "基类额外绑定": ({"lib/Vec.cs": base, "lib/VecBase.cs": "public class VecBase { }",
                       "app/Extra.cs": 'class E { void R() => Bind(typeof(VecBase), "ToArray"); }'}, "另有对 VecBase 的引用"),
            "语言侧扩展": ({"lib/ext.old8": "extension Vec {\n}\n"}, "声明了扩展"),
            "语言侧换行扩展": ({"lib/ext.old8": "extension\n    Vec\n{\n}\n"}, "声明了扩展"),
            "语言侧注释隔开的扩展": ({"lib/ext.old8": "extension // {\n Vec {\n}\n"}, "声明了扩展"),
            "以文字注册": ({"app/Extra.cs": 'class E { void R() => Add("Vec", "ToArray"); }'}, "另有对 Vec 的引用"),
            "额外绑定": ({"app/Extra.cs": "class E { void R() => Bind(typeof(Vec)); }"}, "另有对 Vec 的引用"),
            "重复注册": ({"app/Modules.cs": REGISTRY + REGISTRY}, "唯一注册"),
            "未注册": ({"app/Modules.cs": REGISTRY.replace("typeof(Vec)", "typeof(None)")}, "唯一注册"),
            "模块附带源码": ({"app/Modules.cs": REGISTRY.replace("]));", "], SourceCode: Extra));")}, "引用"),
        }
        self.retire()
        for title, (files, needle) in cases.items():
            with self.subTest(title):
                for relative, text in files.items():
                    self.put(relative, text)
                self.refused(needle)
                git(self.root, "checkout", "-q", "--", "lib", "app")
                git(self.root, "clean", "-q", "-fd", "lib", "app")
        self.assertEqual([], self.check())

    def test_record_structure(self):
        self.retire()
        record = self.data["ledger"]["retired"]["API-FAKE:normal"]
        for broken in ({k: v for k, v in record.items() if k != "member"}, {**record, "by": ["API-FAKE:boundary"]},
                       {**record, "member": 1}, {**record, "reason": "误收"}):
            self.data["ledger"]["retired"]["API-FAKE:normal"] = broken
            self.assert_blocked("撤销记录无效: API-FAKE:normal")

    def test_feature_removed_stays_strict(self):
        # 新类别不放宽旧规则：误收条目仍不能按特性移除撤销。
        self.retire_entry("API-FAKE")
        self.assert_blocked("API-FAKE:normal（实现仍在 lib/Vec.cs）")


class RealNeverExistedTests(unittest.TestCase):
    """用真实仓库核对已登记的 8 个误收成员，以及不得撤销的真实成员。"""

    RETIRED = {
        "API-MOD-162": "Vector.Vector2.ToArray", "API-MOD-164": "Vector.Vector2.Unit",
        "API-MOD-178": "Vector.Vector3.ToArray", "API-MOD-180": "Vector.Vector3.Unit",
        "API-MOD-183": "Vector.Vector4.Cross", "API-MOD-194": "Vector.Vector4.ToArray",
        "API-MOD-196": "Vector.Vector4.Unit", "API-MOD-199": "Vector.VectorN.Cross"}

    @classmethod
    def setUpClass(cls):
        cls.states = history.load_history(REPO)
        cls.sources = history._worktree_sources(REPO)

    def problem(self, entry_id: str, member: str, states=None) -> str | None:
        return history._once_existed(states or self.states, entry_id, member, {}, REPO, lambda: self.sources)

    def test_registered_members_are_absent(self):
        self.assertEqual(set(self.RETIRED), {i for i, e in self.states[0].entries.items() if e.get("phantom")})
        for entry_id, member in self.RETIRED.items():
            self.assertIsNone(self.problem(entry_id, member), entry_id)

    def test_extra_sources_on_real_repository_are_refused(self):
        impl = "libs/Old8LangLib/VectorLib.cs"
        text = self.sources[impl]
        cases = {
            "同文件绑定": {impl: text + '\nstatic class E { static void R() => Bind(typeof(Vector2), "ToArray", 1); }\n'},
            "同文件别名扩展": {impl: "using V2 = Old8LangLib.Vector2;\n" + text
                        + "\nstatic class E { public static double[] ToArray(this V2 v) => []; }\n"},
            "语言侧换行扩展": {"libs/extra.old8": "extension\nVector2 {\n    ToArray() { return [] }\n}\n"},
        }
        target = (impl, "Vector2", "Vector", "ToArray")
        self.assertIsNone(history.member_history.member_problem(self.sources, *target))
        for title, files in cases.items():
            with self.subTest(title):
                self.assertRegex(history.member_history.member_problem({**self.sources, **files}, *target) or "", "引用|扩展")

    def test_real_members_are_refused_even_with_forged_anchor(self):
        for entry_id, member, needle in (
                ("API-MOD-210", "Vector.VectorN.ToArray", "VectorN 中出现 ToArray"),
                ("API-MOD-229", "Net.HttpWebClient.ToString", "继承自 object")):
            self.assertIn("没有 phantom 标记", self.problem(entry_id, member))
            forged = {**self.states[0].entries, entry_id: {**self.states[0].entries[entry_id], "phantom": True}}
            states = [dataclasses.replace(self.states[0], entries=forged), *self.states[1:]]
            self.assertIn(needle, self.problem(entry_id, member, states))


class WiringTests(unittest.TestCase):
    """门禁必须真正被测试脚本与 CI 调用。"""

    def test_runner_invokes_history_and_self_test(self):
        text = (REPO / "tests" / "Tools" / "run_tests.py").read_text(encoding="utf-8")
        # 构建前运行的脚本：历史校验在前，且 tests/Tools 下的每个单元测试都接入门禁。
        block = re.search(r"for script in \((.*?)\):\n\s+if subprocess\.run\(", text, re.S)
        self.assertIsNotNone(block)
        scripts = re.findall(r'"([\w.]+)"', block[1])
        self.assertEqual("coverage_history.py", scripts[0])
        gate_tests = {path.name for path in (REPO / "tests" / "Tools").glob("test_*.py")}
        # 这两项检验独立工具，由各自的使用者运行。
        gate_tests -= {"test_contract_consumer.py", "test_refresh_resource_index.py"}
        self.assertEqual(set(), gate_tests - set(scripts))
        command = text[text.index("report_cmd = ["):text.index("report = subprocess.run(report_cmd")]
        self.assertIn('"--self-test"', command)

    @staticmethod
    def cloud_self_test_blocks_strict(text: str) -> bool:
        """云端验收在运行候选代码之前，必须先通过核验脚本的自测；自测不得带条件或忽略失败。"""
        jobs = {re.match(r"[\w-]+", job)[0]: job for job in re.split(r"^  (?=[\w-]+:\s*$)", text[text.index("\njobs:") + 6:], flags=re.M)[1:]}
        validate, strict = jobs.get("validate", ""), jobs.get("strict", "")
        steps = re.split(r"^      - ", validate, flags=re.M)
        wired = [s for s in steps if re.search(r"^        run: python -I trusted/tests/Tools/test_cloud_acceptance\.py$", s, re.M)]
        return (len(wired) == 1 and not re.search(r"^\s*(if|continue-on-error):", wired[0], re.M)
                and not re.search(r"^    (if|continue-on-error):", validate, re.M)
                and re.search(r"^    needs: validate$", strict, re.M) is not None
                and not re.search(r"^    if:", strict, re.M))

    def test_cloud_acceptance_runs_its_self_test_first(self):
        text = (REPO / ".github" / "workflows" / "cloud-acceptance.yml").read_text(encoding="utf-8")
        self.assertTrue(self.cloud_self_test_blocks_strict(text))
        command = "        run: python -I trusted/tests/Tools/test_cloud_acceptance.py\n"
        for broken in (text.replace(command, "        run: python -I trusted/tests/Tools/cloud_acceptance.py\n"),
                       text.replace(command, command.replace("run:", "# run:")),
                       text.replace(command, command[:-1] + " || true\n"),
                       text.replace(command, "        if: false\n" + command),
                       text.replace(command, "        continue-on-error: true\n" + command),
                       text.replace("    needs: validate\n", "", 1)):
            self.assertNotEqual(text, broken)
            self.assertFalse(self.cloud_self_test_blocks_strict(broken))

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
