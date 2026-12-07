# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 并发与内存管理

- [x] **VM `spawn` 线程在 `ResourceManager.Threads` / `ThreadPayloads` 长期运行内存增长（2026-12-04 发现，2026-12-04 已修复）**
  - **来源**：`changes/2026-12-03-性能基线与热点优化` 阶段 5 的 30 分钟稳定负载内存测试（`--phase5-suite --soak --minutes 30`）。
  - **现象**：在每批次创建 4 个 `spawn` 线程并 `Join()`（不显式调用 `Dispose`）的 MPMC 负载下，托管存活量随批次线性增长（约 2.2 KB/已结束线程，30 分钟 697k 批次累计增长至 5.83 GB；消除 `VirtualMachine` 的 `ThreadLocal<T>` 泄漏后，2 分钟复测 46k 批次仍线性增长至 408 MB）。
  - **根因**：`Old8Lang.Concurrency/Concurrency/ResourceManager.cs` 的静态 `ConcurrentDictionary`（`Threads`、`ThreadPayloads`、`ResourceTypes`）在 `spawn()` 时注册 `VMThreadWrapper` 与负载，但 `Join()` 完成后不自动回收，且大多数脚本不显式调用线程 `Dispose`。
  - **解决记录**：见 `changes/2026-12-04-线程资源内存泄漏修复/`。将 `VMThreadWrapper` 与重试负载所有权回归至 `VMThreadLangValue`（实现 `IDisposable`，不写入 `ResourceManager` 全局静态字典，随 GC 自动回收），执行后清空委托引用并补清 `CallFrame.ClearForPool()` 的 `[ThreadStatic]` 帧池引用。2 分钟 Phase 5 Soak 复测（49,468 MPMC 批次 / 197,872 线程）托管存活量稳定在 `1.15 MB`（修复前 `424.94 MB`）。2026-12-06 第三轮 A3 最终二进制 30 分钟 soak（2P2C、898,319 批次）静态并发资源全程 0、强制存活 1.21→1.22 MB，未出现该增长；4-spawn 形状的覆盖仍以原修复记录为准。

- [x] **VM CyclicBarrier 阶段协调默认档偶发 9→8（2026-12-05 发现，2026-12-06 已解决）**
  - **来源**：`changes/2026-12-05-Todo剩余六项推进` 的 Release 默认档复跑。
  - **现象**：`VMConcurrencyCyclicBarrierTests.CyclicBarrier_PhaseCoordination_ExecutesCorrectly` 断言 3 个 worker × 3 阶段 = 9，偶发得到 8；同一全量运行前一轮通过，隔离复跑 10 次中 1 次失败。
  - **初步判断**：测试脚本用固定 `Sleep(500)` 后读取共享列表 `results.Count()`，未 Join worker；失败可能是主线程在第三个 worker 完成第三次 `Add` 前读取，或共享列表写入竞态。与本轮 JSON/监控改动无关，未修改测试或 VM 实现。
  - **证据**：`changes/2026-12-05-Todo剩余六项推进/artifacts/{default-tests-rerun,cyclicbarrier-isolated-4}.txt`；同 change `test.md` §7。
  - **解决记录**：第三轮 B1（`changes/2026-12-05-第三轮性能与确定性验证/test.md` §6.2–§6.4）确认两层原因：用例用 Sleep 观测且未 Join；VM 并发 `List.Add` 快/慢路径无锁，Join 后仍会丢写（组 2 20 进程 229 次缺项）。barrier 本身在组 3 的 2,000 次生命周期中零违例。修复 VM `List.Add` 并发锁（`VirtualMachine.Core.cs`、`ListAddMethod.cs`），用例改为独立轨迹 + `AtomicInt` + 全部 `Join`，并新增共享列表无丢写回归。修复后组 1 50/50 `9/9`、组 2/3 各 2,000 生命周期 0 失败、无屏障压力 1,000 生命周期 0 失败，`VMConcurrencyCyclicBarrierTests` 12/12 通过。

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
  - 2026-12-05 本轮压力基线：新增多进程 IL 压力（同步完成 24,000 次、CPU 饱和下 delay=1 共 6,000 次、delay=10 共 2,400 次双分支调用），全部通过；本轮合计 32,400 次无失败。仍未复现，未改 async 状态机；下一步考虑在挂起/恢复边界加一次性受控插桩，或引入 GC/线程调度压力工具后再定位。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/await-*.txt`。
  - 2026-12-05 第三轮 B2：新增 `AwaitInterleavingMatrixTests`（受控 TCS 交错、故障/取消、实例隔离、探针开关一致性、静态状态机/IL 形状），并从 20 个独立进程各跑 10,000 次、共 200,000 次；历史用例 50 个独立进程与完整默认档 3 次均通过。仍未复现，未改产品代码；边界为仅 IL 后端、宿主侧被动探针、不控制系统调度/GC 时机。证据：`changes/2026-12-05-第三轮性能与确定性验证/test.md` §7。
  - 2026-12-06 第五轮阶段 4：新增 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds` 验证测试宿主故障注入时 `source.old8`/`movenext.il`/`meta.json`/`events.jsonl`（含 seed、线程 ID、IL 形状）完整落盘；固定 `O8_AWAIT_SEED=20261206` 下 `O8_AWAIT_PROBE=1`（8/8）、`O8_AWAIT_PROBE=0`（8/8）及性能档受控压力（1/1）均通过，仍未复现，未修改产品异步状态机，继续保持未解决。证据：`changes/2026-12-06-第五轮性能再验收与编译生命周期/test.md`。
  - 2026-12-06 第五轮阶段 4：在 `AwaitInterleavingMatrixTests` 新增宿主侧故障注入验证 `FailureDump_InjectedHostError_WritesSourceMoveNextMetaAndEventsWithSeedAndThreadIds`（不改产品状态机），验证 `source.old8`、`movenext.il`、`meta.json`、`events.jsonl` 与 seed/线程 ID/IL 形状落盘可用；固定 `O8_AWAIT_SEED=20261206` 在 `O8_AWAIT_PROBE=1`（8/8）与 `O8_AWAIT_PROBE=0`（8/8）下结果一致；性能压力档（1/1）通过。仍未复现历史偶发空串，未修改产品状态机，保持未解决。

## 第二轮性能收尾后的候选（2026-12-05）

