# 测试计划与记录

## 当前记录

2026-12-07（P0）：按 design.md §8 完成代码核对（解析、yield、三端推导式、LINQ 实例方法、Channel、全局函数注册、IL 函数引用/类型推断），未改产品代码，未执行 dotnet 构建或功能测试。冻结契约与既有冲突见 design.md §8；P1 起逐级实测记录追加在下方。

2026-12-07：本次只新增设计文档和入口索引；未改产品代码。未执行 dotnet 构建、功能或性能测试，不声称拟议语法可运行。已检查文档状态、相对链接和 diff 空白。以下均为待实施测试。

2026-12-07（P1 完成）：`dotnet build Old8Lang.sln` 0 错误。四级用例实测：
- 语法：`TestFiles/SyntaxTests/lazy_comprehension_syntax.old8`（`-s` EXIT=0）、`lazy_comprehension_missing_in.old8`（`-s` EXIT=1，语法错误）。
- 解释：`TestFiles/InterpreterTests/lazy_comprehension_p1.old8` EXIT=0（创建期外层来源一次且零投影/条件读取、重复消费、晚绑定、循环变量契约、嵌套来源、生成器惰性、谓词短路）；`lazy_comprehension_single_shot_error.old8` 按约定以 `error` 结尾，去掉末行单独运行得到真实运行时错误 `INVALID_OPERATION_ERROR 单次来源已被消费，不能再次遍历`（EXIT=1）。
- IL：`TestFiles/CompilerTests/lazy_comprehension_p1.old8` EXIT=0；`lazy_comprehension_single_shot_error.old8` 去掉末行运行，异常栈落在 `LazySequenceRuntime.SingleShotEnumerable.GetEnumerator`（EXIT=1）。
- VM：`TestFiles/VirtualMachine/lazy_comprehension_p1.old8` EXIT=0；`lazy_comprehension_single_shot_error.old8` 去掉末行运行，异常栈落在 `NativeLazySequenceRuntime.EnumerateLevel`（EXIT=1）。
- 单次来源消费一次后正常结束的 IL 探针：修复 `RuntimeGlobalWriter` 后在程序结束回写时不再枚举惰性序列（此前会把投影/筛选再执行一遍并在单次来源上误抛），EXIT=0；VM 无回写枚举问题。
- P1 期间修复的三个后端缺陷：IL `CreateComprehension` 六参调用栈平衡；IL for-in 循环变量需同步写入被捕获槽位；IL 顶层变量回写对 `NativeLazySequenceValue` 的隐式枚举。

2026-12-07（P2 完成）：同步惰性序列操作以全局函数交付，`dotnet build Old8Lang.sln` 0 错误。实现为 `LazySequenceFunctions.cs`（9 个函数）+ `LazySequenceOperations` 共享迭代核心 + `NativeLazySequenceRuntime` 后端共享操作；解释器回调经当前作用域执行，IL/VM 经各自注入的调用与来源钩子，无跨后端引用。四级用例实测：
- 语法：`TestFiles/SyntaxTests/lazy_sequence_operations_syntax.old8`（`-s` EXIT=0）。
- 解释：`TestFiles/InterpreterTests/lazy_sequence_operations_p2.old8` EXIT=0，覆盖 Where/Select/SelectMany/Take/Skip/ToList/Any/Fold/ForEach、组合链、Range 来源、创建期零回调、Take(0) 零上游触碰、可重复来源重复消费、生成器单次来源首次消费、无限来源 `Take(3)` 预算、Any 首匹配短路、Fold 顺序、ForEach 顺序；`lazy_take_negative_error.old8` 实测 `ARGUMENT_ERROR Take 的 count 不能为负数`（EXIT=1）；`lazy_single_shot_second_use_error.old8` 实测 `INVALID_OPERATION_ERROR 单次来源已被消费，不能再次遍历`（EXIT=1）。
- IL：`TestFiles/CompilerTests/lazy_sequence_operations_p2.old8` EXIT=0（同一矩阵，含未消费链在程序结束回写时不枚举、无限来源与短路）；`lazy_take_negative_error.old8` 实测 ArgumentError（EXIT=1）；`lazy_sequence_single_shot_second_use_error.old8` 实测 InvalidOperationError（EXIT=1）。
- VM：`TestFiles/VirtualMachine/lazy_sequence_operations_p2.old8` EXIT=0（同一矩阵，生成器来源经 `EnumerateSequenceSource` 钩子）；`lazy_take_negative_error.old8` 实测 ArgumentError（EXIT=1）；`lazy_sequence_single_shot_second_use_error.old8` 实测 InvalidOperationError（EXIT=1）。
- 期望失败标记修正：`.old8` 的末行约定是注释 `// error`（裸 `error` 会被解析器拒绝，原因错误但退出码同样非零），已修正 P1/P2 相关用例。

