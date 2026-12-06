# 实施计划（Plan）

## 阶段划分

1. **阶段 1：并发层改造（`Old8Lang.Concurrency`）**
   - 改造 `VMThreadWrapper` 支持 `Func<object?>` 并在执行/取消/释放后清空入口委托引用。
   - 在 `ResourceManager` 新增 `AllocateThreadId()`、修复 `Shutdown()` 清理 `ThreadPayloads`、为裸 ID 路径补充惰性空闲清理。
2. **阶段 2：运行时线程对象改造（`Old8Lang.Runtime`）**
   - 改造 `VMThreadLangValue` 实现 `IDisposable` 并直接持有 `VMThreadWrapper` 与可选 `_retryPayload`（保留裸 ID 回退兼容）。
   - 改造 `SpawnFunction.ExecuteInVMInternal` 与 `VmThreadMethods` 使用托管构造路径。
3. **阶段 3：测试与验证**
   - 新增 xUnit 单元测试（生命周期、组合方法、`using`/`Dispose`、GC 回收与无泄漏验证）。
   - 全量构建、Architecture 测试、xUnit 默认档、VM `.old8` 脚本测试。
   - Release 构建下运行 `--phase5-suite --soak --minutes 2 --interval-sec 20` 复测，对比修复前基线（424.94 MB）。
4. **阶段 4：收尾**
   - 编写 `changes/2026-12-04-线程资源内存泄漏修复/test.md`。
   - 更新 `changes/Todo.md` 标记完成。

## 回滚点

- 改动仅涉及 5 个源文件，均保持向后兼容，可随时按 git commit 完整回滚。
