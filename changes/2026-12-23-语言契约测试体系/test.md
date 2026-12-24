# 验证记录

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

§1–§3 是测试体系的调研数据和验收计划，尚无实现结果。§4 是 CMD-033、CMD-034 的修复记录。

## 1. 基线

| 指标 | 数值 |
|---|---|
| Conformance 测试方法 | 1542，其中 `Migrated` 1033 |
| 最近一次 Conformance 执行（`20261223T133405Z-85c6cbc5`） | 2879 条全部通过 |
| 登记的契约用例 | 705 |
| 语法清单 / 场景清单中的语法 | 88 / 71 |
| 语法场景：报告值 | 303 / 303 |
| 语法场景：计回豁免（32）和漏登记（51） | 303 / 386，78% |
| API 场景 | 已覆盖 2450，仅声明 339，豁免 730 |
| API 豁免中“由文件桥接覆盖” | 183 |
| 已知缺陷登记 | 0 |
| 直接创建后端的 Conformance 文件（不含 `Infrastructure/`） | 25 个，296 个测试方法 |
| CI 默认门禁耗时（最近两次成功的 `push`） | 10 分 30 秒、15 分 18 秒 |

`e8a74698` 缺少 17 项语法的场景登记，CI 仍然通过，说明没有检查覆盖这种情况。

## 2. 探针

环境：macOS Arm64，Release。用 `git archive` 导出 `f23e5b5a` 单独构建，不含工作区未提交的改动。工作区构建的结果相同。

45 个组合程序分别以 `-f`、`-il`、`-vm` 运行：28 个一致，14 个不一致，3 个三端报同类错误（其中 1 个是探针写法错误）。**其中一部分取自 Todo 的已知差异，因此这个比例不代表缺陷率。**

未登记的问题：

| 编号 | 程序 | 解释器 | IL | VM | 裁定 |
|---|---|---|---|---|---|
| N1 | `f <- (a:int) -> a` 后 `f("s")` | TYPE_ERROR | TYPE_ERROR | `s` | CMD-001 |
| N2 | `a:Age <- 1`、`b:Age <- 2` 后 `(a, b) <- (200, 3)`，`Age` 上限 150；数组解构相同 | TYPE_ERROR | `200` | TYPE_ERROR | CMD-003 |
| N3 | 类中定义 `Dispose()`，执行 `using r <- R() { ... }`。小写 `dispose()` 三端正常 | 不调用 | 调用 | 调用 | CMD-004 |
| N4 | 生成器首行 `defer { PrintLine("d") }`，随后两次 `yield` | 不执行 | 编译失败 | 产出首个值前执行 | CMD-005 |
| N5 | `await v(3) < 5`、`await v(3) + 1`、`await v(3) == 3` | 报错 | 报错 | 报错 | CMD-029 |

N2 中普通 `int` 变量的解构三端都会拒绝，只有别名约束漏检。N5 加括号写成 `(await v(3)) < 5` 后正常，原因是 `PrimaryParser.Main.cs:89` 用完整表达式解析 `await` 的操作数。

对已知差异的补充：

| 程序 | 解释器 | IL | VM |
|---|---|---|---|
| `true or false and false` | `false` | `false` | `false` |
| `7.5 / 0.0` | 报错 | 报错 | `Infinity` |
| `[() -> i for i in [1,2,3]]` 首个元素的调用结果 | 不是函数 | 编译失败 | `3`（应为 `1`） |
| 默认参数 `n <- mk()` 连续调用两次，`mk` 每次加一 | `1`、`2` | `1`、`2` | 编译失败 |

### 裁定边界

确定 C4–C8 细则时补测。使用工作区构建，VM 部分包含未提交的改动，P3 须在干净提交上重测。

| 程序 | 解释器 | IL | VM | 裁定 |
|---|---|---|---|---|
| `a <- 2147483647` 后 `a + 1` | `2147483648` | `-2147483648` | `2147483648` | CMD-025 |
| `a:int` 为最大值时 `a++`、`a +<- 1` | TYPE_ERROR | RUNTIME_ERROR | TYPE_ERROR | CMD-025 |
| `a:int` 为最小值时 `-a` | `-2147483648` | `-2147483648` | `-2147483648` | CMD-025 |
| `65536 * 65536` | `4294967296` | `4294967296` | `4294967296` | CMD-025 |
| `2 ^ 40` | `2147483647` | `2147483647` | `2147483647` | CMD-026 |
| `[2147483647, 1].Sum()` | `-2147483648` | `-2147483648` | `-2147483648` | CMD-026 |
| `7 / 0.0` | `0` | ZERO_DIVISION_ERROR | `Infinity` | CMD-027 |
| `7.5 % 0.0` | ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | `NaN` | CMD-027 |
| `true or true xor true` | `false` | `false` | `false` | CMD-028，应为 `true` |
| `true xor true and false` | `false` | `false` | `false` | CMD-028，应为 `true` |
| `g <- 10`，`func f(x:int <- g)`，`g <- 20` 后 `f()` | `20` | `20` | 编译失败 | CMD-030 |
| `func f(x:int, y:int <- x + 1)` 后 `f(4)` | NAME_ERROR | `5` | 编译失败 | CMD-031 |
| `0.0 ^ -1` | `Infinity` | `Infinity` | `Infinity` | CMD-032 |
| `7 / 2.0` | `0.2857142857142857` | `3.5` | `3.5` | CMD-033 |
| `7 % 2.5` | `2.5` | `2.5` | INVALID_OPERATION_ERROR | CMD-034 |
| `1.0 / 0.0000001` | ZERO_DIVISION_ERROR | `10000000` | `10000000` | CMD-035 |
| `1.0 % 0.0000001` | ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | 约 `4.5E-17` | CMD-035 |

