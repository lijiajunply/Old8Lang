using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 恢复异步生成器执行。
    /// </summary>
    /// <remarks>
    /// <para>&lt;b>必须整体同步执行，不能在这里 <c>await</c>。&lt;/b>虚拟机的求值栈、调用栈与帧池都按线程存放
    /// （<c>_callStack</c> 等是 <c>ThreadLocal</c>／<c>ThreadStatic</c>），一旦某个 <c>await</c> 让线程池线程
    /// 接管后续代码，恢复出来的就是那个线程上的空栈，表现为
    /// <c>IteratorMoveNext</c> 报「求值栈为空」，或 <c>_callStack.Pop()</c> 抛 <c>Stack empty</c>。
    /// 生成器体内的 <c>await</c> 因此改为阻塞等待（与 <c>OpCode.Await</c> 的普通路径一致）。</para>
    /// </remarks>
    public LangValueType? ResumeAsyncGenerator(int asyncGeneratorId,
        CancellationToken cancellationToken = default)
    {
        if (!_asyncGenerators.TryGetValue(asyncGeneratorId, out var asyncGeneratorState))
        {
            throw new Exception($"异步生成器 {asyncGeneratorId} 不存在");
        }

        // 检查生成器状态
        if (asyncGeneratorState.Status == GeneratorStatus.Completed)
        {
            return null;
        }

        // 检查取消令牌
        cancellationToken.ThrowIfCancellationRequested();

        ResetStaleRecursionUnwindState();
        var recursionState = GetThreadState();
        EnsureVmStackSpace(asyncGeneratorState.Function);

        int ip;
        object?[] locals;
        Stack<LangValueType> stack;

        // 首次执行：初始化参数到局部变量
        if (asyncGeneratorState.Status == GeneratorStatus.NotStarted)
        {
            ip = 0;
            locals = new object?[asyncGeneratorState.Function.LocalCount];
            stack = new Stack<LangValueType>();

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

        // 恢复栈
        Stack.Clear();
        foreach (var item in stack.Reverse())
        {
            Stack.PushObject(item);
        }

        // 异步生成器帧的求值栈只包含它自己的元素：帧基准为 0，catch 展开时据此截断
        frame.OperandStackBase = 0;

        CallStack.Push(frame);

        var completedNormally = false;
        var yielded = false;
        try
        {
            // 将状态重置为NotStarted,这样当生成器自然完成时可以正确识别
            // (如果执行了yield,状态会被重新设置为Suspended)
            if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
            {
                asyncGeneratorState.Status = GeneratorStatus.NotStarted;
            }

            // 继续执行指令直到下一个yield或函数结束
            while (frame.IP < asyncGeneratorState.Function.Instructions.Count)
            {
                var instruction = asyncGeneratorState.Function.Instructions[frame.IP];
                frame.IP++;

                try
                {
                    // 执行一条生成器指令（同步，见 ResumeAsyncGenerator 的线程说明）
                    ExecuteAsyncGeneratorInstruction(instruction, frame, cancellationToken);

                    // 检查是否遇到了yield（IP被设置到函数末尾）
                    if (frame.IP >= asyncGeneratorState.Function.Instructions.Count)
                    {
                        completedNormally = true;
                        // 检查是否是yield（状态为Suspended）还是函数结束
                        if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
                        {
                            // 刚刚执行了yield，返回值
                            yielded = true;
                            return asyncGeneratorState.CurrentValue;
                        }
                        else
                        {
                            // 函数正常结束
                            asyncGeneratorState.Complete();
                            return null;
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
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
                    }
                }
            }

            // 函数正常结束
            asyncGeneratorState.Complete();
            completedNormally = true;
            return null;
        }
        finally
        {
            if (recursionState.RecursionUnwind is not null)
            {
                if (completedNormally && recursionState.RecursionCleanupDepth == 0)
                {
                    recursionState.RecursionUnwind = null;
                }
                else if (!completedNormally)
                {
                    ExecuteRecursionFinallysSafely(frame, asyncGeneratorState.Function);
                }
            }
            if (!yielded)
                ExecuteDefers(frame);
            CallStack.Pop();

            // 还原调用方的求值栈
            Stack.RestoreFromBottom(callerStack);
        }
    }

    /// <summary>
    /// 异步生成器恢复的异步接口（当前实现同步完成，见 <see cref="ResumeAsyncGenerator"/>）。
    /// </summary>
    /// <remarks>
    /// 返回的 <see cref="Task"/> 在调用时即已完成，因此调用方 <c>await</c> 之后仍在同一线程上继续执行。
    /// </remarks>
    public Task<LangValueType?> ResumeAsyncGeneratorAsync(int asyncGeneratorId,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ResumeAsyncGenerator(asyncGeneratorId, cancellationToken));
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
            case OpCode.Await:
            case OpCode.AwaitUncancellable:
            {
                // 从栈中弹出 TaskLangValue (或 Task ID)
                var value = Stack.PopObject();

                TaskLangValue taskLangValue;
                if (value is TaskLangValue t)
                {
                    taskLangValue = t;
                }
                else if (value is int taskId)
                {
                    taskLangValue = GetTask(taskId);
                }
                else
                {
                    throw new TypeError(GetPosition(instruction),
                        $"await 只能用于 Task，但得到 {GetValueTypeName(value)}");
                }

                // 阻塞等待，保持在当前线程上（见 ResumeAsyncGenerator 的线程说明）
                var result = taskLangValue.Await();

                // 将结果压入栈（还原成栈上的原生表示）
                Stack.PushObject(UnwrapToVmValue(result));
            }
                break;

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
                        var stackArray = Stack.ToObjectArrayTopToBottom();
                        var stackCopy = new Stack<LangValueType>();
                        foreach (var item in stackArray.Reverse())
                        {
                            if (item is LangValueType langValue)
                                stackCopy.Push(langValue);
                        }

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

        asyncGeneratorState.Status = GeneratorStatus.NotStarted;
        asyncGeneratorState.InstructionPointer = 0;
        asyncGeneratorState.Locals = new object?[asyncGeneratorState.Function.LocalCount];
        asyncGeneratorState.Stack = new Stack<LangValueType>();
        asyncGeneratorState.CurrentValue = null;
        asyncGeneratorState.PendingTask = null;
        asyncGeneratorState.DeferredActions = null;
        asyncGeneratorState.DeferredStarts = null;

        return cleanupError;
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
}
