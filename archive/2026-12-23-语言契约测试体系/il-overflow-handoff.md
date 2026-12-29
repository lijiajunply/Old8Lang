# 给 IL 强类型特化任务：整数溢出改为报错

2026-12-23 · 维护者已裁定，现在采用 · 对照分支 `feat/il-typed-lowering`（`e635ab28` 及 23:28 的未提交改动）

## 1. 结论

**两个 `int` 运算溢出时一律抛 `OVERFLOW_ERROR`。不回绕，不提升为 `double`，与是否写注解、结果赋给谁无关。**

这取代了设计 §2“运算规则”中 `int` 的 `+ - *` 三行和其后关于 `int * int` 的说明。

请先看 §3：**正在写的整型推测（`CSharpTranspiler.Lowering.Speculation.cs`）不再需要。** 它要解决的是“乘法可能变成 `double`”，裁定后这种情况不存在。

## 2. 新规则

| 运算 | 结果 | 静态类型 |
|---|---|---|
| `int + int`、`int - int`、`int * int` | 溢出抛 `OVERFLOW_ERROR` | `Int` |
| `-int`、`++`、`--`、`+<-`、`-<-`、`*<-` | 同上 | `Int` |
| `int / int` | 除数为 0 抛 `ZERO_DIVISION_ERROR`；最小值除以 `-1` 抛 `OVERFLOW_ERROR` | `Int` |
| `int % int` | 除数为 0 抛 `ZERO_DIVISION_ERROR`；最小值对 `-1` 取余得 `0` | `Int` |
| `int` 与 `double` 混合、`double` 之间 | 不变，溢出仍为 `Infinity` | `Double` |
| 超出范围的整数字面量 | 不变，仍为 `double` | `Double` |

- 使用现有的 `Old8Lang.Error.OverflowError`，带运算所在的源码位置，可被语言的 `try/catch` 捕获。
- 中间结果溢出也报错。`a * b - a * b + 3` 在 `a * b` 溢出时抛错，不再得到 `3`。

## 3. 代码改动

强类型路径和动态路径必须**同时**改。否则特化开关两侧结果不同，A8 的差分会失败。

**强类型路径**

| 位置 | 改动 |
|---|---|
| `IlFast.Arithmetic.cs` | 保留 `AddChecked`，补 `SubtractChecked`、`MultiplyChecked`、`NegateChecked`，都返回 `int` |
| 同上，`ThrowOverflow` | 现在抛宿主 `OverflowException`，最终显示为 `RUNTIME_ERROR`。改抛 `OverflowError` |
| 同上，`DivideIntSlow`、`RemainderIntSlow` | 单独处理除数为 `-1` 的情况，现在会漏出宿主异常 |
| 同上，`MultiplyInt` 和全部 `*Speculative` | 删除 |
| `CSharpTranspiler.Lowering.cs` | `int` 的加减乘和取负统一调用上面的方法，类型为 `Int`；去掉 `unchecked` |
| `LowerContext.CheckedAdd`、`checkedIntAddition`、`AddAssignInt` 的 `isChecked` | 删除，不再有“要不要检查”的区别 |
| `CSharpTranspiler.TypedExpressions.cs` | 关闭特化时仍走这里，其中的 `checked`、`unchecked` 也要换成同一套方法 |

**动态路径**（`IlDynamicIntrinsics`，只有 IL 使用）

| 方法 | 改动 |
|---|---|
| `Add`、`Sub`、`Mul` 的 `int, int` 分支 | 溢出抛 `OverflowError`，位置取法与 `Div` 相同 |
| `AddCheckedInt` | 与 `Add` 相同后删除 |
| `Negate` | 检查最小值 |
| `Div`、`Mod` | 处理除数为 `-1` 的情况 |
| `PostIncrement` | 经 `Add`、`Sub` 自动生效；参数 `position` 目前没有使用，需要用它定位 |

**位置标记**：整数运算现在都可能抛错。按设计 §6.1 归入“只有原生运算可能抛错”，由冷路径带位置，不必恢复逐语句的 `Mark`。

