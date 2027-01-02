using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private enum AsyncGeneratorStepKind
    {
        Yielded,
        Completed,
        AwaitPending
    }

    private readonly record struct AsyncGeneratorStepOutcome(
        AsyncGeneratorStepKind Kind,
        LangValueType? Value,
        TaskLangValue? PendingTask,
        bool IgnoreCancellation,
        SourcePosition Position)
    {
        public static AsyncGeneratorStepOutcome Yielded(LangValueType? value) =>
            new(AsyncGeneratorStepKind.Yielded, value, null, false, default);

        public static AsyncGeneratorStepOutcome Completed() =>
            new(AsyncGeneratorStepKind.Completed, null, null, false, default);

        public static AsyncGeneratorStepOutcome AwaitPending(TaskLangValue task, bool ignoreCancellation,
            SourcePosition position) =>
            new(AsyncGeneratorStepKind.AwaitPending, null, task, ignoreCancellation, position);
    }

    private readonly record struct PendingGeneratorAwait(TaskLangValue TaskValue, bool IgnoreCancellation);

    /// <summary>
    /// 恢复异步生成器执行。同步 API 保留给旧的同步枚举器：内部等待仍走异步状态机，
    /// 只在同步调用边界阻塞等待，不占用调用方的线程池线程执行生成器体。
    /// </summary>
    public LangValueType? ResumeAsyncGenerator(int asyncGeneratorId,
        CancellationToken cancellationToken = default) =>
        ResumeAsyncGeneratorAsync(asyncGeneratorId, cancellationToken).GetAwaiter().GetResult();

    /// <summary>
    /// 异步生成器恢复的非阻塞入口：遇到未完成的 await 时保存帧状态并返回续体等待，
    /// 任务完成或取消后在续体中恢复帧，不阻塞任何工作线程。
    /// </summary>
    public async Task<LangValueType?> ResumeAsyncGeneratorAsync(int asyncGeneratorId,
        CancellationToken cancellationToken = default)
    {
        LangValueType? pendingResult = null;
        Exception? pendingException = null;
        while (true)
        {
            AsyncGeneratorStepOutcome outcome;
            var previousVm = VMContext.CurrentVM;
            VMContext.CurrentVM = this;
            try
            {
                outcome = ResumeAsyncGeneratorStep(asyncGeneratorId, cancellationToken,
                    pendingResult, pendingException);
            }
            finally
            {
                VMContext.CurrentVM = previousVm;
            }

            pendingResult = null;
            pendingException = null;
            if (outcome.Kind == AsyncGeneratorStepKind.Yielded)
                return outcome.Value;
            if (outcome.Kind == AsyncGeneratorStepKind.Completed)
                return null;

            var taskValue = outcome.PendingTask
                ?? throw new InvalidOperationException("异步生成器挂起状态缺少待等待任务");
            var waitToken = outcome.IgnoreCancellation ? CancellationToken.None : cancellationToken;
            try
            {
                if (waitToken.CanBeCanceled)
                    await taskValue.Task.WaitAsync(waitToken).ConfigureAwait(false);
                else
                    await taskValue.Task.ConfigureAwait(false);
                pendingResult = taskValue.Task.Result;
            }
            catch (OperationCanceledException) when (waitToken.IsCancellationRequested && !taskValue.Task.IsCompleted)
            {
                // 外部取消打断等待：保持挂起帧不变，由消费方 Close/Dispose 展开 finally。
                throw;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                if (taskValue.Task.IsCompleted)
                {
                    // 任务已失败/取消：复用同步 Await 的异常分类，保持语言层错误类型口径。
                    try
                    {
                        pendingResult = taskValue.Await();
                    }
                    catch (Exception classified) when (classified is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        pendingException = classified;
                    }
                }
                else
                {
                    pendingException = ex;
                }
            }
        }
    }

    private AsyncGeneratorStepOutcome ResumeAsyncGeneratorStep(
        int asyncGeneratorId,
        CancellationToken cancellationToken,
        LangValueType? pendingResult,
        Exception? pendingException)
    {
        if (!_asyncGenerators.TryGetValue(asyncGeneratorId, out var asyncGeneratorState))
        {
            throw new Exception($"异步生成器 {asyncGeneratorId} 不存在");
        }

        if (asyncGeneratorState.Status == GeneratorStatus.Completed)
        {
            return AsyncGeneratorStepOutcome.Completed();
        }

        // 恢复时携带的异常/结果表示我们已经在续体中等待完毕，不应被取消检查提前打断清理。
        if (pendingException is null && pendingResult is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        ResetStaleRecursionUnwindState();
        var recursionState = GetThreadState();
        EnsureVmStackSpace(asyncGeneratorState.Function);

        int ip;
        object?[] locals;
        VmValue[] stack;

        // 首次执行：初始化参数到局部变量
        if (asyncGeneratorState.Status == GeneratorStatus.NotStarted)
        {
            ip = 0;
            locals = new object?[asyncGeneratorState.Function.LocalCount];
            stack = [];

            // 将参数复制到局部变量（参数占据前N个局部变量槽位）
            if (asyncGeneratorState.Arguments != null)
            {
                for (int i = 0; i < asyncGeneratorState.Arguments.Length && i < locals.Length; i++)
                {
                    locals[i] = asyncGeneratorState.Arguments[i];
                }
            }
        }
        else
        {
            // 恢复执行状态
            asyncGeneratorState.RestoreState(out ip, out locals, out stack);
        }

        // 创建调用帧
        var frame = new CallFrame(asyncGeneratorState.Function, asyncGeneratorState.Function.LocalCount)
        {
            IP = ip,
            AsyncGeneratorId = asyncGeneratorId,
            ConstantPool = asyncGeneratorState.ConstantPool ?? _bytecodeFile.ConstantPool,
            ClosureEnvironment = asyncGeneratorState.ClosureEnvironment
        };

        // 设置局部变量
        RestoreLocalsFromObjects(locals, frame.Locals);
        frame.RestoreDeferredActions(asyncGeneratorState.DeferredActions);
        frame.RestoreDeferStarts(asyncGeneratorState.DeferredStarts);

        // 保存调用方的求值栈：生成器执行期间 _stack 要交给生成器自己的栈使用，
        // 与同步生成器 ResumeGenerator 的做法一致。不保存的话，调用方压在栈上的
        // 迭代器对象会被生成器的栈覆盖，恢复后就再也找不回来。
        var callerStack = Stack.SnapshotBottomToTop();

        // 恢复栈（原样恢复 VmValue，保留基础类型与引用元素）
        Stack.RestoreFromBottom(stack);

        // 异步生成器帧的求值栈只包含它自己的元素：帧基准为 0，catch 展开时据此截断
        frame.OperandStackBase = 0;

        CallStack.Push(frame);

        var completedNormally = false;
        var yielded = false;
        var awaiting = false;
        try
        {
            // 将状态重置为NotStarted,这样当生成器自然完成时可以正确识别
            // (如果执行了yield,状态会被重新设置为Suspended)
            if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
            {
                asyncGeneratorState.Status = GeneratorStatus.NotStarted;
            }
            asyncGeneratorState.SuspendedAtAwait = false;
            asyncGeneratorState.PendingAwaitTask = null;

            // 继续执行指令直到下一个yield、await挂起点或函数结束
            while (true)
            {
                try
                {
                    if (pendingException is not null)
                    {
                        var ex = pendingException;
                        pendingException = null;
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
                    }

                    if (pendingResult is not null)
                    {
                        Stack.PushObject(UnwrapToVmValue(pendingResult));
                        pendingResult = null;
                    }

                    if (frame.IP >= asyncGeneratorState.Function.Instructions.Count)
                    {
                        completedNormally = true;
                        asyncGeneratorState.Complete();
                        return AsyncGeneratorStepOutcome.Completed();
                    }

                    var instruction = asyncGeneratorState.Function.Instructions[frame.IP];
                    frame.IP++;

                    if (instruction.OpCode is OpCode.Await or OpCode.AwaitUncancellable)
                    {
                        var pending = TryExecuteAsyncGeneratorAwait(instruction, frame, cancellationToken);
                        if (pending is { } wait)
                        {
                            var stackCopy = Stack.SnapshotBottomToTop();

                            var awaitPosition = GetPosition(instruction);
                            asyncGeneratorState.SaveAwaitState(
                                frame.IP,
                                CopyLocalsToObjects(frame.Locals, frame.LocalCount),
                                stackCopy,
                                wait.TaskValue,
                                wait.IgnoreCancellation,
                                awaitPosition);
                            asyncGeneratorState.DeferredActions = frame.SnapshotDeferredActions();
                            asyncGeneratorState.DeferredStarts = frame.SnapshotDeferStarts();
                            awaiting = true;
                            return AsyncGeneratorStepOutcome.AwaitPending(wait.TaskValue,
                                wait.IgnoreCancellation, awaitPosition);
                        }
                    }
                    else
                    {
                        // 执行一条生成器指令（同步主体；只有 await 会挂起）
                        ExecuteAsyncGeneratorInstruction(instruction, frame, cancellationToken);
                    }

                    // 检查是否遇到了yield（IP被设置到函数末尾）
                    if (frame.IP >= asyncGeneratorState.Function.Instructions.Count)
                    {
                        completedNormally = true;
                        // 检查是否是yield（状态为Suspended）还是函数结束
                        if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
                        {
                            // 刚刚执行了yield，返回值
                            yielded = true;
                            return AsyncGeneratorStepOutcome.Yielded(asyncGeneratorState.CurrentValue);
                        }
                        else
                        {
                            // 函数正常结束
                            asyncGeneratorState.Complete();
                            return AsyncGeneratorStepOutcome.Completed();
                        }
                    }
                }
                catch (Exception ex) when (ex is not RecursionError ||
                                           HasRecursionLanguageCatch(asyncGeneratorState.Function, frame.IP - 1))
                {
                    if (ex is not RecursionError && recursionState.RecursionUnwind is not null &&
                        recursionState.RecursionCleanupDepth == 0)
                    {
                        recursionState.RecursionUnwind = null;
                    }
                    // 异常处理
                    ExecuteDefers(frame);
                    if (!HandleException(ref ex, frame, asyncGeneratorState.Function))
                    {
                        asyncGeneratorState.Complete();
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
                    }
                }
            }
        }
        finally
        {
            if (recursionState.RecursionUnwind is not null)
            {
                if (completedNormally && recursionState.RecursionCleanupDepth == 0)
                {
                    recursionState.RecursionUnwind = null;
                }
                else if (!completedNormally && !awaiting)
                {
                    ExecuteRecursionFinallysSafely(frame, asyncGeneratorState.Function);
                }
            }
            if (!yielded && !awaiting)
                ExecuteDefers(frame);
            CallStack.Pop();

            // 还原调用方的求值栈
            Stack.RestoreFromBottom(callerStack);
        }
    }

    /// <summary>执行生成器中的 await：任务已完成时立即取结果；未完成时返回挂起请求。</summary>
    private PendingGeneratorAwait? TryExecuteAsyncGeneratorAwait(Instruction instruction, CallFrame frame,
        CancellationToken cancellationToken)
    {
        var value = Stack.PopObject();
        var ignoreCancellation = instruction.OpCode == OpCode.AwaitUncancellable;
        if (!ignoreCancellation)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        TaskLangValue taskValue;
        if (value is TaskLangValue task)
        {
            taskValue = task;
        }
        else if (value is int taskId)
        {
            taskValue = GetTask(taskId);
        }
        else
        {
            throw new TypeError(GetPosition(instruction),
                $"await 只能用于 Task，但得到 {GetValueTypeName(value)}");
        }

        if (!taskValue.Task.IsCompleted)
        {
            return new PendingGeneratorAwait(taskValue, ignoreCancellation);
        }

        var result = taskValue.Await();
        Stack.PushObject(UnwrapToVmValue(result));
        return null;
    }

    /// <summary>
    /// 异步执行单条指令（用于异步生成器）
    /// </summary>
    private void ExecuteAsyncGeneratorInstruction(Instruction instruction, CallFrame frame,
        CancellationToken cancellationToken)
    {
        // 检查取消令牌
        cancellationToken.ThrowIfCancellationRequested();

        // 对于大多数指令，直接调用同步版本
        // 只有异步相关的指令需要特殊处理
        switch (instruction.OpCode)
        {
            case OpCode.AwaitYield:
            {
                // 异步生成器的 yield 操作
                // 从栈中弹出要 yield 的值
                var yieldValue = Stack.PopObject();

                // 获取当前异步生成器状态
                if (frame.AsyncGeneratorId.HasValue)
                {
                    var asyncGeneratorId = frame.AsyncGeneratorId.Value;
                    if (_asyncGenerators.TryGetValue(asyncGeneratorId, out var asyncGeneratorState))
                    {
                        // 保存当前执行状态
                        var stackCopy = Stack.SnapshotBottomToTop();

                        // 保存状态并标记为暂停
                        asyncGeneratorState.SaveState(
                            frame.IP,
                            CopyLocalsToObjects(frame.Locals, frame.LocalCount),
                            stackCopy);
                        asyncGeneratorState.DeferredActions = frame.SnapshotDeferredActions();
                        asyncGeneratorState.DeferredStarts = frame.SnapshotDeferStarts();

                        // 将 yield 的值转换为 LangValueType（无损），并保留栈上的原生表示供迭代使用
                        asyncGeneratorState.CurrentValue = yieldValue as LangValueType ??
                                                           ConvertResultToLangValue(yieldValue);

                        asyncGeneratorState.Status = GeneratorStatus.Suspended;

                        // 设置 IP 到函数末尾，触发返回
                        frame.IP = asyncGeneratorState.Function.Instructions.Count;
                    }
                }
            }
                break;

            default:
                // 其他指令使用同步版本
                ExecuteInstruction(instruction, frame);
                break;
        }
    }

    /// <summary>
    /// 提前关闭异步生成器：在挂起点展开尚存的语言 finally，并从状态表移除。
    /// 返回首个清理异常，由调用方决定是否在无其他异常时抛出。
    /// </summary>
    public Exception? CloseAsyncGenerator(int asyncGeneratorId)
    {
        if (!_asyncGenerators.Remove(asyncGeneratorId, out var asyncGeneratorState))
        {
            return null;
        }

        var state = GetThreadState();
        var savedOuterUnwind = state.RecursionUnwind;
        Exception? cleanupError = null;
        RecursionUnwindContext? cleanupUnwind = null;
        state.RecursionUnwind = null;
        try
        {
            // 挂起中：从挂起点展开 finally（含 for-in 迭代器释放）；未开始则无需清理
            if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
            {
                asyncGeneratorState.RestoreState(out var ip, out var locals, out var stack);
                AbortSuspendedGenerator(asyncGeneratorState.Function, null, asyncGeneratorId, ip, locals, stack,
                    asyncGeneratorState.ConstantPool, asyncGeneratorState.ClosureEnvironment,
                    asyncGeneratorState.DeferredActions, asyncGeneratorState.DeferredStarts);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            cleanupError = ex;
            cleanupUnwind = state.RecursionUnwind is { } context && ReferenceEquals(context.Error, ex)
                ? context
                : null;
        }
        finally
        {
            state.RecursionUnwind = null;
            asyncGeneratorState.Complete();
        }

        state.RecursionUnwind = cleanupError is null
            ? savedOuterUnwind
            : cleanupError is RecursionError recursionError
                ? cleanupUnwind ?? new RecursionUnwindContext(recursionError)
                : null;
        return cleanupError;
    }

    /// <summary>
    /// 重置异步生成器：先释放暂停帧中持有的资源，再回到未开始状态以便重新执行。
    /// 返回首个清理异常。
    /// </summary>
    public Exception? ResetAsyncGenerator(int asyncGeneratorId)
    {
        if (!_asyncGenerators.TryGetValue(asyncGeneratorId, out var asyncGeneratorState))
        {
            return null;
        }

        var cleanupError = DisposePausedFrameResources(asyncGeneratorState);
        ResetAsyncGeneratorState(asyncGeneratorState);
        return cleanupError;
    }

    /// <summary>
    /// 异步重置生成器：全程 await 释放暂停帧中的异步资源，供异步消费者使用，禁止阻塞线程。
    /// </summary>
    public async Task<Exception?> ResetAsyncGeneratorAsync(int asyncGeneratorId)
    {
        if (!_asyncGenerators.TryGetValue(asyncGeneratorId, out var asyncGeneratorState))
        {
            return null;
        }

        var cleanupError = await DisposePausedFrameResourcesAsync(asyncGeneratorState).ConfigureAwait(false);
        ResetAsyncGeneratorState(asyncGeneratorState);
        return cleanupError;
    }

    private static void ResetAsyncGeneratorState(AsyncGeneratorState asyncGeneratorState)
    {
        asyncGeneratorState.Status = GeneratorStatus.NotStarted;
        asyncGeneratorState.InstructionPointer = 0;
        asyncGeneratorState.Locals = new object?[asyncGeneratorState.Function.LocalCount];
        asyncGeneratorState.Stack = [];
        asyncGeneratorState.CurrentValue = null;
        asyncGeneratorState.PendingTask = null;
        asyncGeneratorState.PendingAwaitTask = null;
        asyncGeneratorState.PendingAwaitIgnoresCancellation = false;
        asyncGeneratorState.SuspendedAtAwait = false;
        asyncGeneratorState.DeferredActions = null;
        asyncGeneratorState.DeferredStarts = null;
    }

    /// <summary>
    /// 释放暂停帧里持有的可释放迭代器资源（for-in 枚举器等）。
    /// 只处理迭代器类型，避免误释放用户对象。
    /// </summary>
    private static Exception? DisposePausedFrameResources(AsyncGeneratorState asyncGeneratorState)
    {
        Exception? firstError = null;

        foreach (var value in asyncGeneratorState.Locals)
        {
            try
            {
                switch (value)
                {
                    case IAsyncEnumerator<object?> asyncEnumerator:
                        asyncEnumerator.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        break;
                    case IEnumerator enumerator:
                        (enumerator as IDisposable)?.Dispose();
                        break;
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                firstError ??= ex;
            }
        }

        return firstError;
    }

    /// <summary>
    /// 异步释放暂停帧里持有的迭代器资源：对异步枚举器使用 <c>await DisposeAsync()</c>，绝不阻塞线程。
    /// </summary>
    private static async Task<Exception?> DisposePausedFrameResourcesAsync(AsyncGeneratorState asyncGeneratorState)
    {
        Exception? firstError = null;

        foreach (var value in asyncGeneratorState.Locals)
        {
            try
            {
                switch (value)
                {
                    case IAsyncEnumerator<object?> asyncEnumerator:
                        await asyncEnumerator.DisposeAsync().ConfigureAwait(false);
                        break;
                    case IEnumerator enumerator:
                        (enumerator as IDisposable)?.Dispose();
                        break;
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or System.Net.Sockets.SocketException or OperationCanceledException) {
                firstError ??= ex;
            }
        }

        return firstError;
    }
}
