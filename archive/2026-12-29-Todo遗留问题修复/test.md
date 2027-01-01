# 验证记录

[需求](spec.md) · [方案](design.md) · [计划](plan.md) · [清单](task.md)

## 1. 开工基线（P0-03）

| 项目 | 命令 | 结果 |
|---|---|---|
| 严格档（开工基线） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` | 退出 1：七项目仅 Conformance 中 `DirectedReplayPilotEvidenceTests.PilotManifest_RepeatableAndReferencesExactlyFiveExistingCases` 失败，引用已归档文档旧路径（Todo 已登记）。完整契约报告因此未运行；本轮 evidence 记录 869 条 KnownFailure、24 条 Undecided（6 用例 × 4 模式），13,485 条 Passed。运行 ID `20261230T023137Z-8fc51d7f`。 |
| PR 档（过程对照） | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | A-01 修复后的完整档运行退出 1，仅已登记的归档路径测试失败（运行 ID `20261230T025417Z-c240bc77`）；不是开工前基线。 |
| IL 性能（开工基线记录） | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter 'FullyQualifiedName~CollectionPerformanceSmokeTests'` 与 `Old8Lang.Benchmarks --cross-mode-report` | `CollectionPerformanceSmokeTests` 记录的基线（commit `aeaf559de`，Release，macOS Arm64，.NET 10）：IL 列表构造+索引 504,024 B、逃逸闭包创建+调用 1,761,568 B、对象聚合 332,992 B；预算分别为 1.5 MB / 5 MB / 1.7 MB。历史跨模式基线的 IL 字段/循环数据见 [归档 IL 特化基线](../../archive/2026-12-23-IL强类型特化达到原生性能/test.md#1-基线)（ObjectFieldAndMethod 8.239 ms、ObjectCreateAndField 9.495 ms、ArithmeticLoop 0.167 ms）。原性能档 `--profile performance --gate strict` 曾因 `CallbackConcurrencyStressTests... vm` 失败而退出 1（运行 ID `20261230T024250Z-9e026bcf`），不能作为 A7 基线。 |
| IL 性能（修复后对照） | 同上，2026-12-31 复查 | `CollectionPerformanceSmokeTests`：IL 列表 504,624 B（较基线 +0.12%）、逃逸闭包 1,762,168 B（+0.03%）、对象聚合 293,680 B（-11.8%）；耗时 0.089 / 0.459 / 0.171 ms，均远低于 2000 ms 上限。跨模式报告：ArithmeticLoop IL 中位 0.029 ms（2,544 B）、ObjectFieldAndMethod IL 中位 0.217 ms（2,688 B）、ObjectCreateAndField IL 中位 0.152 ms（322,656 B）、CollectionList IL 中位 0.070 ms（504,960 B），均不劣于历史基线 10% 上限。 |

## 2. 阶段记录

每阶段结束时追加：命令、结果、新增/删除的 KnownDefect 数、失败项与结论。

- 2026-12-30，T-01：`python3 tests/Tools/run_tests.py --self-test` 通过；合成全 Passed TRX 与退出码 1 被识别为基础设施错误，同时检查退出 0 与真实 Failed 的情况。KnownDefect 无变化。
- 2026-12-30，A-05：修正预处理示例；`python3 tools/dev_check.py --tier fast` 通过。
- 2026-12-30，A-06：EBNF 补充异步流表达式并登记至 SYN-ERR-005；`python3 tools/dev_check.py --tier fast` 与 EBNF 规则归属检查通过；`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --no-build --filter 'FullyQualifiedName~ResourceAndAsyncContractTests'` 通过 20 条，包含既有四模式契约 SYN-ERR-005-CN1。
- 2026-12-30，A-08：`dotnet run --project Old8Lang.CodeGen -- generate-stubs --config <临时配置>` 实际输出解释器和字节码两份骨架，检查字节码方法返回 `Instruction?`；`python3 tools/dev_check.py --tier small --project Integration --filter ArchitectureProjectDependencyTests` 通过（8 个测试，示例 30 通过、3 个已登记不兼容）。KnownDefect 无变化。
- 2026-12-30，A-04：新增 CLI 条件编译回归，修复前失败、修复后通过；`-s Docs/examples/language-preprocessor.old8` 退出 0。`python3 tools/dev_check.py --tier small --project Integration --filter SyntaxTestCommand_` 通过（2 个测试，示例 30 通过、3 个已登记不兼容）。KnownDefect 无变化。
- 2026-12-30，A-01：运行时边界测试修复前 2 失败、2 通过，修复后 4 通过；`AdjudicatedOperatorTests` 51 条通过；`python3 tools/dev_check.py --tier small --features SYN-OP-001 --no-examples` 通过（1,759 条测试，484 个契约用例证据完整）；移除 CMD-035 的 3 条 KnownFailure。`python3 tools/dev_check.py --tier full` 退出 1，唯一失败是开工基线已有的归档路径测试；六个其余项目通过，因门禁失败未进入官方示例步骤（运行 ID `20261230T025417Z-c240bc77`）。
- 2026-12-30，A-01：单独运行 `python3 tools/run_examples.py`，三模式 30 个通过、3 个已登记不兼容、0 失败。
- 2026-12-30，A-03：原有双引号解析已有实现；新增文件往返回归发现带引号换行被拆行，修复前失败、修复后通过。`CMD-116-CSV-NEWLINE` 在四种执行方式通过；`python3 tools/dev_check.py --tier small --project Libraries,Conformance --filter Csv` 通过（库测试 21 条、契约测试 15 条；示例 30 通过、3 个已登记不兼容）。KnownDefect 无变化。
- 2026-12-30，A-02：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Debug --no-build --filter 'FullyQualifiedName~ApiImmutableListNull|FullyQualifiedName~ApiImmutableListTypedNullFollowupTests'` 通过 8 条；无注解及可空元素已保留 null，但显式非可空 int 的现有断言仍期望转换为 0，暂不判定 A-02 全部完成。
- 2026-12-30，T-02：`WaitAll`/`WaitAny` 用完成源控制任务先后，Debug 定向用例通过，Release 无重编译连续 25 次通过。
- 2026-12-30，T-04：核对确认已按本线程统计分配；定向实测三次均约 58 KB，阈值调整为 320 KB（约 5.6 倍），仍低于逐轮装箱预期量。`python3 tools/dev_check.py --tier small --project Backends --filter 'FullyQualifiedName~TaskCompleted_WaitAll_WaitAny_WorkInVM|FullyQualifiedName~ClosureUpValueWriteBackLoop_AllocationRemainsBounded'` 通过 2 项，示例 30 通过、3 个已登记不兼容。
- 2026-12-30，A-07：移除未构造的节点、Visitor 方法与 AST 覆盖豁免，保留 Core 的指令模型；CodeGen 在临时目录重生成 55 个文件，除时间戳外均无差异。首次标准档发现遗漏的 AST 豁免，清除后 `AstNodeCoverageTests` 3 项通过，`python3 tools/dev_check.py` 重跑通过（架构 79 项、契约测试 4,148 项，3,394 条契约证据完整；示例 30 通过、3 个已登记不兼容；1 条环境契约未执行）。KnownDefect 无变化。
- 2026-12-30，T-03：内联及文件契约使用主线程放行的完成源；内联用例 Release 连续 25 次通过，文件契约的解释、IL、VM 和字节码往返均通过。修改文件后刷新资源索引。
- 2026-12-30，T-07：定向回放证据测试改为引用已归档的原始裁定文件，Release 3 项通过；`python3 tools/dev_check.py --tier small --project Conformance --filter 'FullyQualifiedName~ImportedLetAlso_ExplicitCallbacksShortCircuitAndPrecedence_AllModes|FullyQualifiedName~DirectedReplayPilotEvidenceTests'` 通过 4 项，示例 30 通过、3 个已登记不兼容。完整档还需重跑确认门禁闭环。
- 2026-12-30，P0-02/H-11（CMD-106）：两条原 Undecided 按 R12 改成断言返回值的非空输出后缀，不约束可变调试前缀；新增后缀断言的正反例及跨模式差异自测，Debug/Release 定向测试通过。`python3 tools/dev_check.py --tier small --project Conformance --filter 'FullyQualifiedName~ContractOutputSuffixTests|FullyQualifiedName~ApiInputAndDynamicContractTests'` 通过 26 项，示例 30 通过、3 个已登记不兼容。其余 4 个 Undecided 仍未完成。
- 2026-12-30，完整复验：修正归档路径后 `python3 tools/dev_check.py --tier full` 通过，七项目对账 13,101 条无失败，契约门禁反向自测通过，示例 30 通过、3 个已登记不兼容（运行 ID `20261230T034418Z-538f6907`）。本轮契约 evidence：13,548 Passed、866 KnownFailure、16 Undecided；严格档清零仍未完成。
- 2026-12-30，G-08/P0-02（CMD-057）：先将同步用例按 R2 改为错误断言，修复前解释器和 IL 假通过，VM 及字节码往返正确报 `ASSERTION_ERROR`；修复后新增同步与异步回调契约，连同常规业务异常用例共 29 项通过。`python3 tools/dev_check.py --tier small --project Conformance --filter 'FullyQualifiedName~AdjudicatedResourceTests|FullyQualifiedName~ApiAssertStaticClassConformanceTests|FullyQualifiedName~ApiAsyncCallbackConformanceTests'` 通过，示例 30 通过、3 个已登记不兼容。未新增 KnownDefect；余 3 个 Undecided 待处理。
- G-08 完整档：上次执行进程已不存在，日志停在零警告 Release 构建结束；重新运行 `python3 tools/dev_check.py --tier full` 退出 0，七项目对账 13,102 条无失败，门禁自测通过，示例 30 通过、3 个已登记不兼容（运行 ID `20261230T072740Z-51869b55`）。契约 evidence：13,556 Passed、866 KnownFailure、12 Undecided；严格档尚未清零。
- F-10/CMD-085：先将待裁定用例改为解析期错误，并新增函数、方法、lambda 与嵌套块四条解析器回归；修复前 4 条失败，修复后 4 条通过。`AdjudicatedClassAndFunctionTests` 23 项通过；`python3 tools/dev_check.py` 通过（架构 79 项、契约测试 4,159 项，3,399 条契约证据完整；示例 30 通过、3 个已登记不兼容；1 条环境契约未执行）。余 CMD-056、107 两个 Undecided 待处理。
- CMD-107 排查：以 `Task.Factory()` 作同类静态属性调用对照，解释器报 `ATTRIBUTE_ERROR`，IL 编译期报 `INVALID_OPERATION_ERROR`，VM 也错误接受；因此不能直接沿用 VM 当前属性调用路径，需要同时核对静态属性的取值与调用分派。
- CMD-107 契约按对照行为改写后的修复前结果：解释器通过；IL 报 `COMPILER_ERROR`，VM 和字节码往返接受调用（`ApiTaskStaticClassConformanceTests` 25 通过、1 失败）。
- CMD-107 实现后：IL 编译期按属性调用报 `INVALID_OPERATION_ERROR`，VM 及往返在运行时报 `ATTRIBUTE_ERROR`；相关跨模式契约 26 项通过，VM 静态类一等值读取/调用回归 2 项通过。`python3 tools/dev_check.py` 通过：零警告构建、架构 79 项、契约测试 4,159 项；示例 30 通过、3 个已登记不兼容，1 条环境契约未执行。
- CMD-056 初步复现：开发期 scratch 脚本先 `Cancel()`、再 `Start()` 和 `Join()`；解释器和 IL 输出 `started/ran/joined`，VM 输出 `started/INVALID_OPERATION_ERROR`。这与设计表中「仅 VM 需改」不符；须为三端补正式契约并核对取消后 Join 的具体错误语义，不能仅按原模式清单修复。
- CMD-056 已补正式契约：预取消后 `Start()` 不执行主体、`IsAlive()` 为 false、`Join()` 返回；修复前三端均失败，修复后 `AdjudicatedResourceTests` 与 `ApiThreadInstanceConformanceTests` 定向测试通过。完整档首次退出 1：Conformance 6,445 项通过，但 Parser 3 项、Backends 1 项和 LanguageServer 1 项仍断言旧语义。保留历史差分语料及金标准，为已裁定的单个差异增加精确诊断和词法前缀校验；其余历史用例按新语义调整。Parser 13 项、Backends 1 项和 LanguageServer 1 项定向复测通过，完整档仍须重跑。
- CMD-056 第二次完整档：六个项目通过，Integration 11 项因解析器差分测试源文件指纹变化而连带失败。核对该文件只有 R16 的定向差异断言后，更新来源契约指纹；`BenchmarkScriptInventoryTests` 33 项定向复测通过。完整档需再次运行。
- CMD-056 第三次完整档：`python3 tools/dev_check.py --tier full` 通过，七项目对账 13,107 条无失败，示例 30 通过、3 个已登记不兼容（运行 ID `20261230T084907Z-84eb1bca`）。契约 evidence 为 13,568 Passed、866 KnownFailure、0 Undecided；严格档仍未清零。
- CMD-028：新解析树测试修复前 3 项失败、1 项通过；按 `and > xor > or` 分层后，解析器优先级及条件模式定向 64 项、运算符契约类 51 项通过。另补充 `or`/`xor` 下嵌套模式绑定的拒绝测试，模式解析器 15 项通过。32 条 CMD-028 登记已移除；标准档通过：零警告构建、架构测试 79 项、契约测试 4,171 项及官方示例 30 项通过，3 项已登记不兼容。
- CMD-029：解析树回归修复前三项失败，修改后异步与优先级解析器 39 项通过，运算符契约类 52 项通过。原有两个索引契约改用 `(await task)[i]` 明确等待结果索引，新增 `await tasks[i]` 等待索引结果以覆盖方案中的后缀结合；标准档通过，架构 79 项、契约 4,183 项、示例 30 项通过，3 项已登记不兼容，另有 1 条契约缺少环境。
- CMD-115：新增命令行符号继承、模块本地符号隔离契约，修复前两项均失败，修复后两项通过。VM 字节码在需要携带预定义符号时使用 2.5，普通文件仍写 2.4；含读回后运行模块的定向序列化测试与旧格式测试共 87 项通过。完整档待运行。
- CMD-115 补充：主脚本 `#define` 的四种执行方式先均输出错误分支，调整符号快照时机后通过。CMD-117/118：无块 `async scope`、空泛型参数原先均被解析器接受，修复后解析器相关 22 项、对应三模式与 VM 往返契约通过。
- 本轮首个完整档（`20261230T130220Z-2a967c86`）：构建零警告，六个测试项目通过；Parser 的历史差分因 CMD-028 两个语料的 AST 合法改变而失败。已保留原金标准，并在确认词法记录不变后固定两份完整新记录的哈希；Debug 下深层语料暴露的解析栈增长也已用优先级爬升消除，差分及新增语法定向 18 项通过。后续改动需要重跑完整档。
- CMD-094：三个索引解析树测试修复前失败、切片对照通过；修复后四项全部通过，运算符契约类 52 项通过。完整档仍待覆盖该改动。
- CMD-063：函数外及顶层普通块中的 `yield` 修复前均被接受，修复后解析器及异步语法 19 项、模式与异步资源契约 34 项通过；函数和顶层异步流中的合法 `yield` 保持通过。分级自检待运行。
- CMD-026：新增整数幂边界及混合数值求和用例，修复前溢出用例失败；修复后新旧运算符契约共 57 项通过，包含错误行号与 VM 往返，完整档待运行。
- 完整档 `20261230T132745Z-962e5553` 未通过：Parser、Conformance、Runtime、Backends、Libraries 均通过；执行期间源码继续修改，Integration 的历史语料责任文件哈希失配，LanguageServer 增量构建碰到已修复的中间编译错误。已更新责任文件哈希，需保持源码静止后重跑完整档。
- 2026-12-30，P0-03：严格档已通过前置布局和历史检查，Release 构建 0 警告、0 错误；测试运行中断（退出 130），尚无完整基线。性能档未完成，仍需单独运行。

## 3. 方案编写时的检查

- 2026-12-29 `python3 tools/dev_check.py --tier fast`：退出码 0，布局检查通过（0 条存量债务，134 个 >600 行存量文件在基线内）。

## 4. 收口记录（2026-12-31）

- 全量 Conformance 审计 `audit10`（`O8_CONFORMANCE_RUN_ID=audit10 O8_CONFORMANCE_EVIDENCE_FILE=TestResults/conformance-evidence/audit10.jsonl dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build --logger trx;...`）：**6,360 条全部通过**，0 失败、0 跳过；evidence 14,102 行 bad cases 0。
- P0-04：新增 `AdjudicatedTodoClosureTests`（CMD-119、CMD-122–CMD-140 共 20 条）并在 `AdjudicatedAsyncAndCallbackTests.HostCases` 补 CMD-120、CMD-121、CMD-141；全部经解释器、IL、VM、VM 字节码往返通过。CMD-116/117/118 已在此前登记。新增用例后定向运行 `AdjudicatedTodoClosureTests|AdjudicatedAsyncAndCallbackTests` 36 条全部通过。
- H-02/H-03：VM 宿主方法返回 `Task` 时统一经 `HostTaskBridge.ConvertResult` 包装为 `TaskLangValue`，字段读取/写入解包 `NativeAnyLangValue`；`typeof(client.GetAsync(...))` 三模式均为 `Task`，失败任务 `.Result` 保留宿主异常类型和 `RUNTIME_ERROR`，`Task.WhenAll/WhenAny` 接受宿主任务。契约 CMD-120、CMD-121 通过。
- H-04/R15：宿主任务超时/取消后读取 `.Result` 在解释器、IL、VM 统一抛 `OperationCancelledError`（`OPERATION_CANCELLED_ERROR`）并保留宿主异常原消息；直接 `await` 仍按 CMD-105 报告 `TaskCanceledException`/`RUNTIME_ERROR`。契约 CMD-141 通过。
- A-02：无注解与可空元素列表 `SetItem(i, null)` 保留 `null`（CMD-119、API-INS-432、ApiImmutableList* 用例通过）；显式非可空 `list<int>` 沿用库级既有 `null -> 0` 转换并在 API_REFERENCE、MODE_SUPPORT、CHANGELOG 中写明口径，按现有库契约结项。
- T-05：按源码复核 `TestResults/conformance-inventory.json` 中全部 API 场景关联（`API-CLI` 与构造类名称单独忽略），初始 41 个 API 场景的关联用例源码未调用对应 API；为 19 个聚合用例补齐缺失调用（Global 并发原语、List/Dict/Array/Tuple/Value/Char/TypeValue/Task/Thread、Time/Math/Csv/Database 边界场景），复核后残留 0 项；相关定向 159 条全部通过。
- T-06：`API-MOD-240-import_alias_and_selective` 在回环服务上循环执行 VM 模式 **200 次**，0 失败；无法复现原偶发失败，转为观察项；在 `ApiNetClientContractTests.Four` 生成的 `Use(c)` 中增加仅在失败路径输出的 `client-state:<IsConnected>:<ErrorCode>:<Message>` 诊断，成功输出不变；相关定向测试通过。
- 布局与门禁修复：拆分超限源文件（CSharpTranspiler、ClosureCaptureAnalyzer、IlDynamicIntrinsics、VariateManager、FuncLangValue、BytecodeCompiler、VirtualMachine、AnyLangValue、TypeTemplate、ModuleSystemService 等 partial/独立类文件），刷新 `tests/TestFiles/resource-index.json` 哈希，运行 `contract_rules.py --shrink` 清理 1 条过期债务；`python3 tests/Tools/check_layout.py` 通过（0 条存量债务，133 个 >600 行存量文件在基线内）。
- D-19（按方案可延期）：`StaticSemanticAnalyzer` 的函数类型变量分支未新增静态实参数量/类型诊断；动态契约已统一为 `ARGUMENT_ERROR`/`TYPE_ERROR`（CMD-125 通过），静态诊断留待后续静态语义专项，按原计划不阻塞本收口。
- 收口期门禁问题修复：`ParserDifferentialTests.cs` 调用位置金标准更新后同步 `ExternalCorpusContracts` 的源契约哈希，`BenchmarkScriptInventoryTests` 33 项通过；IL 递归守卫分离同步线程内计数与异步执行流 `AsyncLocal` 计数，避免挂起任务把递归深度泄漏给同线程其他任务，新增默认档回归 `IlAsyncGeneratorStreamTests.CompiledAsyncFanOut_ConcurrentTasks_DoNotLeakRecursionDepth`，性能档 `IlAsyncGeneratorStreamTests` 定向通过。
- 第 1 轮独立审核修复（2026-12-31）：完成 18 项高优先级与 5 项中优先级意见的代码修复与回归补充：IL 集合字面量编译期错误统一为 `TYPE_ERROR`；补强 `AdjudicatedTodoClosureTests` 4 条契约并保持 21 条通过；A-02 显式 `list<int>` 不可变 `SetItem(null)` 统一为 `0`；类型别名/联合注解列表校验与 `int -> double` 提升不篡改源列表；静态字段延迟初始化覆盖顶层函数/构造并支持失败重试；IL 控制流、VM 异步生成器与泛型类方法、共享绑定并发、算术零除边界、IL 递归守卫、解析器边界、VM 命名实参与异常恢复均已覆盖。新增 `CrossModeRegressionTests` 14 项定向测试，并同步更新受行为变化影响的既有契约/保留测试（集合字面量错误码、`list<int>` 不可变元素元数据、具名函数重绑定）。布局检查通过（0 条存量债务，134 个超限存量大文件在基线内），Release 全量构建 0 警告 0 错误。
- 最终严格档：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` 通过，运行 ID `20261230T223757Z-6cd10dcb`；七项目 13,120 项全部通过（Parser 1,517、Conformance 6,434、Runtime 468、Backends 2,262、Libraries 298、LanguageServer 1,012、Integration 1,129），0 失败、0 跳过、0 KnownFailure；契约报告 6,434 条，场景覆盖 3,891/3,893，缺口 0、仅缺陷 0；`known-defects.json` 的 `conformanceEntries` 为 0，无 `Contract.Undecided`。
- 最终完整自检：`python3 tools/dev_check.py --tier full` 退出 0，运行 ID `20261230T225310Z-925b2b7e`；七项目全部通过（13,120 项，0 失败），门禁反向自测全部检出；`Docs/examples` 三模式通过 30、已标注不兼容 3、失败 0。
- 最终性能档：`python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` 退出 0，运行 ID `20261230T230638Z-a6c69187`；七项目 516 项全部通过（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79），0 失败、0 跳过。

## 5. 第 2 轮复审修复（2026-12-31）

针对第 2 轮复审的 10 项遗留意见（7 高、3 中），完成如下修复并补充回归：

- 模块系统与符号提取统一过滤 `IsPresetBuiltinStatic`，空模块或选择性导入不再导出/缓存预设内建静态类。
- 原生 `list<T>` 的 `SetItem`/`Add` 经统一类型校验，支持 `list<Person>`、`list<double>` 等用户类与数值元素写回；`Add` 返回加入值。
- IL `protected` 访问支持跨模块父类解析与 `?.` 调用，并为 `protected` 增加调用方派生关系校验；基类调用派生重写保持虚派发。
- 不可变集合返回值保留类型与不可变性；`TypeChecker` 及强制转换统一 `dict`/`dictionary` 拼写。
- VM 重绑定函数使用独立的 `IsNameRebound`/`IsNestedRebound` 标记（不复用装饰器标志），覆盖直接调用、内联、JIT、模块与异步回退；字节码升级到 2.7 并兼容读取 2.6 及更早版本。闭包回退写全局同步错误位置。
- 解释器局部遮蔽判定结合函数 `Id` 与绑定作用域深度，修复重绑定后遮蔽调用错误。
- 编译器外部模块顶层名收集支持导入别名、模块别名与通配导入。
- 运行时边界：`int.MinValue % -1` 三模式返回 `0`，`int.MinValue / -1` 报 `OVERFLOW_ERROR`；`using`/`LifecycleRuntime` 等待异步释放并传播异常；异步方法字段修改跟踪隔离并在执行后同步；共享绑定锁顺序调整消除 AB-BA 死锁。
- VM 热路径：构造函数快路径补充 `double`/列表校验与参数注解注册，字段与静态字段校验注册列表注解；`StaticFieldsInitialized` 改为 volatile；构造内联缓存仅在实例创建成功后写入。
- 新增 `tests/Old8Lang.Tests.Conformance/Language/Migrated/Contracts/RuntimeAndCompilerRegressionTests.cs`（8 个测试），并补强 `AdjudicatedTodoClosureTests`（CMD-139 回显服务断言命名参数重排与 `contentType`）、`CrossModeRegressionTests.Issue22_*` 约束字段 `x++` 用例；同步 `tests/Catalog/migrated-feature-map.json`。

定向验证：`RuntimeAndCompilerRegressionTests|CrossModeRegressionTests|AdjudicatedTodoClosureTests` 43 项通过；相关 Conformance 过滤套件 797 项通过；Backends 全量 2,262 项、Runtime 全量 468 项通过；字节码序列化相关 136 项通过（含版本 2.7 断言与旧版本兼容）。补充说明：第 2 轮曾将 `SemanticsTests.Stage2_NamedTupleAndSpread_SurviveVersion23BytecodeRoundTrip` 的版本字节断言从 2.6 更新为 2.7；修复后定向通过。Backends 的 `CancellationTokenRetainedTests.Run_CancellationTokenWithTimeout_CancelsAfterTimeout`（性能冒烟计时用例）在首次全量时偶发失败，单项重跑 3 次均通过，后续全量已通过。

### 第 2 轮修复后的最终门禁

- 严格档：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` 通过，运行 ID `20261230T235411Z-c7fa890d`；七项目 13,128 项全部通过（Parser 1,517、Conformance 6,442、Runtime 468、Backends 2,262、Libraries 298、LanguageServer 1,012、Integration 1,129），0 失败、0 跳过、0 KnownFailure；契约报告 6,442 条，场景覆盖 3,891/3,893（99.95%），缺口 0、仅缺陷 0、deferred 2。
- 完整自检：`python3 tools/dev_check.py --tier full` 退出 0，PR 档运行 ID `20261231T000925Z-b968f07d`；七项目 13,128 项全部通过，门禁自测各项检出；`Docs/examples` 三模式通过 30、已标注不兼容 3、失败 0；零警告 Release 构建。
- 性能档：`python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` 退出 0，运行 ID `20261231T002308Z-79b3e72c`；七项目 516 项全部通过（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79），0 失败、0 跳过。
- 布局检查 `python3 tests/Tools/check_layout.py` 通过：0 条已登记存量债务，134 个 >600 行存量文件在基线内。Release 全量 `dotnet build Old8Lang.slnx -c Release -warnaserror` 0 警告 0 错误。

## 6. 第 3 轮复审阻塞问题修复（2026-12-31）

第 3 轮复审确认第 1、2、3、4、8、9、10 项闭环，指出第 5、6、7 项修复新引入 3 处阻塞回归，已集中修复并补回归：

- **VM 重绑定扫描与运行期嵌套写回判定**：`MarkReboundFunctions` 改为扫描已编译字节码的真实 `OpCode.StoreGlobal` 指令，排除函数声明自身的 `StoreGlobal`（由字节码访问器登记引用），形参/局部/类字段赋值不再误标；字节码扫描在主函数编译后、优化前执行。`GlobalSlot` 新增 `LastStoreFromNested`，解释器帧循环、栈指令、JIT 快路径/慢路径与闭包回退写全局统一记录来源帧，`IsStoredBeforeDeclaration` 改按该运行期标记判断，不再依赖静态 `IsNestedRebound`。重绑定函数若全局仍指向同名 `FunctionMetadata`（重载组或嵌套重绑定尚未执行），`TryResolveCallableFunction` 仍按调用点索引派发重载；`ResolveAsyncCallFunction` 同样识别同名函数/声明前 dual-use，异步调用遇到非可调用重绑定值统一报 `TYPE_ERROR`（原先报 `METHOD_NOT_FOUND_ERROR`）。
- **解释器类方法裸调重载**：`InterpreterVisitor` 的局部遮蔽判断改为 `bindingDepth > 0 && bindingDepth != FieldBindingScopeDepth`，不再把 `FieldBindingScopeDepth` 注入的实例方法表误判为重绑定遮蔽，类方法内裸调同族重载恢复 `implicitThis` 重载匹配。
- **IL 跨模块延迟静态字段共享判定**：`RoslynModuleGraph` 新增 `DeferredStaticFieldRegistry`，各模块转译器把自身实际算出的延迟静态字段键集合发布到共享注册表，根模块/其他模块引用外部类时直接复用提供方模块判定，不再用根模块的导入表启发式重算；本模块 `CollectDeferredStaticFields` 顶层集合补入模块别名（`_imports.ModuleAliases.Keys`），外部模块导入本地符号名随 `ImportedModuleInfo` 一并传递，通配符判定仅在 `ModuleAlias is null` 时生效。
- **回归测试**：`RuntimeAndCompilerRegressionTests` 新增 `Vm_FunctionRebindingScan_IgnoresLocalScopeAndReportsAsyncTypeError`（覆盖无关形参/局部/字段不影响声明前 dual-use、嵌套重绑定执行前仍走原函数、同名重载不被无关作用域赋值破坏、异步重绑定不可调用值在 VM 与字节码往返报 `TYPE_ERROR`）、`Interpreter_ClassMethodBareOverloadCall_ResolvesArity`（三模式/往返类方法裸调重载）、`ModuleAliasAndUnrelatedWildcardImport_DeferredStaticField_IlAndVm`（模块别名导入静态字段、通配导入与无关模块同名碰撞的 IL/VM 编译与结果）。

定向验证：上述回归连同 `CrossModeRegressionTests`、`AdjudicatedTodoClosureTests` 共 46 项通过；`Adjudicated|ModuleSystem|ModulePreprocessor|Function|Overload|Bytecode|StaticField|Decorator|Closure` 相关 Conformance 过滤 651 项通过；`SemanticsTests|ApiNetClient|ApiModule` 过滤 343 项通过；Backends 全量 2,262 项、Runtime 全量 468 项通过；`check_layout.py` 通过（拆分新增辅助文件后 0 条存量债务，134 个 >600 行存量文件在基线内）；Release 全量构建 0 警告 0 错误。

### 第 3 轮修复后的最终门禁

- 严格档：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` 通过，运行 ID `20261231T104038Z-615eeec2`；七项目 13,131 项全部通过（Parser 1,517、Conformance 6,445、Runtime 468、Backends 2,262、Libraries 298、LanguageServer 1,012、Integration 1,129），0 失败、0 跳过、0 KnownFailure；契约报告 6,445 条，场景覆盖 3,891/3,893（99.95%），缺口 0、仅缺陷 0、deferred 2。
- 完整自检：`python3 tools/dev_check.py --tier full` 退出 0，PR 档运行 ID `20261231T105700Z-36411fa3`；七项目 13,131 项全部通过，门禁反向自测均检出；`Docs/examples` 三模式通过 30、已标注不兼容 3、失败 0；零警告 Release 构建。
- 性能档：`python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` 退出 0，运行 ID `20261231T111139Z-c9a84a99`；七项目 516 项全部通过（Parser 4、Conformance 75、Runtime 49、Backends 264、Libraries 11、LanguageServer 34、Integration 79），0 失败、0 跳过。
- 布局检查 `python3 tests/Tools/check_layout.py` 通过：0 条已登记存量债务，134 个 >600 行存量文件在基线内。Release 全量 `dotnet build Old8Lang.slnx -c Release -warnaserror` 0 警告 0 错误。

## 7. 第 4 轮独立复审与最终确认（2026-12-31）

- 第 4 轮独立复审结论：**通过**。Reviewer 逐项核对第 3 轮 3 项阻塞回归修复及本轮改动文件，并独立复验构建、门禁、官方示例、新增回归与三项最终门禁产物。
- 最终代码与门禁一致性：最后一次代码/测试修改后未再改动；三项最终门禁均晚于该时间执行（严格档 `20261231T104038Z-615eeec2`、完整自检 `20261231T105700Z-36411fa3`、性能档 `20261231T111139Z-c9a84a99`），按复审意见直接作为最终全量测试证据：
  - 严格档 13,131/13,131 通过，evidence 14,342/14,342 全部 `Passed`，`known-defects.json` 的 `entries`/`conformanceEntries`/`skippedEntries` 均为 0，无 `Contract.Undecided`。
  - 完整自检 13,131/13,131 通过，官方示例 30 通过 / 3 已标注不兼容 / 0 失败。
  - 性能档 516/516 通过。
- Reviewer 独立复测：`dev_check.py --tier fast` 通过（0 存量债务，134 个存量文件在基线内）；`run_tests.py --self-test` 通过；`git diff --check` 无输出；`run_examples.py` 通过；定向回归 46/46、Architecture 79/79 通过。
- 验收状态：spec A1–A7 均已满足，代码审核与测试通过；当前 453 个未提交改动保持原样（未提交、未推送、未合并）。未验证/延期项：P7-05 云端三平台 `full` 复验、D-19 静态语义诊断延期项及 `changes/Todo.md` 中不阻塞交付的观察项与后续建议。
