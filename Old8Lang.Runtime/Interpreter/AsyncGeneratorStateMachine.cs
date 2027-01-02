using System.Collections.Concurrent;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Error.Enhanced;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Interpreter;

/// <summary>
/// 异步生成器状态机（新架构）
/// 使用 GeneratorExecutionContext 进行状态管理，支持状态保存和恢复
/// </summary>
public class AsyncGeneratorStateMachine
{
    private readonly AsyncFuncLangValue AsyncFunc;
    private readonly VariateManager Manager;
    private readonly CancellationToken CancellationToken;
    private readonly GeneratorAstScanner.ScanResult ScanResult;

    private int StatePoint;
    private readonly Dictionary<string, LangValueType> Locals = new();

    /// <summary>中止标志：恢复挂起点时抛出哨兵，展开生成器体内尚未执行的 finally。</summary>
    private bool _abortRequested;
    private volatile bool _completed;

    private enum WorkerRequestKind
    {
        MoveNext,
        Abort
    }

    private sealed class WorkerRequest(WorkerRequestKind kind)
    {
        public WorkerRequestKind Kind { get; } = kind;
        public TaskCompletionSource<bool> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _workerGate = new();
    private BlockingCollection<WorkerRequest>? _workerQueue;
    private Thread? _workerThread;

    /// <summary>
    /// 跨 yield 保存的非语言值流缓存（如异步序列的枚举器）。
    /// Locals 只能存 LangValueType，枚举器等原生对象在此单独保存。
    /// </summary>
    private readonly Dictionary<string, object> PersistentStreamObjects = new();
    private object? _errorHandlerSnapshot;