2026-12-07（P3 完成）：管道固定首参与保序降级，`dotnet build Old8Lang.sln` 0 错误。实现为 `PipelineExpression`（Syntax）+ `PipelineCallLowering`（Syntax，生成与手写调用同形的 `CallExpression`/`Operation`）+ 四个 Visitor 各自的 `VisitPipelineExpression`（解释器求值左值一次；IL 用带类型的 `$pipe_left_N` 局部槽；VM 用 `$pipe_left_N` 局部槽；类型推断走降级 AST）。四级用例实测：
- 语法：`TestFiles/SyntaxTests/pipeline_syntax.old8`（`-s` EXIT=0，覆盖函数引用/调用/默认/命名/算术与空值合并优先级/左结合链/点链/换行续行/语句形式/类方法）；`pipeline_invalid_target.old8`（`-s` EXIT=1，报 `管道右侧必须是函数引用、点链或调用表达式，但得到 '2'`）。
- 解释：`TestFiles/InterpreterTests/pipeline_p3.old8` EXIT=0（13 组断言：函数引用、首参降级、默认/命名参数、左结合链、算术与空值合并优先级、三元整体、`c.plus` 成员引用与 `c.plusOffset(0)` 方法调用、左侧只求值一次、左值先于显式参数求值、显式 `await`、`nums |> ForEach(show)` 语句形式）；`pipeline_error_left_first.old8` 末行 `// error`，实测 `boom()` 先抛错且 `mark("argument")`/`sink` 均未执行（EXIT=1）。
- IL：`TestFiles/CompilerTests/pipeline_p3.old8` EXIT=0（同矩阵 + 顶层计数器验证左值一次与 `L`/`A`/`B` 求值顺序 + 显式 await + `5 |> PrintLine` 语句）；`pipeline_error_left_first.old8` 实测 `boom` 先抛错、无参数副作用（EXIT=1）。
- VM：`TestFiles/VirtualMachine/pipeline_p3.old8` EXIT=0（完整矩阵，含 null 合并优先级与 `ForEach` 语句形式）；`pipeline_error_left_first.old8` 实测 `boom` 先抛错、无参数副作用（EXIT=1）。
- 语句形式补丁：以调用开头的管道语句（`boom() |> sink(...)`）原先在 `ParseFuncRunStatement` 提前结束；现于 `ExpressionParser.ParsePipelineContinuation` 统一续解析，`ParseExpression` 与语句形式共用。
- 用例修正：`double` 是既有内置名，会遮蔽用户定义的 `func double`（`PrintLine(double(5))` 本身即输出 5，与管道无关），P3 用例改用 `twice`；该既有遮蔽行为记入 `changes/Todo.md`。`7 |> c.plus(0)` 按 `F(left, args)` 会传两参给单参方法，属用例语义错误，已改为双参 `plusOffset`。
- 已知模式差异：IL/VM 用例覆盖标量、类方法与显式 await；IL 未纳入动态列表的 `ForEach` 语句（VM/解释已覆盖），IL 的 null 合并优先级未纳入本用例。

2026-12-07（P4 完成）：两种容量 API 与提示增长策略，`dotnet build Old8Lang.sln` 0 错误。实现为 `CapacityListRuntime`（Runtime，`ConditionalWeakTable` 按底层列表对象挂提示策略）+ `ListWithCapacity`/`ListWithCapacityHint` 两个全局函数 + List `Add`/`AddList`/`Insert` 与 IL `NativeCollectionWriteHelper`/`IlNativeCollectionBridge` 的容量钩子；IL 命名参数全局函数改走原生重排/发射（原先落入解释器语义会丢原生列表状态），VM 命名参数全局函数补原生 `ExecuteInVM` 分发。四级用例实测：
- 语法：`TestFiles/SyntaxTests/capacity_list_syntax.old8`（`-s` EXIT=0，位置/命名/混合参数全形式）。
- 解释：`TestFiles/InterpreterTests/capacity_list_p4.old8` EXIT=0（预留 0/5 后越界增长、expected=1000000/min=4 追加 100、位置与命名省略 min、expected<min、expected=0/min=0、批量 AddList 与 Insert、普通列表不受影响）。
- IL：`TestFiles/CompilerTests/capacity_list_p4.old8` EXIT=0（同矩阵；命名参数全局函数经新增原生路径，未使用解释回退）；VM：`TestFiles/VirtualMachine/capacity_list_p4.old8` EXIT=0（同矩阵；命名参数全局函数经新增原生分发）。
- 错误用例三端一致：`capacity_list_negative_error` 实测 `ARGUMENT_ERROR ListWithCapacity 的 n 不能为负数`；`capacity_list_hint_negative_min_error` 实测 `ARGUMENT_ERROR ... min 不能为负数`；`capacity_list_non_integer_error` 实测 `ARGUMENT_ERROR ... 必须是整数`；均 EXIT=1，`PrintLine("不应到达这里")` 未执行。
- 容量策略 xUnit：`Old8Lang.Tests/Runtime/CapacityListRuntimeTests.cs` 10 项通过，实测 Count=0、Hint 创建时 Capacity=0、首次分配 min=4、expected=1000000 时增长序列 4→16→64、expected<baseGrowth 走倍增、expected=0/min=0、无提示不变容量、批量与 Insert 遵循提示、立即预留不缩容。