CMD-033、CMD-034 的原因是 `IntLangValue.Divide`、`Mod` 遇到 `double` 时调用 `other.Divide(this)`，操作数顺序颠倒。CMD-035 的原因是 `DoubleLangValue` 把绝对值小于 `0.000001` 的除数当作零。上表是修复前的结果。

## 3. 待执行的验收

| 验收 | 方法 |
|---|---|
| A1、A3 | 临时加入未登记的语法条目，再删除已有登记，确认门禁失败 |
| A2 | 临时新增直接创建后端的测试文件，确认布局门禁失败 |
| A4、A6 | 核对裁定表与登记；用自测适配器模拟“已修复”，确认要求清理 |
| A5 | 只启用矩阵，确认报告出 N1–N4 |
| A7 | 用自测适配器注入错误，确认可按种子复现并缩小 |
| A8 | 比较前后三次 CI 耗时的中位数 |
| A9 | 检查提交范围只含 `tests/`、`tools/`、`Docs/`、`changes/`、`.github/`、`.agents/`、`AGENTS.md`。CMD-033、CMD-034 的修复在单独分支，不计入 |

## 4. CMD-033、CMD-034 修复

2026-12-24，分支 `fix/int-double-division`，基于 `f23e5b5a`，不含其他任务的改动。

| 改动 | 内容 |
|---|---|
| `IntLangValue.Divide`、`Mod` | 遇到 `double` 时直接计算，不再把操作数对调。解释器和 IL 的 `%` 共用此处 |
| VM `Mod` | 补 `int % double`、`double % int`。JIT 和解释执行调用同一个函数 |

| 程序 | 解释器 | IL | VM |
|---|---|---|---|
| `7 / 2.0`，含变量、带类型函数、`/<-` | `0.2857` → `3.5` | `3.5` | `3.5` |
| `7 % 2.5`，含带类型函数、`%<-` | `2.5` → `2` | `2.5` → `2` | 报不支持 → `2` |
| `7.5 % 2` | `1.5` | `1.5` | 报不支持 → `1.5` |
| `7 / 0.0` | `0` → ZERO_DIVISION_ERROR | ZERO_DIVISION_ERROR | `Infinity`，未改 |
| `7 % 0.0` | `0` → ZERO_DIVISION_ERROR | `0` → ZERO_DIVISION_ERROR | 报不支持 → ZERO_DIVISION_ERROR |

最后两行属于 C5。新写的分支按裁定报错，VM 的 `/` 和 `double % double` 仍留给 CMD-027。`double` 作被除数时的极小除数问题也未改（CMD-035）。

用例在 `IntDoubleArithmeticConformanceTests`，共 5 条，每条都包含 VM 字节码往返，覆盖两种操作数顺序、负数、有无类型注解、复合赋值、循环 3000 次调用和零除数。修复前 5 条全部失败。

| 检查 | 结果 |
|---|---|
| `python3 tools/dev_check.py` | 通过，零警告，Architecture 77 条通过 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 通过（`20261224T010147Z-1c4ed9c9`）：7 个项目共 8179 条，无失败、无跳过。Parser 1444，Conformance 2885，Runtime 427，Backends 1749，Libraries 170，LanguageServer 932，Integration 572 |

重新生成 `scenario-catalog.json` 时，除本次 5 条用例外，还补入了 `e8a74698` 漏登记的 17 项语法（P1-03 所指），它们显示为“仅声明”，因此报告的映射率从 89.0% 降到 87.6%。这是原先漏算，不是覆盖倒退。

验证时另外发现 VM 的 `/`、`%` 不接受枚举作右操作数，已记入 [Todo](../Todo.md#语言行为虚拟机)。VM 中溢出后得到的 `Int64` 也不能取模，C4 实现后不再出现这种值，归入 CMD-025。
