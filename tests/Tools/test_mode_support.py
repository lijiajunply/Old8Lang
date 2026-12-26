#!/usr/bin/env python3
"""mode_support.py 的单元测试：漏绑、错绑、缺陷表与用例不一致、没有执行证据都必须报错。"""
from __future__ import annotations

import unittest

import mode_support

DOC = """## 支持矩阵
| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|---|---|---|---|---|
| 不在编号章节内 | ✅ | ✅ | ✅ | |

### 2. 运算符
| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|---|---|---|---|
| 加法 | ✅ | ✅ | ❌ | `a \\| b` |
| 工具 | ✅ | ❌ | ❌ | |

### 已登记缺陷
| 场景 | 应为 | 解释器 | IL | 虚拟机 |
|---|---|---|---|---|
| **数值** |  |  |  |  |
| 溢出 | 报错 | 正确 | 错值 | 正确 |

### IL 模式
| 特性 | 说明 |
|---|---|
| 其他表格 | x |
"""


class ModeSupportTests(unittest.TestCase):
    def setUp(self):
        self.rows = mode_support.table_rows(DOC)
        self.bindings = {
            "2. 运算符": {"加法": ["SYN-OP-001"], "工具": ["@tests/Tools/mode_support.py"]}, "已登记缺陷": {"溢出": ["CMD-001"]}}
        self.inventory = {"cases": [
            {"caseId": "A", "featureIds": ["SYN-OP-001"], "scenarioIds": ["SYN-OP-001:normal"], "defectIds": []},
            {"caseId": "B", "featureIds": ["SYN-OP-001"], "scenarioIds": ["SYN-OP-001:normal"], "defectIds": ["CMD-001"]}]}
        self.evidence = [{"caseId": "A", "mode": mode, "modePassed": True} for mode in mode_support.MODES]

    def check(self) -> list[str]:
        return mode_support.check(self.rows, self.bindings, {"SYN-OP-001", "SYN-OP-002"}, self.inventory, self.evidence)

    def test_rows_cover_only_numbered_sections_and_defects(self):
        self.assertEqual([("2. 运算符", "加法"), ("2. 运算符", "工具"), ("已登记缺陷", "溢出")], list(self.rows))
        self.assertEqual([], self.check())

    def test_missing_and_stale_rows(self):
        self.bindings["2. 运算符"]["减法"] = self.bindings["2. 运算符"].pop("加法")
        errors = "\n".join(self.check())
        self.assertIn("未绑定用例: 2. 运算符 / 加法", errors)
        self.assertIn("绑定的行不存在: 2. 运算符 / 减法", errors)

    def test_unknown_targets(self):
        for target in ("SYN-OP-009", "SYN-OP-001:missing", "CMD-404", "@tests/Tools/none.py"):
            self.bindings["2. 运算符"]["工具"] = [target]
            self.assertIn(f"绑定目标不存在: 2. 运算符 / 工具 -> {target}", self.check())

    def test_defect_table_follows_cases(self):
        self.inventory["cases"][1]["defectIds"] = ["CMD-002"]
        errors = "\n".join(self.check())
        self.assertIn("绑定目标不存在: 已登记缺陷 / 溢出 -> CMD-001", errors)
        self.assertIn("缺陷表: CMD-002", errors)
        self.inventory["cases"][0]["openQuestion"] = "应为哪一种？"
        self.assertIn("缺陷表: A", "\n".join(self.check()))

    def test_supported_mode_needs_a_passing_case(self):
        self.evidence[1]["modePassed"] = False
        self.assertEqual(["标为支持但没有通过的用例: 2. 运算符 / 加法 [Il]"], self.check())


if __name__ == "__main__":
    unittest.main()