2026-12-07（P5 完成）：异步有界数据流，`dotnet build Old8Lang.sln` 0 错误。实现为 `AsyncSequenceRuntime`（Runtime 共享驱动：会话取消源、concurrency/capacity 双许可、wake 唤醒、首故障优先、清理错误优先、`Buffer` 有界 Channel 阶段、外部令牌链接、`ToListAsync`/`ForEachAsync` 终结操作）+ `NativeAsyncSequenceValue`/`NativeAsyncSequenceRuntime`（IL/VM 原生值，VM 经同步 `IEnumerable` 桥接）+ `AsyncSequenceFunctions.cs` 五个全局函数（解释器按当前作用域回调，IL 发射原生 Build，VM `ExecuteInVMInternal` 经 `InvokeFunctionObjectAsync`）+ 解释器 `async for` 的 `IAsyncSequenceProvider` 通用分支（此前只识别具体类型）。构造期校验 concurrency/capacity > 0；回调必须返回任务；有序按输入索引、无序按完成顺序；capacity 为「已接收未交付」许可，`yield` 后才释放（背压）；首个故障取消会话、等待已启动回调并保留原异常，其后外部取消不再覆盖；无故障时清理异常才上报；流水线只关闭自建 Channel，外部 Channel 不关闭；无重试。四级用例与 xUnit 实测：
- 语法：`TestFiles/SyntaxTests/async_sequence_syntax.old8`（`-s` EXIT=0，五个 API 位置/命名参数、组合链、`async for`+break、显式/未显式 await）。
- 解释：`TestFiles/InterpreterTests/async_sequence_p5.old8` EXIT=0（有序结果顺序、`async for` 逐项、无序集合和、命名参数、Buffer 叠加在 ParallelMap 后、WithCancellation 正常完成、ForEachAsync 顺序、创建期零回调、回调故障 try/catch 捕获、背压轨迹 `breakSeen=[2,4]`/`trace=[1,2]`（并发1/容量1 第二项后 break）、生成器+Buffer 单次消费成功）；错误文件 5 个均 EXIT=1：`callback_not_task`（`TYPE_ERROR ... 回调必须返回任务，但得到 IntLangValue`）、`invalid_concurrency`/`invalid_capacity`（`ARGUMENT_ERROR`）、`single_shot`（`INVALID_OPERATION_ERROR 单次来源已被消费，不能再次遍历`）、`external_cancel`（`The operation was canceled.`，`OperationCanceledException` 属既有不可被语言 try/catch 捕获的裸异常，按预期失败文件验证）。
- IL：`TestFiles/CompilerTests/async_sequence_p5.old8` EXIT=0（同矩阵；背压轨迹同为 `[2,4]`/`[1,2]`）；错误文件 5 个均 EXIT=1（同诊断；`callback_not_task` 报 `TYPE_ERROR 期望 Task，但得到 Int32`）。IL 背压用例的生成器改用 `while` 形式：生成器体内 for-in 在第二次 MoveNext 抛 NRE 是既有 IL 缺陷（最小复现已记入 `changes/Todo.md`），与本特性无关。
- VM：`TestFiles/VirtualMachine/async_sequence_p5.old8` EXIT=0（同矩阵；VM 的 `async for` 经原生值同步桥接枚举，break 正常释放）；错误文件 5 个均 EXIT=1（`TypeError`/`ArgumentError`×2/`InvalidOperationError`/`OperationCanceledException`）。
- 核心契约 xUnit：`Old8Lang.Tests/Runtime/AsyncSequenceRuntimeTests.cs` 14/14 通过（关键等待用 TCS/信号控制，另有 100–150ms 窗口确认「没有额外工作启动」，类级标 `[Trait("Category", "PerformanceSmoke")]`——默认档包含该分档，性能档亦包含；2026-12-07 审核前复查时补标，补标后与 `CapacityListRuntimeTests` 合计 24/24 重跑通过）：并发上限、有序等待早索引、无序先完成先交付、容量 1 空闲消费者下只预拉 1 项、首故障取消已启动工作且异常同一实例、外部取消上报 OCE、故障先于后续外部取消、break 后 Dispose 取消在飞回调并释放来源、清理错误不覆盖原故障、无故障时清理错误上报、Buffer 预拉界限与来源释放、上游故障原样重抛、外部 Channel 不被流水线关闭、多阶段预算相加仍有限。
- 反向验证发现的缺陷并修复：解释器 `ToListAsync` 曾把已是语言值的元素再经 `ObjToValue` 包成 `NativeAnyLangValue`（`Assert.Equal` 对 `NativeObject(2)` 失败），`AsyncSequenceFunctionBase.ToListLangTask` 改为 `item as LangValueType ?? ObjToValue(item)` 后通过。
- 消费者退出资源契约（2026-12-07 补齐，取代此前「IL 异常路径不 Dispose」的边界）：新增 `async_consumer_exit_p5.old8` 三份用例（`TestFiles/InterpreterTests/`、`CompilerTests/`、`VirtualMachine/`），四个场景——异步函数体内 throw、异步函数体内 return、顶层同步桥接 throw、普通函数同步桥接 return。每个场景退出后立即断言 `finished == started`（Dispose 已等待在飞回调），再 `Sleep(150)` 断言 `started` 不再增长（取消后不再启动新回调）。实测三端全部 EXIT=0：解释器各场景 started=5，IL started=2，VM started=5。
- 对应实现修复：IL `async for` 在生成代码中把循环体包进 try/finally 释放枚举器（异常、return、break、正常结束均 Dispose；MoveNext 挂起时由状态守卫跳过释放），分析器把循环体作为受保护区域；非 async 函数内 return 用临时返回标签收尾。解释器 `IAsyncSequenceProvider` 分支在循环体后检查 `manager.IsReturn` 并立即停止消费。VM 在 `ExecuteFunctionAndGetResult`/`ExecuteClosureAndGetResult` 设置并恢复 `VMContext`（worker 线程上的异步函数才能调用需要 VM 的全局函数），并在快速与普通 `Return`/`ReturnVoid` 退出前按异常表展开当前区域 finally（内层到外层），return 退出 for-in 不再跳过迭代器释放。普通 `try/finally`+`return` 三端均只执行一次 finally（实测 `finally-ran` 后 `r=1`）。

