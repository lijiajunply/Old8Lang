# 测试与实测报告

日期：2026-12-05
工作树：`<repo>`
分支：`qoder/old8lang-todo`；基线提交：`76f6a270`
环境：macOS arm64，.NET 10.0，默认权限；仅本工作树改动，未提交/推送。

## 命令汇总

```bash
# 优先项回归（3 个独立进程重复）
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~JsonCompareEquivalenceTests|FullyQualifiedName~PerformanceEvolutionTests"

# await 条件分支既有用例
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~AwaitInConditional"

# 受影响性能档：读写锁
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~VMConcurrencyReadWriteLockTests"

# 监控相关
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~PerformanceMonitorTests|FullyQualifiedName~PerformanceMonitoringTests"

# Release 构建与默认档
dotnet build Old8Lang.sln -c Release
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -c Release --no-build

# 诊断探针（change 内临时工程，不入产品代码）
dotnet run --project changes/2026-12-05-Todo剩余六项推进/diagnostics/Diagnostics.csproj -- rwlock
dotnet run --project changes/2026-12-05-Todo剩余六项推进/diagnostics/Diagnostics.csproj -- await <iterations> 1 <delay>
dotnet run --project changes/2026-12-05-Todo剩余六项推进/diagnostics/Diagnostics.csproj -- channel
dotnet run --project changes/2026-12-05-Todo剩余六项推进/diagnostics/Diagnostics.csproj -- parse
python3 changes/2026-12-05-Todo剩余六项推进/diagnostics/startup_bench.py --current ... --baseline ... --minimal ...
```

## 1. JsonCompare 等价转义（已修复）

**失败基线**：新增 `Old8Lang.Tests/Runtime/JsonCompareEquivalenceTests.cs` 后，用与回归相同的过滤器首次运行：10 项中 7 失败（6 个等价转义 + 监控正值用例），3 个反例通过。失败点均为字符串分支落到 `GetRawText()`，`\"` 与 `\u0022`、`A` 与 `\u0041`、`/` 与 `\/`、`\n` 与 `\u000A` 等解码后相同的值被判不等。

**修复**（`Old8Lang.Runtime/GlobalFunctions/Implementations/JsonFunction.cs`）：

```csharp
case JsonValueKind.String:
    return string.Equals(element1.GetString(), element2.GetString(), StringComparison.Ordinal);
```

对象键原本已用解码后的 `p.Name`；数字/布尔/null/数组/对象分支保持原逻辑。

**验证**：`priority-baseline.txt` 记录修复前失败项；`priority-fixed.txt` 16/16 通过（含过滤到的 `Api01_GlobalTypeConversionAndJson_ConsistentAcrossAllModes`）。修复后重复 3 个独立进程：15/15 通过 ×3（`priority-repeat-1..3.txt`），无波动。新增反例（`A`/`a`、`é`/`e`、`a`/`b`）确保仍区分不同解码值。

## 2. 监控 TotalAllocatedBytes 偶发 0（已修复）

**根因验证**：独立探针在 3,000 个短监控窗口中比较两种计数：

| 计数方式 | 窗口差值 ≤ 0 | 样本 |
|---|---|---|
| 原实现（非精确 `GC.GetTotalAllocatedBytes(false)`） | 2,803/3,000 | 连续 0 |
| 同窗口精确 `precise: true` | 0/3,000 | 均 > 0 |
| 修复后监控实现 | 0/3,000 | 均 > 0 |
| 修复后原始非精确窗口 | 1,824/3,000 | 仍为 0 |

结论：非精确计数按块刷新且不含当前线程未刷新的分配，短窗口起止值相同导致差值为 0，不是测试偶发或环境噪声。

**修复**（`Old8Lang.Observability/Profiler/PerformanceMonitor.cs`）：汇总基线/结束值改用 `precise: true`；MemoryHistory 趋势采样保留独立的非精确基线 `_initialSampledAllocatedBytes`，避免精确基线把采样值压成 0。

