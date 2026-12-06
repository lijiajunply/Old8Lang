# 需求规格说明（Spec）：VM `spawn` 线程资源内存泄漏修复

## 1. 背景与问题

在 `changes/2026-12-03-性能基线与热点优化` 阶段 5 的长期稳定负载内存测试（`--phase5-suite --soak`）中发现：
- 每批次创建 4 个 `spawn` 线程并 `Start()` / `Join()`（不显式调用 `Dispose()`）的 MPMC 负载下，托管存活内存随批次线性增长（约 2.2 KB/已结束线程；消除 `VirtualMachine` 的 `ThreadLocal<T>` 泄漏后，2 分钟 46k 批次仍线性增长至 ~408–425 MB）。
- 根因：`SpawnFunction` 和 `VmThreadMethods` 在 VM 模式下将 `VMThreadWrapper` 和 `ThreadPayloads` 登记在 `Old8Lang.Concurrency.ResourceManager` 的全局静态 `ConcurrentDictionary`（`Threads`、`ThreadPayloads`、`ResourceTypes`）中，但绝大多数脚本在 `Join()` 后不会显式调用 `Dispose()`，导致这些字典构成永久 GC Root，持续滞留 `VMThreadWrapper`、入口委托（捕获了整个 `VirtualMachine` 实例与参数）以及重试负载。

## 2. 目标与范围

### 2.1 目标
1. 消除 VM 模式下 `spawn` / `Then` / `WithTimeout` / `Retry` 线程在未显式调用 `Dispose()` 时的长期内存线性增长问题。
2. 保持全部既有线程语义 100% 兼容：
   - `Start()` / `Join()` / 重复 `Join()` / `IsAlive()` / `ThreadId` / `ToStr()`
   - `Retry(retryCount, delayMs?)`（包括在 `Start()` 前、后以及 `Join()` 后调用）
   - `Then(callback)`、`WithTimeout(timeoutMs)`、`Cancel()`
   - 显式 `Dispose()` 与 `using` 语句自动释放
   - 未 `Start()` 即丢弃的线程、以及 `Start()` 后未 `Join()`（fire-and-forget）的线程均安全且可回收
3. 保持 `ResourceManager` 既有公共静态 API（`CreateThread`/`StartThread`/`JoinThread`/`IsThreadAlive`/`DisposeThread`/`TryDispose`/`Shutdown` 等）与 `OpCode.Thread*` 裸 ID 路径完全向后兼容。
4. 并发扩展性与热路径性能不退化（预期因减少全局静态字典争用与分配而持平或略优）。

### 2.2 明确不做
- 不修改解释器/IL 模式的 `ThreadLangValue` 实现。
- 不改动 `ResourceManager` 中非线程类并发资源（`Mutex`、`Semaphore`、`Channel`、`AtomicInt` 等）的生命周期模型与公开 API。
- 不修改语言语法或公开 API 签名（无需变更 `Docs/CHANGELOG.md`）。

## 3. 验收标准

1. **内存回收单元测试**：大量循环创建 `spawn` 线程并 `Join()`（不显式 `Dispose()`）后，触发 Full GC，已丢弃的 `VMThreadLangValue` 及 `VMThreadWrapper` 可被 GC 回收，托管存活堆增长保持在平稳常数量级，且 `ResourceManager.Threads` / `ThreadPayloads` 不累积。
2. **语义兼容性测试**：覆盖 `Join()` 重复调用、`Join()` 后 `IsAlive()`、`Join()` 后 `Retry()`、链式 `Then()`、`WithTimeout()` 正常与超时、`Cancel()` 启动前与运行中、`using` 自动释放、显式 `Dispose()` 后访问报错、未 `Start()` 丢弃、fire-and-forget 后台线程完成不报错。
3. **长时稳定负载复测**：运行 `--phase5-suite --soak --minutes 2 --interval-sec 20`，验证托管存活堆（`Forced Live`）不再随 MPMC 批次线性增长，对比修复前基线（424.94 MB）大幅下降至平稳低位。
4. **全量回归**：
   - `dotnet build Old8Lang.sln` 0 错误
   - `Old8Lang.Tests.Architecture` 通过
   - xUnit 默认档全量通过
   - VM `.old8` 端到端测试脚本（`run_vm_tests.sh`）全部通过
