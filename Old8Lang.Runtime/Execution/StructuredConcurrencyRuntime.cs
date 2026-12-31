using System.Reflection;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>async scope 的共享运行期协调：登记直接子任务、取消传播、等待与多故障聚合。</summary>
public static class StructuredConcurrencyRuntime
{
    public sealed class ScopeHandle : IDisposable
    {
        internal ScopeState State { get; }
        internal ScopeHandle(ScopeState state) => State = state;
        public void Dispose() => State.Dispose();
    }

    internal sealed class ScopeState : IDisposable
    {
        public object SyncRoot { get; } = new();
        public CancellationTokenSource Cancellation { get; }
        public CancellationToken Token { get; }
        public List<TaskLangValue> Tasks { get; } = [];
        public HashSet<Task> RegisteredTasks { get; } = [];
        public List<CancellationTokenSource> LinkedSources { get; } = [];
        public bool Completed { get; set; }
        public bool ResourcesDisposed { get; set; }
        private readonly ScopeState? _previousCurrent;
        private readonly ScopeState? _previousRegistration;
        private readonly CancellationToken _previousTaskToken;

        public ScopeState(CancellationToken externalToken = default)
        {
            _previousCurrent = CurrentSlot.Value;
            _previousRegistration = RegistrationSlot.Value;
            _previousTaskToken = TaskTokenSlot.Value;
            var parentToken = _previousCurrent?.Token ?? CancellationToken.None;
            var taskToken = externalToken.CanBeCanceled ? externalToken : TaskTokenSlot.Value;
            if (parentToken.CanBeCanceled && taskToken.CanBeCanceled &&
                !parentToken.Equals(taskToken))
            {
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(parentToken, taskToken);
            }
            else if (parentToken.CanBeCanceled)
            {
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
            }
            else if (taskToken.CanBeCanceled)
            {
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(taskToken);
            }
            else
            {
                Cancellation = new CancellationTokenSource();
            }

            Token = Cancellation.Token;
            CurrentSlot.Value = this;
            RegistrationSlot.Value = this;
            TaskTokenSlot.Value = Token;
        }

        public void Dispose()
        {
            if (ReferenceEquals(CurrentSlot.Value, this))
                CurrentSlot.Value = _previousCurrent;
            if (ReferenceEquals(RegistrationSlot.Value, this))
                RegistrationSlot.Value = _previousRegistration;
            if (TaskTokenSlot.Value == Token)
                TaskTokenSlot.Value = _previousTaskToken;
        }
    }

    private static readonly AsyncLocal<ScopeState?> CurrentSlot = new();
    private static readonly AsyncLocal<ScopeState?> RegistrationSlot = new();
    private static readonly AsyncLocal<CancellationToken> TaskTokenSlot = new();
    private static ScopeState? Current => CurrentSlot.Value;
    private static ScopeState? RegistrationScope => RegistrationSlot.Value;

    /// <summary>当前异步任务自身的外部取消令牌（由异步函数入口设置）。</summary>
    public static CancellationToken CurrentTaskToken => TaskTokenSlot.Value;

    /// <summary>进入一个异步任务执行上下文，把任务自身的外部取消令牌挂到当前异步流。</summary>
    public static IDisposable EnterTask(CancellationToken externalToken) => new TaskTokenGuard(externalToken);

    private sealed class TaskTokenGuard : IDisposable
    {
        private readonly CancellationToken _previous = TaskTokenSlot.Value;
        private bool _disposed;

        public TaskTokenGuard(CancellationToken externalToken)
        {
            TaskTokenSlot.Value = externalToken;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            TaskTokenSlot.Value = _previous;
        }
    }

    public static IDisposable PushScope(CancellationToken externalToken = default) => new ScopeState(externalToken);

    public static CancellationToken CurrentScopeToken
    {
        get
        {
            var scope = Current;
            if (scope is null) return CancellationToken.None;
            lock (scope.SyncRoot)
                return scope.Completed ? CancellationToken.None : scope.Token;
        }
    }

