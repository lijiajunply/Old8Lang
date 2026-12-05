# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 并发与内存管理

- [x] **VM `spawn` 线程在 `ResourceManager.Threads` / `ThreadPayloads` 长期运行内存增长（2026-12-04 发现，2026-12-04 已修复）**
  - **来源**：`changes/2026-12-03-性能基线与热点优化` 阶段 5 的 30 分钟稳定负载内存测试（`--phase5-suite --soak --minutes 30`）。
  - **现象**：在每批次创建 4 个 `spawn` 线程并 `Join()`（不显式调用 `Dispose`）的 MPMC 负载下，托管存活量随批次线性增长（约 2.2 KB/已结束线程，30 分钟 697k 批次累计增长至 5.83 GB；消除 `VirtualMachine` 的 `ThreadLocal<T>` 泄漏后，2 分钟复测 46k 批次仍线性增长至 408 MB）。
  - **根因**：`Old8Lang.Concurrency/Concurrency/ResourceManager.cs` 的静态 `ConcurrentDictionary`（`Threads`、`ThreadPayloads`、`ResourceTypes`）在 `spawn()` 时注册 `VMThreadWrapper` 与负载，但 `Join()` 完成后不自动回收，且大多数脚本不显式调用线程 `Dispose`。
  - **解决记录**：见 `changes/2026-12-04-线程资源内存泄漏修复/`。将 `VMThreadWrapper` 与重试负载所有权回归至 `VMThreadLangValue`（实现 `IDisposable`，不写入 `ResourceManager` 全局静态字典，随 GC 自动回收），执行后清空委托引用并补清 `CallFrame.ClearForPool()` 的 `[ThreadStatic]` 帧池引用。2 分钟 Phase 5 Soak 复测（49,468 MPMC 批次 / 197,872 线程）托管存活量稳定在 `1.15 MB`（修复前 `424.94 MB`）。

## IL 持久化 DLL 编译

- [x] **持久化 DLL 模式下顶层 `int` 全局字段调用 `.ToStr()` 缺少 `box int32`（2026-12-05 发现并修复）**
  - **来源**：`changes/2026-12-04-第二轮性能优化与长期稳定性` 阶段 3 持久化 DLL 回归测试。
  - **现象**：顶层 `sum:int <- 0` 经 `PersistedIlCompiler` 映射为 `private static int32 __global_sum` 后，执行 `sum.ToStr()` 生成 `ldsfld int32 Old8Program::__global_sum` 后直接调用 `DotOperatorILHelper::InvokeDynamicObjectMethod(object, string, object[])` 未发射 `box int32`，运行期触发 `System.InvalidProgramException`。
  - **修复记录**：见 `changes/2026-12-05-Todo既有缺口修复/`。复现为首次定义值类型字段后，从集合 `Pop()` 赋值使分析槽位拓宽为 object；字段物理类型保持不变。全局读取现在按调用方的分析类型转换，值类型拓宽时装箱。int/double/bool/string 的方法接收者及动态实参在 DLL 加载与独立进程中通过。

- [x] **持久化 DLL 的可写逃逸捕获在调用间丢失状态（2026-12-05 阶段 3 复验）**
  - **复现**：`func make() -> object { state:int <- 0; return () -> { state <- state + 1; return state } }; f <- make(); result:int <- f() * 100 + f()`；内存 IL 得 `102`，持久化 DLL 得 `101`。
  - **基线确认**：`afe1b319` 加相同回归，DLL 加载矩阵 5 通过、1 失败，与本次补丁一致；记录见本 change 的 `artifacts/stage3-verification/baseline-persisted-regression.txt`。
  - **归因**：`PersistedAssemblyHelper` 将捕获字段加载到方法局部槽，赋值未写回显示类字段。前次续验按硬规则 6 留待独立处理；本次用户明确要求完成阶段 3 总验收，将该缺口纳入范围，改为显示类持有每实例环境数组并复用捕获槽位读写，不再复制到普通局部变量。
  - **回归入口**：`TypedClosureOptimizationTests.CapturedDelegate_PersistedDll_WritableEscapingCapture_PreservesState` 已解除 Skip，期望 `102`，本次实测通过；新增提前返回、异常退出、嵌套逃逸、实例隔离与遮蔽的三类执行边界回归全部通过。


## 性能测试口径