2026-12-07（P6 完成）：文档收口与串行性能测量。
- 文档实测更新：`Docs/Old8Lang_Grammar.md` 新增 §4.10 圆括号惰性推导式、§4.11 管道 `|>`，§4.1 优先级表加入管道层；`Docs/Old8Lang.ebnf` 增加 `pipelineExpression`/`pipelineTarget`/`lazyComprehension`；`Docs/API_REFERENCE.md` 全局函数 99→115，新增 §2.7 惰性序列、§2.8 集合容量、§2.9 异步数据流；`Docs/MODE_SUPPORT.md` 增加 2026-12-07 复核条目与管道、惰性推导式、惰性函数、容量函数、异步数据流五行；`Docs/CHANGELOG.md` 2026-12-07 节补充 P5 API。模式矩阵校正：实测 IL 既有列表推导式恒返回空列表（设计 P0 已记录、`changes/Todo.md` 有最小证据），该行由 ✅ 改为 ❌ 并注明；圆括号惰性推导式 IL 为真实原生实现。
- 性能口径：Release 构建（`dotnet build Old8Lang.sln -c Release`，0 错误），串行执行，无并发负载；计时用脚本内 `Time.GetUnixTimeMilliseconds()`（VM 需限定名 `Time.GetUnixTimeMilliseconds()`，裸函数名在 VM/IL 下分别为方法未找到/名称未定义），每段单独计时，解释器/IL 各 3 轮取代表值（轮间差异在 ±20% 内，take10 与毫秒级小项除外）；VM 单轮。脚本位于 `/tmp/old8perf`，为一次性测量，不进入仓库测试目录。
- 同步全量消费（N=200000，解释器 3 轮）：手写循环 241–247ms，立即列表推导 305–322ms，惰性推导+ToList 179–214ms；低命中过滤（i%7==0）循环 96–103ms、立即推导 82–103ms、惰性 122–152ms；链式 Where+Select 立即 101–106ms、惰性 337–387ms。结论：整表消费时惰性实现与手写循环/立即推导同量级（本轮整表偶见更快，不据此宣称普遍加速）；低命中与多级操作链惰性有逐项回调开销，实测更慢；不宣称惰性普遍更快。
- 取前 10（来源 1e6）：手写循环 0–1ms，惰性 `Take` 0–1ms，先完整立即推导再取 742–884ms。惰性短路收益有实测支撑。
- 管道开销（10 万次调用）：直接 `twice(5)` 103–109ms，`5 |> twice` 106–110ms，差异在噪声内；管道在解析期降级，无运行时对象。
- IL 同步（3 轮）：全量循环 23–27ms、惰性 33ms；过滤循环 23–26ms、惰性 57–58ms；链式惰性 51–52ms；取前 10 均为 0–1ms；管道调用 2–3ms 对 2–3ms。IL 的立即列表推导为既有空壳（Count 恒 0），未参与对照，缺口已在 `changes/Todo.md`。
- VM 同步（单轮）：全量循环 86ms、立即推导 36ms、惰性 94ms；过滤循环 46ms、立即 36ms、惰性 94ms；链式立即 68ms、惰性 208ms；取前 10 循环 0ms、惰性 1ms、先完整推导 329ms；管道 37ms 对 33ms（噪声内）。结论同上，短路收益在 VM 同样成立。
- 容量（N=200000）：解释器 3 轮默认/立即预留/Hint=342–348/301–331/87–184ms；超提示（expected=100000 追加 200000）73–75ms；Hint 8 元素×10000 次 59–65ms。IL 3 轮默认/预留/Hint=5–6/3/8ms，超提示 7–8ms，小批 8–9ms。VM 单轮默认/预留/Hint=40/16/19ms，超提示 13ms，小批 16ms。结论：立即预留三端均减少追加耗时（解释器约 10–15%、IL 约 2 倍、VM 约 2.5 倍），但为单机单版本数据，不承诺固定比例；Hint 在解释器本轮快于默认（增长策略差异），在 IL 略慢于默认、VM 与默认接近——Hint 的价值是不预分配与按提示渐进，不宣称普遍加速。
- 异步数据流（8 项，每项阻塞 20ms；concurrency=4/capacity=8）：解释器顺序等待 187–190ms、无序并行 48–50ms、有序并行 44–45ms（约 4 倍吞吐）；VM 顺序 186ms、并行 53/45ms（约 3.5–4 倍）。IL 顺序 233–243ms、并行 188/179ms，仅约 1.3 倍——IL 的阻塞型回调在并发阶段未取得近线性收益，按实测记录，不宣称 IL 同步加速；有界性与正确性仍由 P5 的 14 项 xUnit 契约用例与背压轨迹保证。
- 全量门禁（2026-12-07 修复后串行执行，均在同一工作树）：`dotnet build Old8Lang.sln` 0 错误；默认档 xUnit 7762 通过 / 0 失败 / 3 跳过（共 7765）；Architecture 73/73；
- 性能档：未过滤运行在既有 `VMEdgePerformanceTests.Edge_DeepRecursion` 处栈溢出并中止测试宿主（中止前 185 通过，EXIT=1；基线 66cbd1a4 可复现，见 `changes/Todo.md`，不能写成完整通过）；排除该用例后 193/193 通过（EXIT=0）。
- 分档补标后的复跑（2026-12-07 审核前复查）：`AsyncSequenceRuntimeTests` 14 项按并发用例规则补标 `PerformanceSmoke` 后，默认档仍为 7762/0/3（EXIT=0），过滤性能档由 179 增至 193/193（EXIT=0），未过滤性能档中止前通过数由 171 增至 185（EXIT=1，崩溃点仍为既有 VMEdge 用例）。
- 审核前同一工作树复跑（2026-12-07，串行）：`dotnet build Old8Lang.sln` EXIT=0（0 警告）；Architecture 73/73（EXIT=0）；四套脚本 语法 121/121、解释 259/259、IL（Compiler）227/227、VM 150/150，全部 EXIT=0。此轮证据在独立审核（review.md）之前取得，审核发现的产品缺陷修复后的最终全量门禁由主控在复审通过后安排。
- 四套完整脚本（`TestFiles/run_*.sh --no-build`，串行）：语法 121/121、解释 259/259、IL（Compiler）227/227、VM 150/150，全部 EXIT=0。解释/IL/VM 较修复前各 +1，即新增 `async_consumer_exit_p5.old8` 三份用例。