- [x] **首次解析/加载启动开销进一步归因（2026-12-05 已用隔离 A/B 与热解析验证）**：本轮独立进程短脚本 `-f/-il/-vm` 中位 209/237/231 ms，最小 .NET 对照 26 ms；宿主探针首次解析约 140 ms、官方模块注册仅 1.8 ms。延迟模块装配不足以支持 ≥10% 目标，已延期。后续需拆分首次 JIT、语法基础设施、加载与解析本体；不得将探针分段直接当作完整 CLI 归因。原始记录见第二轮 change `artifacts/completion/startup.json`。
  - 2026-12-05 后续：拆分探针显示首次词法器静态初始化占主要成本；将关键字表由 Frozen 集合改为普通集合后，单独初始化中位约 197→141 ms（各 11 个进程，非交错采样）。尚须用同机交错端到端 CLI 和热解析基准确证收益及回归，详见 `changes/2026-12-05-第二轮性能候选修复/`。
  - 2026-12-05 完成验证：以当前 HEAD 临时回退 `LangToken.cs` 的 Frozen 版本构建隔离基线，同机交错 CLI（tiny 21 轮 / medium 15 轮）当前相对 Frozen 中位快 7.3/3.1/3.4 ms（tiny，-f/-il/-vm），medium 中位快 4.7/6.1/19.0 ms（噪声较大）。解析探针交错 8 轮：tokenizer 静态初始化 13.77→9.73 ms，首次 tokenize 18.82→17.74 ms，热 tokenize 0.39→0.42 ms、热 parse 3.69→3.47 ms，热路径无回退。启动分解（13 轮中位）：最小 .NET 28.3、`--version` 36.4、`-s` 81.7、`-f` 82.0 ms；`DOTNET_TieredCompilation=0` 133.0、`DOTNET_ReadyToRun=0` 183.7 ms，说明 JIT/加载占主要部分，语法与解析约 45 ms。本机无采样 profiler，首次 JIT 只用环境变量上下界估计；收益与回归均已证实，候选关闭。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/{startup-ab-tiny,startup-ab-medium,startup-breakdown,parse-ab,keyword-probe}.json`。
- [x] **共享 Channel 的包装/轮询和调度成本分析（2026-12-06 已取得锁栈归因并作出决策）**：三轮 C# Native/ResourceManager/VM 共享与分片对照见同 change `artifacts/completion/channels-*.json`。原生共享队列同样出现竞争扩展平台；VM 分片收益不能透明应用到共享队列。保持消息路由/顺序、背压、取消与超时语义后，取得锁栈及等待归因再考虑引擎优化；当前 CPU/墙钟统计不等同于锁分析。
  - 2026-12-05 分层归因：包装层（`ConcurrentDictionary` 查找 + `UpdateLastAccessTime`）热身后每对 send/receive 约增加 31~58 ns；空通道 `TryReceiveChannel(id, 10)` 在 505 ms 内仅约 48 次调用、CPU 约 5~7 ms（`SpinWait` 会退让，不是主要 CPU 来源）。4 worker 同负载既有数据中位：Native 共享 4.22→分片 1.32 ms，ResourceManager 14.58→2.46 ms，VM 20.45→6.81 ms；共享损失在原生队列已存在，包装层放大绝对成本，VM 再叠加约 4~6 ms。尚未取得锁栈/等待归因：本机无 dotnet-trace/counters/dump，安装工具需网络与授权，因此未改 Channel 实现。下一步：用 EventPipe 锁争用事件或采样 profiler 取得 BCL Channel 内部争用栈，再评估按句柄缓存包装或减少每操作查找，且须保持消息顺序、背压、取消与超时语义。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/channel-probe.json`。
  - 2026-12-06 锁栈归因与决策：用仓库内 diagnostics（EventPipe Contention + 采样 + 栈）对 4 worker 共享通道采集 8 s。RM 层 101,763 次争用中 98,155 次（96.3%）叶子在 `BoundedChannel.TryRead/TryWrite` 内部锁，仅约 3.5% 叶子停在 `ResourceManager.TrySend/TryReceiveChannel`（包装层字典/时间戳）；native 层 165,486 次争用同样以 BCL 内部锁为主（9.3 万次接收侧内联帧 + 6.8 万次 TryWrite）；VM 层 18,127 次中 84% 为 BCL 锁、约 5% 为包装层，`GlobalFunctionRegistry` 锁可忽略。同机未采样吞吐 8 s：native 3,771 万、RM 1,908 万、VM 1,280 万（4 worker，wait=0，零丢弃）。结论：共享有界通道的竞争来自 BCL 单锁本身，包装层争用占比小；按句柄缓存/减少查找不会降低主锁竞争，且会破坏 Dispose 后 ID 失效语义，**不做引擎优化**，扩展路径仍是分片；VM 分片收益不能透明迁移到共享队列。证据：`changes/2026-12-06-第四轮缺口修复/artifacts/channel-trace/`（nettrace、*‑stacks.json、load-*.txt）与 `test.md`。
- [x] **读写锁多读者性能测试未达到预期重叠度，根因待查（2026-12-05 已定位为测试计数器竞态）**：第二轮最终相关性能档首次 112 项中 111 通过，`ReadWriteLock_MultipleReaders_ExecutesCorrectly` 期望至少 2 个读者重叠、实际 1。脚本用 Sleep(400) 持读锁、主线程 Sleep(1000) 后读取，没有启动屏障或 Join 保证；本轮未改并发运行时代码，不将该次失败归因于锁实现，也不改断言放行。三次单项独立进程复跑均得到 1，仍失败；固定等待不足可能影响结果，但尚未证明它是唯一根因。首轮与后续隔离复跑保存在该 change `artifacts/completion/{related-performance-tests,readers-isolated-*}.txt`，最终结论见 test.md §15。
  - 2026-12-05 后续：测试改为持锁时用带超时的门闩证明三个读者同时进入，并 Join 传播线程错误；新用例多次通过。旧用例在本次复现时也通过，原失败的具体原因仍未确定，保留此项跟踪。
  - 2026-12-05 根因定位：旧用例的 `max <- AtomicIntGet(maxCount); if current > max { AtomicIntCompareAndSet(...) }` 是无重试的丢失更新。门闩让 3 个读者同时持读锁、且都先读到 racyMax=0 后再 CAS：20/20 次正确最大值均为 3，而旧测法得到 1 共 15 次、2 共 4 次、3 共 1 次。旧脚本原样运行 10 次都得到 3，说明失败取决于调度交错而非锁串行化。现测试已改为门闩并断言 3 个读者重叠，属于测量方式修正而非并发语义变更。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/rwlock-probe.json`。

## 集合缺口修复验收发现的其他问题（2026-12-05）

- [x] **JsonCompare 按原始文本比较字符串，等价转义写法会判为不等（2026-12-05 已修复）**
  - `JsonCompareFunction.CompareJsonElements` 的字符串分支落到 `GetRawText()` 比较。例如 JSON 中 `\"` 与 `\u0022` 表示相同引号，但序列化前后的 JsonCompare 结果可能为 false。
  - 本次转义字符串往返测试改用 `JsonElement.DeepEquals` 核对实际内容；保留 JsonCompare 原实现，另案处理。源码位置：`Old8Lang.Runtime/GlobalFunctions/Implementations/JsonFunction.cs` 的 `CompareJsonElements`。
  - **修复**：字符串分支改为比较 `GetString()` 解码值（Ordinal）；对象键本就使用解码名，其余原始文本分支保持不动。新增 `Old8Lang.Tests/Runtime/JsonCompareEquivalenceTests.cs`，覆盖 `\"`/`\u0022`、`A`/`\u0041`、`/`/`\/`、换行/制表转义、数组嵌套与 3 组反例。修复前 6 项失败、3 项反例通过，修复后全部通过。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/{priority-baseline,priority-fixed}.txt`。

## Todo 既有缺口修复验收发现的其他问题（2026-12-05）

- [x] **监控默认档用例 TotalAllocatedBytes 正值断言偶发失败（2026-12-05 已修复）**
  - `PerformanceEvolutionTests.DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 在完整默认档与相关项筛选中均失败于第 69 行 `metrics.TotalAllocatedBytes > 0`；其手工记录函数分配 3072 B 的断言通过。最终完整默认档复跑 7591 通过 / 3 Skip / 0 失败，故保留为偶发问题。
  - 本任务未修改监控实现或该测试，尚未做旧版本对照，不宣称由本次引入或已确定根因。按无关问题规则单独记录；日志见 `changes/2026-12-05-Todo既有缺口修复/artifacts/`。
  - **修复**：根因是非精确 `GC.GetTotalAllocatedBytes(false)` 在本机按块刷新且不含当前线程未刷新的分配；独立探针 3,000 个短监控窗口中原实现 2,803 次差值为 0，同窗口精确模式 0 次。`PerformanceMonitor` 的汇总基线/结束值改用 `precise: true`，趋势采样保留独立的非精确基线，避免 MemoryHistory 被精确基线压成 0；新增 200 次会话重复回归。修复后监控 0/3,000 为 0，非精确原始窗口仍有 1,824/3,000 为 0，精确窗口 0/3,000。证据：`changes/2026-12-05-Todo剩余六项推进/artifacts/{monitor-probe,priority-baseline,priority-fixed}.txt`。

