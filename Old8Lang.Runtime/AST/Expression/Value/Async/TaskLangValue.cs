using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Task 状态枚举，表示异步操作的完整生命周期
/// </summary>
public enum TaskStatus
{
    /// <summary>任务已创建但尚未开始</summary>
    Pending,

    /// <summary>任务正在执行</summary>
    Running,

    /// <summary>任务已成功完成</summary>
    Completed,

    /// <summary>任务执行过程中发生异常</summary>
    Failed,

    /// <summary>任务被取消</summary>
    Canceled
}

/// <summary>
/// Task 值类型，表示异步操作
/// 包装 .NET Task&lt;LangValueType&gt;，支持异步执行和 await 等待
/// </summary>
public partial class TaskLangValue : LangValueType
{
    public readonly Task<LangValueType> Task;
    internal readonly CancellationToken _cancellationToken;
    internal LangValueType? _result;
    internal Exception? _exception;

    /// <summary>
    /// 由 Task.WhenAll 组合产生。组合任务因“只有取消、没有失败”而被取消时，
    /// await 要呈现语言的 OperationCancelledError，而不是宿主取消文本。
    /// </summary>
    internal bool IsWhenAllComposition { get; init; }

    /// <summary>Roslyn 转译桥模拟 Legacy IL 的原生 Task 视图：.Status 返回底层 .NET TaskStatus 数值。</summary>
    public bool UseUnderlyingStatus { get; set; }
    internal bool IsHostTask { get; init; } // 宿主方法返回的任务不登记到 async scope。

    /// <summary>Roslyn 转译桥的 Task.WhenAll 结果按 Legacy IL 契约呈现为数组。</summary>
    public bool WhenAllResultAsArray { get; set; }

    private bool IsWhenAllCancellation =>
        Task.IsCanceled && (IsWhenAllComposition || TaskWhenAllCollector.IsWhenAllComposition(Task));

    /// <summary>
    /// 外部变量管理器，用于访问外部作用域和Interpreter
    /// 类似于AnyLangValue的ExternalManager
    /// </summary>
    public VariateManager? ExternalManager { get; set; }

    /// <summary>
    /// 获取任务结果（与 `.Result` 属性同一语义：等待任务完成后取结果）
    /// </summary>
    /// <remarks>
    /// 任务可能在从未被 await 的情况下于后台完成，此时缓存的 <see cref="_result"/> 仍为 null，
    /// 因此这里在任务已成功完成时直接读取底层 Task 的结果，避免已完成的返回值被当成 null。
    /// 任务尚未完成时阻塞等待（<see cref="Await"/>）：解释器的 `.Result` 就是这种语义
    /// （见 <see cref="Dot"/>）。VM 通过反射读这个属性，若在此处返回 null，同一段代码
    /// 重跑时 `.Result` 就会在回调值与 null 之间跳动。
    /// </remarks>
    public LangValueType? Result
    {
        get
        {
            if (_result is not null)
                return _result;

            if (Task.IsCompletedSuccessfully)
                _result = Task.Result;

            // 尚未完成：阻塞等待，与解释器 `.Result`（Await）保持一致；失败/取消同样在这里抛出。
            return _result ?? Await();
        }
    }

    /// <summary>
    /// 获取任务异常（如果已失败）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Result"/> 同理：任务可能后台失败而从未被 await，
    /// 此时需要从底层 Task 中取出异常，否则异常会被静默吞掉。
    /// </remarks>
    public Exception? Exception
    {
        get
        {
            if (_exception is not null)
                return _exception;

            if (Task.IsFaulted)
                _exception = Task.Exception?.InnerException ?? Task.Exception;

            return _exception;
        }
    }

    /// <summary>
    /// 获取取消令牌
    /// </summary>
    public CancellationToken CancellationToken => _cancellationToken;

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="task">.NET Task对象</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="position">源代码位置</param>
    public TaskLangValue(Task<LangValueType> task, CancellationToken cancellationToken = default,
        SourcePosition position = default)
        : base(position)
    {
        Task = task;
        _cancellationToken = cancellationToken;
    }