- [x] **VM 字符串存活堆测试错误地要求全进程 GC 后净增量为正（2026-12-05 发现并修复）**
  - **来源**：第二轮优化阶段 2～3 收尾的扩展性能档；105 项中 104 通过、该项失败，默认档与 7 项 smoke 均通过。
  - **复现**：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --settings Old8Lang.Tests/performance.runsettings --filter FullyQualifiedName~MemoryUsage_StringAllocation_MemoryIncreases`。
  - **现象**：完整性能档净差 -11,458,184 B，单项 -11,892,248 B；旧快照 afe1b319 同一测试净差 -10,306,064 B，证明不是本次 DLL 修复新增。日志见 `changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts/stage2-3-completion/*memory*.txt`。
  - **问题**：前后各做两次强制 GC 后使用全进程 `GC.GetTotalMemory(false)` 差值，旧对象回收会产生负数；不能将 `memoryIncrease > 0` 当作字符串正确分配或泄漏的证据。当时建议另案改用明确结果/存活根校验与分配计数，并独立验证泄漏；阶段 2～3 收尾未调整该断言。

修复记录：见 `changes/2026-12-05-Todo既有缺口修复/`。原字符串用例替换为完整结果与同步执行线程分配预算校验；GC 后保留 VM 根再次校验结果；另用隔离方法和弱引用确认失去 VM 根后的 VM/字符串可回收。完整性能档 166 项通过。这不改变以下历史基线核对结论。

补充基线核对：阶段 2 前 `ec644586` 的同源测试首次构建运行及三轮 `--no-build` 独立进程均通过；阶段 2 后、此次收尾前 `afe1b319` 和当前版本失败。因此不能声称该断言在优化前也失败，亦不将符号变化自动认定为泄漏或速度回退。保留 `pre-stage2-control.json` 与 `string-memory-pre-stage2*.txt`，以上为历史核对结论；阶段 2～3 收尾未改 VM 执行代码或该测试，测量方法已在本次独立任务中修正。

## 阶段 4 集合验收中发现的既有缺口（2026-12-05）

- [x] **持久化 DLL 的泛型集合 TypeRef 被指向 System.Runtime（2026-12-05 已修复）**
  - `items:list <- {1, 2}` / 字典字面量可编译为 DLL，但执行时分别报 `Could not load type 'System.Collections.Generic.List\`1'` / `Dictionary\`2` from `System.Runtime`；内存 IL 正常。
  - 阶段 4 验收尝试的 5 条 DLL 语义案例中，4 条涉及原生泛型集合的案例失败，非集合接收者回退通过。候选关闭的同 HEAD 控制快照同样 4 失败 / 1 通过，日志见 `changes/2026-12-04-第二轮性能优化与长期稳定性/artifacts/stage4-completion/baseline-persisted-collections.txt`。阶段 4 当时未改 DLL 元数据规范化，缺口保留至本次修复。
  - **修复**：见 `changes/2026-12-05-集合验收缺口修复/`。按 TypeRef 选择实际导出该类型的框架合约，集合使用 System.Collections；全部 5 条集合语义案例在 DLL 加载及独立进程中通过。
  - 复跑：`dotnet run --project Old8Lang.App -- build-dll TestFiles/CompilerTests/stage4_dynamic_collections.old8 -o /tmp/stage4-dll/stage4.dll`，再 `dotnet /tmp/stage4-dll/stage4.dll`。
- [x] **解释器嵌套集合 JSON 往返及 AnyLangValue 索引缺口（2026-12-05 已修复）**
  - `JsonDeserialize(JsonSerialize({"values": {1, "two", 3.5}, "pair": {"a": 7}}))` 在解释器报 `JSON反序列化失败: One of the identified items was in an invalid format`。平坦字典往返可通过；其反序列化结果直接取 `restored["a"]` 又报 `不支持的集合类型: AnyLangValue`。
  - 证据：本 change `artifacts/stage4-completion/initial-regressions.txt`、`fixed-regressions.txt`、`semantic-tests.txt`；阶段 4 当时未改解释器/JSON 实现，仅验收了平坦字典的 JsonCompare 往返与字典转类。
  - **修复**：修正小数读取、递归序列化和 JSON null 映射；JSON 对象支持字符串键索引及嵌套读取，保留普通类 `_getitem` 分派。嵌套/平坦对象、null、布尔与转义文本回归通过。
- [x] **VM 闭包内向被捕获集合下标赋值时丢失捕获名（2026-12-05 已修复）**
  - 复现：`func run() -> int { calls:list <- {0}; next <- () -> { calls[0] <- calls[0] + 1; return calls[0] }; next(); return calls[0] }; result <- run()`。
  - 解释器和内存 IL 通过，VM 在闭包中报 `名称 'calls' 未定义`。日志见本 change `artifacts/stage4-completion/semantic-tests-captured-index.txt`。阶段 4 当时未改 VM，单次求值回归使用显式集合形参。
  - **修复**：闭包分析补齐索引接收者、键及赋值左侧的自由变量；连续修改、只写、只读、捕获键及嵌套集合回归通过。
- [ ] **默认档 await 条件分支偶发返回空字符串，尚未稳定复现**
  - 阶段 4 首轮默认档 `AwaitInConditional_CompilesAndExecutesCorrectly` 期望 `slow`、实际空串（其余 7,563 通过 / 3 原有 Skip）。候选关闭和最终版本各三次单项独立进程均通过，完整默认档复跑 7,564 通过 / 3 Skip。
  - 保留 `artifacts/stage4-completion/default-tests.txt`、`await-conditional-{before,after}-r*.txt` 与 `default-tests-retry.txt`；未改 async 状态机，不将偶发失败视作已修复或已证明由本次引入。
  - 2026-12-05 本次调查：新增 delay=0/1/10、每组 50 次双分支调用；原测试与新增 3 项在五轮独立进程均通过，默认档也通过。检查挂起/恢复路径未确定根因，未改 async 实现，保持未解决。日志见 `changes/2026-12-05-集合验收缺口修复/artifacts/await-repeat.txt`。

  - 2026-12-05 本次后续调查：新增持久化 DLL 受控 TaskCompletionSource 回归，两类续体策略各 200 次调用，共 400 次双分支调用，覆盖嵌套异步函数、同步完成、明确挂起恢复和线程池完成竞争。现有 delay=0/1/10 重复回归及本用例均通过；检查状态派发、字段提升及 builder 挂起/恢复路径未确定根因，未修改 async 实现，保持未解决。详见 `changes/2026-12-05-Todo既有缺口修复/test.md`。

## 第二轮性能收尾后的候选（2026-12-05）

- [ ] **首次解析/加载启动开销进一步归因**：本轮独立进程短脚本 `-f/-il/-vm` 中位 209/237/231 ms，最小 .NET 对照 26 ms；宿主探针首次解析约 140 ms、官方模块注册仅 1.8 ms。延迟模块装配不足以支持 ≥10% 目标，已延期。后续需拆分首次 JIT、语法基础设施、加载与解析本体；不得将探针分段直接当作完整 CLI 归因。原始记录见第二轮 change `artifacts/completion/startup.json`。
  - 2026-12-05 后续：拆分探针显示首次词法器静态初始化占主要成本；将关键字表由 Frozen 集合改为普通集合后，单独初始化中位约 197→141 ms（各 11 个进程，非交错采样）。尚须用同机交错端到端 CLI 和热解析基准确证收益及回归，详见 `changes/2026-12-05-第二轮性能候选修复/`。
- [ ] **共享 Channel 的包装/轮询和调度成本分析**：三轮 C# Native/ResourceManager/VM 共享与分片对照见同 change `artifacts/completion/channels-*.json`。原生共享队列同样出现竞争扩展平台；VM 分片收益不能透明应用到共享队列。保持消息路由/顺序、背压、取消与超时语义后，取得锁栈及等待归因再考虑引擎优化；当前 CPU/墙钟统计不等同于锁分析。
- [ ] **读写锁多读者性能测试未达到预期重叠度，根因待查**：第二轮最终相关性能档首次 112 项中 111 通过，`ReadWriteLock_MultipleReaders_ExecutesCorrectly` 期望至少 2 个读者重叠、实际 1。脚本用 Sleep(400) 持读锁、主线程 Sleep(1000) 后读取，没有启动屏障或 Join 保证；本轮未改并发运行时代码，不将该次失败归因于锁实现，也不改断言放行。三次单项独立进程复跑均得到 1，仍失败；固定等待不足可能影响结果，但尚未证明它是唯一根因。首轮与后续隔离复跑保存在该 change `artifacts/completion/{related-performance-tests,readers-isolated-*}.txt`，最终结论见 test.md §15。
  - 2026-12-05 后续：测试改为持锁时用带超时的门闩证明三个读者同时进入，并 Join 传播线程错误；新用例多次通过。旧用例在本次复现时也通过，原失败的具体原因仍未确定，保留此项跟踪。

## 集合缺口修复验收发现的其他问题（2026-12-05）

- [ ] **JsonCompare 按原始文本比较字符串，等价转义写法会判为不等**
  - `JsonCompareFunction.CompareJsonElements` 的字符串分支落到 `GetRawText()` 比较。例如 JSON 中 `\"` 与 `\u0022` 表示相同引号，但序列化前后的 JsonCompare 结果可能为 false。
  - 本次转义字符串往返测试改用 `JsonElement.DeepEquals` 核对实际内容；保留 JsonCompare 原实现，另案处理。源码位置：`Old8Lang.Runtime/GlobalFunctions/Implementations/JsonFunction.cs` 的 `CompareJsonElements`。

## Todo 既有缺口修复验收发现的其他问题（2026-12-05）

- [ ] **监控默认档用例 TotalAllocatedBytes 正值断言偶发失败**
  - `PerformanceEvolutionTests.DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 在完整默认档与相关项筛选中均失败于第 69 行 `metrics.TotalAllocatedBytes > 0`；其手工记录函数分配 3072 B 的断言通过。最终完整默认档复跑 7591 通过 / 3 Skip / 0 失败，故保留为偶发问题。
  - 本任务未修改监控实现或该测试，尚未做旧版本对照，不宣称由本次引入或已确定根因。按无关问题规则单独记录；日志见 `changes/2026-12-05-Todo既有缺口修复/artifacts/`。