## 4. 不要改的部分

| 部分 | 原因 |
|---|---|
| `IntLangValue`、`DoubleLangValue`、`Sum()` | 与解释器、VM 共用，改动会影响另外两端。`2 ^ 40` 和 `Sum()` 的溢出留给后续修复任务 |
| `IlContractArithmetic`、`LoopInvariantRuntime`、`ComptimeRuntime` | 规约和编译期求值靠捕获宿主 `OverflowException` 转成各自的错误，现有行为正确 |
| `ExceptionWrapper` 中把所有 `OverflowException` 映射为 `OverflowError` | 类型转换也会抛这个异常，统一映射会改变它们的错误码。应在运算处直接抛 |

## 5. 测试改动

只改 IL 一侧的期望，解释器和 VM 仍断言现状。

| 测试 | IL 的新期望 |
|---|---|
| `IlTypedLoweringSemanticsTests`：两条加法链、减号下的内层加法、返回表达式的加法、赋值减法、乘法不能返回 `int`、乘法不能赋给 `int`、乘法中间结果溢出、`object` 返回的乘法 | `!OVERFLOW_ERROR`。最后一条现在是三端相同，需要拆开 |
| 同上：两条“溢出的错误类型” | `OverflowError`，两种调用方式相同 |
| `OperatorsConformanceTests` 的 `SYN-OP-001-O1` | IL 改为预期 `OVERFLOW_ERROR` |
| `CollectionOptimizationTests.IntegerAccumulator_EmittedOverflowThrows` | 直接断言 `OverflowError`，不再检查内部异常 |
| `VmNumericBoundaryTests`、`IntegerMultiplicationOverflowCrossModeTests` | 只改其中 IL 的期望 |

需要新增：`-a`、`a++`、`a--`、`a * b`、最小值除以 `-1`、最小值对 `-1` 取余。每条分别覆盖有注解和无注解、特化开和关，并断言行号与可捕获。

文档：`MODE_SUPPORT` 的“32 位 `int` 溢出”一行更新 IL 列；`CHANGELOG` 写明 IL 整数溢出由回绕或提升改为报错。

## 6. 对本任务方案的影响

- **D2、D3**：结论不变，但错误统一为 `OverflowError`。
- **P1-05**：由“只在 `int` 目标内走原生乘法”简化为“`int * int` 总是原生乘法”。
- **类型推断**：`int * int` 是 `Int`，含乘法的函数返回类型、变量槽和参数可以继续保持原生类型，P2 的返回类型推断也会受益。
- **性能**：加减新增溢出检查，乘法去掉了提升和装箱。净效果没有测过，请用现有稳态基准重测。A1–A9 不下调；如果只因溢出检查而达不到，请停下来告诉维护者，不要去掉检查。

## 7. 完成条件

以下保留交接时的检查条件。后续实施与签收见 [IL 特化 P1 与 P5 记录](../../archive/2026-12-23-IL强类型特化达到原生性能/task.md)，整数幂及集合求和仍由 [CMD-026](../Todo.md#语言行为多个模式) 跟踪。

- §2 每一行在 IL 中都有用例，特化开关两侧结果一致
- IL 的整数运算不再产生 `RUNTIME_ERROR` 或宿主 `OverflowException`
- 解释器和 VM 的输出没有变化
- 设计 §2、`task.md` 的 P1-04 和 P1-05 已同步
- ArithmeticLoop 重测，记录采用前后的数据

## 8. 顺带提醒

调研时发现 `IntLangValue` 的 `Divide`、`Mod` 遇到 `double` 时把两个操作数颠倒了：

- 解释器 `7 / 2.0` 得 `0.2857`。IL 的除法有自己的分支，结果正确。
- IL 的 `7 % 2.5` 经 `IlDynamicIntrinsics.Mod` 走到共用代码，得 `2.5`，正确值是 `2`。

两处已修复并合入 `master`。IL 任务不需要重复修改 `IntLangValue`，但请不要把修复前的 `int % double` 结果固定成预期，也不要在强类型路径中复现它。
