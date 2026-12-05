# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 并发与内存管理

- [x] **VM `spawn` 线程在 `ResourceManager.Threads` / `ThreadPayloads` 长期运行内存增长（2026-12-04 发现，2026-12-04 已修复）**
  - **来源**：`changes/2026-12-03-性能基线与热点优化` 阶段 5 的 30 分钟稳定负载内存测试（`--phase5-suite --soak --minutes 30`）。
  - **现象**：在每批次创建 4 个 `spawn` 线程并 `Join()`（不显式调用 `Dispose`）的 MPMC 负载下，托管存活量随批次线性增长（约 2.2 KB/已结束线程，30 分钟 697k 批次累计增长至 5.83 GB；消除 `VirtualMachine` 的 `ThreadLocal<T>` 泄漏后，2 分钟复测 46k 批次仍线性增长至 408 MB）。
  - **根因**：`Old8Lang.Concurrency/Concurrency/ResourceManager.cs` 的静态 `ConcurrentDictionary`（`Threads`、`ThreadPayloads`、`ResourceTypes`）在 `spawn()` 时注册 `VMThreadWrapper` 与负载，但 `Join()` 完成后不自动回收，且大多数脚本不显式调用线程 `Dispose`。
  - **解决记录**：见 `changes/2026-12-04-线程资源内存泄漏修复/`。将 `VMThreadWrapper` 与重试负载所有权回归至 `VMThreadLangValue`（实现 `IDisposable`，不写入 `ResourceManager` 全局静态字典，随 GC 自动回收），执行后清空委托引用并补清 `CallFrame.ClearForPool()` 的 `[ThreadStatic]` 帧池引用。2 分钟 Phase 5 Soak 复测（49,468 MPMC 批次 / 197,872 线程）托管存活量稳定在 `1.15 MB`（修复前 `424.94 MB`）。

## IL 持久化 DLL 编译

- [ ] **持久化 DLL 模式下顶层 `int` 全局字段调用 `.ToStr()` 缺少 `box int32`（2026-12-05 发现）**
  - **来源**：`changes/2026-12-04-第二轮性能优化与长期稳定性` 阶段 3 持久化 DLL 回归测试。
  - **现象**：顶层 `sum:int <- 0` 经 `PersistedIlCompiler` 映射为 `private static int32 __global_sum` 后，执行 `sum.ToStr()` 生成 `ldsfld int32 Old8Program::__global_sum` 后直接调用 `DotOperatorILHelper::InvokeDynamicObjectMethod(object, string, object[])` 未发射 `box int32`，运行期触发 `System.InvalidProgramException`。
  - **范围说明**：与本轮性能优化无关的既有持久化 DLL 代码生成问题，留待独立任务修复。

- [ ] **持久化 DLL 的可写逃逸捕获在调用间丢失状态（2026-12-05 阶段 3 复验）**
  - **复现**：`func make() -> object { state:int <- 0; return () -> { state <- state + 1; return state } }; f <- make(); result:int <- f() * 100 + f()`；内存 IL 得 `102`，持久化 DLL 得 `101`。
  - **基线确认**：`afe1b319` 加相同回归，DLL 加载矩阵 5 通过、1 失败，与本次补丁一致；记录见本 change 的 `artifacts/stage3-verification/baseline-persisted-regression.txt`。
  - **归因**：`PersistedAssemblyHelper` 将捕获字段加载到方法局部槽，赋值未写回显示类字段。与签名传播及委托调用优化无关，依硬规则 6 不在本次修复。
  - **回归入口**：`TypedClosureOptimizationTests.CapturedDelegate_PersistedDll_WritableEscapingCapture_PreservesState` 暂显式 Skip，保留期望 `102`；修复后解除 Skip。阶段 3 不得声称持久化可写捕获全部验收通过。