2026-12-07（P6 证据补齐，审核后）：针对 review.md 指出的「缺少 GC 分配字节、峰值内存、释放后存活与冷/热启动拆分」逐项补测。全部串行（无并发负载），Release 构建，同一工作树。xUnit 证据类 `Old8Lang.Tests/Performance/LazyPipelineEvidenceTests.cs` 标 `[Trait("Category", "Performance")]` 与 `[Collection("Sequential")]`，命令：

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release \
  --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~LazyPipelineEvidenceTests"
```

6/6 通过（EXIT=0），实测输出如下。

- 冷/热拆分（生成器 200000 项 + Where + Take(10)）：主机+解释器 0.01/0.01/0.01ms；解析 0.04/0.05/0.04ms；首次执行 7.48/0.20/0.18ms；冷路径合计中位 0.27ms。同一 AST/解释器热执行 0.24/0.17/0.17/0.15/0.16ms，去首轮中位 0.17ms；取前 10 冷首次 0.20ms、热中位 0.17ms。首轮 7.48ms 为 JIT/首次路径，后续 0.18–0.20ms。
- GC 分配字节（进程级 `GC.GetTotalAllocatedBytes(true)`，非线程局部）：惰性 Take(10) 215296/110744/110480B，中位 110744B（0.11MB）；立即全量消费同一生成器 979447016/969451376/969312432B，中位 969451376B（924.54MB）；分配比 8754×。惰性耗时 0.46/0.20/0.15ms，立即 660.26/410.74/364.60ms；全量消费吞吐中位 486925 元素/秒。
- 全量消费后保留内存：执行后强制 GC + 终结器，相对基线保留 4899776B（4.67MB，64MB 阈值内）。
- 释放后存活（WeakReference + 强制 GC）：解释器与 manager 释放后，惰性序列与 manager 均不可达（False/False）。说明：进程内有两个既有静态根会保留最近一次解析的解释器，与惰性序列无关——`TypeChecker` 的 `[ThreadStatic]` 管理器与 `Old8Exception.CurrentSourceContextProvider`（`Build` 写入，供错误窗口使用）；测试先将前者替换为空管理器、后者置 null 再判定。独立控制台复现（/tmp/o8p6repro）验证：不中和时仅解析阶段即保留 manager；中和后「仅创建」「仅解析」「解析+惰性执行」三场景对象均被回收，确认无产品侧泄漏。
- 异步分配与延迟（进程级计数，含线程池工作线程）：ParallelMap(64 项, concurrency=4, capacity=8, 有序) 327624/246184/252200B，中位 252200B（0.24MB）；耗时 12.24/0.62/0.52ms，中位 0.62ms，单项约 0.010ms；首轮 12.24ms 含线程池/JIT 预热。
- 编译耗时（同一脚本）：解析 0.09ms，IL 编译 53.09ms，VM 字节码编译 11.35ms，均执行成功。

外部进程峰值 RSS（Release CLI `Old8Lang.App.dll`，`/usr/bin/time -l`，每模式 3 轮，输出值正确）：

- 惰性 Take(10)：`-f` 64798720/64634880/64782336B（中位 64782336B ≈ 61.8MiB，墙钟 0.08–0.11s）；`-il` 70189056/70336512/70254592B（中位 70254592B ≈ 67.0MiB，0.11–0.12s，解析约 27ms）；`-vm` 69222400/69058560/69238784B（中位 69222400B ≈ 66.0MiB，0.10–0.11s）。
- 对照立即全量（`-f`，同生成器 ToList 10 万偶）：85639168/86130688/85884928B（中位 85884928B ≈ 81.9MiB），墙钟 0.91–0.92s；峰值增量约 21MB 主要来自 10 万语言值列表，惰性取前 10 无此增量。RSS 含 .NET 宿主基线（约 62–64MB），应看增量而非绝对值。
- 脚本位于 `/tmp/o8p6cli`（`lazy_take10.old8` / `eager_full.old8`），一次性测量，未进入仓库测试目录。

结论：P6 要求的分配、峰值、释放、冷热拆分、吞吐/延迟与编译耗时均有实测数字；惰性短路在取前 10 场景的分配与耗时显著低于立即全量（实测约 8754× 分配比），不对普遍性能做超出测量值的宣称。

2026-12-07（修复后门禁，按主控要求仅执行到语法套件）：`dotnet build Old8Lang.sln` EXIT=0（0 错误，12 条既有分析器警告，均来自测试源码的 VSTHRD/xUnit2002 规则，非本次修改引入）；`TestFiles/run_syntax_tests.sh --no-build` EXIT=0，121/121 通过。按主控指示，其余解释/IL/VM 完整脚本、全量 xUnit、Architecture 与性能档在 agy 复审通过后再执行，本轮不提前宣称最终门禁通过；本次门禁运行未修改产品代码，也未提交。

## 功能矩阵

| 范围 | 必测项目 |
|---|---|
| 解析 | 元组/括号歧义、函数参数、嵌套 for/if、类型注解、换行、非法组合、管道结合/优先级 |
| 求值 | 来源一次求值、创建零读取、逐项过滤投影次数、内层来源次数、外层绑定变化、源对象重绑定 |
| 生命周期 | 重复来源重新执行、单次来源第二次报错、并发获取拒绝、break/异常/return/嵌套释放、闭包和宿主隔离 |
| 操作 | 空来源、Take(0)、负数、少于n、恰好n不多读、无限来源取有限项、SelectMany内层退出 |
| 管道 | 左侧/目标/参数顺序、函数引用、默认/命名参数、错误阻断、显式await、无隐式并发 |
| 容量 | 初始Count=0、Hint空时零元素数组、首次min、min=0、expected=0/小于min/超大、非法数值、溢出、超expected继续追加、直接预留实际分配 |
| 并发 | 最大活动数及总许可上限、慢首项重排有界、背压、capacity<concurrency、多阶段预算相加、外部Channel不关闭 |
| 故障取消 | 受控任务交错、首故障、外部取消、消费者break、清理异常优先、所有任务被观察和回收 |

关键顺序用受控计数/TCS/屏障验证；仅用 100–150ms 有界窗口确认「没有额外工作启动」，不用 Sleep 猜测完成。无限来源测试需预算/超时防止失败时挂死；取消不合作工作使用可控终结门。

## 测试顺序与命令

先 `dotnet build Old8Lang.sln`。每项新增语法的用例依次放入下列目录执行，前级不过不进后级：

```bash
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