    /// <summary>为当前作用域内的直接异步调用链接取消令牌；无作用域时原样返回。</summary>
    public static CancellationToken LinkCancellationToken(CancellationToken original)
    {
        var scope = Current;
        if (scope is null) return original;
        lock (scope.SyncRoot)
        {
            if (scope.Completed) return original;
            var linked = CancellationTokenSource.CreateLinkedTokenSource(original, scope.Token);
            scope.LinkedSources.Add(linked);
            return linked.Token;
        }
    }

    /// <summary>进入独立异步函数任务体时屏蔽调用方继承的 async scope，避免孙任务误登记。</summary>
    public static IDisposable SuppressInheritedScope() => new SuppressedScopeGuard();

    /// <summary>释放任务由 await using 自行等待，启动时不继承正在取消的作用域。</summary>
    public static IDisposable EnterCleanup() => new SuppressedScopeGuard(detach: true);

    private sealed class SuppressedScopeGuard : IDisposable
    {
        private readonly ScopeState? _previousRegistration = RegistrationSlot.Value;
        private bool _disposed;

        private readonly ScopeState? _previousCurrent = CurrentSlot.Value;

        public SuppressedScopeGuard(bool detach = false)
        {
            RegistrationSlot.Value = null;
            if (detach) CurrentSlot.Value = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CurrentSlot.Value = _previousCurrent;
            RegistrationSlot.Value = _previousRegistration;
        }
    }

    /// <summary>开启结构化作用域并返回句柄；externalToken 表示调用方异步任务自身的外部取消令牌。</summary>
    public static ScopeHandle BeginScope(CancellationToken externalToken = default) =>
        new(new ScopeState(externalToken));

    /// <summary>IL/VM 任务的登记入口：把任意 .NET 任务包成语言任务后登记。</summary>
    public static void RegisterTask(Task task)
    {
        var scope = RegistrationScope;
        if (scope is null)
            return;
        if (!TryReserveTask(scope, task))
            return;

        if (task is Task<LangValueType> typedTask)
        {
            RegisterReservedTask(scope, new TaskLangValue(typedTask));
            return;
        }

        if (task is Task<object?> objectTask)
        {
            RegisterReservedTask(scope, new TaskLangValue(ProjectObjectTaskAsync(objectTask)));
            return;
        }

        RegisterReservedTask(scope, new TaskLangValue(ProjectVoidTaskAsync(task)));
    }

    private static bool TryReserveTask(ScopeState scope, Task task)
    {
        lock (scope.SyncRoot)
        {
            if (scope.Completed || scope.ResourcesDisposed)
                return false;
            return scope.RegisteredTasks.Add(task);
        }
    }

