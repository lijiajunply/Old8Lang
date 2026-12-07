# 审核问题修复记录（对应 review.md）

- 起始日期：2026-12-07
- 审核报告：[review.md](review.md)（原文保留不改）
- 状态说明：待修复 / 修复中 / 已修复（附回归证据）/ 不成立（附精确证据）

## 复现基线（2026-12-07，修复前，`Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll`）

| 项 | 复现文件 | 实测 | 预期 |
|---|---|---|---|
| C1 场景1 | `/tmp/lp_fix/c1a.old8` | `-f g=4`；`-vm 14` | 两端 `g=4` |
| C1 场景2 | `/tmp/lp_fix/c1b.old8` | `-f sum=198`；`-vm sum=boomboom` | 两端 `sum=198` |
| H1a | `/tmp/lp_fix/h1a.old8` | `-vm 2`；`-f [TYPE_ERROR] ...但得到 IntLangValue` | 两端 `2` |
| H1b | `/tmp/lp_fix/h1b.old8` | `-vm hits=1 r=1`；`-f hits=2 r=2` | 两端 `hits=1 r=1` |
| H2a | `/tmp/lp_fix/h2a.old8` | `-vm x_after=99 r0=2`；`-f x_after=2 r0=2` | 两端 `x_after=99 r0=2` |
| H2b | `/tmp/lp_fix/h2b.old8` | `-vm r0=10 r1=20`；`-f [NAME_ERROR] 名称 'k' 未定义` | 两端 `r0=10 r1=20` |
| H4 | `/tmp/lp_fix/h4.old8` | 三模式均 `r=10` | 三模式均 `r=20` |

## 修复状态