命令中 `<case>` 为将来实际用例名，不是当前存在的文件。注释用 //、输出用 PrintLine、预期失败最后一行 error。IL 用例补足类型。修改装配/作用域派生必须跑 Architecture。无关失败记 changes/Todo.md。

## 性能计划

对照手写循环、已有列表推导式、yield：空/小/百万元素全量、只取前10项、低命中过滤、多层展开、重复遍历、慢生产/慢消费、CPU/IO工作分别测量。容量对照默认增长、立即百万预留、Hint(min=4)的空/少/百万/超提示及大小批量追加。

固定源树、Release二进制和环境，交错多轮，分别报告构建/编译、冷启动、热执行、分配、峰值/释放后存活、吞吐与延迟。不将线程局部分配计数冒充全异步分配。性能/并发用例标 Category=Performance；仅关键粗阈值用 PerformanceSmoke（实测5～10倍）。容量/融合候选以相同语义基线判断，无收益如实回退；结果、回收与内存预算分别验证。

## Round 2 定向回归（2026-12-07，R2-1～R2-7）

第二轮复审不通过后，按主控指示逐项复现、修复并补回归；按「禁止整套门禁循环」要求，只跑与本次修复相关的定向用例，严格按解释→IL→VM 顺序。以下均为实测结果，未执行的完整门禁在文末单列。