## 第三轮性能与确定性验证发现的其他问题（2026-12-05）

- [x] **IL 模式原生 List.Add 无并发保护（2026-12-06 已修复）**：B1 已修 VM `OpCode.CallMethod` 快路径与 `ListAddMethod` 慢路径的并发丢写（解释器原本加锁，VM 现与之一致），但 IL 端 `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs` 的 `InvokeDynamicObjectMethod1` 与 `ListAddMethod.EmitNativeListAdd` 仍直接调用 `List.Add`/`IList.Add`。未在 B1 中改 Compiler 层；若集合 Add 的线程安全约定同样适用于 IL，需另行修复并回归。
  - **修复**：IL 快路径 `IlFastCollectionHelper.ListAdd/ListAddAndReturn/ListPop/ListClear` 统一持 `lock(list)`；静态类型为 `ListLangValue`（如非流式 LINQ 结果）的回退分支改走 `NativeCollectionWriteHelper.AddLangValue`，持与解释器/VM 相同的 `GetSyncRoot()`；`InvokeDynamicObjectMethod1` 与 `EmitNativeListAdd` 此前已分别持锁。回归：`Old8Lang.Tests/Compiler/Threading/ListAddConcurrencyIlTests.cs` 2/2（typed `list` 与 `object` 全局列表，各 10 轮 × 3 线程 × 200 次），修复前分别 6/10、3/10 轮丢写；`TestFiles/CompilerTests/ListAddConcurrencyTest.old8` 20 轮输出 `il list add concurrency ok`。证据见 `changes/2026-12-06-第四轮缺口修复/test.md`。
- [x] **VM 其他原生集合写操作并发未保护（2026-12-06 已修复）**：`VirtualMachine.Core.cs` 中 `OpCode.SetIndex` 对 `List<object?>` 的下标赋值、`ListClearMethod`/`ListRemoveAtMethod` 等原生 `IList` 分支仍未加锁。本轮只修 B1 证据覆盖的 Add；若共享集合写入约定扩展，需逐项评估。
  - **修复**：VM `OpCode.SetIndex` 对 `List<object?>`/`IDictionary` 的下标写入在 `_globalsState.IsConcurrent` 时持 `lock(list/dict)`；`ListClearMethod`/`ListRemoveAtMethod` 的 VM 原生 `IList` 分支与 `IlNativeCollectionBridge.TryInvokeFastNative` 的 Add/Clear/Pop/Remove 持 `lock(list)`。回归：`Old8Lang.Tests/Concurrency/NativeCollectionWriteTests.cs` 3/3（4×2000 并发 Add 无丢失、Clear/Add 与 RemoveAt/Add 交叉后顺序写入完整）；`TestFiles/VirtualMachine/ListWriteConcurrencyTest.old8` 10 轮下标赋值与 Add 交错后 `Count()==401`，输出 `vm list write concurrency ok`。
  - **2026-12-06 补审扩展**：同一锁约定扩展到 VM `ListInsert`/`ListRemove`/`ListPop`/`ListAddList` 与 `DictAdd`/`DictRemove`/`DictClear`/`DictUpdate` 分支；IL 桥接慢路径对原生 `IList`/`IDictionary` 改为「快照→执行→整表 SyncBack」整段持接收者锁（只锁写回会被过期快照互相覆盖），字典快路径 `Clear`/`Remove` 同步加锁；排序方法对副本排序，无需加锁。回归：`NativeCollectionWriteTests` 增至 7/7（新增 Insert+Pop、Remove+Add、AddList、字典四项；补锁前 AddList 用例复现 `Source array was not long enough`），新增 `IlNativeCollectionBridgeConcurrencyTests` 2/2 与 `TestFiles/VirtualMachine/NativeCollectionMutateConcurrencyTest.old8`（5 轮，连跑 5 次通过）。全量默认档 7,641/0/3，Architecture 73/73。详见 `changes/2026-12-06-第四轮缺口修复/test.md` §12。
- [x] **barrier 其他固定等待用例仍有计时风险（2026-12-06 已改造）**：`CyclicBarrierGetWaitingCount_BasicUsage_ReturnsCount`、`CyclicBarrierAwaitTimeout_Success_ReturnsTrue` 仍依赖 Sleep 或较短超时观测中间状态，未纳入本轮 Join 改造；在本轮 12 项 barrier 用例多次执行中未失败，保留跟踪。
  - **修复**：`CyclicBarrierGetWaitingCount_BasicUsage_ReturnsCount` 与 `CyclicBarrierAwaitTimeout_Success_ReturnsTrue` 改为有界轮询（`while waited < 500 && ... { Sleep(10); ... }`）等待中间状态，再 `t.Join()` 传播线程异常并在 VM 宿主内执行；目标 3 项 barrier 用例通过，不再依赖单次固定 Sleep 的调度假设。
