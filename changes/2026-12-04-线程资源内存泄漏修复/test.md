# 测试报告（Test）：VM `spawn` 线程资源内存泄漏修复

## 1. 改动摘要

1. **`Old8Lang.Concurrency/Concurrency/VMThreadWrapper.cs`**：
   - 新增 `VMThreadWrapper(Func<object?> func, bool preferDedicatedThread = false)` 构造函数，保留既有 `Action` 构造。
   - 在 `RunCore()` 开始时通过 `Interlocked.Exchange` 将 `_action` / `_func` 移入局部变量并清空字段；启动前取消与未启动即 `Dispose()` 同样清空字段，避免执行完毕后继续强引用 `VirtualMachine` 与闭包。
2. **`Old8Lang.Concurrency/Concurrency/ResourceManager.cs`**：
   - 新增 `AllocateThreadId()`，供托管 `VMThreadLangValue` 分配唯一递增 ID，不再向全局静态字典 `Threads` / `ThreadPayloads` / `ResourceTypes` 写入强引用。
   - 修复 `Shutdown()` 遗漏 `ThreadPayloads.Clear()` 的缺陷，并为裸 ID 路径（`CreateThread`）增加限流惰性空闲清理。
3. **`Old8Lang.Runtime/AST/Expression/Value/Async/VMThreadLangValue.cs`**、**`SpawnFunction.cs`**、**`VmThreadMethods.cs`**：
   - `VMThreadLangValue` 实现 `IDisposable` 并直接持有 `VMThreadWrapper` 与可选的重试负载（保留裸 `int threadId` 构造的回退兼容路径）；`spawn` / `Then` / `WithTimeout` / `Retry` / `Cancel` 全部切换至托管所有权路径，对象不可达时由 .NET GC 自动回收。
4. **`Old8Lang.Runtime/Bytecode/Core/CallFrame.cs`**（验证过程中顺带定位的同源 GC Root 问题）：
   - `ClearForPool()` 补充清空 `Function`、`Locals`、`LocalCount`、`UsesPooledLocals`、`ProfileSample`，防止 `[ThreadStatic] s_threadFramePool` 在空闲期间作为 GC Root 滞留最后一次执行的 `FunctionMetadata` 及其指令内联缓存中引用的 `GlobalSlot`（全局变量值）。

## 2. 2 分钟 Phase 5 Soak 稳定性复测（Release）

复跑命令：
```bash
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll \
  --phase5-suite --soak --minutes 2 --interval-sec 20 \
  --out changes/2026-12-04-线程资源内存泄漏修复/artifacts
```

产物：[phase5_soak_2min_20261204_193920.md](artifacts/phase5_soak_2min_20261204_193920.md)、[CSV](artifacts/phase5_soak_2min_20261204_193920.csv)

### 采样曲线

| Elapsed (s) | Phase | VM Iters | IL Iters | MPMC Batches | Managed Heap (MB) | Forced Live (MB) | WorkingSet (MB) | Gen0/1/2 |
|---:|---|---:|---:|---:|---:|---:|---:|---|
| 0 | Warmup | 0 | 0 | 0 | 1.65 | **1.43** | 80.97 | 3/3/3 |
| 20 | Warmup | 156,900 | 156,900 | 7,845 | 3.38 | - | 93.28 | 1091/43/8 |
| 40 | Steady | 328,380 | 328,380 | 16,419 | 1.91 | - | 93.34 | 2316/88/15 |
| 60 | Steady | 498,920 | 498,920 | 24,946 | 5.33 | - | 93.38 | 3533/94/21 |
| 80 | Steady | 670,200 | 670,200 | 33,510 | 9.02 | - | 93.53 | 4756/101/28 |
| 100 | Steady | 833,620 | 833,620 | 41,681 | 7.01 | **1.23** | 69.66 | 5924/109/36 |
| 120 | Final | 989,360 | 989,360 | 49,468 | **2.96** | **1.15** | **60.94** | 7036/149/43 |

### 修复前后对比（同为 2 分钟 Phase 5 Soak）

| 指标 | 修复前基线（46k MPMC 批次） | 修复后（49,468 MPMC 批次，197,872 个 `spawn` 线程） | 变化 |
|---|---:|---:|---|
| t=120s Managed Heap | 424.94 MB | **2.96 MB** | **-99.3%** |
| t=120s Forced Live | > 408 MB（线性增长） | **1.15 MB**（相对 t=0s `1.43 MB` 零增长） | **彻底消除线性增长** |
| t=120s WorkingSet | 403.55 MB | **60.94 MB** | **-84.9%** |
| Gen1 GC 次数 | 930 | **149** | **-84.0%** |

## 3. 构建与回归测试记录

| 检查项 | 命令 | 结果 |
|---|---|---|
| Debug 全解决方案构建 | `dotnet build Old8Lang.sln --no-restore --disable-build-servers -m:1` | **通过**（22 程序集，0 警告 0 错误） |
| Release 全解决方案构建 | `dotnet build Old8Lang.sln --configuration Release --no-restore --disable-build-servers -m:1` | **通过**（22 程序集，0 警告 0 错误） |
| 新增线程生命周期/GC 回收/架构测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~VMThreadLifecycleAndReclamationTests\|FullyQualifiedName~VMSpawnTests\|FullyQualifiedName~VMThreadTests\|FullyQualifiedName~Old8Lang.Tests.Architecture"` | **94 / 94 通过**（0 失败，526 ms） |
| xUnit 默认档全量测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build` | **7,514 通过 / 0 失败 / 3 既有跳过**（53 s） |
| xUnit VM 并发性能档 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings --filter "FullyQualifiedName~VMConcurrencyPerformanceTests"` | **3 / 3 通过**（0 失败，452 ms） |
| VM `.old8` 端到端套件 | `cd TestFiles && ./run_vm_tests.sh --no-build` | **80 / 80 通过**（0 失败，含 `thread_methods_vm_test.old8` 与 `using_statement_test.old8`） |

## 4. 结论

- VM `spawn` 及线程组合方法（`Then` / `WithTimeout` / `Retry` / `Cancel`）在未显式调用 `Dispose()` 时的长期线性内存增长问题已彻底根治；197,872 个 `spawn` 线程连续执行后托管存活量保持在 `1.15 MB`（0 增长）。
- 所有既有线程语义、裸 ID 兼容路径、程序集边界与全量回归测试均 100% 通过。
- 未改动公开语法与 API，无需更新 `Docs/CHANGELOG.md`。
