# 第三十八批：VM Char 比较与类字段非常量默认值（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 函数调用/返回边界三模式差异（子项：字符范围比较与字符串迭代） | `'a' < 'b'` 等字符比较、`for c in "abc"` 中的 `c >= 'b'` 在 VM 报 `INVALID_OPERATION_ERROR` | **VM**：`VirtualMachine.Helpers.Comparison.cs` 的 `Greater`/`Less`/`GreaterEqual`/`LessEqual` 补齐 `Char` 与 `Char` 分支，按 `AsChar` 比较；`Equals` 原有 Char 快路径不变。 |
| 函数调用/返回边界三模式差异（子项：类字段初始化读取顶层变量被 VM 拒绝） | 类字段默认值引用顶层变量/表达式时 VM 拒绝或取错值 | **VM 字节码**：`BytecodeCompiler.DeclareClass` 先尝试常量求值，仅 `NotSupportedException` 时把默认值编译为零参合成函数 `<field_default:类.字段>`（`CompileDeferredFieldInitializer`，编译期间临时清空 `_currentClass`）；`ClassInstanceLayout.DeferredFieldDefaultsPlan` 保存合成函数名（`internal object?`，不参与序列化）；首次创建实例时按「类层级 + 所属字节码文件/常量池」逐层解析并求值（派生子类优先），异常时回退栈快照。常量默认值仍走常量池，不生成合成函数。 |

## 2. 证据

**探针（修复后三模式一致）**

| 探针 | 场景 | `-f` | `-il` | `-vm` |
|---|---|---|---|---|
| `/tmp/b38/char_cmp2.old8` | `'x'`/`'y'` 的 `< > <= >= == !=` | `true false true false false true` | 同左 | 同左 |
| `/tmp/b38/char_range2.old8` | `'a' < 'b'`、`'b' <= 'a'` | `true false` | 同左 | 同左 |
| `/tmp/b38/field_default.old8` | 字段默认值 `<- g`（顶层 `g=5`） | `5` | `5` | `5` |
| `/tmp/b38/field_arith.old8` | 字段默认值 `<- g * 2 + 1` | `11` | `11` | `11` |
| `/tmp/b38/field_rebind.old8` | `g<-5; c1<-C(); g<-7; c2<-C()` 后读 `c1.x`/`c2.x` | `5` `7` | `5` `7` | `5` `7` |

修复前：字符比较在 VM 抛 `INVALID_OPERATION_ERROR`；字段默认值引用顶层变量/表达式时 VM 拒绝创建实例。

**残留（转入批次 39）**

`for c in "abc"` 的循环元素类型：`-f`/`-vm` 为 `Char`，`-il` 仍为单字符 `String`，导致 `c >= 'b'` 在 IL 恒真（`/tmp/b38/char_range2.old8` IL 计数 3，其余模式 2）。根因是 IL 的 `EmitForInElementConversion` 把 `CharEnumerator` 元素转成单字符 string；已在批次 39 委派修复。

## 3. 回归

- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Values/CharComparisonCrossModeTests.cs`：6 个比较运算符、`char()` 与字面量混用、`CompareTo` 一致，三模式逐行比对。
- 新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/ClassFieldDefaultExpressionCrossModeTests.cs` 4 例：顶层变量默认值、`g * 2 + 1` 表达式、多实例取不同值（`5` 后 `7`）、常量默认值仍为常量且产物无 `<field_default:` 合成函数。
- 定向 26/26 通过（含批次 28 的 `ImportedClassDefaultsCrossModeTests`，确认层级解析未回归）。

## 4. 门禁

`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` -> 退出码 0（Parser 965 / Conformance 996 / Runtime 209 / Backends 2199+2 skipped / Libraries 131 / LanguageServer 556 / Integration 148；failures 为空）。详见 test.md §8.73。

## 5. 遗留

- 静态字段与 mixin 字段的非常量默认值仍按常量路径处理，未支持表达式。
- IL 字符串 for-in 元素类型（见上「残留」），批次 39 处理。