### 构建

```bash
dotnet build Old8Lang.sln
```

EXIT=0，0 错误。

### 四级用例（新增回归文件）

| 用例 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `finally_self_catch_r2.old8`（R2-1/R2-2：finally 内自捕获异常不丢 return/原异常） | EXIT=0 | EXIT=0 | EXIT=0 |
| `finally_return_r2.old8`（R2-3：异常路径 finally 内 return 后不再执行剩余语句） | EXIT=0，caught=orig\|0 | 未纳入：编译期拒绝「在finally块中不允许使用return语句」（既有约束，见 Todo.md） | EXIT=0，caught=orig\|0 |
| `lazy_late_binding_r2.old8`（R2-5：定义后改绑定对后续消费可见） | EXIT=0，r0=10 r1=20 | 未纳入：`变量 'factor' 未声明`（既有 async 局部变量捕获限制，见 Todo.md） | EXIT=0，r0=10 r1=20 |
| `lazy_closure_writeback_r2.old8`（R2-6：函数返回后同帧闭包写回同步） | EXIT=0，r0=7 | EXIT=0，r0=7 | EXIT=0，r0=7 |
| `async_generator_exit_r2.old8`（R2-7：异步生成器提前 break/throw/return 释放内部枚举器） | EXIT=0，started==finished | EXIT=0，started==finished | EXIT=0，started==finished |

`async_generator_exit_r2.old8` 在退出后追加 `Sleep(300)` 复查，仍未完成的在途回调数保持为 0，证明退出路径在返回控制权前完成 Dispose 与在途等待。文件按模式分别位于 `TestFiles/InterpreterTests/`、`TestFiles/CompilerTests/`、`TestFiles/VirtualMachine/`。

### xUnit 定向用例

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj \
  --filter "FullyQualifiedName~AsyncGeneratorResetTests"
```

2/2 通过（485ms）：`Reset_DisposesPendingInnerEnumerator_AndWaitsInFlightCallbacks`、`Dispose_DisposesPendingInnerEnumerator_AndWaitsInFlightCallbacks`。用例先推进解释器异步生成器产出一项（此时 ParallelMap 存在在途回调），再 Reset/Dispose，断言 `started.Count() == finished.Count()`。

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj \
  --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~LazySequenceValue_ReleasesWhileHostManagerStaysAlive|FullyQualifiedName~LongLivedHost_BatchCreateRelease_DoesNotAccumulateFrameListeners"
```