| 项 | 状态 | 修复说明 | 回归证据 |
|---|---|---|---|
| C1 | 已修复 | VM finally 展开：待返回值从共享求值栈移入 `ref PendingReturnState`；finally 体内 return/return void/throw 被解释为状态转移；异常传播路径的 finally 内 return 丢弃值（与解释器一致）、throw 转派；`executed` 集合防止嵌套 return 重复执行外层 finally | `/tmp/lp_fix/c1a..f` 全部与解释器一致（c1a g=4，c1b sum=198，c1c 异常传播，c1d r=7，c1e 2/2，c1f fin/f=1）；`TestFiles/VirtualMachine/finally_return_override.old8` 通过（-f/-vm；IL 禁止 finally 内 return 属既有约束） |
| H1 | 已修复 | 解释器管道左侧求值后包成 `ValueExpression`（Accept 直接返回已求值对象），避免生成器被再次步进、元组/字典/数组字面量被重复求值 | `/tmp/lp_fix/h1a..c` 三模式一致（h1a=2，h1b hits=1 r=1，h1c hits=1 res=1）；`pipeline_p3.old8` 新增第 13/14 节 H1 回归，-f/-il/-vm 全部通过 |
| H2 | 已修复（含 2026-12-07 主控补充验收） | 解释器惰性推导式改为按绑定捕获定义帧（`LazyComprehensionCapture`）：持有定义帧各作用域字典引用，消费时读取绑定当前值（同帧内对局部变量的后续赋值、同帧闭包写回均可观察）；`VariateManager.RemoveChildren` 在清空作用域前经 `IFramePoppingListener` 通知捕获冻结该作用域最终值，序列逃逸出函数后仍读到最终值且不会读到回池复用字典；跨线程/令牌失效退回创建时快照（与闭包存活判断一致）。循环绑定仍写入新建子作用域（`SetLocal`），不泄漏外部。 | 原 `h2a..b` 三模式一致（`x_after=99 r0=2`、`r0=10 r1=20`）；主控补充场景 `/tmp/lp_fix/h2c`（函数内 `factor<-2; seq<-(x*factor for x in [1]); factor<-3; return seq`）现三模式均 `r=3`（修前 `-f` 为 2）；`h2d`（同帧闭包写回 `factor+5` 后返回再遍历）现三模式均 `r=7`（修前 `-f` 为 2）；三模式 `lazy_comprehension_p1.old8` 新增第 8/9 节（必要时按模式编号）后全部通过 |
| H3 | 已修复 | 移除按元素增长的 `wrappers` 列表；回调生命周期改由 `ParallelMapState` 的 `_activeCallbacks` 计数 + 排空 TCS 管理（`Register` 在启动回调前同步递增，`RunCallbackAsync` 在释放信号量后递减，排空等待于 pump 结束后进行，无先移除后添加竞态），结构上不再保留任何 O(元素数) 集合 | xUnit `ParallelMap_LongStream_DoesNotRetainPerElementTasks`（PerformanceSmoke，`[Collection("Sequential")]`）：200 万元素中途强制 GC 实测额外占用 0.82MB（旧实现按元素保留 Task 约 160MB 以上），阈值 16MB；`AsyncSequenceRuntimeTests` 16 项全部通过 |
| H4 | 已修复 | `ParseTernaryExpression` 的 true/false 分支改用 `ParsePipelineOperand()`（不再调用含管道延续的 `ParseExpression()`），`cond ? a : b \|> F` 归约为 `(cond ? a : b) \|> F`；分支内需管道时用括号 | `/tmp/lp_fix/h4.old8` 三模式由 `r=10` 变为 `r=20`；三模式 `pipeline_p3.old8` 新增无括号 `flag ? 2 : 99 \|> twice` 断言（=4）全部通过；`SyntaxTests/pipeline_syntax.old8` 语法检查 exit 0 |
| H5 | 已修复 | 根因与建议位置略有差异：真正缺失在 `AsyncExpressionAwaitLowerer.ContainsAwait/LowerExpression`——状态机分析前本应把表达式内 await 提升到栈空位置（临时变量赋值），但降级器不认识 `PipelineExpression`/`LazyComprehension`，await 原样留在管道/推导式内，分析器也未遍历，代码生成才报「未登记」。修复：降级器补两类节点的包含检测与降级（管道左值/显式参数/惰性推导式外层来源中的 await 提升为 `< >__async_tmp_N <- await …`，右侧含 await 时对非纯左值先快照保持求值顺序）；惰性推导式延迟部分（筛选/投影/内层来源）的 await 无法回到 MoveNext 入口，降级器直接给出明确编译错误；分析器补 `PipelineExpression`/`LazyComprehension` 防御分支，遗留位置（如 case 值）给出「暂不支持该位置…请先赋给变量」而非「分析阶段未登记该节点」 | `/tmp/lp_fix/h5b.old8` 三模式一致 `r=10 n=3 ord=9`（修前 -il 编译失败）；三模式 `pipeline_p3.old8` 新增第 14/15 节 H5 回归（两侧 await=10、显式参数 await=10）、`lazy_comprehension_p1.old8` 新增外层来源 await 节全部通过；`-s` 两文件 exit 0；负向 `/tmp/lp_fix/h5c.old8` 投影内 await 输出明确「IL 模式暂不支持惰性推导式投影表达式中的 await」 |
| M1 | 已修复 | 消费方 break 离开后：main loop 增加 `cleanupErrorPropagated` 标记，异常路径已转派则不重复；finally 中在 `Fault is null` 且未取消时把晚到 `CleanupError` 重新抛出（成功完成路径在完成分支直接转派并置标记） | xUnit `ParallelMap_ConsumerBreak_CleanupErrorPropagatesWithoutOriginalFault`：MoveNext 一次后 `DisposeAsync` 实测抛出同一 cleanup 异常实例；原 CleanupError 系列用例保持通过 |
| M2 | 已修复 | 泵循环在 `state.Gate` 内读取 `ProducerDone`（快照到局部变量），`CompleteWithoutResult` 在削减 outstanding 后释放 `wake` 信号量，避免泵睡眠错过完成通知 | 代码证据；`AsyncSequenceRuntimeTests` 16 项全过（含提前完成/取消/故障路径），P5 三模式套件通过 |
| M3 | 已修复 | `InvokeFunctionObjectAsync` 不再在调用前拒绝非 async 函数：非 async 函数在 worker VM 中先执行，返回值经 `ToAsyncResult` 按解释器/IL 共同契约校验（`Task`/`TaskLangValue` 均可，其余报 TypeError）；async 路径保持原 `Task.Run` 直接返回形态，避免 `ContinueWith(task.Result)` 把异常包成 AggregateException | 复现 `/tmp/lp_fix/m3.old8`（`func wrap(x){return workAsync(x)}` 传入 ParallelMap）：修前 `-f/-il r0=10 r1=20`，`-vm` 报「不是异步函数」；修后三模式均 `r0=10 r1=20`。三份 `async_sequence_p5.old8` 新增第 12 节回归，-s/-f/-il/-vm 全部通过；负向 `async_sequence_callback_not_task_error.old8` 三模式仍按预期报错 |
| M4 | 已修复 | `LazySequenceCallbacks` 新增 `EnsureCallable`（放行 IL/VM 的合法函数表示：委托、`FuncLangValue`/`AsyncFuncLangValue`、`ClosureValue`、`FunctionMetadata`；VM 函数引用实测只有 `FunctionMetadata`/`ClosureValue`，不含 int，故 int 字面量可安全拒绝）；`NativeLazySequenceRuntime.Where/Select/SelectMany` 与 `NativeAsyncSequenceRuntime.ParallelMap` 在构建期调用校验 | 复现 `/tmp/lp_fix/m4.old8`（空来源 + `123` 回调）：修前 IL/VM `survived=3`（Where/Select/SelectMany 静默通过；ParallelMap 原也在消费时才报），修后三模式 `survived=0`。三份 `lazy_sequence_operations_p2.old8` 追加 M4 回归（三函数全被拒）、三份 `async_sequence_p5.old8` 追加第 13 节（ParallelMap 被拒），-s/-f/-il/-vm 全部通过；命名函数回调（`isEven`/`double` 等）未误伤 |
| M5 | 已修复 | `NativeLazySequenceRuntime.EnumerateLevel` 不再硬转 `(bool)`，改经新增 `LazySequenceCallbacks.ToConditionBool` 归一化；报错文案与解释器一致（「期望布尔表达式」），接受原生 `bool` 与 `BoolLangValue` | 复现 `/tmp/lp_fix/m5b.old8`（`(x for x in [1, 2] if 123)`）：修前 IL/VM 为 `InvalidCastException`/`RUNTIME_ERROR`，修后三模式均 `[TYPE_ERROR] 类型不匹配: 期望布尔表达式，但得到 IntLangValue/Int32`。三份 `lazy_comprehension_p1.old8` 追加 M5 回归（捕获 TYPE_ERROR、正常条件不受影响），-s/-f/-il/-vm 全部通过 |
| M6 | 已修复 | 两处回退路径均改为显式 `new VariateManager { StandardLibraries = StandardLibraryCatalog.Empty }`：`LazySequenceCallbacks.Invoke`（NativeLazySequenceValue.cs）与 `AsyncSequenceRuntime.InvokeCallbackAsync`（AsyncSequenceRuntime.cs）。行为不变（属性默认即 Empty），改为符合 old8lang-dev §3「新建 VariateManager 必须传宿主目录」的显式约定 | 构建 0 警告 0 错误；`dotnet test --filter FullyQualifiedName~Old8Lang.Tests.Architecture` 73/73 通过（含 HostModuleIsolationTests） |
| L1 | 已修复 | `RunWithGeneratorContext` 新增 `IAsyncSequenceProvider` 分支与 `RunGeneratorContextAsyncSequence`：枚举器跨 yield 缓存于 `AsyncStreamCache`，正常完成/break 时 `DisposeAsync` 并清理缓存与 LoopStates（yield 时保留枚举器）；配套 `AsyncGeneratorStateMachine` 新增 `PersistentStreamObjects`，把非 `LangValueType` 的缓存（枚举器）与 LangValueType 流一起跨 ExecuteStep 保存/恢复/重置。修复前 `async for item in ParallelMap(...) { yield item }` 每步重建来源并重复产出（`-f` 死循环，456% CPU）；修复后三模式一致 | `/tmp/lp_fix/l1.old8` 三模式 `n=3 first=10 last=30`；`/tmp/lp_fix/l1b.old8`（并行度1/容量1、消费方 break）三模式 `first=10 n=1`（旧路径整批 `GetItems()` 为 n=6，证明逐项惰性消费）；三份 `async_sequence_p5.old8` 新增第 14 节（跨 yield 三次产出 + break 后 trace<4），`-s` exit 0，`-f/-il/-vm` 全部输出「P5 … 全部检查通过」 |
| L2 | 已修复 | ① `ToCapacity(object?)` 增加 `long` 分支：按负数/超上限分别报 `ArgumentError`，范围内转 `int`（与 `ToIntArgument` 口径一致）；② `ListLangValue.SetSlice` 在 `InsertRange` 前调用 `CapacityListRuntime.EnsureBeforeAdd(Values, valuesList.Count)`；③ VM 命名参数全局函数未匹配任何重载时，新增 `ThrowIfUnknownNamedGlobalArgument`：参数名不属于任何重载则报 `ArgumentError「全局函数 'X' 没有名为 'y' 的参数」`，否则才回落 `MethodNotFoundError`；IL `TryEmitNamedGlobalFunctionCall` 在多重重载时优先选择覆盖全部命名参数的候选（当前所有全局函数组均为单重载，属防御性修正） | 新增 xUnit：`ListWithCapacityFunction_Build_AcceptsLongWithinCapacity`（16L → Capacity=16）、`ListWithCapacityFunction_Build_RejectsOutOfRangeLong`（int.MaxValue+1 与 -1L 均 `ArgumentError`）、`SetSlice_RespectsHint`（hint(1000,4) 切片插入 8 项后 Count=10 且 Capacity≥10）；`CapacityListRuntimeTests` 13/13 通过。新增三份 `named_global_arg_unknown_error.old8`（末行 `error`）：`-f/-il/-vm` 均 exit 1 且报 `[ARGUMENT_ERROR] … 没有名为 'foo' 的参数。可用的参数名称: n`（修前 VM 为 MethodNotFound） |
| P6 证据 | 已补 | `LazyPipelineEvidenceTests`（`[Collection("Sequential")]`、`Category=Performance`）6/6 通过：冷/热拆分（冷合计中位 0.27ms、热中位 0.17ms）、进程级分配（惰性 Take(10) 中位 110744B vs 立即全量 969451376B，8754×）、全量消费后保留 4.67MB、WeakReference 释放存活 False/False、异步 ParallelMap 分配中位 252200B/延迟中位 0.62ms、编译耗时（解析 0.09ms / IL 53.09ms / VM 11.35ms）。外部 Release CLI `/usr/bin/time -l` 三轮：惰性 Take(10) 峰值 RSS -f 61.8MiB / -il 67.0MiB / -vm 66.0MiB，对照立即全量 -f 81.9MiB。释放测试中发现两个既有静态根（TypeChecker ThreadStatic 与 `Old8Exception.CurrentSourceContextProvider`）会保留最近解释器，与惰性序列无关，已中和后验证；详见 test.md「P6 证据补齐」节 | 命令与全部数字见 [test.md](test.md) 2026-12-07（P6 证据补齐，审核后）节；独立控制台复现三场景全部回收 |