    /// <summary>
    /// 等待 Task 完成并返回结果（阻塞）
    /// </summary>
    /// <returns>任务的执行结果</returns>
    /// <exception cref="Exception">任务执行过程中发生的异常</exception>
    public LangValueType Await()
    {
        try
        {
            // 同步等待任务完成并获取结果
            var result = Task.Result;

            _result = result;
            _exception = null;

            return result;
        }
        catch (AggregateException aggEx)
        {
            // 展开 AggregateException，抛出内部异常
            var innerException = aggEx.InnerException ?? aggEx;
            _exception = innerException;
            _result = null;

            // 纯取消的组合结果保留取消状态，语言层只看 OperationCancelledError。
            if (IsWhenAllCancellation)
            {
                throw CreateWhenAllCancelledError();
            }

            // 语言异常保留原始类型与记录；原始值载体只在语言执行内透传，
            // 宿主直接 Await 仍按既有契约包成语言错误。
            if (innerException is Old8Exception old8Ex)
            {
                throw old8Ex;
            }
            if (innerException is LangThrownException thrown
                && LangErrorRuntimeState.HostScopeDepth.Value > 0)
            {
                throw thrown;
            }

            throw new CustomError(this, innerException.Message) { AwaitedFailure = innerException };
        }
        catch (Exception ex)
        {
            _exception = ex;
            _result = null;

            if (IsWhenAllCancellation)
            {
                throw CreateWhenAllCancelledError();
            }

            // 语言异常保留原始类型与记录；原始值载体只在语言执行内透传，
            // 宿主直接 Await 仍按既有契约包成语言错误。
            if (ex is Old8Exception old8Ex)
            {
                throw old8Ex;
            }
            if (ex is LangThrownException thrown
                && LangErrorRuntimeState.HostScopeDepth.Value > 0)
            {
                throw thrown;
            }
            else
            {
                throw new CustomError(this, ex.Message) { AwaitedFailure = ex };
            }
        }
    }

    /// <summary>
    /// 异步等待 Task 完成并返回结果（非阻塞）
    /// </summary>
    public async Task<LangValueType> AwaitAsync()
    {
        // 链接任务自身的取消令牌：外部取消触发时即使底层 Task 不主动完成，等待也能及时取消。
        return await AwaitAsync(CancellationToken.None);
    }

    /// <summary>
    /// 异步等待 Task 完成并返回结果（非阻塞，带超时）
    /// </summary>
    /// <param name="timeoutMs">超时时间（毫秒），-1 表示无超时</param>
    /// <returns>任务结果</returns>
    /// <exception cref="TimeoutException">任务超时</exception>
    /// <exception cref="OperationCanceledException">任务被取消</exception>
    public async Task<LangValueType> AwaitAsync(int timeoutMs)
    {
        try
        {
            // 检查取消请求
            _cancellationToken.ThrowIfCancellationRequested();

            LangValueType result;
            if (timeoutMs <= 0)
            {
                // 无超时，异步等待任务完成
                result = await Task;
            }
            else
            {
                // 带超时，使用 Task.WhenAny 实现超时机制
                var timeoutTask = System.Threading.Tasks.Task.Delay(timeoutMs, _cancellationToken);
                var completedTask = await System.Threading.Tasks.Task.WhenAny(Task, timeoutTask);

                // 检查取消请求
                _cancellationToken.ThrowIfCancellationRequested();

                if (completedTask == timeoutTask)
                {
                    // 超时
                    throw new TimeoutException($"Task 等待超时（{timeoutMs}ms）");
                }

                // 任务已完成，获取结果
                result = await Task;
            }

            _result = result;
            _exception = null;

            return result;
        }
        catch (OperationCanceledException ex)
        {
            _exception = ex;
            _result = null;

            if (IsWhenAllCancellation)
                throw CreateWhenAllCancelledError();

            throw;
        }
        catch (Exception ex)
        {
            _exception = ex;
            _result = null;

            throw;
        }
    }

    /// <summary>
    /// 尝试异步等待 Task 完成并返回结果（非阻塞，带超时）
    /// </summary>
    /// <param name="timeoutMs">超时时间（毫秒）</param>
    /// <returns>任务结果，如果超时则返回 null</returns>
    public async Task<LangValueType?> TryAwaitAsync(int timeoutMs)
    {
        try
        {
            return await AwaitAsync(timeoutMs);
        }
        catch (TimeoutException)
        {
            // 超时情况下不更新任务状态，返回 null
            return null;
        }
    }