    private static void RegisterReservedTask(ScopeState scope, TaskLangValue task)
    {
        lock (scope.SyncRoot)
        {
            if (scope.Completed || scope.ResourcesDisposed)
                return;
            scope.Tasks.Add(task);
        }

        task.Task.ContinueWith(_ =>
        {
            try
            {
                lock (scope.SyncRoot)
                {
                    if (scope.ResourcesDisposed) return;
                }
                scope.Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 作用域已释放，取消信号已无意义；这里仅兜底延续任务。
            }
        }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static async Task<LangValueType> ProjectObjectTaskAsync(Task<object?> source)
    {
        var result = await source.ConfigureAwait(false);
        return result as LangValueType ?? (result is null ? VoidLangValue.Instance : Old8Lang.InstanceMethods.Core.IlValueBridge.Wrap(result));
    }

    private static async Task<LangValueType> ProjectVoidTaskAsync(Task source)
    {
        await source.ConfigureAwait(false);
        return VoidLangValue.Instance;
    }

    /// <summary>登记块内新创建的异步任务；任务失败时立刻请求作用域内其余任务取消。</summary>
    public static void RegisterTask(TaskLangValue task)
    {
        var scope = RegistrationScope;
        if (scope is null)
            return;
        if (!TryReserveTask(scope, task.Task))
            return;
        RegisterReservedTask(scope, task);
    }

    public static void CompleteScopeSuccess(ScopeHandle handle, SourcePosition position)
    {
        try
        {
            if (handle.State.Completed)
                return;
            Complete(null, false, position, handle.State);
        }
        finally
        {
            handle.Dispose();
        }
    }

    public static void CompleteScopeEarlyExit(ScopeHandle handle, SourcePosition position)
    {
        try
        {
            if (handle.State.Completed)
                return;
            Complete(null, earlyExit: true, position, handle.State);
        }
        finally
        {
            handle.Dispose();
        }
    }

    public static void CompleteScopeFailure(ScopeHandle handle, Exception? bodyException, SourcePosition position)
    {
        try
        {
            if (handle.State.Completed)
            {
                if (bodyException is not null)
                    ExceptionDispatchInfo.Capture(bodyException).Throw();
                return;
            }
            Complete(bodyException, false, position, handle.State);
        }
        finally
        {
            handle.Dispose();
        }
    }

    /// <summary>完成当前作用域：请求点取消、等待全部子任务，按主体在前、登记顺序聚合失败。</summary>
    public static void Complete(Exception? bodyException, bool earlyExit, SourcePosition position)
        => Complete(bodyException, earlyExit, position, Current);

    private static void Complete(Exception? bodyException, bool earlyExit, SourcePosition position,
        ScopeState? scope)
    {
        if (scope is null)
            return;
        List<TaskLangValue> tasks;
        lock (scope.SyncRoot)
        {
            if (scope.Completed)
                return;
            scope.Completed = true;
            tasks = [.. scope.Tasks];
        }

        if (bodyException is not null || earlyExit)
            scope.Cancellation.Cancel();

        var childFailures = new List<(TaskLangValue Task, Exception Error)>();
        foreach (var task in tasks)
        {
            try
            {
                task.Task.Wait();
            }
            catch (AggregateException) when (task.Task.IsFaulted || task.Task.IsCanceled)
            {
                if (task.Task.IsFaulted)
                {
                    var error = task.Task.Exception?.InnerException ?? task.Task.Exception!;
                    childFailures.Add((task, error));
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or Old8Exception)
            {
                if (!task.Task.IsCanceled)
                    childFailures.Add((task, ex));
            }
        }

        DisposeScopeResources(scope);
        ThrowCompletionOutcome(scope, tasks, bodyException, earlyExit, childFailures, position);
    }

    private static void DisposeScopeResources(ScopeState scope)
    {
        List<CancellationTokenSource> linked;
        lock (scope.SyncRoot)
        {
            scope.ResourcesDisposed = true;
            linked = [.. scope.LinkedSources];
            scope.LinkedSources.Clear();
        }

        foreach (var source in linked)
            source.Dispose();
        scope.Cancellation.Dispose();
    }

    private static void ThrowCompletionOutcome(ScopeState scope, IReadOnlyList<TaskLangValue> tasks,
        Exception? bodyException, bool earlyExit,
        List<(TaskLangValue Task, Exception Error)> childFailures, SourcePosition position)
    {
        if (bodyException is OperationCanceledException or Old8Lang.Error.OperationCancelledError &&
            childFailures.Count > 0 && scope.Token.IsCancellationRequested)
        {
            bodyException = null;
        }

        if (bodyException is not null)
        {
            bodyException = Unwrap(bodyException);
            var sameIndex = FindSameFailureIndex(childFailures, bodyException);
            if (sameIndex >= 0)
                childFailures.RemoveAt(sameIndex);

            if (childFailures.Count == 0)
                ExceptionDispatchInfo.Capture(bodyException).Throw();

            ThrowAggregate(bodyException, childFailures.Select(item => item.Error), position);
        }

        if (childFailures.Count > 0)
        {
            if (childFailures.Count == 1)
                ExceptionDispatchInfo.Capture(childFailures[0].Error).Throw();
            ThrowAggregate(null, childFailures.Select(item => item.Error), position);
        }

        if (earlyExit)
            return;

        if (scope.Token.IsCancellationRequested || tasks.Any(task => task.Task.IsCanceled))
            throw new OperationCancelledError(position, "async scope");
    }

    private static int FindSameFailureIndex(List<(TaskLangValue Task, Exception Error)> failures, Exception bodyException)
    {
        for (var index = 0; index < failures.Count; index++)
        {
            if (ReferenceEquals(failures[index].Error, bodyException) ||
                SameFailure(failures[index].Error, bodyException))
                return index;
        }

        return -1;
    }

    /// <summary>IL 异步作用域收口：不阻塞线程池线程地等待所有子任务。</summary>
    public static async Task CompleteScopeSuccessAsync(ScopeHandle handle, SourcePosition position)
    {
        try
        {
            if (!handle.State.Completed)
                await CompleteAsync(null, earlyExit: false, position, handle.State).ConfigureAwait(false);
        }
        finally
        {
            handle.Dispose();
        }
    }

    public static async Task CompleteScopeFailureAsync(ScopeHandle handle, Exception? bodyException,
        SourcePosition position)
    {
        try
        {
            if (handle.State.Completed)
            {
                if (bodyException is not null)
                    ExceptionDispatchInfo.Capture(bodyException).Throw();
                return;
            }

            await CompleteAsync(bodyException, earlyExit: false, position, handle.State).ConfigureAwait(false);
        }
        finally
        {
            handle.Dispose();
        }
    }

    public static async Task CompleteScopeEarlyExitAsync(ScopeHandle handle, SourcePosition position)
    {
        try
        {
            if (!handle.State.Completed)
                await CompleteAsync(null, earlyExit: true, position, handle.State).ConfigureAwait(false);
        }
        finally
        {
            handle.Dispose();
        }
    }

    private static async Task CompleteAsync(Exception? bodyException, bool earlyExit, SourcePosition position,
        ScopeState? scope)
    {
        if (scope is null)
            return;
        List<TaskLangValue> tasks;
        lock (scope.SyncRoot)
        {
            if (scope.Completed)
                return;
            scope.Completed = true;
            tasks = [.. scope.Tasks];
        }

        if (bodyException is not null || earlyExit)
            scope.Cancellation.Cancel();

        var childFailures = new List<(TaskLangValue Task, Exception Error)>();
        foreach (var task in tasks)
        {
            try
            {
                await task.Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                if (task.Task.IsCanceled)
                    continue;
                childFailures.Add((task, task.Task.IsFaulted
                    ? task.Task.Exception?.InnerException ?? task.Task.Exception ?? ex
                    : ex));
            }
        }

        DisposeScopeResources(scope);
        ThrowCompletionOutcome(scope, tasks, bodyException, earlyExit, childFailures, position);
    }

    public static void ThrowAggregateFailures(Exception? bodyException, IEnumerable<Exception> childErrors,
        SourcePosition position)
    {
        ThrowAggregate(bodyException, childErrors, position);
    }

    private static void ThrowAggregate(Exception? bodyException, IEnumerable<Exception> childErrors,
        SourcePosition position)
    {
        var tasks = new List<TaskLangValue>();
        if (bodyException is not null)
        {
            var failed = new TaskCompletionSource<LangValueType>();
            failed.SetException(bodyException);
            tasks.Add(new TaskLangValue(failed.Task, CancellationToken.None, position));
        }
        foreach (var error in childErrors)
        {
            var failed = new TaskCompletionSource<LangValueType>();
            failed.SetException(error);
            tasks.Add(new TaskLangValue(failed.Task, CancellationToken.None, position));
        }

        // 复用 Task.WhenAll 的共享单故障/多故障归一与 AggregateError 构造。
        TaskLangValue.WhenAll(tasks, position).Await();
    }

    private static bool SameFailure(Exception left, Exception right)
    {
        left = FailureOrigin(left);
        right = FailureOrigin(right);
        if (ReferenceEquals(left, right)) return true;
        // 跨后端重新包装的同一次 throw 仍共享诊断对象。
        return left is Runtime.IlSupport.LangThrownException { Diagnostic: { } origin } &&
               right is Runtime.IlSupport.LangThrownException thrown && ReferenceEquals(origin, thrown.Diagnostic);
    }

    // 仅比较来源时穿透 await 包装，向调用方抛出时保留语言错误。
    private static Exception FailureOrigin(Exception exception)
    {
        exception = Unwrap(exception);
        return exception is CustomError { AwaitedFailure: { } source } ? Unwrap(source) : exception;
    }

    private static Exception Unwrap(Exception exception)
    {
        while (true)
        {
            if (exception is AggregateException { InnerExceptions.Count: 1 } aggregate)
            {
                exception = aggregate.InnerExceptions[0];
                continue;
            }
            if (exception is TargetInvocationException { InnerException: { } inner })
            {
                exception = inner;
                continue;
            }
            return exception;
        }
    }
}