## 交接状态（2026-12-07）

- 产品代码已冻结：上述修复完成后未再修改产品源码；本轮只更新 test/task/fixes 文档。
- 修复后已实测：`dotnet build Old8Lang.sln` EXIT=0（0 错误，12 条既有分析器警告）；`TestFiles/run_syntax_tests.sh --no-build` EXIT=0，121/121。
- 其余完整脚本、全量 xUnit、Architecture 与性能档按主控要求待 agy 复审通过后执行；未提交、未推送、未创建 PR。

## Round 2 修复（2026-12-07，R2-1～R2-7）

第二轮复审（review.md 末尾 Round 2）不通过，按主控指示解除产品冻结，逐项复现并修复全部 R2-1～R2-7（不只 High），补回归后再次交主控安排第三轮复审。review.md 原文未改动。

| 项 | 严重度 | 根因 | 修复 | 回归证据（实测） |
|---|---|---|---|---|
| R2-1/R2-2 | High | VM finally 展开的 Throw 分支把 finally 内部自捕获的异常一律当作「已转移」，导致 return 值丢失、原异常被吞 | `VirtualMachine.Exceptions.cs` 的 `ExecuteFinallyBodyForReturn` 与 `ExecuteFinallyBlock` 在 `TryHandleExceptionInline` 命中后检查 `frame.IP`：仍落在 `[finallyStart, finallyEnd)` 内时清空 `InlineExecutedFinallyStarts` 并 `continue` 继续执行 finally 内的 catch 体；仅当 IP 越出 finally 区间才按期转移。异常路径的 Return/ReturnVoid 恢复 `savedIP` 并返回 `FinallyBodyOutcome.Completed`，不再继续执行 return 之后的 finally 语句 | `finally_self_catch_r2.old8`：`-f`/`-il`/`-vm` 全部 EXIT=0（return 场景=1 且 caught:ignored；throw 场景 inner_caught + outer_caught:orig） |
| R2-3 | Medium | 异常传播路径上 finally 内 return 只弹出返回值，未终止 finally 剩余语句 | 同上，异常路径 Return/ReturnVoid 恢复 `savedIP` 后直接返回 `Completed`（解释器语义：finally 内 return 后只执行 catch 首条语句即结束） | `finally_return_r2.old8`：`-f`/`-vm` 均 caught=orig\|0（`after` 保持 0，未执行 return 后语句）；IL 按既有约束编译期禁止 finally 内 return，未纳入该模式（见 Todo.md） |
| R2-4 | High | 全局槽监听器只在作用域池回收时清理；长寿命宿主下全局槽永不冻结，监听器强引用永久泄漏，出栈通知 O(N) | 改为 `CapturedFrameEnvironment` + `FrameCaptureHandle` 单帧环境模型：`VariateManager.CaptureFrame()` 每帧至多一个环境，仅在 `Scopes.Count > 1` 时注册监听器；帧出栈 `OnFramePopping` 标记槽位 Popped，`Scopes.Count == 2` 时注销监听器并 `ReleaseCapturedFrame`；环境只在前端局部帧存活期间被 manager 引用，不使用弱引用，也无需快照 | 新增 xUnit（性能档，Sequential）`LazySequenceValue_ReleasesWhileHostManagerStaysAlive`：宿主 manager 存活、`del seq` 后 WeakReference 序列 IsAlive=False；`LongLivedHost_BatchCreateRelease_DoesNotAccumulateFrameListeners`：500 批创建/释放后 `_framePoppingListeners` 为空、`_capturedFrame` 已解绑（输出「监听器=0，捕获环境=已解绑」）。两项 2/2 通过（80ms） |
| R2-5 | High | 跨线程/令牌不一致时回退到创建时快照，违反晚绑定（同一函数内定义后再赋值、异线程消费读旧值） | `LazyComprehensionCapture` 正常路径改为 `CaptureFrame()` → `FrameCaptureHandle`；消费时 `CreateView()` 基于共享作用域字典和 `ScopeTokens`，携带宿主目录 `StandardLibraries = _home.StandardLibraries`。仅当 `ScopeTokens.Count != Scopes.Count`（生成器恢复的 manager）才退回快照；出栈与跨线程路径均不再静默快照 | `lazy_late_binding_r2.old8`：`-f`/`-vm` 均 r0=10 r1=20（定义后改绑定可见）；IL 因既有「async 函数局部变量被闭包/推导式捕获」限制无法执行（Todo.md 既有条目），未纳入 |
| R2-6 | Medium | 函数返回后同帧闭包写回与惰性序列不同步（解释器闭包写回走克隆帧） | `FuncLangValue` 捕获帧与惰性推导式共用同一 `CapturedFrameEnvironment`；解释器执行闭包时在 `Resolve()` 视图中读写同一绑定，函数返回后写回对后续消费可见；局部 `del` 与池复用隔离由 Popped 槽位标记保证 | `lazy_closure_writeback_r2.old8`：`-f`/`-il`/`-vm` 全部 r0=7；CHANGELOG 与 MODE_SUPPORT 已按用户可见语义补充「函数返回后同帧闭包写回可见」 |
| R2-7 | Medium | 解释器异步生成器提前 break/throw/return/Reset 未释放跨 yield 缓存的内部枚举器，ParallelMap 在途回调继续执行 | `AsyncGeneratorStateMachine.PersistentStreamObjects` 统一登记原生 `IAsyncEnumerator<object?>`；`ClosePersistentStreams()` 逐个 Dispose、递归关闭 `__stream__` 的 `AsyncGeneratorLangValue`/`AsyncStreamLangValue`、清空登记；`AsyncGeneratorLangValue.Close()` 取消 CTS 并调用清理，清理异常仅在无原发异常时抛出（故障优先）；`Reset()` 同样清理；`RunAsync` 增加 `Closed` 守卫。VM 侧 `CloseAsyncGenerator`/`ResetAsyncGenerator` 只 Dispose 暂停帧中的枚举器，枚举器 `finally { CloseQuietly(); }` 把 for-in 展开接到 VM 资源释放，行为与解释器一致 | 新增 xUnit `AsyncGeneratorResetTests`（Sequential）：`Reset_DisposesPendingInnerEnumerator_AndWaitsInFlightCallbacks`、`Dispose_...` 2/2 通过（485ms）；`async_generator_exit_r2.old8`（break/throw/return 三条路径 + 300ms 后复查）`-f`/`-il`/`-vm` 全部 EXIT=0，started==finished |