2/2 通过（80ms），实测输出：

- 「宿主管理器存活期间，已丢弃的惰性序列仍存活=False」——宿主 `VariateManager` 保持强引用，函数内创建的惰性序列在语言层 `del seq` 后被 GC 回收，说明帧出栈监听器不再强引用已丢弃序列。
- 「长寿命宿主批量创建/释放 500 次后：帧出栈监听器=0，捕获环境=已解绑」——同一解释器连续执行 500 次「函数内创建并消费惰性序列」，`_framePoppingListeners` 为空、`_capturedFrame` 为 null，无监听器累积。

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj \
  --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

73/73 通过（238ms），确认新增捕获帧模型未破坏程序集边界与宿主模块隔离。

### 说明与遗留

- R2-1/R2-2 的 VM 修复点：finally 内部自捕获异常命中后，只有 `frame.IP` 越出 `[finallyStart, finallyEnd)` 才视为转移；否则继续执行 finally 内的 catch 体。R2-3 的异常路径 Return/ReturnVoid 恢复 `savedIP` 后直接结束 finally。
- R2-4/R2-5 的模型：`VariateManager.CaptureFrame()` 每帧至多一个 `CapturedFrameEnvironment`，仅在存在局部帧时注册监听器，帧全部出栈时注销并解绑；消费视图共享作用域字典/令牌并携带宿主目录，跨线程或出栈都不再静默快照；仅生成器恢复导致 `ScopeTokens` 与 `Scopes` 数量不一致时才退回快照。
- 解释器在「异常路径 finally 内 return」后只执行 catch 首条语句即结束的既有怪癖，使 R2-3 用例把断言合并为 catch 内的单条语句；该怪癖连同 IL 的两条限制已记入 `changes/Todo.md`，本次不顺手修改。
- 文档按用户可见语义更新：`Docs/CHANGELOG.md` 与 `Docs/MODE_SUPPORT.md` 写明「函数返回后同帧闭包的写回对惰性序列后续消费可见」。
- 按主控指示，本轮未重跑解释/IL/VM 完整脚本、全量 xUnit 默认档、性能档全集与四套脚本；这些最终门禁在 agy 第三轮复审通过后的整体测试阶段执行。未提交、未推送、未创建 PR。


## 最终整体测试（2026-12-07，主控，第三轮审核通过后）

源码冻结后串行执行，原始命令、退出码和耗时见 `artifacts/final-validation/results.json`，各套件日志同目录。主控仅将包含 Sleep 同步的 `AsyncGeneratorResetTests` 标为 `Category=Performance`；恢复无关 change 索引并补齐本 change 审核/修复入口。

| 检查 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln` | EXIT=0，0 错误，12 条分析器警告 |
| 默认 xUnit（`--no-build`） | 7767 通过、3 跳过、0 失败，EXIT=0 |
| Architecture（`--filter FullyQualifiedName~Old8Lang.Tests.Architecture`） | 73/73，EXIT=0 |
| 完整性能档（`--settings Old8Lang.Tests/performance.runsettings`） | EXIT=1，测试宿主在 VMEdgePerformanceTests.Edge_DeepRecursion_CompletesAndReturnsExpected 栈溢出，Test Run Aborted；不是通过 |
| 性能档排除整个已知 VMEdgePerformanceTests 类 | 205/205，EXIT=0；只表示过滤后的集合通过 |
| 语法完整脚本 | 121/121，EXIT=0 |
| 解释完整脚本 | 265/265，EXIT=0 |
| IL 完整脚本 | 231/231，EXIT=0 |
| VM 完整脚本 | 157/157，EXIT=0 |
| `git diff --check` | 通过 |

四套脚本在 TestFiles 下使用 `bash run_*_tests.sh --no-build` 按语法→解释→IL→VM执行。完整性能档的崩溃与 changes/Todo.md 已记录的 66cbd1a4 独立 worktree 基线复现相同；本次不修改无关 VM 深递归问题。默认档与四套功能脚本均通过，完整性能档仍未通过，不能称“全部测试通过”。

首次受限环境构建因 MSBuild 服务器连接超时在 301 秒后失败（0 编译诊断），未进入测试；随后正常本机权限下设置 DOTNET_CLI_USE_MSBUILD_SERVER=0、MSBUILDDISABLENODEREUSE=1 重跑，结果如上。

结论：三轮独立审核通过；实现、回归及测试证据已可供提交审阅。因用户要求“测试通过后提交”，完整性能档仍有基线既有崩溃，最终实现提交暂未执行，等待用户决定是否接受该已知例外。规划提交仍为 66cbd1a4。