- [x] **起点性能档 `CountDownLatch_MultipleWaiters_ExecutesCorrectly` 偶发 expected 3 actual 2（2026-12-05 已归因，观测失败由 B1 修复覆盖）**
  - **来源**：A1 起点 clean worktree（提交 `b16e21ae`）完整性能档 165/166，失败项即此用例（`VMConcurrencyCountDownLatchTests.cs:333`）；同版本独立重复 10 次为 8 通过 / 2 失败。
  - **归因**：3 个 waiter 并发对 VM 列表字面量执行 `results.Add(id)`，与 B1 共享列表丢写同根因；非 latch 计数语义错误。
  - **验证**：B1 修复后同项 10/10、完整性能档 166/166（仅单次全量 + 10 次单测，不构成概率保证）。证据 `changes/2026-12-05-第三轮性能与确定性验证/artifacts/determinism/countdown-repeats.log` 与 `artifacts/baseline/results-perf-prefix-canonical/`。
  - **未做**：用例仍以 `Sleep(250)` 等待 waiter 完成，未改 Join/有界等待；其它 CountDownLatch 交错场景未做专项矩阵，按 B2/B3 范围另行处理。
- [x] **函数体内中间赋值不检查声明类型（解释器与 VM 不一致，2026-12-06 已修解释器）**：C1 语义用例中发现，函数内先以注解声明 `x:int <- 0`，后续 `x <- "bad"` 时 VM 会因注解守卫抛 `VmException`，解释器不报错并接受该值；文件顶层/初始声明路径未见差异。属既有模式差异，未在 C1 中修改；证据见 `changes/2026-12-05-第三轮性能与确定性验证/artifacts/c1/semantics/` 与 `test.md` §9.5。
  - **修复**：解释器 `VariateManager` 记录函数作用域内带注解局部变量的声明类型，赋值时按 `TypeChecker.IsAssignmentCompatible`（严格赋值方向，`int→double` 允许、`double→int` 拒绝）校验并报「变量 'x' 赋值类型不匹配」；顶层与初始声明路径不变。IL 对已注解局部变量的后续赋值仍不校验（既有差异，已写入 `Docs/MODE_SUPPORT.md` §15 与 `CHANGELOG`）。验证：完整默认档 7,635 通过 / 0 失败 / 3 跳过，日志见本 change `artifacts/default-suite.txt`。
- [x] **IL 闭包写回后外层函数直接读取局部变量仍是旧值（2026-12-06 发现，已修复）**：`func writeback() -> int { x:int <- 1; inc <- () -> { x <- x + 10; return x }; a:int <- inc(); b:int <- inc(); ... }` 中闭包内两次写回自身可见（11、21），但外层函数随后直接读 `x` 仍得 1，`x + a + b` 返回 33；解释器输出 53、1110、21、7。干净 HEAD（`3b941dc6`）用同一 harness 复现相同输出，非 C2 引入；`MODE_SUPPORT` 对「IL 闭包写回外层局部变量」标 ✅，未覆盖“写回后外层直接读取”这一边界。证据：`changes/2026-12-05-第三轮性能与确定性验证/artifacts/c2/recheck/semantics/{c2-writeback.old8,base-pre-existing.log,semantics.log}` 与 `test.md` §10.5。
  - **修复**：IL 在顶层直线代码创建闭包时改用共享捕获环境（`SharedCaptureEnvironmentLocal` + `SharedCapturedLocals`/`SharedCaptureSlots`，仅 `BlockDepth <= 1` 且排除 `this` 与已捕获名），后续外层读写经 `EmitLoadSharedCaptureEnvironment` 走同一数组槽位；控制流内的闭包保持原快照语义。验证：`c2-writeback.old8` 在解释/IL/VM 均得 11、21（合计 53），`MODE_SUPPORT` 矩阵备注已更新。
- [x] **IL 嵌套闭包把 int 结果经 `-> object` 返回时为空，显示触发 NRE（2026-12-06 发现，已修复）**：`func nested(base:int) -> object { outer <- (a:int) -> { inner <- (b:int) -> { return base + a + b }; return inner(100) }; return outer(10) }` 在解释器得 1110；IL 在干净 HEAD 与 C2 树均在 `PrintLine(r)` 抛 NullReferenceException（`VMValueFormatter.ToDisplayString`），说明嵌套闭包的 int 返回值经 object 返回路径丢失。非 C2 引入；证据同上 `o8-c2-nested.old8`、`base-pre-existing.log`（base 与 curr 均 NRE）。
  - **修复**：`ClosureDisplayClassFactory` 与 `FuncLangValueIlCompilerExtensions.BuildLambdaDynamicMethod` 补齐 `ReturnValueLocal` 赋值（原返回值槽位未写回），`TypeInferenceVisitor` 为本地/捕获 lambda 调用补充委托返回类型。验证：`o8-c2-nested.old8` 三模式均输出 1110，不再触发 `VMValueFormatter.ToDisplayString` 的 NRE。
- [x] **VM lambda 内 `this.field` 访问抛 ATTRIBUTE_ERROR（2026-12-06 已修复）**：类方法内返回 `(x:int) -> this.value + x`，解释器得 7、IL 得 7，VM 报 `类型 'Int' 没有属性 'value'`；干净 HEAD 的 VM 输出与 C2 树一致（C2 只改 Compiler，VM 代码未变）。证据：`changes/2026-12-05-第三轮性能与确定性验证/artifacts/c2/recheck/semantics/{o8-c2-this.old8,o8-c2-display.old8,base-pre-existing-vm.log}` 与 `test.md` §10.5。
  - **修复**：`ClosureCaptureAnalyzer` 识别 lambda 体对 `this` 的引用并把 `"this"` 加入捕获列表；VM `LoadThis` 在 `frame.Arguments[0]` 之前优先读 `frame.ClosureEnvironment.TryGetVmValue("this", ...)`（解释器循环与异常指令路径同步）。验证：`o8-c2-this.old8` 三模式均输出 7；`o8-c2-display.old8` 三模式输出 53/1110/21/7。
- [x] **Channel Dispose 不唤醒已阻塞的接收者（2026-12-06 已修复）**：`DisposeChannel` 仅从 `ResourceManager.Channels`/`ResourceTypes` 移除条目，不完成底层通道；native 与 RM 的阻塞接收者在 Dispose 后 1500 ms 仍不返回，VM 消费者在 Dispose 后仍存活；Dispose 后的新收发按已删除 ID 抛 `ArgumentException`，而 `Close` 能正常唤醒。需决定是明确记录“Dispose ≠ Close”语义，还是让 Dispose 完成底层通道并补关闭/清理回归。证据：`changes/2026-12-05-第三轮性能与确定性验证/artifacts/d1/channel-edge.json` 与 `test.md` §11.3。
  - **修复（选定“Dispose 即关闭并释放”）**：`DisposeChannel` 移除条目后调用 `wrapper.Resource.Writer.TryComplete()`，唤醒阻塞在 Send/Receive 的线程；条目已删除，后续对同一 ID 的操作仍抛「不存在」。回归：`Old8Lang.Tests/Concurrency/ChannelResourceManagerTests.cs` 4/4（含 Dispose 后阻塞接收者 5 s 内返回 closed、有界通道阻塞发送被消费唤醒、顺序/背压）；`TestFiles/VirtualMachine/ChannelDisposeWakesReceiverTest.old8` 输出 `channel dispose wakes receiver`。
