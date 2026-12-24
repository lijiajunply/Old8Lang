# 全局待办清单（Todo）

记录各任务中发现、但不在当次范围内的遗留问题。

- 语言行为问题的现象和三模式结果只写在 [MODE_SUPPORT 的已登记缺陷表](../Docs/MODE_SUPPORT.md#已登记缺陷)，这里只写原因和处理。标有 CMD 编号的，正确行为见 [裁定表](2026-12-23-语言契约测试体系/design.md#6-裁定表)。
- 修复并合入后，删除这里的条目和缺陷表中对应的行，不保留已勾选项。

## 语言行为：多个模式

- [ ] **整数溢出**（CMD-025、CMD-026）：统一报 `OVERFLOW_ERROR`。IL 的 `+ - *`、取负、自增自减由 [IL 强类型特化](2026-12-23-IL强类型特化达到原生性能/spec.md) 完成，解释器、VM、幂运算和 `Sum()` 待处理。VM 溢出后得到的 `Int64` 也不能取模，随本项解决。
- [ ] **浮点除零**（CMD-027、CMD-032）：`7 / 0.0`、`7.5 % 0.0`、`0.0 ^ -1` 统一报 `ZERO_DIVISION_ERROR`。IL 取余的错误位置为 `0:0`。
- [ ] **逻辑运算符优先级**（CMD-028）：改为 `and` 高于 `xor` 高于 `or`，同步修改语法文档 §4.1 和 EBNF。
- [ ] **`await` 的结合方式**（CMD-029）：`PrimaryParser` 用完整表达式解析 `await` 的操作数，应只取基本表达式。
- [ ] **类中的 `async func` 不可调用**（CMD-021）：`await using` 的 `DisposeAsync()` 目前须写成返回任务的普通方法。
- [ ] **生成器内的 `defer`**（CMD-005）：三个模式各不相同，都不正确。
- [ ] **推导式内的 lambda**（CMD-019）：IL 引用了不存在的 `__lambda_N`；VM 没有逐轮捕获。
- [ ] **超过 7 个元素的元组不能传给宿主方法**：解释器和 IL 的 `TupleLangValue.GetValueTupleTypeStatic` 对第 8 个元素又包了一层元组类型，因此找不到 `ValueTuple` 构造函数；VM 传出内部的嵌套编码。
- [ ] **抛出字符串时 `catch` 得到的类型不一致**：异步函数和 `Gui.Run` 重新抛出的错误只有 VM 包装为 `CustomError`，因此 `e.Message` 只在 VM 可用；`list.Map` 回调只有 IL 保留字符串，解释器和 VM 的消息文字也不同。须先确定正确行为。
- [ ] **宿主异步方法的返回形式不一致**：解释器和 IL 自动等待，再写 `await` 会报错；VM 返回任务，须用 `.Result`。同一脚本因此无法直接跨模式使用 `Net.WebApiClient`。须先确定正确行为。
- [ ] **`Thread.Cancel()` 在启动前调用**：解释器和 IL 无效果，VM 使 `Start()` 报错。须先确定正确行为。
- [ ] **`Assert.Throws` 吞掉断言失败**：解释器和 IL 把回调内的断言失败当作“抛出了异常”，可能造成假通过，异步函数相同。VM 原样上报，更合理。统一前须确认现有测试没有依赖解释器的行为。
- [ ] **类型校验不一致**（CMD-007、008、009、011、012、013、017）：涉及返回值、形参改写、整数转 `double`、静态字段、属性、`list<int>` 重新赋值、带注解的同名局部变量。带别名约束的字段和属性已在三模式校验。
- [ ] **函数名重新赋值、派生类重载**（CMD-015、CMD-016）：解释器和 VM 需要修改。
- [ ] **`using` 块内变量的可见性**（CMD-018）：解释器和 VM 应与 `if`、`await using` 一致，块外不可见。

## 语言行为：解释器

- [ ] **`using` 不调用大写的 `Dispose()`**（CMD-004）。
- [ ] **`using` 释放时读不到全局变量，异常也被吞掉**：`dispose()` 内访问模块变量会失败，但没有任何提示，释放动作因此中断；直接调用 `r.dispose()` 正常。IL 能读到变量，但同样吞掉 `dispose()` 抛出的异常，VM 会上报。须先确定释放异常的正确行为。
- [ ] **静默忽略对宿主只读属性的赋值**：如 `r.Status <- 500`，应与 IL、VM 一样报错。
- [ ] **极小除数被当作零**（CMD-035）：`DoubleLangValue.Divide`、`Mod` 以 `0.000001` 为阈值，应只判断恰为零。IL 的 `%` 也受影响。
- [ ] **经模块别名读变量得到旧值**：`a.bump()` 修改模块变量后，`a.count` 仍为导入时的值，`a.get()` 正确。

## 语言行为：IL

- [ ] **不能调用接口类型形参的方法**：`func f(x:Shape):int { return x.area() }` 在编译期报 METHOD_NOT_FOUND_ERROR，接口方法有无默认实现都一样。接口类型的变量、字段、返回值和列表元素正常。
- [ ] **`spawn(f).Retry(n)` 不重试**：首次失败后直接抛出。现有用例只覆盖首次即成功的函数。
- [ ] **表达式中自增顶层变量**：`c <- b++`、`a * b++` 报 `ROSLYN_R1_UNSUPPORTED`，函数内正常。
- [ ] **私有方法检查可绕过**：`A().p()` 或经未注解形参调用时不检查。
- [ ] **解构绕过别名约束**（CMD-003）：元组和数组解构都可写入越界值。
- [ ] **字段 `+<-` 不校验类型**（CMD-010）。
- [ ] **静态字段默认值引用顶层变量**：报 NAME_ERROR。
- [ ] **默认值可引用其他形参**（CMD-031）：应拒绝。
- [ ] **缺失的枚举成员**：报 ATTRIBUTE_ERROR，其他模式为 NAME_ERROR。
- [ ] **条件中的 lambda**：编译时引用了不存在的 `__lambda_N`，先把结果赋给变量则正常。只确认了 `if`，`while` 等未测。

## 语言行为：虚拟机

- [ ] **私有方法访问判定过宽**（CMD-022）：`ExecuteBytecodeInstanceMethodCall` 把“任一活跃帧的首个实参是同类实例”当作类内调用，因此首参恰为该类实例的普通函数会被放行。
- [ ] **函数值的形参注解未校验**（CMD-001、CMD-002）：`CallDynamic` 只校验附着了声明签名的函数值，lambda 自身的注解没有检查。
- [ ] **非常量默认参数**（CMD-030）：`BytecodeVisitor.EvaluateConstantExpression` 只接受字面量，静态字段和 mixin 字段的默认值同样受限。
- [ ] **`defer` 早于 `finally` 执行**（CMD-006）。
- [ ] **列表推导式的循环变量覆盖外层同名变量**：函数内的局部变量同样受影响。
- [ ] **选择性导入的宿主函数不支持命名实参**：写成 `模块.函数(名称: 值)` 时正常。
- [ ] **用户类 `dispose()` 的返回值残留在操作数栈上**：函数内 `using a <- R() { ... }` 后返回，`"r " + f().ToStr()` 的左操作数变成空值并报 INVALID_OPERATION_ERROR。先把 `f()` 赋给变量再拼接则正常，内置资源也正常。
- [ ] **`is Pair` 对泛型实例为假**（CMD-014）。
- [ ] **`/`、`%` 不接受枚举作右操作数**：`7 + C.D`、`C.D % 2` 正常。
- [ ] **.NET 异常未包装为语言错误**（CMD-024）：`GetClassInfo(5)`、`GetField(5, "x")` 抛出 `InvalidOperationException`，捕获后没有 `ErrorCode`。应在原生调用边界统一转换，并补负例。
- [ ] **泛型类构造不支持命名参数**：`Box<int>(v: 3)` 报缺少参数，`Box(v: 3)` 编译失败。
- [ ] **`TestRunner` 结果中的字符串不能调用字符串方法**：`r["errorMessage"].Contains("x")` 报错，拼接空串后仍报错。推测 `ConvertTestResult` 返回的字典保留了语言值包装，未深查。
- [ ] **无限递归终止进程**（CMD-023）：IL 相同。

## 测试与门禁

- [ ] **覆盖缺口 893 项**：清单见 `tests/Catalog/coverage-gaps.json`，由 [语言契约测试体系](2026-12-23-语言契约测试体系/task.md) P5 清理，严格档在此之前会失败。
- [ ] **227 项维度豁免待逐项复核**：只按理由文字筛查过，独立复审已证实 14 项不成立。其中 69 项的理由含“由 normal 用例覆盖”一类说法，按新的文字标准不合格，应优先处理。属于 P1-05。
- [ ] **42 个已覆盖场景的关联用例没有调用对应 API**：独立复审按源码比对得出，例如 `API-GLB-039:normal` 关联的 `API-GLB-007-N1` 只调用了 `CyclicBarrierAwaitTimeout`。须改正关联或补用例，可随 P1-07 处理。
- [ ] **性能报告与采样回调并发访问 `MemoryHistory`**：`PerformanceAnalyzer.AnalyzeMemoryUsageBottlenecks` 枚举时采样回调仍在追加，`PerformanceEvolutionTests.GenerateMarkdownReport_ShouldContainSessionAndFunctionRows` 和 `DebugProfilerServiceTests.TestGeneratePerformanceReport_Existing` 因此偶发 “Collection was modified”。应对 `MemoryHistory` 取快照或加锁。
- [ ] **`HttpWebClientTests.HttpClient_ShouldHandleTimeout` 偶发失败**：客户端 500 毫秒超时后立即断言服务端已记录请求，机器繁忙时服务端可能尚未读到。`7145ba26f` 的 CI 门禁因此失败，该提交只改了基准脚本和文档。应先等待服务端记录请求，再断言。
- [ ] **VM 值表示分配冒烟用例在并行直跑下偶发越过 64 KB 阈值**
  - **来源**：本轮全七项目直接复跑时 `VMValueRepresentationTests.ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation` 单次测得 66824 B（阈值 < 64 KB）；单测重跑与 Backends 全项目重跑 1749 用例全绿。
  - **再次出现（2026-12-23）**：官方模块缺陷修复的 Release 全量门禁中测得 166456 B；单独运行 5 次、Backends 全项目运行 3 次均通过。
  - **待办**：复核该分配阈值与并行测试背景噪声敏感度，避免门禁偶发抖动。
- [ ] **IL 集合分配冒烟用例超出旧基线（2026-12-23）**
  - **来源**：第三轮审查回归全量 Conformance 复跑。
  - **现象**：`CollectionPerformanceSmokeTests.ListBuildAndIndex_StaysWithinAllocationBudget(vm: False)` 实测 5,625,680 B（预算 3,750,000 B），`ObjectAggregate_StaysWithinAllocationBudget(vm: False)` 实测 21,121,216 B（预算 20,000,000 B）；VM 两项通过。该用例仅测量运行期执行分配，与第三轮编译期泛型推断修改无关，疑似 Roslyn 后端替换后基线未同步。
  - **复查（第四轮审查）**：Debug 单独运行 6 项通过，Release 全量门禁未再失败，暂未复现。
  - **待办**：核对当前 Roslyn IL 执行路径的稳定分配基线，确认是更新预算还是优化执行期分配。
- [ ] **CI 固定的 SDK 构建 Runtime 报 CA1708**：用 SDK 10.0.100（`.github/workflows` 固定版本）单独构建 `Old8Lang.Runtime` Release 报 3 处 CA1708（`AnyValueFuncStatic.cs`、`ClassSyntaxRuntimeFactory.cs`、`GeneratorExecutionExtensions.cs` 的 `extension` 成员），因警告视为错误而失败；本机默认的 SDK 11.0.100 不报。基线 `335615e9` 在 macOS 上复现，未在 CI 上核实。仓库没有 `global.json`，两边 SDK 版本不一致不会被提前发现。
- [ ] **`Old8Lang.CodeGen` 仍生成已删除后端的骨架**：`generate-stubs` 会输出 `CompilerVisitor` 和 `TypeInferenceVisitor`，两者已不存在。
- [ ] **Python extern 用例使用已移除的语法**：性能档的 `PythonProcessExitTests.PythonExternCli_ExitsAfterExecution` 稳定失败。其脚本 `tests/TestFiles/Backends/Fixtures/Interpreter/test_python_simple.old8` 仍写 `func add(a:int, b:int) -> int`，解析时报 SYNTAX_ERROR，`335615e9` 同样失败。改为 `:int` 后需确认进程能正常退出。

## 扩展库

- [ ] **ORM 非自增主键无法使用**：`OrmWrapper` 把所有带 `[Key]` 的属性都当作自增主键，`Insert` 会忽略调用方给出的值，再用数据库生成的整数回填。字符串或 GUID 主键因此写不进去，回填时类型转换也会失败。来源：[官方模块缺陷修复](2026-12-23-官方模块缺陷修复/spec.md) 调研时阅读 `libs/Old8Lang.DatabaseLib/OrmWrapper.cs` 得出，未运行验证。

## 基准与夜间任务

- [ ] **基准脚本的语法错误发现得太晚**：语法精简后内嵌脚本没有迁移，夜间性能回归从 2026-12-23 起失败。脚本已迁移，以下两项未做：
  - 并发测试失败时把错误打印到控制台。目前只写入报告文件，CI 日志看不到原因。
  - 加一条测试，用解析器检查所有内嵌脚本和 `TestData/`。默认门禁只编译基准项目，不解析脚本。
- [ ] **5 段 Parser 基准从未解析成功**：`ParserMemoryUsageBenchmark.cs` 4 段、`ParserLargeDataPerformanceBenchmark.cs` 的 `ComplexAlgorithmsCode` 使用 `new Array(n)`、`delete`、`x if c else y` 等本语言没有的写法，语法精简之前也报 `SYNTAX_ERROR`。需重写脚本或删除对应基准。
- [ ] **`Docs/examples/` 的 11 个示例都不能解析**：用 `-s` 检查，全部在第 1 行报 `SYNTAX_ERROR`。
  - **文件头被误改**：`f940ba27b` 把 `!` 批量替换为 `not` 时，将 `#!encoding`、`#!author` 等改成了 `#not encoding`、`#not author`。
  - **旧语法未迁移**：恢复文件头后只有 `api-stdlib.old8` 通过，其余还有 `-> 类型 { ... }`、`catch (e)`、`extends` 等已删除的写法。
  - **待办**：恢复文件头，迁移旧写法，逐个用 `-s` 和 `-f` 复核，并纳入上述解析测试。这些示例原先按维护者要求保留不改，2026-12-24 已同意迁移。

## IL 强类型特化方案调研发现的跨模式差异（2026-12-23）

来源：[IL 强类型特化方案](2026-12-23-IL强类型特化达到原生性能/spec.md) 的语义探测，在 `335615e9` 上实测。以下保留基线观察，已知进展在各条中注明。

- [ ] **`-> int` 函数的返回值校验**：`return null` 在 IL 返回 `null`，解释器和 VM 报 TYPE_ERROR。返回 `3.7` 时三种模式分别得到 `3.7`、`3`、TYPE_ERROR。
- [ ] **整数溢出**：`func f(a:int,b:int):int { return a + b }` 传入 `2147483647, 1`，解释器得 `2147483648`，VM 报 TYPE_ERROR。IL 已按 2026-12-23 裁定统一抛 OVERFLOW_ERROR，解释器和 VM 待跟进。`2 ^ 40` 与 `Sum()` 的溢出三端都未处理。
- [ ] **派生类以不同参数类型声明同名方法**：基类 `score(x:int)`、派生类 `score(x:string)`，对派生实例调用 `score(1)`，IL 调用基类版本，解释器和 VM 报 TYPE_ERROR。
- [ ] **函数名被重新赋值**：`func f(n:int):int { return 1 }` 后执行 `f <- (n:int) -> 2`，`f(0)` 在 IL 得 `2`，解释器和 VM 得 `1`。
- [ ] **形参改写为其他类型**：`x:int` 形参执行 `x <- "s"`，IL 报 TYPE_ERROR，解释器和 VM 接受。
- [ ] **`double` 局部变量接收整数**：`x:double <- 3` 后 `x / 2`，IL 得 `1.5`，解释器和 VM 得 `1`。
- [ ] **`double` 除以或取余 0**：`1.5 / 0.0`、`7.5 % 0.0` 解释器和 IL 报除零，VM 得 `Infinity`、`NaN`。IL 取余的错误位置为 `0:0`。
- [ ] **无限递归**：解释器抛可捕获的 RecursionError，IL 和 VM 栈溢出并终止进程。
- [ ] **类型别名遮蔽标量注解名**：`type Number <- int` 后 `func f(x:Number):object { return x }`，`f(3)` 在 IL 按内置 `number` 转成 double，解释器和 VM 保持 int。
- [ ] **单个大写字母的类名跳过类型校验**：`class A {...}` 的 `a:A` 变量在 IL 可改写为 `5`（`A` 被当成泛型形参），解释器和 VM 报 TYPE_ERROR。
- [ ] **`double` 加法产生 NaN**：正负无穷相加，解释器报 OVERFLOW_ERROR；IL 赋给 `double` 局部变量时得 NaN，直接返回时报错；VM 得 NaN。
- 历史记录（主线已修复，见 [混合运算变更](../Docs/CHANGELOG.md)）：**`int` 与 `double` 的除法、取余操作数颠倒**：`IntLangValue.Divide`、`Mod` 遇到 `double` 时调用 `other.Divide(this)`。`7 % 2.5` 在解释器和 IL 得 `2.5`，应为 `2`；VM 报 INVALID_OPERATION_ERROR。解释器的 `7 / 2.0` 同样受影响，IL 的除法有独立分支，结果正确。
- [ ] **作用域扩展用例依赖 10 ms 延时顺序**：`STAGE4-E4-SCOPE-EXTENSIONS` 与 `ScopeExtensionsCrossModeTests.ImportedLetAlso_...` 断言 `after-call` 先于 `slow-end`，主线程若超过 10 ms 未打印就会失败。IL 无缓存运行 25 次，特化改动前的版本失败 2 次。应改为由主线程放行的同步点。
- [ ] **枚举写入 `int` 变量或形参**：`x:int <- Color.Green` 解释器和 VM 报 TYPE_ERROR，IL 得到整数 `1`（字段已按 2026-12-24 裁定报错）。