**回归**：`PerformanceEvolutionTests` 新增 `DetailedMonitoring_TotalAllocatedBytes_IsPositiveAcrossRepeatedSessions`，200 次独立监控会话每次断言 `> 0`；原有 `DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 未改动。两者在 3 个独立进程中均通过；监控相关筛选 22/22 通过（`monitor-tests.txt`）。

**副作用核对**：精确计数会同步 GC 块状态，但只在 `StartMonitoring`/`GetMetrics`（`StopMonitoring` 等）边界调用，未进入每函数调用的热路径；MemoryHistory 仍走非精确计数。性能档未观察到相关退化（见第 6 节读写锁性能档）。

## 3. 读写锁多读者重叠度（已定位，测试测量修正）

**对照实验**（`rwlock-probe.json`）：

- 门闩受控脚本：3 个读者都持读锁、都先读取 `racyMax=0` 后才各做一次 CAS。20/20 次 `correctMax=3`（三读者确实重叠），而旧测法 `racyMax` 分布为 1×15、2×4、3×1。
- 旧脚本原样（无门闩、Sleep 窗口）：10/10 次得到 3。

结论：原失败是测试内的丢失更新竞态（get-then-CAS 无重试），不是读写锁串行化。重叠本身成立；旧断言对“至少 2 个读者重叠”的测量方式不可靠。现测试已改为门闩证明三读者同时进入并 Join 传播异常，属于测量修正，未改变锁实现或并发语义。

**验证**：`VMConcurrencyReadWriteLockTests` 在 `performance.runsettings` 下 12/12 通过（`rwlock-perf.txt`）。

## 4. 启动开销归因（已测量，候选关闭）

隔离 A/B：以当前 HEAD 临时回退 `LangToken.cs` 的 Frozen 关键字表构建基线（构建后已恢复，`cmp` 验证一致），同机交错运行：

| 场景 | 当前相对 Frozen 基线中位差 |
|---|---|
| tiny `-f` / `-il` / `-vm`（21 轮） | -7.3 / -3.1 / -3.4 ms |
| medium `-f` / `-il` / `-vm`（15 轮） | -4.7 / -6.1 / -19.0 ms（噪声较大） |

解析探针交错 8 轮：tokenizer 静态初始化 13.77→9.73 ms，首次 tokenize 18.82→17.74 ms，热 tokenize 0.39→0.42 ms、热 parse 3.69→3.47 ms，热路径无回退。

启动分解（13 轮中位）：最小 .NET 28.3 ms、`--version` 36.4、`-s` 81.7、`-f` 82.0；`DOTNET_TieredCompilation=0` 133.0、`DOTNET_ReadyToRun=0` 183.7 ms。语法与解析约 45 ms，其余主要为 JIT/加载；本机无采样 profiler，JIT 部分仅为环境变量上下界估计。结论：Frozen→普通集合收益小但可复现且无热路径回退，候选关闭。

证据：`startup-ab-tiny.json`、`startup-ab-medium.json`、`startup-breakdown.json`、`parse-ab.json`、`keyword-probe.json`。

## 5. 共享 Channel 成本（部分归因，保持未勾选）

- 包装层（`ConcurrentDictionary` 查找 + `UpdateLastAccessTime`）：热身后每对 send/receive 增加 31~58 ns（7 轮，首轮 3/93 ns 为冷启动）。
- 空通道 `TryReceiveChannel(id, 0)`：约 430~500 万次/200 ms，CPU 199 ms（立即返回的非阻塞语义，调用方自行轮询）。
- 空通道 `TryReceiveChannel(id, 10)`：505 ms 内仅约 48 次调用、CPU 5~7 ms；`SpinWait` 会退让，不是主要 CPU 来源。
- 既有 4 worker 同负载中位：Native 共享 4.22→分片 1.32 ms，ResourceManager 14.58→2.46 ms，VM 20.45→6.81 ms；共享损失在原生队列已存在，包装层放大绝对成本，VM 再叠加约 4~6 ms。

**阻塞**：本机无 dotnet-trace/counters/dump，安装需网络与授权，无法取得 BCL Channel 内部锁栈/等待归因。未改 Channel 实现，保留未勾选。下一步：用 EventPipe 锁争用事件或采样 profiler 取得争用栈，再评估按句柄缓存包装或减少每操作查找，且须保持消息顺序、背压、取消与超时语义。

证据：`channel-probe.json`。

## 6. await 条件分支偶发空串（未复现，保持未勾选）

多进程 IL 压力（`await-*.txt`，每次均为独立进程、期望失败数 0）：

| 批次 | 参数 | 进程数 | 每进程双分支调用 | 合计 |
|---|---|---|---|---|
| 同步完成 | 2000 次迭代 × 1 轮，delay=0 | 6 | 4,000 | 24,000 |
| CPU 饱和（8 个忙等进程） | 500 次迭代 × 1 轮，delay=1 | 6 | 1,000 | 6,000 |
| 正常异步 | 200 次迭代 × 1 轮，delay=10 | 6 | 400 | 2,400 |

合计 32,400 次双分支调用全部返回 `fast`/`slow`，无空串，`total=0`。既有 `AwaitInConditional` 相关用例 6/6 通过（`await-tests.txt`）。仍未确定根因，未改 async 状态机。下一步：在挂起/恢复边界加一次性受控插桩，或引入 GC/线程调度压力工具后再定位。

## 7. Release 构建与默认测试

- `dotnet build Old8Lang.sln -c Release`：Build succeeded，0 Error（`release-build.txt`）。
- 默认档第一次运行：7600 通过 / 1 失败 / 3 Skip，失败为 `CliDllCompilationTests.BuildDllCommand_CliEndToEnd_GeneratesRunnableDll`；该用例硬编码调用 `Old8Lang.App/bin/Debug/net10.0/Old8Lang.App`，而本次只构建了 Release，属于环境前置缺失。补 `dotnet build Old8Lang.sln`（Debug）后单项复跑通过（`cli-dll-retest.txt`）。
- 默认档第二次运行：7600 通过 / 1 失败 / 3 Skip，失败换成 `VMConcurrencyCyclicBarrierTests.CyclicBarrier_PhaseCoordination_ExecutesCorrectly`（期望 9、实际 8），与本轮改动无关。隔离复跑 10 次 9 通过 1 失败（`cyclicbarrier-isolated-*.txt`）；测试用固定 `Sleep(500)` 后读取共享列表且不 Join worker。按无关问题规则记入 `changes/Todo.md`，未改测试或 VM 实现。
- 默认档第三次运行：**7601 通过 / 0 失败 / 3 Skip / 共 7604，56 s**（`default-tests-rerun2.txt`）。

## 实际源码 diff

```text
Old8Lang.Observability/Profiler/PerformanceMonitor.cs   +7/-3
Old8Lang.Runtime/GlobalFunctions/Implementations/JsonFunction.cs  +3
Old8Lang.Tests/Diagnostics/PerformanceEvolutionTests.cs +22
Old8Lang.Tests/Runtime/JsonCompareEquivalenceTests.cs  新增
changes/Todo.md                                         +12/-4
changes/2026-12-05-Todo剩余六项推进/                    新增（spec/task/test/诊断/产物）
```

未改动 `LangToken.cs`（隔离 A/B 后已恢复并比对）；未改动 Concurrency、VirtualMachine、Compiler、Interpreter 源码。

## 逐项状态

| 项 | 状态 | 结论 |
|---|---|---|
| JsonCompare 等价转义 | [x] 已修复 | 7 失败基线 → 8 用例 + 反例全通过，3 进程重复稳定 |
| 监控分配偶发 0 | [x] 已修复 | 非精确计数根因实证；精确汇总 + 200 会话回归通过 |
| 读写锁多读者 | [x] 已定位 | 测试丢失更新竞态；门闩用例 20/20 三读者重叠；性能档 12/12 |
| 启动开销 | [x] 已测量 | 隔离 A/B 收益可复现、热路径无回退；JIT/加载为主因 |
| 共享 Channel | [ ] 保留 | 分层成本已量化；缺锁栈工具，未改实现 |
| await 偶发空串 | [ ] 保留 | 32,400 次压力未复现；需边界插桩/调度压力工具 |
| Release 构建 | [x] | Build succeeded，0 Error |
| 默认测试 | [x] | 7601 通过 / 0 失败 / 3 Skip（另有一次无关 CyclicBarrier 偶发，已记 Todo） |