- [x] **AllowSynchronousContinuations 有界通道上的阻塞 WriteAsync 触发 ValueTaskSourceAsTask 状态异常（2026-12-06 已处置）**：与 `ResourceManager.CreateBoundedChannel` 相同选项的原生基线在 4 生产者持续负载下 `writer.WriteAsync(value).AsTask().GetAwaiter().GetResult()` 3/3 次在 0.95–2.49 s 内以 `ArgumentOutOfRangeException`（`ValueTaskSourceAsTask...ThrowUnexpectedStateForKnownCallback`，栈顶 `BoundedChannelWriter.TryWrite`）崩溃；同轮 RM 阻塞发送路径 3/3 通过。需复现并确认是否影响 RM/VM 的 timeout<0 发送，再决定通道选项或阻塞策略。证据：`changes/2026-12-05-第三轮性能与确定性验证/artifacts/d1/throughput-native-w4-t-1*.txt` 与 `test.md` §11.3。
  - **处置**：`ResourceManager.CreateBoundedChannel` 显式设置 `AllowSynchronousContinuations = false`，阻断 `TryWrite` 在线程内直接触发 `ValueTaskSourceAsTask` 回调的 BCL 状态竞态；阻塞发送仍用 `WriteAsync(value).AsTask().GetAwaiter().GetResult()`，顺序/背压/超时语义不变。验证：同选项原生 4 生产者负载 3/3 通过（本次未再复现原崩溃，原崩溃日志来自中间版本，已在该 change `test.md` 记录不可复现结论）；RM 负载 3/3（12.3M 次，零丢弃）、VM 负载 2/2（8M 次）、语义/顺序/背压/超时 3/3。回归：`ChannelResourceManagerTests` 4/4、`TestFiles/VirtualMachine/ChannelBoundedOrderTest.old8` 输出 `bounded channel order preserved`。

## 第五轮性能再验收发现的既有边界（2026-12-06）

- [x] **内存 IL 同函数内第二个闭包不共享新局部变量的写回（2026-12-06 已修复）**：`FuncLangValueIlCompilerExtensions.TryAdoptSharedCaptureEnvironment` 在 `local.SharedCaptureEnvironmentLocal is not null` 时直接返回；若函数内第一个闭包（如 `filterFn`）已占用共享环境数组，后续第二个闭包（如 `postFn`）对新局部变量（如 `matchedCount`）的写回不会反映回外层直接读取（VM 与 C# 正常）。发现于第五轮应用级闭包基准构造，与本次性能优化无关，记录待独立语义修复。
  - **修复记录**：见 `changes/2026-12-06-第五轮遗留边界与门禁修复/`。扩展 `CapturedLocal` 与 `LocalManager` 支持多波次共享捕获环境，后续顶层闭包新增的局部变量同样纳入共享槽位且既有共享变量复用原引用不分裂，同时保留单直返闭包 `DirectFields` 优化。回归：`MultiClosureSharedCaptureTests` 与 `TypedClosureOptimizationTests` 等 39/39 通过，`TestFiles/CompilerTests/MultiClosureSharedCaptureTest.old8` 四级测试全部通过。
- [x] **持久化 DLL 闭包对标量局部的写回与用户类字段捕获边界（2026-12-06 已修复）**：`PersistedIlCompiler` 不走内存 C2 显示类路径，对标量捕获（如 `calls <- calls + 1`）按值快照不写回外层局部，且闭包内捕获并修改用户类实例字段在持久化 DLL 调用中抛 `TargetInvocationException`。发现于第五轮应用级闭包基准的持久化 DLL 独立验证，记录待独立排查。
  - **修复记录**：见 `changes/2026-12-06-第五轮遗留边界与门禁修复/`。持久化 DLL `PersistedAssemblyHelper` 接入统一共享捕获环境并补齐 `ReturnValueLocal`；修复 `PersistedAssemblyBuilder` 下用户类 `TypeBuilder` 在捕获读取与非 `this` 字段赋值中被误跳过 `castclass`/`stfld` 导致 `InvalidProgramException`（ALC 包装为 `TargetInvocationException`）的缺陷。`OrderPipeline_PrecreatedReuse` 与 `EventHandler_DispatchCycle` 在内存 IL、VM、ALC 加载与独立 `dotnet` 进程均通过并结果一致（`ClosureAppBenchmarkRunner` 8/8 场景校验通过）。

## 第五轮性能再验收发现的其他问题（2026-12-06）

- [x] **IL 同函数体第二个闭包无法为新增局部变量建立共享写回环境（2026-12-06 阶段 3 发现，2026-12-06 已修复）**
  - **现象**：同一函数体内先创建 `filterFn`（触发 `TryAdoptSharedCaptureEnvironment` 建立 `SharedCaptureEnvironmentLocal`），随后创建 `postFn` 捕获并修改外层局部 `matchedCount <- matchedCount + 1`，外层读取 `matchedCount` 仍为初始值 `0`（VM 与解释器均可见写回）。
  - **原因**：`FuncLangValueIlCompilerExtensions.TryAdoptSharedCaptureEnvironment` 在 `local.SharedCaptureEnvironmentLocal is not null` 时直接返回，不合并/扩展后续闭包新增的捕获变量。与本轮优化无关，按硬规则 6 记录待另案处理。
  - **修复**：同上（见 `changes/2026-12-06-第五轮遗留边界与门禁修复/test.md`）。
- [x] **持久化 DLL 闭包对标量局部捕获按值快照、不写回外层局部（2026-12-06 阶段 3 发现，2026-12-06 已修复）**
  - **现象**：在 `EventHandler_DispatchCycle` 中 `calls:int <- 0; onEvent <- (delta:int) -> { calls <- calls + 1; ... }`，内存 IL 与 VM 均将 `calls` 写回外层（结果 6,500），持久化 DLL（`PersistedIlCompiler`）仅在闭包内修改副本、外层 `calls` 仍为 0（结果 5,500）；且 `OrderPipeline_PrecreatedReuse` 中持久化 DLL 闭包访问捕获的用户类字段时触发 `TargetInvocationException`。
  - **原因**：持久化 DLL 路径未接入内存 IL 的 `SharedCaptureEnvironmentLocal` 与直存显示类优化。已列为已知 DLL 边界，待另案统一。
  - **修复**：同上（见 `changes/2026-12-06-第五轮遗留边界与门禁修复/test.md`）。

## 第五轮综合评估发现的测量门禁缺口（2026-12-06）