    /// <summary>
    /// 异步等待 Task 完成并返回结果（支持外部取消令牌）
    /// </summary>
    /// <param name="externalCancellationToken">外部取消令牌</param>
    /// <returns>任务结果</returns>
    public async Task<LangValueType> AwaitAsync(CancellationToken externalCancellationToken)
    {
        CancellationTokenSource? linkedCts = null;
        try
        {
            CancellationToken waitToken;
            if (_cancellationToken.CanBeCanceled && externalCancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken,
                    externalCancellationToken);
                waitToken = linkedCts.Token;
            }
            else if (_cancellationToken.CanBeCanceled)
            {
                waitToken = _cancellationToken;
            }
            else
            {
                waitToken = externalCancellationToken;
            }

            var result = waitToken.CanBeCanceled
                ? await Task.WaitAsync(waitToken)
                : await Task;

            _result = result;
            _exception = null;
            return result;
        }
        catch (OperationCanceledException ex)
        {
            _exception = ex;
            _result = null;
            if (IsWhenAllCancellation)
                throw CreateWhenAllCancelledError();
            Old8Lang.Runtime.HostTaskBridge.ThrowIfOwnCancellation(this, ex, externalCancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _exception = ex;
            _result = null;
            throw;
        }
        finally
        {
            linkedCts?.Dispose();
        }
    }

    /// <summary>
    /// 非阻塞检查任务是否完成
    /// </summary>
    public bool IsCompleted
    {
        get => Task.IsCompleted;
    }

    /// <summary>
    /// 获取任务的状态
    /// </summary>
    public TaskStatus Status
    {
        get
        {
            if (_cancellationToken.IsCancellationRequested || Task.IsCanceled)
            {
                return TaskStatus.Canceled;
            }

            if (Task.IsFaulted)
            {
                return TaskStatus.Failed;
            }

            if (Task.IsCompletedSuccessfully)
            {
                return TaskStatus.Completed;
            }

            return Task.Status is System.Threading.Tasks.TaskStatus.Created or
                   System.Threading.Tasks.TaskStatus.WaitingForActivation or
                   System.Threading.Tasks.TaskStatus.WaitingToRun
                ? TaskStatus.Pending
                : TaskStatus.Running;
        }
    }

    /// <summary>
    /// 获取底层 Task 对象
    /// </summary>
    public override object GetValue() => Task;

    /// <summary>
    /// 类型字符串表示
    /// </summary>
    public override string TypeToString() => "Task";

    /// <summary>
    /// 值的字符串表示
    /// </summary>
    public override string ToString()
    {
        return Status switch
        {
            TaskStatus.Pending => "Task(Status: Pending)",
            TaskStatus.Running => "Task(Status: Running)",
            TaskStatus.Completed => $"Task(Completed: {Result?.ToString() ?? "void"})",
            TaskStatus.Failed => $"Task(Failed: {Exception?.ToString() ?? "Unknown error"})",
            TaskStatus.Canceled => "Task(Canceled)",
            _ => "Task(Status: Unknown)"
        };
    }

    /// <summary>
    /// Dot 方法：支持属性访问和方法调用
    /// </summary>
    /// <remarks>
    /// Then 方法通过扩展方法实现（在 FuncStatic.cs 中），通过 ExternalManager 访问 Interpreter
    /// Retry 方法在 Operation.cs 中特殊处理，因为需要重新执行原始函数调用
    /// </remarks>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 处理属性访问（ClassMemberId 继承自 LangId）
        if (dotExpression is LangId id)
        {
            var propertyName = id.IdName;

            return propertyName switch
            {
                "IsCompleted" => new BoolLangValue(IsCompleted, Position),
                "Status" => new StringLangValue(Status.ToString(), Position),
                "Result" => Await(), // 访问 Result 属性时会阻塞等待任务完成
                _ => throw new AttributeError(dotExpression.Position, propertyName, "Task")
            };
        }

        // 处理方法调用（Instance）
        if (dotExpression is Instance instance)
        {
            // 调用扩展方法（在 Instance.FromClassToResult 中处理）
            return instance.FromClassToResult(this, manager);
        }