定向验证（严格四级顺序，仅本次相关用例）：

1. `-f`：`finally_self_catch_r2`、`finally_return_r2`、`lazy_late_binding_r2`、`lazy_closure_writeback_r2`、`async_generator_exit_r2` 全部 EXIT=0。
2. `-il`：`finally_self_catch_r2`、`lazy_closure_writeback_r2`、`async_generator_exit_r2` EXIT=0；`finally_return_r2`（finally 内 return 编译期被拒）与 `lazy_late_binding_r2`（变量 'factor' 未声明）为 Todo.md 记录的既有 IL 限制，非本次回归。
3. `-vm`：五个用例全部 EXIT=0。
4. `dotnet build Old8Lang.sln`：EXIT=0，0 错误。
5. `dotnet test --filter "FullyQualifiedName~AsyncGeneratorResetTests"`：2/2 通过。
6. `dotnet test --settings performance.runsettings --filter "FullyQualifiedName~LazySequenceValue_ReleasesWhileHostManagerStaysAlive|FullyQualifiedName~LongLivedHost_BatchCreateRelease_DoesNotAccumulateFrameListeners"`：2/2 通过，输出「宿主管理器存活期间，已丢弃的惰性序列仍存活=False」「长寿命宿主批量创建/释放 500 次后：帧出栈监听器=0，捕获环境=已解绑」。
7. `dotnet test --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：73/73 通过（238ms）。

## 交接状态（Round 2 修复后，待第三轮复审）

- 全部 R2-1～R2-7 已修复并完成上述定向回归；产品修改到此停止，交主控安排 agy 第三轮只读复审。
- 按主控指示，本轮不重跑整套门禁（解释/IL/VM 完整脚本、全量 xUnit 默认档、性能档、四套脚本），待第三轮复审通过后的整体测试执行。
- 未提交、未推送、未创建 PR。