- [x] **CompileChurnRunner 未将预算中止/采样不完整/非预期保留纳入退出码（2026-12-06 已修复）**：源码 Run 最终仅 `return report.FinalRetainedClosuresValid ? 0 : 1`。即使 `StoppedEarly=true` 或未达请求检查点、弱引用/静态注册表存在非预期增长，只要保留闭包校验成功仍可退出0。本次为源码核查，未做故障注入；已有第五轮final原始JSON均完成5,000次，不能因此否定其结果。后续应增加独立验收判定与测试侧故障注入，显式区分retain-closures预期5个存活、并发常量根和异常增长。证据见 `changes/2026-12-06-第五轮性能再验收与编译生命周期/assessment.md` §6。
  - **修复记录**：见 `changes/2026-12-06-第五轮遗留边界与门禁修复/`。在 `Old8Lang.Benchmarks/Tools/CompileChurnRunner.cs` 新增 `AcceptanceResult` 与公开独立判定 `EvaluateAcceptance(ChurnReport)`，将 `StoppedEarly`、检查点完整性、保留闭包校验、静态注册表计数（`!=0` 含 `<0` 与 `>0`）、弱引用追踪与零存活、以及按组策略区分的存活动态程序集数（`retain-closures` 严格 5、`concurrent-2/4` 常量根 `<=2/<=4`、`control-exec` `<=1`、其余 `==0`）统一纳入报告与退出码（`acceptance.Passed ? 0 : 1`）。新增 `Old8Lang.Benchmarks/Tests/CompileChurnAcceptanceTests.cs` 覆盖全量单元测试故障注入与真实 `Run` 退出码验证（`--max-minutes 0` 返回 1、`retain-closures` 返回 0），`Old8Lang.Benchmarks` 67/67 通过。

## IL 模式既有缺口

- [ ] **IL 下函数局部变量与顶层 `int?` 变量同名时，顶层写 null 崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 用例；**不含 `??` 的 6 行最小程序即可复现**，与本特性无关。
  - **最小复现**：`func explode() -> int { x <- 1 / 0; return x }; x:int? <- null; PrintLine("B")` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`（位置指向 `x:int? <- null`），解释与 VM 正常。
  - **机制判断**：`GlobalVariableAnalysis` 按名字把函数体中出现过的名字归为顶层全局；全局字段类型取函数内赋值 `x <- 1 / 0` 的 `int`（`int?` 注解在推断中被去问号），随后顶层 `x:int? <- null` 向 int 字段写 null 触发崩溃。函数内改名为 `tmp` 即通过。
  - **影响**：IL 模式顶层可空注解变量若与任意函数局部变量同名，会被错误提升/定型。`??` 测试已通过改用不冲突的局部名隔离该既有缺陷。
  - **待办**：全局分析应按作用域区分同名局部变量，并对 `?` 注解保留可空槽位；补最小回归。

- [ ] **IL 模式下 `int?` 形参/返回值被擦成非可空 `int`，传 null 即崩溃（2026-12-07 空值合并 P1 测试中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 验证 `??` 的可空路径时发现；**不含 `??` 的代码同样复现**，与本特性无关。
  - **现象**：`func idv(v: int?) -> int? { return v }; PrintLine(idv(null))` 在 `-il` 下运行期抛 `Old8Exception: Object reference not set to an instance of an object.`，解释与 VM 正常。`x:int? <- null` 顶层局部变量本身可正常声明与读取（槽位为 object），但函数形参与返回类型经 `TypeInferenceVisitor.VisitLangId` 的注解路径把 `int?` 去问号后返回 `typeof(int)`（`Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs` 约 169-172 行），导致参数槽位/返回转换按非可空 `int` 发射。
  - **影响**：IL 模式可空注解仅对顶层/局部变量（object 槽位）有效；函数签名上的 `int?`/`string?`（除引用类型外）无法安全承接 null。`??` 已按物理槽位为这类局部变量做了兼容（`NullishCoalescingTypeRules`），但形参表示是独立缺口。
  - **待办**：统一 `ResolveParameterType`/返回转换对 `?` 注解的降级规则（下沉为 object 或真实 `Nullable<T>`），并补 IL 可空形参 null/有值两路径回归。

- [ ] **IL 异步函数内闭包写回的函数局部变量对 async 函数不可见（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 构造「await 期间修改接收者」回归时的对照探针；**不含 `??`/`?.` 的代码同样复现**，与本特性无关。
  - **现象**：async 函数内创建闭包并由闭包写回函数局部变量（同步调用、无嵌套 async）后，async 函数继续读取该局部，IL 得到 null/旧值，解释器与 VM 得到写回后的值（探针为 42）。async 状态机把局部提升为字段，闭包写回的目标与状态机字段不是同一存储。
  - **影响**：IL 模式 async 函数与闭包共享局部变量时语义与另外两模式不一致；快照回归已改用全局变量/全局接收者构造，避开该缺口。
  - **待办**：让异步状态机提升后的字段与闭包捕获存储统一（与上一条「IL 异步函数内闭包捕获局部编译失败」同属状态机捕获边界），补跨模式回归。

- [ ] **IL 异步函数中「保存局部副本后 await，期间全局类实例被重绑定」触发 MoveNext NRE（2026-12-07 `??`/`?.` 快照回归探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的对照探针；**不含 `??`/`?.` 同样复现**：`recv <- target; tmp <- await swap("!"); return recv.greet(tmp)`，其中 `swap` 在 await 内把全局 `target <- null`。
  - **现象**：IL 运行期在 `MoveNext` 抛 `NullReferenceException`（`Old8Exception: Object reference not set to an instance of an object.`），解释器与 VM 正常返回 `user!`。仅在全局为类实例、await 期间被重绑定、且 await 前保存了局部副本时出现；快照回归已改用 `target?.greet(await wipeTarget(...))` 形式避开该组合。
  - **影响**：IL 模式 async 中「局部持有类实例 + await 改写同名全局」不可用，属状态机字段提升/类型推断边界。
  - **待办**：复查提升字段的类型与赋值路径（是否被推断为具体类并在重绑定后保存了失效引用），补最小回归。

- [ ] **IL 中「顶层初始化为 null、函数内赋值 int」的全局参与 `??` 时在函数内 NRE（2026-12-07 `??` 探针中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 IL 探针；与「IL 下函数局部变量与顶层 `int?` 变量同名」同属 `GlobalVariableAnalysis` 全局定型问题，此处为独立表现。
  - **现象**：全局初始化为 `null`、随后在某函数内赋 int 后，该全局被推断为 int 字段；在另一个函数内执行 `g ?? fallback` 运行期抛 NRE，顶层直接 `g ?? fallback` 正常；同一形状改用 string（`g <- "changed"`）在函数内正常。
  - **影响**：IL 模式函数体内的 `??` 不能安全用于「null 起步、函数内改写为值类型」的全局；快照回归因此使用 string 型全局。
  - **待办**：随全局作用域/可空性定型修复一并处理，补 int/string 两路径回归。

- [ ] **带参数的静态类方法调用生成无效 IL（2026-12-07 弃元规则测试中发现）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证具名函数弃元形参时，扩展到类方法发现。
  - **现象**：`class C { static func stat(a, b) { return b + 1 } }; PrintLine(C.stat(1, 2))` 在 `-il` 下报 `IL验证错误 [IL001]: 无效的IL代码: Common Language Runtime detected an invalid program`（CLR 在创建委托时检测到无效 IL）；完全不含 `_` 与 `del` 时同样失败，解释与 VM 均输出 3。既有的 `CompilerTests/15_class_declaration.old8` 中静态方法无参数且未实际调用，未覆盖此路径。
  - **影响**：IL 模式下带参数静态方法的弃元形参无法验证（实例方法的 `_` 形参在 IL 下已验证通过）。
  - **待办**：复查静态方法参数绑定与调用点的 IL 生成。

## 解释器既有缺口

- [ ] **解释模式下异步函数形参与外层同名变量共享绑定，调用后外层变量被改写（2026-12-07 安全成员访问 P2 异步用例中发现）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 的 `TestFiles/InterpreterTests/safe_member_access_async.old8`；**不含 `?.`/`??` 的纯 `.` 版本同样复现**，与本特性无关。
  - **最小复现**：`async func plainDot(u) { Sleep(1); return u.greet("hi ") }`（`import Time`），先 `try { await plainDot(null) } catch (e) { }`，随后 `PrintLine("outer u after call: " + u)` 输出 `null`，再 `await plainDot(u)` 抛 `AttributeError: 类型 'NullLangValue' 没有属性 'greet'`。`AsyncFuncLangValue.RunAsync` 的参数绑定写进了定义处的作用域管理器，而不是调用期的新作用域。
  - **影响**：解释模式下，异步函数形参名与调用方/外层变量同名时会互相覆盖；第一个调用若传 null，外层变量随即变为 null。`?.` 异步用例已通过改用不同形参名隔离。
  - **待办**：`RunAsync` 为每次调用创建独立作用域再绑定参数；补“异步形参不污染外层同名变量”的回归测试。

## IL/VM 对象解构（2026-12-07 弃元与变量删除开发中发现）

- [ ] **IL/VM 模式对象解构 `{name: n} <- obj` 无法使用（IL 编译期抛 `AnyLangValue类型缺少GetPropertyValue方法`，VM 字节码生成期报「不支持的赋值左侧表达式类型: Operation」）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 补充 IL/VM 弃元测试时发现；不含弃元的普通对象解构同样失败，与弃元/删除特性无关。
  - **现象**：解释模式输出正常（`Alice` / `30`）；IL 模式编译期在 `CompilerVisitor.Statements.cs` 的对象解构分支调用 `typeof(AnyLangValue).GetMethod("GetPropertyValue", ...)` 返回 null，直接抛 `InvalidOperationError`（`GetPropertyValue` 在 Runtime/Interpreter 中已不存在，疑似历史重构遗留的失效引用）；VM 模式在 `BytecodeVisitor.VisitSetStatement` 把对象解构误当 `Operation` 赋值目标，抛 `NotSupportedException`。
  - **影响**：IL/VM 模式无法使用对象解构语法，因此对象解构中的显式别名弃元（`{name: _}`）在 IL/VM 也无法验证；解释模式该语义已有测试（`TestFiles/InterpreterTests/discard_destructuring.old8`）。
  - **待办**：改用当前运行时 API 实现对象解构的属性读取，补齐 VM 对象解构编译，并补 IL/VM 对象解构与别名弃元测试。

## 弃元与变量删除开发中发现的其他问题（2026-12-07）

- [ ] **IL 与解释器/VM 的非 await 异步调用启动时机不同（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「丢弃 Task 不隐式等待」时发现。
  - **现象**：`t <- bump()`（不写 `await`）后立即读取被异步函数修改的全局量：IL 输出 2（调用同步运行到完成），解释器与 VM 输出 1（异步体尚未写回）。改为 `_ <- bump()` 弃元时结果相同，与本特性无关。
  - **待办**：若需统一三种模式的异步启动/恢复时机，先明确语言语义（eager vs queued），再补跨模式回归。

- [ ] **IL/VM 的 `lock()` 不建立真实锁定语义（既有差异）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证「锁定变量不能删除」时发现。
  - **现象**：解释器 `lock(counter)` 会把原变量名登记为锁定变量，`del counter` 被拒绝；IL 只把值包成 `LockedVariableLangValue` 且不登记锁定名，VM 的 `ExecuteInVMInternal` 直接返回 `null`，因此两模式中 `del counter` 不会被锁定保护拒绝。锁定保护仅解释器生效，已写入 Grammar §5.4.9 与 MODE_SUPPORT 备注。
  - **待办**：若需三模式一致的锁定语义，先让 `lock()` 在 IL/VM 建立可查询的锁定标记，再补跨模式回归；在此之前不宣称该保护跨模式一致。

- [ ] **IL 异步函数内的闭包捕获该函数局部变量编译失败（既有缺口）**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` P3 状态机路径验证时发现。
  - **现象**：`async func f() -> ... { v:int <- 1; g <- () -> v; ... }` 在 IL 模式编译期报「变量 'v' 未声明」；不使用 `del` 时同样失败，与删除特性无关。已写入 `Docs/MODE_SUPPORT.md` IL 已知限制第 11 条。
  - **待办**：让异步状态机提升后的局部变量可被同函数闭包捕获，并补跨模式回归。