        // 其他情况使用基类实现
        return base.Dot(dotExpression, manager);
    }

    /// <summary>
    /// 同步等待任务完成
    /// </summary>
    /// <returns>任务执行结果</returns>
    public LangValueType Wait()
    {
        return Await();
    }

    #region 任务组合方法

    /// <summary>
    /// 并行执行多个任务，等待所有任务完成
    /// </summary>
    public static TaskLangValue WhenAll(IEnumerable<TaskLangValue> tasks, SourcePosition position = default)
    {
        // 输入只枚举一次，重复任务按多个槽位计算。
        var slots = tasks.Select(t => t.Task).ToList();
        var whenAllTask = TaskWhenAllCollector.Collect(slots,
            values => (LangValueType)new ListLangValue(
                values.Select(value => value as LangValueType ?? VoidLangValue.Instance).ToList(),
                position: position),
            position);
        return new TaskLangValue(whenAllTask, CancellationToken.None, position)
        {
            IsWhenAllComposition = true,
            UseUnderlyingStatus = true,
            WhenAllResultAsArray = true
        };
    }

    /// <summary>
    /// 纯取消的 WhenAll 组合任务在语言层呈现为 OperationCancelledError。
    /// </summary>
    public static OperationCancelledError CreateWhenAllCancelledError() =>
        new(new SourcePosition(), "Task.WhenAll");

    /// <summary>
    /// 组合任务被取消时向回调链传播语言取消错误；普通任务的取消保持宿主取消状态。
    /// </summary>
    internal static void ThrowIfWhenAllCanceled(Task task)
    {
        if (task.IsCanceled && TaskWhenAllCollector.IsWhenAllComposition(task))
            throw CreateWhenAllCancelledError();
    }

    /// <summary>
    /// 回调链传播取消状态：无令牌取消改用已取消令牌，避免 <see cref="Task.FromCanceled{TResult}"/> 拒绝默认令牌。
    /// </summary>
    internal static Task<T> CanceledTask<T>(Task source) =>
        System.Threading.Tasks.Task.FromCanceled<T>(new CancellationToken(true));

    /// <summary>
    /// IL 同步等待 WhenAll 组合结果：保留取消状态，但把取消映射成语言错误。
    /// 仅组合任务做映射，普通 <see cref="Task{TResult}"/> 的取消按既有行为抛出。
    /// </summary>
    public static object[] AwaitWhenAllResult(Task<object[]> task)
    {
        try
        {
            return task.GetAwaiter().GetResult();
        }
        catch (TaskCanceledException ex)
        {
            throw MapWhenAllCancellation(task, ex);
        }
    }

    /// <summary>
    /// IL 异步等待取消映射：只有 WhenAll 组合任务把取消呈现为 OperationCancelledError，
    /// 其余任务保留原始取消异常。
    /// </summary>
    public static Exception MapWhenAllCancellation(Task task, TaskCanceledException exception) =>
        TaskWhenAllCollector.IsWhenAllComposition(task)
            ? CreateWhenAllCancelledError()
            : exception;

    /// <summary>
    /// 等待第一个完成的任务
    /// </summary>
    public static TaskLangValue WhenAny(IEnumerable<TaskLangValue> tasks, SourcePosition position = default)
    {
        var dotnetTasks = tasks.Select(t => t.Task).ToList();
        var whenAnyTask = ComposeWhenAny(dotnetTasks, position);
        return new TaskLangValue(whenAnyTask, CancellationToken.None, position);
    }

    /// <summary>
    /// IL 模式读取原生 Task 的 Result 时复用语言层 Await 语义（失败/取消映射为语言错误）。
    /// </summary>
    public static object? GetTaskResultForIl(Task task)
    {
        var result = ((TaskLangValue)InstanceMethods.Core.IlValueBridge.Wrap(task)).Await();
        return result is VoidLangValue
            ? VoidLangValue.Instance
            : InstanceMethods.Core.IlValueBridge.UnwrapDynamic(result);
    }

    /// <summary>
    /// 组合首完成任务的共享实现：空集合立即报语言错误；多个已完成按输入顺序取首个；
    /// 首个任务失败时传播归一后的失败，取消时映射为 OperationCancelledError；其余任务保持原状态。
    /// </summary>
    internal static Task<LangValueType> ComposeWhenAny(IReadOnlyList<Task> slots, SourcePosition position)
    {
        if (slots.Count == 0)
            throw new InvalidOperationError(position, "Task.WhenAny 需要至少一个任务");

        return ComposeWhenAnyAsync(slots, position);
    }

    private static async Task<LangValueType> ComposeWhenAnyAsync(IReadOnlyList<Task> slots, SourcePosition position)
    {
        var first = await System.Threading.Tasks.Task.WhenAny(slots).ConfigureAwait(false);
        if (first.IsCanceled)
            throw new OperationCancelledError(position, "Task.WhenAny");
        if (first.IsFaulted)
            throw TaskWhenAllCollector.NormalizeFailure(first.Exception!, position);

        var taskType = first.GetType();
        if (!taskType.IsGenericType)
            return new VoidLangValue(position);

        var resultProperty = taskType.GetProperty("Result");
        var raw = resultProperty?.GetValue(first);
        return raw switch
        {
            LangValueType langValue => langValue,
            null => new NullLangValue(position),
            _ => InstanceMethods.Core.IlValueBridge.Wrap(raw)
        };
    }

    /// <summary>
    /// 创建延迟执行的任务
    /// </summary>
    public static TaskLangValue Delay(int delayMs, CancellationToken cancellationToken = default,
        SourcePosition position = default)
    {
        var delayTask = System.Threading.Tasks.Task.Delay(delayMs, cancellationToken)
            .ContinueWith(LangValueType (_) => new VoidLangValue(position), cancellationToken);
        return new TaskLangValue(delayTask, cancellationToken, position);
    }

    /// <summary>
    /// 创建一个包含指定结果的已完成 Task
    /// </summary>
    public static TaskLangValue FromResult(LangValueType result, SourcePosition position = default)
    {
        var fromResultTask = System.Threading.Tasks.Task.FromResult(result);
        return new TaskLangValue(fromResultTask, CancellationToken.None, position)
        {
            UseUnderlyingStatus = true
        };
    }

    /// <summary>
    /// 在线程池上运行一个函数，并返回一个表示该操作的 Task
    /// </summary>
    public static TaskLangValue Run(FuncLangValue func, CancellationToken cancellationToken = default,
        SourcePosition position = default)
    {
        // 在线程池上执行函数
        // func 已经是一个包含 CapturedScope 的闭包函数
        // 我们直接调用 func.Run(manager, []) 来执行它
        var runTask = System.Threading.Tasks.Task.Run(() =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            // 创建一个临时的 VariateManager，用于函数调用
            // func 内部会使用它自己的 CapturedScope
            var tempManager = new VariateManager();

            // 调用函数，传入空参数列表
            return func.Run(tempManager, []);
        }, cancellationToken);
        return new TaskLangValue(runTask, cancellationToken, position);
    }

    /// <summary>
    /// 任务完成后执行下一个任务
    /// </summary>
    public TaskLangValue ThenTask(Func<LangValueType, TaskLangValue> continuation, SourcePosition position = default)
    {
        var thenTask = Task.ContinueWith(async t =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            ThrowIfWhenAllCanceled(t);

            if (t.IsCanceled)
                return await TaskLangValue.CanceledTask<LangValueType>(t);

            if (t.IsFaulted)
            {
                throw (t.Exception?.InnerException ?? t.Exception)!;
            }

            var result = continuation(t.Result);
            return await result.AwaitAsync(_cancellationToken);
        }, _cancellationToken).Unwrap();
        return new TaskLangValue(thenTask, _cancellationToken, position)
        {
            UseUnderlyingStatus = true
        };
    }

    /// <summary>
    /// 为任务添加超时限制
    /// </summary>
    public TaskLangValue WithTimeout(int timeoutMs) =>
        TaskAdvancedRuntime.WithTimeout(this, new IntLangValue(timeoutMs, Position), Position);

    /// <summary>
    /// 实现任务重试机制
    /// </summary>
    public TaskLangValue RetryTask(int retryCount, int delayMs = 0, SourcePosition position = default)
    {
        var retryTask = System.Threading.Tasks.Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            Exception? lastException = null;

            for (int i = 0; i <= retryCount; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    return await Task;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    lastException = ex;

                    if (i < retryCount)
                    {
                        // 重试前延迟
                        await System.Threading.Tasks.Task.Delay(delayMs, _cancellationToken);
                    }
                }
            }

            // 重试次数耗尽，抛出最后一次异常
            throw lastException ?? new Exception("任务执行失败，重试次数耗尽");
        }, _cancellationToken);

        return new TaskLangValue(retryTask, _cancellationToken, position);
    }

    #endregion
}
