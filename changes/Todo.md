# 全局待办清单（Todo）

记录各任务中发现、但不在当次范围内的遗留问题。

- 语言行为问题的现象和三模式结果只写在 [MODE_SUPPORT 的已登记缺陷表](../Docs/MODE_SUPPORT.md#已登记缺陷)，这里只写原因和处理。标有 CMD 编号的，正确行为见 [裁定表](2026-12-23-语言契约测试体系/design.md#6-裁定表)，用例编号以该编号开头。
- 契约测试登记的全部缺陷及影响范围见 [缺陷清单](2026-12-23-语言契约测试体系/defects.md)，这里不再逐条重复。
- 修复并合入后，删除这里的条目和缺陷表中对应的行，不保留已勾选项。

## 开发方案索引

- [浏览器 Playground](2026-12-23-WebAssembly在线Playground/task.md) · [FIX-09 编译器与 VM 分派核验](2026-12-28-Playground同名分派核验/task.md)

- [主线开发整合入口](2026-12-28-主线开发整合/task.md)
- [语言契约测试体系（含规则驱动重放试点）](2026-12-23-语言契约测试体系/spec.md) · [任务清单](2026-12-23-语言契约测试体系/task.md)
- [下一轮语法与类型推断（S0–S3）](2026-12-27-S0-S3语法/spec.md) · [任务清单](2026-12-27-S0-S3语法/task.md)
- [性能诊断与优化建议（含解释器性能基线）](2026-12-24-性能诊断与优化建议/spec.md) · [任务清单](2026-12-24-性能诊断与优化建议/task.md)

## 语言行为：多个模式

- [ ] **整数幂与集合求和溢出**（CMD-026）：`2 ^ 40` 与 `[2147483647, 1].Sum()` 应报 `OVERFLOW_ERROR`，三模式目前仍给出错误值。CMD-025 的 `+ - *`、取负、递增递减、复合赋值及最小值除以 `-1` 已在解释器、IL、VM 修复。
- [ ] **浮点除零**（CMD-027、CMD-032）：`7 / 0.0`、`7.5 % 0.0`、`0.0 ^ -1` 统一报 `ZERO_DIVISION_ERROR`。IL 取余的错误位置为 `0:0`。
- [ ] **逻辑运算符优先级**（CMD-028）：改为 `and` 高于 `xor` 高于 `or`，同步修改语法文档 §4.1 和 EBNF。
- [ ] **`await` 的结合方式**（CMD-029）：`PrimaryParser` 用完整表达式解析 `await` 的操作数，应只取基本表达式。
- [ ] **类中的 `async func` 不可调用**（CMD-021）：`await using` 的 `DisposeAsync()` 目前须写成返回任务的普通方法。
- [ ] **生成器内的 `defer`**（CMD-005）：三个模式各不相同，都不正确。
- [ ] **推导式内的 lambda**（CMD-019）：IL 引用了不存在的 `__lambda_N`；VM 没有逐轮捕获。
- [ ] **超过 7 个元素的元组不能传给宿主方法**（CMD-099）：解释器和 IL 的 `TupleLangValue.GetValueTupleTypeStatic` 对第 8 个元素又包了一层元组类型，因此找不到 `ValueTuple` 构造函数；VM 传出内部的嵌套编码，7 个元素时也是如此。
- [ ] **抛出字符串时 `catch` 得到的类型仍有不一致**：VM 的 `Task.Run` 回调包装为 `CustomError`；`Filter` 等其他带回调的方法，解释器和 VM 包装为 `InvalidOperationError`，IL 保留原值。异步函数和 `Map` 回调已统一为原值（CMD-103、CMD-104），这些不在那次裁定范围内，须另行确定。
- [ ] **异步按钮抛出字符串时行号错误**（CMD-102）：解释器和 IL 不指向 `throw` 所在行，抛出错误对象时正常。
- [ ] **不可变列表 `SetItem(i, null)` 写入的是 `0`**：三个模式都如此，应保留 `null`。
- [ ] **CSV 写出后读回会丢失双引号**：`FormatCsvLine` 把 `"` 写成 `""`，`ParseCsvLine` 只把它当作引号开关。三个模式相同。
- [ ] **VM 中宿主任务的类型名**：`typeof(client.GetAsync("x"))` 在 VM 得到 .NET 内部类型名（如 ``AsyncStateMachineBox`1``），解释器和 IL 得到 `Task`；读取失败任务的 `.Result` 时，VM 得到没有 `ErrorCode` 的 `AggregateException`，解释器和 IL 得到原错误。
- [ ] **宿主任务的组合与 `.Result`**：VM 的 `Task.WhenAll`、`Task.WhenAny` 不接受宿主任务，报 `TYPE_ERROR`，解释器和 IL 可以；宿主任务超时后读取 `.Result`，解释器和 IL 得到 `CustomError`（“A task was canceled.”），丢失原类型和消息。直接 `await` 已修正（CMD-105）。
- [ ] **VM 导入模块后，主脚本错误显示模块的源码片段**：运行时解析模块会改写当前的源码上下文，结束后没有恢复。行列正确，片段取自最后解析的模块；`-vm` 和 `-execute` 都如此。2026-12-25 实测。
- [ ] **VM 把整数当作函数索引**：`{1, 2}.Map(5)` 在 VM 会调用字节码中的第 5 个函数，解释器和 IL 报 `INVALID_OPERATION_ERROR`。
- [ ] **`Thread.Cancel()` 在启动前调用**（CMD-056）：解释器和 IL 无效果，VM 使 `Start()` 报错。须先确定正确行为。
- [ ] **`Assert.Throws` 吞掉断言失败**（CMD-057）：解释器和 IL 把回调内的断言失败当作“抛出了异常”，可能造成假通过，异步函数相同。VM 原样上报，更合理。统一前须确认现有测试没有依赖解释器的行为。
- [ ] **类型校验不一致**（CMD-007、008、009、011、012、013、017）：涉及返回值、形参改写、整数转 `double`、静态字段、属性、`list<int>` 重新赋值、带注解的同名局部变量。带别名约束的字段和属性已在三模式校验。
- [ ] **函数名重新赋值、派生类重载**（CMD-015、CMD-016）：解释器和 VM 需要修改。
- [ ] **`using` 块内变量的可见性**（CMD-018）：解释器和 VM 应与 `if`、`await using` 一致，块外不可见。

## 语言行为：解释器

- [ ] **`using` 不调用大写的 `Dispose()`**（CMD-004）。
- [ ] **`using` 释放时读不到全局变量，异常也被吞掉**：`dispose()` 内访问模块变量会失败，但没有任何提示，释放动作因此中断；直接调用 `r.dispose()` 正常。IL 能读到变量，但同样吞掉 `dispose()` 抛出的异常，VM 会上报。须先确定释放异常的正确行为。
- [ ] **静默忽略对宿主只读属性的赋值**（CMD-100）：如 `r.Status <- 500`，应与 IL、VM 一样报错。
- [ ] **极小除数被当作零**（CMD-035）：`DoubleLangValue.Divide`、`Mod` 以 `0.000001` 为阈值，应只判断恰为零。IL 的 `%` 也受影响。
- [ ] **经模块别名读变量得到旧值**（CMD-091）：`a.bump()` 修改模块变量后，`a.count` 仍为导入时的值，`a.get()` 正确。

## 语言行为：IL

- [ ] **不能调用接口类型形参的方法**（CMD-040）：`func f(x:Shape):int { return x.area() }` 在编译期报 METHOD_NOT_FOUND_ERROR，接口方法有无默认实现都一样。接口类型的变量、字段、返回值和列表元素正常。
- [ ] **`spawn(f).Retry(n)` 不重试**（CMD-041）：首次失败后直接抛出。现有用例只覆盖首次即成功的函数。
- [ ] **表达式中自增布尔或字符串变量**（CMD-092）：报 `ROSLYN_R1_UNSUPPORTED`，应为 `INVALID_OPERATION_ERROR`。数值变量已正常。
- [ ] **私有方法检查可绕过**（CMD-022）：`A().p()` 或经未注解形参调用时不检查。
- [ ] **解构绕过别名约束**（CMD-003）：元组和数组解构都可写入越界值。
- [ ] **字段 `+<-` 不校验类型**（CMD-010）。
- [ ] **静态字段默认值引用顶层变量**（CMD-044）：报 NAME_ERROR。
- [ ] **默认值可引用其他形参**（CMD-031）：应拒绝。
- [ ] **缺失的枚举成员**（CMD-047）：报 ATTRIBUTE_ERROR，其他模式为 NAME_ERROR。
- [ ] **条件中的 lambda**（CMD-098）：编译时引用了不存在的 `__lambda_N`，先把结果赋给变量则正常。只确认了 `if`，`while` 等未测。

## 语言行为：虚拟机

- [ ] **私有方法访问判定过宽**（CMD-022）：`ExecuteBytecodeInstanceMethodCall` 把“任一活跃帧的首个实参是同类实例”当作类内调用，因此首参恰为该类实例的普通函数会被放行。
- [ ] **函数值的形参注解未校验**（CMD-001、CMD-002）：`CallDynamic` 只校验附着了声明签名的函数值，lambda 自身的注解没有检查。
- [ ] **静态字段与 mixin 字段的默认值为非常量表达式**（CMD-030、CMD-044）：VM 的 `EvaluateConstantExpression` 仍只接受常量，字段初始化尚未改用运行期初始化函数。
- [ ] **`defer` 早于 `finally` 执行**（CMD-006）。
- [ ] **列表推导式的循环变量覆盖外层同名变量**（CMD-097）：函数内的局部变量同样受影响。
- [ ] **lambda 直接返回含外层变量的数组时报 `NAME_ERROR`**：函数内 `p <- 1`，`q <- () -> [p, 2]`，调用 `q()` 时找不到 `p`；解释器和 IL 正常。
- [ ] **选择性导入的宿主函数不支持命名实参**（CMD-101）：写成 `模块.函数(名称: 值)` 时正常。
- [ ] **用户类 `dispose()` 的返回值残留在操作数栈上**（CMD-042）：函数内 `using a <- R() { ... }` 后返回，`"r " + f().ToStr()` 的左操作数变成空值并报 INVALID_OPERATION_ERROR。先把 `f()` 赋给变量再拼接则正常，内置资源也正常。
- [ ] **`is Pair` 对泛型实例为假**（CMD-014）。
- [ ] **`/`、`%` 不接受枚举作右操作数**（CMD-043）：`7 + C.D`、`C.D % 2` 正常。
- [ ] **内置函数参数个数不符时，IL 的错误码不同**：`ParallelMap()` 在解释器和 VM 报 `ARGUMENT_ERROR`，IL 报 `INVALID_OPERATION_ERROR`。IL 的调用边界把个数检查失败与执行失败归为一类。
- [ ] **无实参的语句调用报错时行号不对**：`x <- 1` 后另起一行写 `ParallelMap()` 或缺参数的 `f()`，VM 报上一条语句的行号，解释器报 `0:0` 或函数声明处。解析器没有给语句形式的调用节点及其函数名填位置；有实参时 VM 取实参所在行，结果正确。
- [ ] **泛型类构造不支持命名参数**（CMD-046）：`Box<int>(v: 3)` 报缺少参数，`Box(v: 3)` 编译失败。
- [ ] **`TestRunner` 结果中的字符串不能调用字符串方法**（CMD-048）：`r["errorMessage"].Contains("x")` 报错，拼接空串后仍报错。推测 `ConvertTestResult` 返回的字典保留了语言值包装，未深查。

## 测试与门禁

- [ ] **机器学习契约四模式超时（2026-12-28）**：Playground 自检期间 `API-MOD-272-boundary`（`MachineLearning.TrainSdcaRegression`）在解释、IL、VM 和字节码往返中均达到 60 秒限制。当时有多组测试并行运行，需在低负载下复核。

- [ ] **函数类型变量直接调用的静态参数检查待核**（2026-12-27，S0 静态阅读，未实测）：`StaticSemanticAnalyzer.Expressions.BuiltinCallResolution.cs` 的函数类型变量分支记录返回类型证据，但没有普通实参数量/类型验证。S0 只记录签名证据，不据此宣称错误实参合法，不调整 CMD-001/002/037；后续单独核验诊断阶段与动态契约。详见 `2026-12-27-S0-S3语法/test.md`。

- [ ] **覆盖缺口 481 项**：清单见 `tests/Catalog/coverage-gaps.json`。这是合并候选基线：513 项中已按维护者确认撤销 32 项 Vector 误收成员（见 [test.md §6.16](2026-12-23-语言契约测试体系/test.md#616-误收成员撤销never_existed)），VM 按定向证据移除的 55 项未经完整门禁证明，已恢复且未再手动降低（见 [test.md §6.14](2026-12-23-语言契约测试体系/test.md#614-cmd-024-修复)）。剩余分布须由正式全量重新计算，严格档在此之前会失败。
- [ ] **28 项官方模块的维度豁免不成立**：别名与选择性导入 17 项、机器学习边界 10 项、`CreateInMemoryConnection` 多余实参 1 项。官方模块合入后补用例并撤销，属于 P1-05。
- [ ] **42 个已覆盖场景的关联用例没有调用对应 API**：独立复审按源码比对得出，例如 `API-GLB-039:normal` 关联的 `API-GLB-007-N1` 只调用了 `CyclicBarrierAwaitTimeout`。须改正关联或补用例，可随 P1-07 处理。
- [ ] **VM 分层任务合入后转正等待中的用例**：把 `AwaitVm`、`AwaitRoundTrip` 和矩阵规则中的 VM 条目改为 `KnownDefect` 并登记，再删除这两个方法。步骤见 [TESTING_GUIDE §4.5](../Docs/TESTING_GUIDE.md#45-等待-vm-基线与待裁定)。
- [ ] **夜间运行矩阵全量组合与随机对比**：入口是 `extended` 档，工作流尚未修改，待批准。首次运行可能暴露新的根因。
- [ ] **性能报告与采样回调并发访问 `MemoryHistory`**：`PerformanceAnalyzer.AnalyzeMemoryUsageBottlenecks` 枚举时采样回调仍在追加，`PerformanceEvolutionTests.GenerateMarkdownReport_ShouldContainSessionAndFunctionRows` 和 `DebugProfilerServiceTests.TestGeneratePerformanceReport_Existing` 因此偶发 “Collection was modified”。应对 `MemoryHistory` 取快照或加锁。
- [ ] **`dev_check.py` 契约阶段既有失败（2026-12-28）**：全量契约运行中 `CMD-024-INFO`、`CMD-024-FIELD` 的 IL/VM/VM 往返已通过，但 `KnownDefect` CMD-049 仍把成功当作“缺陷已修复”而失败；`SYN-ERR-007-S2-CANCELLATION`、`SYN-ERR-007-S2-CHILD-FAULT` 没有执行证据。与 VM 分层 JIT 任务无关。
- [ ] **默认档全量门禁在 `4e83b6144` 的 9 项既有失败（2026-12-28）**：Parser 1490/1490、Runtime 464/464、Backends 2247/2247、Libraries 297/297、LanguageServer 1010/1010 全部通过；Conformance 6357/6362（`STAGE4-E4-SCOPE-EXTENSIONS` IL 延时顺序、`API-MOD-272-boundary` 三模式 60 秒超时、`CMD-024-INFO`/`CMD-024-FIELD` KnownDefectRecovered、`ModuleBridgeArgumentError_ReportsCallSitePosition` `-vm` 行号）、Integration 1080/1084（`IntentionalSyntaxError_MatchesExactRegisteredOracle` 等 4 项 `BenchmarkScriptInventory*` 过期登记）。均与 DSL 编辑器无关，DSL 相关用例全部通过；完整汇总见 `changes/2026-12-23-DSL编辑器集成/test.md §7`。
- [x] **默认档门禁前置自检登记 IL P5 工具测试**（2026-12-28）：`f6e99b5f1` 将四项脚本接入 POSIX 默认门禁，WiringTests 3/3 通过。
- [ ] **`VMConcurrencyCyclicBarrierTests.CyclicBarrier_StressTest_ExecutesCorrectly` 偶发 20 秒超时**：2026-12-28 首次全量 VM 后端运行失败（1067/1068），单测复跑和随后全量 1068 项通过；疑似并行负载下测试超时敏感。
- [ ] **`HttpWebClientTests.HttpClient_ShouldHandleTimeout` 偶发失败**：客户端 500 毫秒超时后立即断言服务端已记录请求，机器繁忙时服务端可能尚未读到。`7145ba26f` 的 CI 门禁因此失败，该提交只改了基准脚本和文档。应先等待服务端记录请求，再断言。
- [ ] **VM 值表示分配冒烟用例在并行直跑下偶发越过 64 KB 阈值**
  - **来源**：本轮全七项目直接复跑时 `VMValueRepresentationTests.ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation` 单次测得 66824 B（阈值 < 64 KB）；单测重跑与 Backends 全项目重跑 1749 用例全绿。
  - **再次出现（2026-12-23）**：官方模块缺陷修复的 Release 全量门禁中测得 166456 B；单独运行 5 次、Backends 全项目运行 3 次均通过。
  - **待办**：复核该分配阈值与并行测试背景噪声敏感度，避免门禁偶发抖动。
- [ ] **`Old8Lang.CodeGen` 仍生成已删除后端的骨架**：`generate-stubs` 会输出 `CompilerVisitor` 和 `TypeInferenceVisitor`，两者已不存在。
- [ ] **Python extern 用例使用已移除的语法**：性能档的 `PythonProcessExitTests.PythonExternCli_ExitsAfterExecution` 稳定失败。其脚本 `tests/TestFiles/Backends/Fixtures/Interpreter/test_python_simple.old8` 仍写 `func add(a:int, b:int) -> int`，解析时报 SYNTAX_ERROR，`335615e9` 同样失败。改为 `:int` 后需确认进程能正常退出。

## 语法与文档（契约测试发现，未裁定）

- [ ] **`async { ... }` 异步流块没有写入 EBNF**：四种执行都支持，用例 `SYN-ERR-005-CN1`。
- [ ] **没有语句块的 `async scope`、空类型参数 `func f<>(x)` 都能通过解析**：应报 `SYNTAX_ERROR`，或在语法文档中说明。
- [ ] **`x <- "s"` 后 `x++` 得到 `s1`**：按 `x + 1` 处理。是否允许须裁定。
- [ ] **lambda 块体内的 `yield`**：解释器不当作生成器，IL 和 VM 可以。C# 不允许，Python 允许，须裁定。
- [ ] **对没有的扩展方法、没有重载的运算符，错误码不一致**：解释器和 IL 报 `ATTRIBUTE_ERROR`、`INVALID_OPERATION_ERROR`，VM 报 `METHOD_NOT_FOUND_ERROR`、`UNSUPPORTED_OPERATION_ERROR`。
- [ ] **`ShowValues`、`Exec`、`Compiler`、`TaskScheduler.Default` 的契约不完整**：6 个覆盖缺口因此写不出预期。
  - `ShowValues`：文档写“转储当前全部变量”，没有规定格式。解释器只在 Debug 构建输出类型名，Release、IL 和 VM 都没有输出。
  - `Exec`、`Compiler`：没有写明返回值。
  - `TaskScheduler.Default`：是属性，没有说明按方法调用时应如何处理。三种模式分别为 `ATTRIBUTE_ERROR`、编译失败、接受。
- [ ] **`FileHeaderDirective` 节点没有任何代码构造它**：可以删除。

## 扩展库

- [ ] **IL 模式不能准确判断宿主回调的签名**：`c.SetTextMessageReceivedHandler((m, extra <- 5) -> { ... })` 在解释器和 VM 可用，IL 报 ARGUMENT_ERROR。IL 函数值只记录是否有默认值，没有逐个参数的信息，因此全部按必填处理；也不记录是否为生成器，生成器函数会被接受但函数体不执行，解释器和 VM 报 ARGUMENT_ERROR。`WebApiServer` 的处理函数共用同一判断。
- [ ] **VM 模式不支持宿主实例方法的命名参数**：必填参数用命名形式时报 ARGUMENT_ERROR；可选参数用命名形式时被忽略并改用默认值，例如 `h.UploadFilesAsync(url, files, parameterName: "doc")` 仍以 `files` 上传。解释器和 IL 正常。2026-12-25 实测，早于本次改动存在。
- [ ] **`WebSocketClient` 回调出错的边界**：消息处理函数抛出 `OperationCanceledException` 时会被当作正常取消，接收停止但 `IsConnected` 不变，也不通知；错误处理函数自身出错时，断开处理函数不会被调用。阅读 `libs/Old8Lang.NetLib/WebSocketClient.cs` 得出，未运行验证。
- [ ] **API-MOD-240 选择性导入用例的 VM 网络失败未闭环**：`API-MOD-240-import_alias_and_selective` 曾在 VM 模式的单次运行中失败（原 `runs/13-final/result.trx`：第 9 行 `Wait`，`call().Wait()` 以 `InvalidOperationError` 包装 `AggregateException`，内层 `InvalidOperationException`，WebSocket 状态 `Aborted`）；同例解释器、IL、VM 字节码往返均通过，随后连续 3 次 Net 客户端测试也通过。根因未查明，不能排除并发/回环时序或宿主反射边界交互回归。见 [test.md §6.14](2026-12-23-语言契约测试体系/test.md#614-cmd-024-修复)。
- [ ] **ORM 非自增主键无法使用**：`OrmWrapper` 把所有带 `[Key]` 的属性都当作自增主键，`Insert` 会忽略调用方给出的值，再用数据库生成的整数回填。字符串或 GUID 主键因此写不进去，回填时类型转换也会失败。来源：[官方模块缺陷修复](../archive/2026-12-23-官方模块缺陷修复/spec.md) 调研时阅读 `libs/Old8Lang.DatabaseLib/OrmWrapper.cs` 得出，未运行验证。

## 基准与夜间任务

- [ ] **基准脚本的语法错误发现得太晚**：语法精简后内嵌脚本没有迁移，夜间性能回归从 2026-12-23 起失败。脚本已迁移，以下两项未做：
  - 并发测试失败时把错误打印到控制台。目前只写入报告文件，CI 日志看不到原因。
  - 加一条测试，用解析器检查所有内嵌脚本和 `TestData/`。默认门禁只编译基准项目，不解析脚本。
- [ ] **5 段 Parser 基准从未解析成功**：`ParserMemoryUsageBenchmark.cs` 4 段、`ParserLargeDataPerformanceBenchmark.cs` 的 `ComplexAlgorithmsCode` 使用 `new Array(n)`、`delete`、`x if c else y` 等本语言没有的写法，语法精简之前也报 `SYNTAX_ERROR`。需重写脚本或删除对应基准。
- [x] **`Docs/examples/` 的 11 个示例都不能解析**（2026-12-25）：已恢复文件头与预编译条件运算符，并迁移旧语法。11 个示例用 `-f` 均运行到结尾；`-s` 通过 10 个，例外见下一条。解析测试为 `OfficialExamplesParseTests`，只覆盖官方示例。
- [ ] **`-s` 不执行预处理**：含 `#define`、`#if` 的合法文件用 `-s` 检查会报 `O8-SYN-001`「无法识别的字符 '#'」并返回 1，用 `-f` 运行正常。复现：`Docs/examples/language-preprocessor.old8`。需修改 `SyntaxTestCommand`，并支持 `-D`。本轮隔离集成不扩展该 CLI 功能。
- [ ] **语法文档的预编译条件示例写错**：`Old8Lang_Grammar.md` 第 8 节的示例写成 `#if DEBUG and FEATURE_A`、`#if not PRODUCTION`，预处理器只识别 `&&`、`||`、`!`（同节正文与 `MODE_SUPPORT.md` 均如此说明）。

## IL 强类型特化方案调研发现的跨模式差异（2026-12-23）

来源：[IL 强类型特化方案](2026-12-23-IL强类型特化达到原生性能/spec.md) 的语义探测，在 `335615e9` 上实测。以下保留基线观察，已知进展在各条中注明。

- [ ] **`-> int` 函数的返回值校验**：`return null` 在 IL 返回 `null`，解释器和 VM 报 TYPE_ERROR。返回 `3.7` 时三种模式分别得到 `3.7`、`3`、TYPE_ERROR。
- [ ] **整数溢出**：`func f(a:int,b:int):int { return a + b }` 传入 `2147483647, 1`，解释器得 `2147483648`，VM 报 TYPE_ERROR。IL 已按 2026-12-23 裁定统一抛 OVERFLOW_ERROR，解释器和 VM 待跟进。`2 ^ 40` 与 `Sum()` 的溢出三端都未处理。
- [ ] **派生类以不同参数类型声明同名方法**：基类 `score(x:int)`、派生类 `score(x:string)`，对派生实例调用 `score(1)`，IL 调用基类版本，解释器和 VM 报 TYPE_ERROR。
- [ ] **函数名被重新赋值**：`func f(n:int):int { return 1 }` 后执行 `f <- (n:int) -> 2`，`f(0)` 在 IL 得 `2`，解释器和 VM 得 `1`。
- [ ] **VM 回调入口未校验参数类型注解**：`CallFunctionObject`、`CallCallableReentrant`、可调用字段、运算符重载和属性访问器等路径直接调用函数，不走 `ValidateParameterTypes`。带注解形参的函数被 `Map` 等回调以错误类型调用时，函数体会按错误类型执行（例如标注 `flow: Flow` 的形参实际收到 list，可命中 `list` 的内置异步方法）。Playground 预检当前不把参数类型注解当作接收者证据；应统一校验 VM 回调入口并补跨模式测试。
- [ ] **形参改写为其他类型**：`x:int` 形参执行 `x <- "s"`，IL 报 TYPE_ERROR，解释器和 VM 接受。
- [ ] **`double` 局部变量接收整数**：`x:double <- 3` 后 `x / 2`，IL 得 `1.5`，解释器和 VM 得 `1`。
- [ ] **`double` 除以或取余 0**：`1.5 / 0.0`、`7.5 % 0.0` 解释器和 IL 报除零，VM 得 `Infinity`、`NaN`。IL 取余的错误位置为 `0:0`。
- [ ] **无限递归**：IL 栈溢出并终止进程（CMD-023）。解释器和 VM 已提供可捕获的 RecursionError。
- [ ] **VM 异步生成器提前关闭吞掉清理异常**：`async for ... { break }` 关闭异步生成器时，若其 `finally` 抛出异常（如递归耗尽 `RECURSION_ERROR` 或 `ValueError`），解释器会向外传播，VM 的异步枚举器走 `CloseQuietly` 吞掉了该错误；同步生成器、`VmRecursionTests` 与 Playground 不受影响。与本次 Playground 首版范围（不支持 async）无关。
- [ ] **类型别名遮蔽标量注解名**（CMD-050）：`type Number <- int` 后 `func f(x:Number):object { return x }`，`f(3)` 在 IL 按内置 `number` 转成 double，解释器和 VM 保持 int。
- [ ] **单个大写字母的类名跳过类型校验**（CMD-051）：`class A {...}` 的 `a:A` 变量在 IL 可改写为 `5`（`A` 被当成泛型形参），解释器和 VM 报 TYPE_ERROR。
- [ ] **IL 不校验非原生存储字段的动态写入**：`p.x +<- "x"` 与经 `object` 接收者的 `o.x <- "s"` 能写入这类 `int` 字段，解释器和 VM 报 TYPE_ERROR。不限于未特化的类，普通类中无初值或初值不是字面量的 `int` 字段也受影响，IL 的 `字典 as 类` 同样会接受，情形见 [IL 字段写入校验](../Docs/MODE_SUPPORT.md#il-字段写入校验)。原因：`GetConstrainedFieldAnnotation` 只覆盖原生存储和带别名约束的字段，其余字段由 `TrySetField` 直接写入。
- [ ] **`字典 as 类` 写入错误类型时三种模式的错误类型不同**：`{"x": "s"} as Pt`（`x:int`）解释器报 `NullReferenceError`，VM 报 `CastError`，IL 在字段初值为字面量时报 `TypeError`。解释器泄漏了空引用错误，应使用哪种错误须先确定。
- [ ] **`double` 字段接收整数的语义待裁定**：写入 `3` 后三种模式都保留 `Int`，`x / 2` 得 `1`。CMD-009 只写明变量和形参应转为 `double`，须确认字段是否相同。IL 的 `double` 字段因此只能动态存储，读取累加比 `int` 字段慢两个数量级，见 [评估](2026-12-23-IL强类型特化达到原生性能/design.md#51-字段存储)。
- [ ] **`double` 加法产生 NaN**（CMD-052）：正负无穷相加，解释器报 OVERFLOW_ERROR；IL 赋给 `double` 局部变量时得 NaN，直接返回时报错；VM 得 NaN。
- 历史记录（主线已修复，见 [混合运算变更](../Docs/CHANGELOG.md)）：**`int` 与 `double` 的除法、取余操作数颠倒**：`IntLangValue.Divide`、`Mod` 遇到 `double` 时调用 `other.Divide(this)`。`7 % 2.5` 在解释器和 IL 得 `2.5`，应为 `2`；VM 报 INVALID_OPERATION_ERROR。解释器的 `7 / 2.0` 同样受影响，IL 的除法有独立分支，结果正确。
- [ ] **作用域扩展用例依赖 10 ms 延时顺序**：`STAGE4-E4-SCOPE-EXTENSIONS` 与 `ScopeExtensionsCrossModeTests.ImportedLetAlso_...` 断言 `after-call` 先于 `slow-end`，主线程若超过 10 ms 未打印就会失败。IL 无缓存运行 25 次，特化改动前的版本失败 2 次。应改为由主线程放行的同步点。
- [ ] **枚举写入 `int` 变量或形参**（CMD-053）：`x:int <- Color.Green` 解释器和 VM 报 TYPE_ERROR，IL 得到整数 `1`（字段已按 2026-12-24 裁定报错）。
