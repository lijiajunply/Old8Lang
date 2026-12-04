# 方案设计（Design）：VM 线程对象所有权回归与自动回收

## 1. 备选方案对比

| 方案 | 思路 | 优点 | 缺点 | 结论 |
|---|---|---|---|---|
| 方案 A（选定） | **对象所有权回归 `VMThreadLangValue`** + `VMThreadWrapper` 完成后清空入口委托 + `ResourceManager` 仅服务裸 ID 路径并补充 `Shutdown`/惰性清理 | 零静态 GC Root、零 Finalizer 开销、无后台定时器、减少 `ConcurrentDictionary` 争用与分配、天然兼容重复 `Join()` 和 `Join()` 后 `Retry()`、完全符合 .NET GC 语义（与解释器 `ThreadLangValue` 一致） | 需保持裸 `int threadId` 构造的回退兼容路径 | **采用** |
| 方案 B | 仍存在 `ResourceManager.Threads`，给 `VMThreadLangValue` 加 Finalizer 调用 `DisposeThread` | 改动面略小 | 每个线程对象都进入 Finalizer 队列与 Gen1 晋升，高并发下带来显著 GC/Finalizer 压力；且 fire-and-forget 线程被提前 Finalize 会破坏执行中的 `SetThreadResult` | 不采用 |
| 方案 C | `Join()` 返回时自动从 `ResourceManager` 移除线程 | 简单 | 破坏重复 `Join()`、`Join()` 后 `IsAlive()`、`Join()` 后 `Retry()` 语义；无法覆盖未 `Join()` 或未 `Start()` 的线程 | 不采用 |
| 方案 D | 后台定时扫描 `ResourceManager.Threads` 按 TTL 过期清理 | 无需改 `VMThreadLangValue` | 清理前内存仍大量堆积（秒级并发数万线程），TTL 太短会误杀仍在等待 `Retry()`/`Join()` 的线程 | 仅作为裸 ID 路径的兜底，不作为主方案 |

## 2. 选定方案详细设计

### 2.1 `Old8Lang.Concurrency`

1. **`VMThreadWrapper`**：
   - 支持 `Func<object?>` 构造函数 `VMThreadWrapper(Func<object?> func, bool preferDedicatedThread = false)`，保留既有 `Action` 构造函数。
   - `_action` 与 `_func` 改为可空字段：
     - `RunCore()` 开始执行时通过 `Interlocked.Exchange(ref _action, null)` / `Interlocked.Exchange(ref _func, null)` 取出到局部变量，执行完毕退出栈帧后自然释放对 `VirtualMachine`、函数对象与参数的强引用。
     - 启动前取消（`Start()` 检测到 `_cancelRequested != 0`）或未启动即 `Dispose()` 时同样清空 `_action` 与 `_func`。
2. **`ResourceManager`**：
   - 新增 `public static int AllocateThreadId() => Interlocked.Increment(ref _threadIdCounter);`，供托管 `VMThreadLangValue` 分配唯一递增的 `ThreadId`，**不写入 `Threads`、`ThreadPayloads`、`ResourceTypes` 静态字典**。
   - 修复 `Shutdown()` 遗漏 `ThreadPayloads.Clear()` 的缺陷。
   - 在裸 ID 路径（`CreateThread`）中补充惰性空闲清理：当 `Threads.Count` 达到阈值（1024）且距上次清理超过节流窗口（60s）时，移除 `IsCompleted && IsIdle` 的条目，防止裸 ID 路径无界累积。

### 2.2 `Old8Lang.Runtime`

1. **`VMThreadLangValue`**：
   - 实现 `IDisposable` 接口，自动接入 VM `OpCode.DisposeResource`（`using` 语句）。
   - 保留 `public VMThreadLangValue(int threadId, SourcePosition position = default)` 构造函数（`_ownsWrapper = false`，所有操作回退到 `ResourceManager` 静态字典，100% 兼容外部/旧构造路径）。
   - 新增 `internal VMThreadLangValue(int threadId, VMThreadWrapper wrapper, (object? FuncObject, object?[] Arguments)? retryPayload = null, SourcePosition position = default)` 构造函数（`_ownsWrapper = true`）。
   - 实例方法（`Start`、`Join`、`IsAlive`、`Dispose` 以及 `internal` 的 `WaitCompletion`、`Cancel`、`TryGetRetryPayload`）在 `_ownsWrapper == true` 时直接操作 `_wrapper` 与 `_retryPayload`：
     - 显式 `Dispose()` 后标记 `_disposed = 1`，清空 `_wrapper` 和 `_retryPayload`，后续操作抛出 `ArgumentException($"Thread ID {_threadId} 不存在")`（与 `ResourceManager.ValidateAndGetResource` 保持一致）。
     - 未显式 `Dispose()` 时，对象离开作用域后由 GC 直接回收；若后台线程仍在运行，执行栈持有 `VMThreadWrapper` 直到 `RunCore()` 完成，完成后自动可回收。
2. **`SpawnFunction.ExecuteInVMInternal`**：
   - 改用 `ResourceManager.AllocateThreadId()` + `new VMThreadWrapper(() => vm.ExecuteFunctionObjectInWorker(funcObj, funcArgs))` + `new VMThreadLangValue(threadId, wrapper, (funcObj, funcArgs))`。
   - 消除 `int[] threadIdHolder` 分配与 4 次 `ConcurrentDictionary` 访问。
3. **`VmThreadMethods`（`Then`、`WithTimeout`、`Retry`、`Cancel`）**：
   - 全部改用 `ResourceManager.AllocateThreadId()`、`new VMThreadWrapper(Func<object?>)` 与 `VMThreadLangValue` 内部方法（`WaitCompletion`、`Cancel`、`TryGetRetryPayload`）。
   - `Retry` 使用 `ExceptionDispatchInfo.Capture(lastException).Throw()` 保留原始异常类型与堆栈，并将 `(funcObject, funcArguments)` 传递给新线程（支持链式 `Retry`）。

## 3. 受影响的程序集与边界检查

- `Old8Lang.Concurrency`：`VMThreadWrapper.cs`、`ResourceManager.cs`（无新增外部依赖）。
- `Old8Lang.Runtime`：`VMThreadLangValue.cs`、`SpawnFunction.cs`、`VmThreadMethods.cs`（已引用 `Old8Lang.Concurrency`，无新增跨层依赖）。
- 不涉及 `Old8Lang.Syntax`、Visitor 接口变更或后端间互引。
