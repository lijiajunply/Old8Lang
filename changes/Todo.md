# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 并发与内存管理

- [x] **VM `spawn` 线程在 `ResourceManager.Threads` / `ThreadPayloads` 长期运行内存增长（2026-12-04 发现，2026-12-04 已修复）**
  - **来源**：`changes/2026-12-03-性能基线与热点优化` 阶段 5 的 30 分钟稳定负载内存测试（`--phase5-suite --soak --minutes 30`）。
  - **现象**：在每批次创建 4 个 `spawn` 线程并 `Join()`（不显式调用 `Dispose`）的 MPMC 负载下，托管存活量随批次线性增长（约 2.2 KB/已结束线程，30 分钟 697k 批次累计增长至 5.83 GB；消除 `VirtualMachine` 的 `ThreadLocal<T>` 泄漏后，2 分钟复测 46k 批次仍线性增长至 408 MB）。
  - **根因**：`Old8Lang.Concurrency/Concurrency/ResourceManager.cs` 的静态 `ConcurrentDictionary`（`Threads`、`ThreadPayloads`、`ResourceTypes`）在 `spawn()` 时注册 `VMThreadWrapper` 与负载，但 `Join()` 完成后不自动回收，且大多数脚本不显式调用线程 `Dispose`。
  - **解决记录**：见 `changes/2026-12-04-线程资源内存泄漏修复/`。将 `VMThreadWrapper` 与重试负载所有权回归至 `VMThreadLangValue`（实现 `IDisposable`，不写入 `ResourceManager` 全局静态字典，随 GC 自动回收），执行后清空委托引用并补清 `CallFrame.ClearForPool()` 的 `[ThreadStatic]` 帧池引用。2 分钟 Phase 5 Soak 复测（49,468 MPMC 批次 / 197,872 线程）托管存活量稳定在 `1.15 MB`（修复前 `424.94 MB`）。