- [ ] **VM 模式 `const` 仅部分生效**
  - **来源**：`changes/2026-12-06-弃元与变量删除/` 验证只读变量删除保护时发现。
  - **现象**：`x : const <- 1; del x` 在 VM 字节码生成期被拒绝（与 IL 一致）；但 `x <- 2` 普通重赋值在运行期以「期望 var 类型不匹配: 期望 const」报错，而非专门的只读赋值诊断，与其他赋值类型错误难以区分。删除路径本身符合预期，记录该诊断差异待统一。
  - **待办**：为 VM 只读变量重赋值提供与解释器一致的明确诊断，并补回归。

## 空值合并与安全访问审核中发现的其他问题（2026-12-07）

- [ ] **`await` 调用 void 异步函数时三种模式的返回值不一致（既有差异）**
  - **来源**：`changes/2026-12-07-空值合并与安全访问/` 修复审核缺陷时用 `??` 组合 void 异步调用发现。
  - **现象**：`async func logIt(tag) { PrintLine(tag) }` 后写 `(await logIt("L")) ?? await tick("R")`：解释器与 VM 把 await 结果当成 `VoidLangValue`（不是语言 null），只输出 `L`；IL 把 void 结果视为 null，输出 `L` 与 `R`。
  - **待办**：明确「await 一个无返回值异步函数」的语言语义（void 结果是否等同 null、能否参与 `??`），再统一三模式并补跨模式回归；在此之前不宣称 `??` 对 void await 结果跨模式一致。

## 惰性推导式与管道 P0 核对中发现的其他问题（2026-12-07）

