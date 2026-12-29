# 验证记录

[需求](spec.md) · [方案](design.md) · [计划](plan.md) · [清单](task.md)

## 1. 开工基线（P0-03，待执行）

| 项目 | 命令 | 结果 |
|---|---|---|
| 严格档 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` | 待测。已知：known-defects 869 条（解释器 212、IL 234、VM 201、字节码往返 222），Undecided 6 个用例 |
| PR 档 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 待测 |
| IL 性能 | `python3 tests/Tools/run_tests.py --profile performance --gate strict` | 待测，只记录 IL 字段读写、局部变量与调用开销相关用例 |

## 2. 阶段记录

每阶段结束时追加：命令、结果、新增/删除的 KnownDefect 数、失败项与结论。

## 3. 方案编写时的检查

- 2026-12-29 `python3 tools/dev_check.py --tier fast`：退出码 0，布局检查通过（0 条存量债务，134 个 >600 行存量文件在基线内）。
