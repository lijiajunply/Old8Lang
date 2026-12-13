# 第三十九批：IL 字符串迭代 Char、IL 重赋 null、VM tuple 返回注解与守卫栈截断（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 函数调用/返回边界三模式差异（子项：字符串迭代） | `for c in "abc"` 的循环元素：`-f`/`-vm` 为 `Char`，`-il` 为单字符 `String`，`c >= 'b'` 在 IL 恒真 | **IL**：删除 `ForInElementConverter.ConvertDynamicElement` 的 char→string 历史改写（起因是早期 IL 缺少 Char 实例方法，现已补齐），`EmitForInElementConversion` 只保留 int 数组/泛型集合拆箱再装箱。连带修复动态接收者（object 槽中的装箱 char）的实例方法包装为 `CharLangValue`、object 与 char 的比较走动态比较，并让 object 接收者的实例调用在类型推断端保持 `object`（与发射端一致）。 |
| IL 无注解动态变量纯重赋 null（Todo「IL：无注解动态变量经闭包写回 null…」剩余项） | `y <- 5; y <- getNull(); y == null` 在 `-il` 为 `false`（槽位收敛为 `int`，null 被 `CoerceDynamic` 变成 `0`）；分支合并后再赋 null 报 `NULL_REFERENCE_ERROR` | **IL**：`CompilerVisitor.SetValueToIl` 在预计算槽位为值类型且右值为 `object` 时不再收敛到值类型；新增 `CanWidenSlotToObject`（仅函数/脚本顶层直线代码、非循环、非异步、`BlockDepth<=1`、无非可空值类型注解）把槽位拓宽为 `object` 并保留 null，写槽前仍执行注解 null 守卫；循环/分支/switch/闭包捕获维持预计算路径。`int` 注解重赋 null 仍为 `TYPE_ERROR`。 |
| 函数调用/返回边界三模式差异（子项：tuple 返回注解） | `func pair() -> tuple<int, int>` 在 `-vm` 报 `TYPE_ERROR 期望 tuple<int, int>，但得到 Tuple` | **VM**：返回值校验 `CheckTypeMatch` 增加 `tuple<...>` 分支，按 `VmTupleShape.TryGetElements` 取直接元素与逐项注解递归匹配；个数不符或非元组仍走 `TypeError`。 |
| VM 注解写回守卫异常被同函数捕获后残留操作数栈值（T015） | `Assert.Equal(1, testBlock())` 内联调用读到错位实参（守卫抛出瞬间的临时值留在调用方栈上） | **VM**：`CallFrame` 新增 `OperandStackBase`（池化时重置），`ExecuteFrame` 记录帧入口栈深；`TryHandleExceptionInline`/`HandleException` 入 catch 前用 `TruncateOperandStackToFrameBase` 截断再压异常；生成器与异步生成器帧基准置 0。 |

## 2. 证据

| 探针 | 场景 | 修复前 | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `/tmp/b38/tuple_ret2.old8` | `-> tuple<int, int>` 返回 `(1, 2)` | `-vm` TYPE_ERROR | `3` / `3` / `3` |
| `/tmp/b38/il_null.old8` | `y <- 5; y <- getNull(); y == null` | `-il` `false` | `true` / `true` / `true` |
| `/tmp/b38/char_iter.old8` | 字符串迭代后 `TypeOf`/`c >= 'b'`/`c == 'a'` | `-il` `String,true,false` | 三模式 `Char,false,true` ×3 |
| `/tmp/b38/char_range2.old8` | `for c in "abc"` 中 `c >= 'b'` 计数 | `-il` `3` | `2` / `2` / `2` |
| `/tmp/o8probe/probe4.old8` | try 内返回错误类型、同函数 catch 返回，调用点 `Assert.Equal(1, badReturn())` | `-vm` ASSERTION_ERROR（实参错位） | 三模式通过 |

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/Types/TupleReturnAnnotationCrossModeTests.cs` 6 例：`tuple<int,int>`、`tuple<string,int>`、嵌套、泛型 `tuple<T,T>`、union 含 tuple、非元组/错误元素类型仍报 `TypeError`。
- `tests/Old8Lang.Tests.Backends/Compiler/NullReassignmentCrossModeTests.cs` 7 例：函数返回 null、null 字面量、重赋后 `typeof`、分支合并、循环体内、注解类型拒绝。
- `tests/Old8Lang.Tests.Backends/Compiler/StringIterationCharSemanticsCrossModeTests.cs` 4 例：元素类型、比较、`ToInt` 累加、`ToUpper`/拼接。
- `AnnotatedLocalWriteBack_InlineCallArgument_NoOperandStackResidue`：写回/返回/闭包守卫三种形态内联作两参实参。

## 4. 定向

新用例及既有 `AnnotatedLocalWriteBack` 共 20/20 通过。

## 5. 门禁

全量 PR 门禁通过（EXIT=0，runId `20261213T031539Z-76157f8b`，七项目 5244 例 / 5242 通过 / 2 跳过 / 0 失败），见 test.md §8.74。

## 6. 遗留

- 静态字段与 mixin 字段的非常量默认值仍未支持（批次 38 遗留）。
- `-> (int,int)` 不是合法注解写法，仍只支持 `tuple<...>`。
- 未赋值全局的错误阶段差异（`-f`/`-vm` 运行期 `NAME_ERROR`、IL 编译期）属既有登记项。