    /// <summary>
    /// 当前值
    /// </summary>
    public LangValueType? Current { get; private set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="asyncFunc">异步函数</param>
    /// <param name="manager">变量管理器</param>
    /// <param name="cancellationToken">取消令牌</param>
    public AsyncGeneratorStateMachine(
        AsyncFuncLangValue asyncFunc,
        VariateManager manager,
        CancellationToken cancellationToken)
    {
        AsyncFunc = asyncFunc;
        Manager = manager;
        CancellationToken = cancellationToken;

        // 扫描 AST 获取生成器信息
        var scanner = new GeneratorAstScanner();
        ScanResult = scanner.Scan(asyncFunc.BlockStatement);
    }

    /// <summary>
    /// 异步移动到下一个值。每个生成器实例按需复用一个专用后台工作线程，
    /// 同一次生成器消费中的所有步骤共享该线程，避免每个 yield 都创建/销毁 OS 线程。
    /// </summary>
    /// <returns>如果还有下一个值返回 true，否则返回 false</returns>
    public Task<bool> MoveNextAsync()
    {
        var request = new WorkerRequest(WorkerRequestKind.MoveNext);
        lock (_workerGate)
        {
            if (_completed)
            {
                request.Completion.TrySetResult(false);
                return request.Completion.Task;
            }

            EnsureWorkerLocked();
            _workerQueue!.Add(request);
        }

        return request.Completion.Task;
    }

    private void EnsureWorkerLocked()
    {
        if (_workerQueue is not null) return;
        var queue = new BlockingCollection<WorkerRequest>();
        // 新线程默认不继承 ExecutionContext；显式捕获，保证输出重定向与会话上下文在生成器体内可见。
        var executionContext = ExecutionContext.Capture();
        var thread = new Thread(() =>
        {
            if (executionContext is null)
            {
                WorkerLoop(queue);
                return;
            }

            ExecutionContext.Run(executionContext, _ => WorkerLoop(queue), null);
        })
        {
            IsBackground = true,
            Name = "Old8Lang.AsyncGenerator"
        };
        _workerQueue = queue;
        _workerThread = thread;
        thread.Start();
    }

    private void WorkerLoop(BlockingCollection<WorkerRequest> queue)
    {
        try
        {
            foreach (var request in queue.GetConsumingEnumerable())
            {
                ExecuteWorkerRequest(request);
                if (_completed)
                {
                    lock (_workerGate)
                    {
                        if (ReferenceEquals(_workerQueue, queue))
                        {
                            _workerQueue = null;
                            _workerThread = null;
                        }
                    }

                    while (queue.TryTake(out var pending))
                        pending.Completion.TrySetResult(false);
                    break;
                }
            }
        }
        finally
        {
            lock (_workerGate)
            {
                if (ReferenceEquals(_workerQueue, queue))
                {
                    _workerQueue = null;
                    _workerThread = null;
                }
            }

            while (queue.TryTake(out var pending))
                pending.Completion.TrySetResult(false);
            queue.Dispose();
        }
    }

    private void ExecuteWorkerRequest(WorkerRequest request)
    {
        try
        {
            switch (request.Kind)
            {
                case WorkerRequestKind.MoveNext:
                    request.Completion.TrySetResult(MoveNext());
                    break;
                case WorkerRequestKind.Abort:
                    AbortCore();
                    request.Completion.TrySetResult(true);
                    break;
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            request.Completion.TrySetException(ex);
        }
    }

    internal bool MoveNext()
    {
        CancellationToken.ThrowIfCancellationRequested();
        using var activation = Execution.ActivationGuard.Enter(AsyncFunc.Position, limit: 48);
        var result = ExecuteStep();

        if (result.HasValue)
        {
            Current = result.YieldValue;
            StatePoint = result.NextState;
            return true;
        }

        _completed = true;
        return false;
    }

    /// <summary>
    /// 中止挂起的生成器：在挂起点展开语言 finally（用户 catch 不参与，与同步生成器一致）。
    /// 清理异常直接抛给调用方。
    /// </summary>
    public void Abort()
    {
        WorkerRequest? request = null;
        var runInline = false;
        lock (_workerGate)
        {
            if (_workerQueue is null || ReferenceEquals(_workerThread, Thread.CurrentThread))
            {
                runInline = true;
            }
            else
            {
                request = new WorkerRequest(WorkerRequestKind.Abort);
                _workerQueue.Add(request);
            }
        }

        if (runInline)
        {
            AbortCore();
        }
        else
        {
            request!.Completion.Task.GetAwaiter().GetResult();
        }
    }

    private void AbortCore()
    {
        if (_completed || StatePoint <= 0)
        {
            _completed = true;
            return;
        }

        _abortRequested = true;
        try
        {
            ExecuteStep();
        }
        catch (GeneratorAbortException)
        {
            // 哨兵只用于展开 finally，展开完成即视为中止成功
        }
        finally
        {
            _abortRequested = false;
            _completed = true;
        }
    }

    /// <summary>
    /// 执行一步生成器逻辑
    /// </summary>
    private StateExecutor.ExecutionResult ExecuteStep()
    {
        using var taskScope = LangErrorRuntime.BeginTaskScope();
        // 注意：不要在这里调用 AddChildren()，因为异步生成器需要跨 yield 保持所有变量状态
        // 变量应该保存在外部作用域或通过 _locals 字典管理

        // 恢复局部变量
        RestoreLocals();

        // 创建生成器上下文
        var context = new GeneratorExecutionContext { AbortRequested = _abortRequested };
        Manager.GeneratorContext = context;

        // 如果不是首次执行，设置恢复信息
        if (StatePoint > 0)
        {
            context.ErrorHandlerSnapshot = _errorHandlerSnapshot;
            LangErrorRuntime.RestoreHandlerSnapshot(_errorHandlerSnapshot);
            // 从 locals 中恢复上一次 yield 的路径
            if (Locals.TryGetValue("__last_yield_path__", out var pathValue) && pathValue is StringLangValue strValue)
            {
                context.ExecutionPath = strValue.Value;
            }

            // 从 locals 中恢复循环状态到 LoopStates
            RestoreLoopStates(context);

            // 恢复非语言值流缓存（枚举器等），使异步序列迭代跨 yield 继续
            foreach (var pair in PersistentStreamObjects)
            {
                context.AsyncStreamCache[pair.Key] = pair.Value;
            }
        }

        try
        {
            // 执行函数体直到下一个 yield
            AsyncFunc.BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(Manager));

            // 检查是否 yield
            if (context.HasYielded)
            {
                // 保存当前 yield 的路径
                if (!string.IsNullOrEmpty(context.ExecutionPath))
                {
                    Locals["__last_yield_path__"] = new StringLangValue(context.ExecutionPath);
                }

                // 保存局部变量
                SaveLocals();

                // 保存循环状态
                SaveLoopStates(context);

                _errorHandlerSnapshot = context.ErrorHandlerSnapshot;

                // 返回 yield 的值
                return StateExecutor.ExecutionResult.Yield(context.CurrentValue!, StatePoint + 1);
            }
            else
            {
                // 函数执行完毕：正常完成时循环自身的 finally 已释放内部枚举器，
                // 这里再调用一次（DisposeAsync 幂等）以兜底仍未释放的缓存对象。
                _completed = true;
                _ = ClosePersistentStreams();
                return StateExecutor.ExecutionResult.Complete();
            }
        }
        catch
        {
            // 生成器体抛出的异常已沿正常栈展开执行过语言 finally；
            // 标记完成，避免外层 for-in 清理时 Abort 重放函数体导致 finally 二次执行。
            _completed = true;
            throw;
        }
        finally
        {
            Manager.GeneratorContext = null;
            if (_completed) Manager.ExecuteDefers();
        }
    }

    /// <summary>
    /// 恢复局部变量到环境
    /// </summary>
    private void RestoreLocals()
    {
        foreach (var kvp in Locals)
        {
            // 跳过循环状态变量（以 __loop__ 开头）
            if (kvp.Key.StartsWith("__loop__"))
                continue;

            // 跳过异步流缓存变量（以 __stream__ 开头）
            if (kvp.Key.StartsWith("__stream__"))
                continue;

            // 跳过执行路径变量
            if (kvp.Key == "__last_yield_path__")
                continue;

            var id = new LangId(kvp.Key);
            Manager.Set(id, kvp.Value);
        }
    }

    /// <summary>
    /// 保存环境中的局部变量
    /// </summary>
    private void SaveLocals()
    {
        // 清除旧的局部变量（但保留循环状态、异步流缓存和执行路径）
        var loopStates = Locals.Where(kvp => kvp.Key.StartsWith("__loop__")).ToList();
        var streamCache = Locals.Where(kvp => kvp.Key.StartsWith("__stream__")).ToList();
        var yieldPath = Locals.ContainsKey("__last_yield_path__") ? Locals["__last_yield_path__"] : null;

        Locals.Clear();

        foreach (var loopState in loopStates)
        {
            Locals[loopState.Key] = loopState.Value;
        }

        foreach (var stream in streamCache)
        {
            Locals[stream.Key] = stream.Value;
        }

        if (yieldPath is not null)
        {
            Locals["__last_yield_path__"] = yieldPath;
        }

                // 保存所有扫描到的局部变量
        foreach (var varName in ScanResult.LocalVariables)
        {
            var value = Manager.GetAny(new LangId(varName));
            if (value is not null)
            {
                Locals[varName] = value;
            }
        }

    }

    /// <summary>
    /// 从 locals 恢复循环状态到 context.LoopStates 和 AsyncStreamCache
    /// </summary>
    private void RestoreLoopStates(GeneratorExecutionContext context)
    {
        foreach (var kvp in Locals)
        {
            if (kvp.Key.StartsWith("__loop__") && kvp.Value is IntLangValue intValue)
            {
                // 提取循环路径：__loop__/block[0]/for-in -> /block[0]/for-in
                var loopPath = kvp.Key.Substring("__loop__".Length);
                context.LoopStates[loopPath] = intValue.Value;
            }
            else if (kvp.Key.StartsWith("__stream__"))
            {
                // 恢复异步流缓存：__stream__/block[0]/async-for-in -> /block[0]/async-for-in
                var streamPath = kvp.Key.Substring("__stream__".Length);
                context.AsyncStreamCache[streamPath] = kvp.Value;
            }
        }
    }

    /// <summary>
    /// 保存循环状态从 context.LoopStates 和 AsyncStreamCache 到 locals
    /// </summary>
    private void SaveLoopStates(GeneratorExecutionContext context)
    {
        // 从 LoopStates 字典保存所有循环状态
        foreach (var kvp in context.LoopStates)
        {
            var key = "__loop__" + kvp.Key;
            Locals[key] = new IntLangValue(kvp.Value);
        }

        // 从 AsyncStreamCache 保存所有异步流实例
        PersistentStreamObjects.Clear();
        foreach (var kvp in context.AsyncStreamCache)
        {
            var key = "__stream__" + kvp.Key;
            if (kvp.Value is LangValueType langValue)
            {
                Locals[key] = langValue;
            }
            else
            {
                // 枚举器等原生对象无法存入 Locals，交由本侧字典跨步保存
                PersistentStreamObjects[kvp.Key] = kvp.Value;
            }
        }
    }

    /// <summary>
    /// 关闭跨 yield 缓存的流对象（内部枚举器等），返回首个清理异常。
    /// 外层消费者提前 break/return/异常退出或调用 Reset/Dispose 时必须调用：
    /// 枚举器的 DisposeAsync 会取消底层来源并等待在途回调完成。
    /// </summary>
    internal Exception? ClosePersistentStreams()
    {
        Exception? firstError = null;
        foreach (var value in PersistentStreamObjects.Values)
        {
            try
            {
                switch (value)
                {
                    case IAsyncEnumerator<object?> asyncEnumerator:
                        asyncEnumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        break;
                    case IAsyncDisposable asyncDisposable:
                        asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        break;
                    case IDisposable disposable:
                        disposable.Dispose();
                        break;
                }
            }
            catch (Exception ex) when (ex is Error.Old8Exception or ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                firstError ??= ex;
            }
        }

        PersistentStreamObjects.Clear();

        // 生成器体内被 async-for 缓存的内层异步流/生成器也可能各自持有内部枚举器，
        // 一并关闭，保证提前退出时整条流水线的来源都被回收。
        foreach (var pair in Locals)
        {
            if (!pair.Key.StartsWith("__stream__"))
            {
                continue;
            }

            try
            {
                switch (pair.Value)
                {
                    case AsyncGeneratorLangValue nestedGenerator:
                        nestedGenerator.Close();
                        break;
                    case AsyncStreamLangValue nestedStream:
                        nestedStream.Close();
                        break;
                }
            }
            catch (Exception ex) when (ex is Error.Old8Exception or ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                firstError ??= ex;
            }
        }

        return firstError;
    }

    /// <summary>
    /// 重置状态机
    /// </summary>
    public void Reset()
    {
        StopCompletedWorker();
        var cleanupError = ClosePersistentStreams();
        StatePoint = 0;
        Locals.Clear();
        Current = null;
        _abortRequested = false;
        _completed = false;

        if (cleanupError is not null)
        {
            throw cleanupError;
        }
    }

    private void StopCompletedWorker()
    {
        if (!_completed) return;
        Thread? worker;
        lock (_workerGate)
        {
            worker = _workerThread;
        }

        if (worker is not null && !ReferenceEquals(worker, Thread.CurrentThread))
            worker.Join();

        lock (_workerGate)
        {
            if (worker is not null && !worker.IsAlive && ReferenceEquals(_workerThread, worker))
            {
                _workerQueue = null;
                _workerThread = null;
            }
        }
    }
}