- [ ] **IL 模式既有列表推导式是空壳（生成空 List），与 MODE_SUPPORT 标注不符**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：`Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs:1899-1910` 的 `VisitListComprehension` 只 emit `newobj List<object>()`，没有循环与 Add；`Docs/MODE_SUPPORT.md` 却把列表推导式标为 IL 支持。解释器与 VM 实现正常。
  - **影响**：`[x for x in xs]` 在 IL 模式静默得到空列表；本 change 的新惰性推导式（P1）不复用该空壳，将在 IL 真实实现，但旧方括号推导式的缺口不属于本 change 语义范围。
  - **待办**：按 `ListComprehension` AST 在 IL 生成真实循环（可参考 VM `EmitComprehensionLevel`），补 `TestFiles/CompilerTests` 用例并修订 MODE_SUPPORT。

- [ ] **解释器与 VM 的 for-in / 列表推导式不 Dispose 枚举器**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P0 代码核对。
  - **现象**：解释器列表推导式与 VM for-in 只 `Pop`/`FreeLocal` 迭代器局部，不对 `IDisposable` 枚举器发 Dispose；提前 break 与异常路径同样不清理。IL for-in 已处理。
  - **影响**：对带 `finally`/资源释放的自定义迭代器，解释器与 VM 提前退出时清理不确定。本 change 的新惰性序列驱动自带 `try/finally`，不以旧路径为依赖。
  - **待办**：统一三端 for-in 的枚举器释放契约，并补提前 break / 异常路径回归。
  - **2026-12-07 更新（P5 收尾）**：VM for-in 的普通结束/break 共享 `DisposeResource` 路径、异常走 finally 表项、return 经快慢两条 `Return`/`ReturnVoid` 分发在退出前按异常表展开 finally，均释放迭代器；`async for` 消费异步序列的四场景（正常/break/throw/return）已在 VM 实测由 `async_consumer_exit_p5.old8` 覆盖。剩余缺口在解释器旧 for-in 与列表推导式路径。

- [ ] **`double` 等内置名遮蔽同名用户函数（解释模式）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P3 用例调试。
  - **现象**：定义 `func double(x:int) -> int { return x * 2 }` 后，解释模式 `double(5)` 与 `5 |> double` 均返回 5 而非 10，说明调用解析命中了内置转换而非用户函数；改名 `twice` 后正常。未确认是解析期还是运行期绑定优先级问题，也未在 IL/VM 复核。
  - **影响**：用户函数若与内置名重名会被静默遮蔽，属既有行为，与本 change 管道语义无关。
  - **待办**：确认三模式的一致性预期（报错还是用户定义优先），补回归用例并修订文档。

- [ ] **IL 生成器函数体内的 for-in 循环在第二次 MoveNext 抛 NRE（2026-12-07 P5 测试中发现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 的 IL 背压用例调试；**不含异步管道的最小程序同样复现**，与本特性无关。
  - **最小复现**：`func src() { for i in [1, 2, 3, 4, 5] { yield i } }; for v in src() { PrintLine(v) }` 在 `-il` 下仅输出 `1`，随后抛 `NullReferenceException`；解释与 VM 正常输出全部元素。生成器内改用 `while` 循环（含捕获外层列表）则正常。
  - **影响**：IL 模式下生成器体内不能使用 for-in；P5 IL 用例已改用 while 形式隔离（`TestFiles/CompilerTests/async_sequence_p5.old8` 注释标注）。
  - **待办**：复查生成器状态机对 for-in 循环体的编译（迭代器槽位与恢复点），补最小回归并修订 MODE_SUPPORT/LANGUAGE_FEATURES 标注。

- [ ] **VM 性能档 `VMEdgePerformanceTests.Edge_DeepRecursion` 在 xUnit 工作线程上栈溢出，崩溃测试宿主（2026-12-07 P6 性能档实测，基线可复现）**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` P6 性能档运行。
  - **现象**：`dotnet test --settings Old8Lang.Tests/performance.runsettings` 运行到 `VMEdgePerformanceTests`（`[Trait("Category","Performance")]`）时测试宿主崩溃，报告 `Stack overflow.`，栈顶为 `FunctionMetadata.get_Instructions()` → `VirtualMachine.ExecuteFrameLoop` → `ExecuteFrame` → `TryInvokeResolvedFunctionPositionalFastFromStack` 的重复递归帧；崩溃前已报 `Passed 171`，运行以 `Test Run Aborted.` 结束（EXIT=1）。用例本身为 `deep(120)` 的简单递归。
  - **基线对照**：在 `66cbd1a4` 的独立 worktree 中构建整个解决方案后，单独运行 `--filter FullyQualifiedName~VirtualMachine.Performance.VMEdgePerformanceTests` 同样 `Stack overflow.` 且 `Test Run Aborted.`，与本 change 无关。
  - **旁证**：同一 `deep(120)` 程序直接以 `dotnet run --project Old8Lang.App -- -vm` 在主线程执行成功（VM Execution Time ≈27ms），说明是 xUnit 工作线程栈容量不足时 VM 递归帧开销过大，而非语义错误。
  - **影响**：性能档无法整体跑绿；排除该类后其余性能/并发用例实测 179/179 通过。本 change 的 P0–P6 验收以「其余全绿 + 该既有崩溃基线复现」记录。
  - **待办**：为 VM 递归降低每语言调用栈帧开销，或让该性能用例在更大栈线程/子进程运行；确认后恢复性能档整体运行。

## Round 2 回归测试中发现的其他问题（2026-12-07）

- [ ] **IL 模式在 finally 块内禁止 `return`（编译期），解释器与 VM 允许**
  - **来源**：`changes/2026-12-07-惰性推导式与管道/` 第二轮复审 R2-3 回归用例。
  - **现象**：`try { throw "orig" } finally { if (flag) { return 2 } }` 在 `-il` 编译期报 `CompilerException: 在finally块中不允许使用return语句`；解释器与 VM 可运行（该 return 不覆盖正在传播的异常，只结束 finally 体）。因此 `finally_return_r2.old8` 只放入 InterpreterTests 与 VirtualMachine，未放 CompilerTests。
  - **待办**：确认该限制是有意设计还是既有缺口；若与解释器/VM 对齐，需要允许 finally 内 return 并保证异常优先语义。

- [ ] **解释器在 finally 内 `return` 后提前结束外层语句（catch 块只执行首条语句）**
  - **来源**：同上，编写 R2-3 回归时复现。
  - **现象**：`try { v <- f() } catch (e) { PrintLine(...); PrintLine(...) }`，其中 `f` 的 finally 内执行 `return 2`：解释器进入 catch 后只执行第一条语句，后续语句以及 try 语句之后的顶层语句都不再执行，程序静默退出（EXIT=0）。R2-3 回归因此把断言合并成 catch 首行的单条 `Assert.Equal`。
  - **待办**：修正解释器 return 标志在 finally/catch 边界上的泄漏，使 finally 内 return 只结束函数或仅结束 finally 体，不终止外层块；补三模式一致的回归。
