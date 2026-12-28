# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 回调契约

`IBoundNativeCallback` 现在遇到异步函数时返回 `RejectedAsyncNativeCallback`，调用就抛错。改为真正可以调用，由各模块决定是否接受：

```csharp
public interface IBoundNativeCallback
{
    int DeclaredParameterCount { get; }
    int RequiredParameterCount { get; }
    bool IsAsync { get; }
    bool IsGenericOrGenerator { get; }
    object? Invoke();
    object? InvokeRaw(params object?[] arguments);
    Task<object?> InvokeAsync(params object?[] arguments);
}
```

- `InvokeAsync` 对同步函数也可用：先执行，返回值若是任务则等待，否则直接作为结果。这与第 1 批 `CallbackCompletion` 的规则一致。
- `Invoke` 遇到异步函数仍抛错，避免任务再次被忽略。
- 只接受同步函数的入口继续检查 `IsAsync`，例如 `Gui.Run` 的 `Body`。

| 后端 | 异步调用方式 |
|---|---|
| 解释 | `AsyncFuncLangValue.RunAsync` |
| IL | 调用编译后的函数，取得任务 |
| VM | 沿用现有做法，在派生的工作虚拟机中执行 |

VM 的异步函数在工作线程执行，那里没有显式压入的原生调用上下文。`NativeCallContext.Current` 改为在缺省时向当前线程的虚拟机取得，执行热路径不受影响。

异常必须还原为原始语言错误，不能变成 `AggregateException`。

## 2. Web

### 执行

请求仍进入现有队列，由调用 `Run` 的线程逐个取出。该线程对每个请求依次执行 `Before`、处理器、`After`，每一步都等待任务结束，再取下一个请求。

同步函数返回任务时（`(request) -> load()`）也会等待。现在这种写法返回 500。

| 方案 | 结论 |
|---|---|
| 逐个处理，等待任务 | **采用**。现有脚本无需考虑并发 |
| 等待期间处理其他请求 | 不选。处理器在 `await` 前后看到的全局变量可能已改变 |
| 完全并行 | 不选。同上，且问题更隐蔽 |

代价：异步不会提高吞吐量。一个慢请求会让后面的请求排队，队列满后返回 503。文档必须写明，避免使用者误解。

处理器启动但不等待的任务不受此保证约束，仍会与后续请求并行。

### 停止

- 同步处理器不能中断，与现在相同。
- 异步处理器执行时收到停止信号，最多再等 5 秒。超时后向客户端返回 503，结束 `Run`。
- 超时的任务无法终止，会继续在后台执行，写一条警告。
- 在处理器内部调用 `Stop()` 时，当前请求正常返回后再停止。

## 3. GUI 异步

### 线程规则

| 操作 | 现在 | 改后 |
|---|---|---|
| 后台线程写状态 | 报错并关闭窗口 | 值立即写入，刷新转到界面线程 |
| 后台线程读状态 | 可以 | 可以 |
| 后台线程触发按钮事件 | 报错 | 报错，不变 |
| 渲染期间创建或写状态 | 报错 | 报错，不变 |

值立即写入，因此后台代码 `Set` 之后马上 `Get` 能得到新值。只有刷新是延后的，多次写入合并为一次刷新。

实现：`IGuiDesktop` 增加 `Post(Action)`，由 Avalonia 的界面线程队列执行。`GuiSession` 已有调度参数，但目前没有传入，刷新直接在当前线程执行。改为界面线程上保持立即刷新，其他线程走 `Post`。窗口关闭后到达的刷新直接忽略。

### 异步按钮

```old8
Gui.Button("加载", async () -> {
    status.Set("加载中")
    data <- await Load()
    status.Set("完成")
})
```

- 点击后立即返回，界面线程不等待。
- 同一按钮上一次执行结束前，再次点击无效。按钮外观不自动变化，需要时由脚本用状态控制。
- 不同按钮可以同时执行，因此它们共用的普通变量需要脚本自行保护。`Gui.State` 的单次读写是安全的，“读出、加一、写回”不是。
- 出错时转到界面线程关闭窗口，并在 `Gui.Run` 处抛出原始错误。
- 窗口关闭后，仍在执行的任务不会被取消，`Gui.Run` 也不等待它。之后的错误只写警告。

### 后台任务

不新增 API。R4 完成后，在按钮中使用现有的 `Task.Run` 即可更新界面。

### 需要先验证的风险

后台回调执行时，界面线程可能同时在执行 `Body`。两者共用同一个解释器或虚拟机宿主。语言现有的异步函数已经会与主线程并行，但没有在“反复重新渲染”的条件下验证过。P0 先做压力测试，再决定是否继续。

## 4. 多窗口

```old8
func Settings() { return Gui.Text("设置") }

func Main() {
    return Gui.Button("打开设置", () -> { Gui.OpenWindow("设置", Settings) })
}

Gui.Run("主窗口", Main)
```

- `Gui.OpenWindow(title, body)` 返回窗口对象，提供 `Close()` 和只读的 `IsOpen`。重复关闭无效果。
- 只能在 `Gui.Run` 运行期间调用，否则报错。
- `body` 的要求与 `Gui.Run` 相同，必须是同步函数。
- 从后台线程调用时，立即返回窗口对象，实际打开转到界面线程。
- 渲染期间不能调用，否则每次刷新都会打开一个新窗口。
- 主窗口关闭后全部关闭。任一窗口出错也全部关闭，错误在 `Gui.Run` 处抛出。
- `Gui.Run` 仍然每个进程只能调用一次。

### 实现

每个窗口一个 `GuiSession`。`GuiState` 已经用集合保存订阅的会话，因此共享状态无需改动。

需要改的是退出逻辑：`AvaloniaRenderHost.Close` 现在会关闭整个应用。改为只关闭自己的窗口，由新的窗口管理器在主窗口关闭或出错时退出应用。

```csharp
public interface IGuiDesktop
{
    void Run(string title, GuiSession session);
    void OpenWindow(string title, GuiSession session);
    void Post(Action action);
}
```

测试替身 `HeadlessGuiDesktop` 等实现要同步增加这两个方法，并提供可控的队列，使测试能决定何时执行。

## 5. 受影响的程序集

| 程序集 | 改动 |
|---|---|
| `Old8Lang.Runtime` | 回调契约、解释器与 IL 实现 |
| `Old8Lang.VirtualMachine` | `VmNativeCallContext` |
| `Old8Lang.Modules.Official` | Web 与 GUI 绑定 |
| `libs/Old8Lang.NetLib` | 停止时限 |
| `libs/Old8Lang.GuiLib`、`GuiLib.Avalonia` | 会话、调度、窗口管理 |
