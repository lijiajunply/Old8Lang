using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Runtime;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private bool _asyncExecutionMode;

    /// <summary>当前虚拟机是否处于真异步执行路径。</summary>
    internal bool IsAsyncExecutionMode => _asyncExecutionMode;

    /// <summary>
    /// 当前调用是否位于真异步帧循环中：只有异步帧本身可以挂起宿主异步任务，
    /// 同步函数与同步重入回调内的 Gui.Run 必须拒绝而不是留下孤儿挂起任务。
    /// </summary>
    internal bool CanSuspendForHostTask
    {
        get
        {
            if (!_asyncExecutionMode) return false;
            var callStack = GetThreadState().CallStack;
            return callStack.Count > 0 && callStack.Peek().IsAsyncExecutionFrame;
        }
    }

    /// <summary>异步任务启动策略；单线程 WASM 宿主注入协作调度器。</summary>
    public IAsyncTaskScheduler AsyncTaskScheduler { get; set; } = DefaultAsyncTaskScheduler.Instance;

    /// <summary>
    /// 真异步执行字节码：await 未完成任务时把控制权交还宿主事件循环，不阻塞线程。
    /// </summary>
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        var previousVM = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        var previousAsyncState = _asyncExecutionState.Value;
        var previousStructuredCancellationToken = StructuredCancellationToken;
        _asyncExecutionState.Value = new ThreadExecutionState();
        _asyncExecutionMode = true;
        StructuredCancellationToken = cancellationToken;
        using var errorScope = LangErrorRuntime.BeginHostScope();
        using var nativeCallContextScope = NativeCallContext.Push(NativeCalls);
        try
        {
            if (_bytecodeFile.TypeAliases is { Count: > 0 } aliases)
                Old8Lang.TypeSystem.TypeAliasRuntime.ImportAliases(aliases);

            if (_bytecodeFile.EntryPointIndex < 0 || _bytecodeFile.EntryPointIndex >= _bytecodeFile.Functions.Count)
                throw new Exception("无效的入口点索引");

            var entryFunction = _bytecodeFile.Functions[_bytecodeFile.EntryPointIndex];
            await ExecuteEntryAsync(entryFunction, cancellationToken).ConfigureAwait(false);
        }
        catch (LangThrownException thrown) when (previousVM is null && IsRawPayload(thrown))
        {
            throw new Old8Exception(RuntimeError.ErrorCode, thrown.Message,
                thrown.Diagnostic?.Record?.Position ?? new SourcePosition(), innerException: thrown);
        }
        finally
        {
            StructuredCancellationToken = previousStructuredCancellationToken;
            _asyncExecutionState.Value = previousAsyncState;
            VMContext.CurrentVM = previousVM;
            _asyncExecutionMode = false;
            NativeCalls.TryTakePendingHostTask(out _);
        }
    }

    private async Task ExecuteEntryAsync(FunctionMetadata function, CancellationToken cancellationToken)
    {
        var frame = CreateAsyncFrame(function, [], null, null);
        await ExecuteFrameAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    private CallFrame CreateAsyncFrame(FunctionMetadata function, object?[] arguments,
        ClosureEnvironment? closureEnvironment, ConstantPool? closureConstantPool)
    {
        var resolvedPool = ResolveConstantPool(function, closureConstantPool);
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition(),
            closureEnvironment, resolvedPool);
        var locals = new VmValue[function.LocalCount];
        for (var i = 0; i < processedArguments.Length && i < locals.Length; i++)
            locals[i] = VmValue.FromObject(processedArguments[i]);
        return new CallFrame(function, locals, function.LocalCount, usesPooledLocals: false)
        {
            Arguments = processedArguments,
            ConstantPool = resolvedPool,
            ClosureEnvironment = closureEnvironment,
            DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool)
        };
    }

    private async Task ExecuteFrameAsync(CallFrame frame, CancellationToken cancellationToken)
    {
        ResetStaleRecursionUnwindState();
        var recursionState = GetThreadState();
        using var functionScope = LangErrorRuntime.BeginFunctionScope();
        var stack = Stack;
        var callStack = CallStack;
        using var rootFrameProvider = callStack.Count == 0
            ? Old8Exception.PushExternalFrameProvider(SnapshotActiveCallStack)
            : null;
        callStack.Push(frame);
        frame.IsAsyncExecutionFrame = true;
        frame.OperandStackBase = stack.Count;
        frame.ErrorHandlerDepthBase = LangErrorRuntime.GetHandlerDepth();
        if (_toolingEnabled) OnFrameEnter(frame);
        var contractFunction = frame.Function;
        var hasContracts = contractFunction.Contract is not null || contractFunction.OwnerContract is not null;
        var completedNormally = false;
        try
        {
            if (!HasVmStackSpaceForCall()) ThrowRecursionError(frame.Function);
            if (hasContracts) RunFunctionEntryContracts(frame);

            await ExecuteFrameLoopAsync(frame, stack, cancellationToken).ConfigureAwait(false);
            if (!frame.LeftReturnValue)
                stack.PushRef(VoidLangValue.Instance);
            completedNormally = true;
        }
        finally
        {
            frame.AbortAllObjectInitializations();
            Exception? pendingCleanupException = null;
            try
            {
                if (!completedNormally && recursionState.RecursionUnwind is not null)
                    ExecuteRecursionFinallysSafely(frame, frame.Function);
                if (frame.HasDeferredInstructions)
                    ExecuteDefers(frame);
                if (completedNormally && hasContracts)
                    RunFunctionExitContracts(frame, stack);
                if (completedNormally && recursionState.RecursionCleanupDepth == 0)
                    recursionState.RecursionUnwind = null;
            }
            finally
            {
                LangErrorRuntime.TrimHandlers(frame.ErrorHandlerDepthBase);
                if (_toolingEnabled) OnFrameExit(frame);
                frame.IsAsyncExecutionFrame = false;
                callStack.Pop();
                NativeCalls.TryTakePendingHostTask(out _);
                if (callStack.Count == 0)
                {
                    pendingCleanupException = recursionState.RecursionUnwind?.PendingCleanupException;
                    recursionState.RecursionUnwind = null;
                }
            }

            if (pendingCleanupException is not null)
                ExceptionDispatchInfo.Capture(pendingCleanupException).Throw();
        }
    }

    private async Task ExecuteFrameLoopAsync(CallFrame frame, VmStack stack, CancellationToken cancellationToken)
    {
        var function = frame.Function;
        var instructions = function.GetInstructionArray();
        var count = instructions.Length;
        while (frame.IP < count)
        {
            var ip = frame.IP;
            try
            {
                while ((uint)ip < (uint)count)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var instruction = instructions[ip++];
                    frame.IP = ip;
                    if (_toolingEnabled)
                    {
                        ProbeInstruction(instruction, frame);
                        ip = frame.IP;
                    }

                    await ExecuteInstructionAsync(instruction, frame, cancellationToken).ConfigureAwait(false);
                    await AwaitPendingHostTaskAsync().ConfigureAwait(false);
                    ip = frame.IP;
                }
            }
            catch (Exception ex) when (ex is not RecursionError ||
                                       HasRecursionLanguageCatch(function, (frame.InlineFinallyExceptionIP ?? ip) - 1))
            {
                NativeCalls.TryTakePendingHostTask(out _);
                var currentException = ex;
                var firstDispatch = true;
                while (true)
                {
                    var state = GetThreadState();
                    if (currentException is not RecursionError && state.RecursionUnwind is not null &&
                        state.RecursionCleanupDepth == 0)
                        state.RecursionUnwind = null;

                    if (firstDispatch)
                    {
                        if (frame.InlineFinallyExceptionIP is { } inlineExceptionIP)
                        {
                            frame.InlineFinallyExceptionIP = null;
                            frame.IP = inlineExceptionIP;
                        }
                        else
                        {
                            frame.IP = ip;
                        }

                        firstDispatch = false;
                    }
                    else if (frame.InlineFinallyExceptionIP is { } redispatchIP)
                    {
                        frame.InlineFinallyExceptionIP = null;
                        frame.IP = redispatchIP;
                    }

                    var instructionIndex = Math.Clamp(frame.IP - 1, 0, Math.Max(0, count - 1));
                    var instruction = count > 0 ? instructions[instructionIndex] : new Instruction(OpCode.Nop);
                    if (currentException is DivideByZeroException)
                        currentException = new ZeroDivisionError(GetPosition(instruction));
                    if (currentException is InvalidOperationException { Message: "Stack empty." })
                        throw new StateError(GetPosition(instruction),
                            $"求值栈为空：指令 {instruction.OpCode} 需要从栈上取值，但栈是空的" +
                            $"（所在函数 '{function.Name}'，指令位置 {instructionIndex}）。");

                    ExceptionDispatchResult dispatch;
                    try
                    {
                        dispatch = await HandleExceptionAsync(currentException, frame, function, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception rethrown) when (
                        rethrown is not (OutOfMemoryException or StackOverflowException or AccessViolationException)
                        && (rethrown is not RecursionError ||
                            HasRecursionLanguageCatch(function, (frame.InlineFinallyExceptionIP ?? frame.IP) - 1)))
                    {
                        // finally 中抛出的新异常回到本帧重新分派，外层 catch 才能接管。
                        currentException = rethrown;
                        continue;
                    }

                    if (!dispatch.Handled)
                        ExceptionDispatchInfo.Capture(dispatch.Exception).Throw();
                    break;
                }
            }
            finally
            {
                var state = GetThreadState();
                if (state.RecursionUnwind is not null && frame.InlineFinallyExceptionIP is null)
                    frame.IP = ip;
            }
        }
    }

    private async Task AwaitPendingHostTaskAsync()
    {
        if (!NativeCalls.TryTakePendingHostTask(out var hostTask) || hostTask is null)
            return;

        await hostTask.ConfigureAwait(false);
    }

    private async Task ExecuteAwaitAsync(Instruction instruction, CallFrame frame, CancellationToken cancellationToken)
    {
        var value = Stack.PopObject();
        var ignoreCancellation = instruction.OpCode == OpCode.AwaitUncancellable;
        if (!ignoreCancellation)
            cancellationToken.ThrowIfCancellationRequested();

        if (value is TaskLangValue taskValue)
        {
            if (!taskValue.Task.IsCompleted)
                AsyncStartupContext.Signal();
            var waitToken = ignoreCancellation ? CancellationToken.None : cancellationToken;
            try
            {
                var result = await taskValue.AwaitAsync(waitToken).ConfigureAwait(false);
                Stack.PushObject(UnwrapToVmValue(result));
            }
            catch (OperationCanceledException failure) when (taskValue.Task.IsCanceled)
            {
                if (!ignoreCancellation && !frame.Function.IsAsync && !taskValue.IsHostTask &&
                    !taskValue.IsWhenAllComposition)
                    _awaitCatchProjections.GetValue(failure,
                        error => new CustomError(taskValue, error.Message) { AwaitedFailure = error });
                throw;
            }
            catch (Exception failure) when (failure is not (OperationCanceledException or Old8Exception
                                                            or LangThrownException or Runtime.IlSupport.ILanguageThrow))
            {
                if (taskValue.Task.IsCompleted)
                {
                    var projected = taskValue.Await();
                    Stack.PushObject(UnwrapToVmValue(projected));
                    return;
                }

                throw;
            }
        }
        else if (value is Task task)
        {
            if (!task.IsCompleted)
                AsyncStartupContext.Signal();
            try
            {
                if (!ignoreCancellation && cancellationToken.CanBeCanceled)
                    await task.WaitAsync(cancellationToken).ConfigureAwait(false);
                else
                    await task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (Old8Exception or Runtime.IlSupport.ILanguageThrow) &&
                                       (ex is not OperationCanceledException || task.IsCanceled &&
                                           (ignoreCancellation || !cancellationToken.IsCancellationRequested)))
            {
                throw ex is OperationCanceledException && NativeAsyncSequenceRuntime.IsSequenceTask(task)
                    ? new OperationCancelledError(GetPosition(instruction), "await", ex)
                    : HostTaskBridge.TranslateFault(ex, GetPosition(instruction));
            }

            Stack.PushObject(UnwrapToVmValue(HostTaskBridge.ReadResult(task)));
        }
        else
        {
            throw new TypeError(GetPosition(instruction),
                $"await 只能用于 Task 类型，实际类型为 {DescribeValueType(value)}");
        }
    }

    private const int MaxAsyncCallDepth = 512;

    private Task<LangValueType> CreateAsyncFunctionTask(FunctionMetadata function, object?[] args,
        ClosureEnvironment? closureEnvironment, ConstantPool? closureConstantPool)
    {
        _globalsState.IsConcurrent = true;
        var parentDepth = GetThreadState().AsyncCallDepth;
        if (parentDepth >= MaxAsyncCallDepth)
            ThrowRecursionError(function);
        var scopeCancellationToken = StructuredCancellationToken;
        var asyncVm = CreateWorkerVirtualMachine();
        asyncVm._asyncExecutionMode = true;
        asyncVm.AsyncTaskScheduler = AsyncTaskScheduler;
        asyncVm.StructuredCancellationToken = scopeCancellationToken;
        return AsyncTaskScheduler.RunAsync(() => asyncVm.RunAsyncFunctionTaskAsync(function, args,
            closureEnvironment, closureConstantPool, scopeCancellationToken, parentDepth + 1));
    }

    private async Task<LangValueType> RunAsyncFunctionTaskAsync(FunctionMetadata function, object?[] args,
        ClosureEnvironment? closureEnvironment, ConstantPool? closureConstantPool,
        CancellationToken scopeCancellationToken, int asyncCallDepth)
    {
        using var taskTokenScope = StructuredConcurrencyRuntime.EnterTask(scopeCancellationToken);
        using var taskScope = LangErrorRuntime.BeginTaskScope();
        using var inheritedScopeGuard = StructuredConcurrencyRuntime.SuppressInheritedScope();
        using var hostScope = LangErrorRuntime.BeginHostScope();
        using var nativeScope = NativeCallContext.Push(NativeCalls);
        using var outputScope = Output is null ? null : ExecutionOutput.PushOut(Output);
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        var previousAsyncState = _asyncExecutionState.Value;
        _asyncExecutionState.Value = new ThreadExecutionState { AsyncCallDepth = asyncCallDepth };
        try
        {
            var frame = CreateAsyncFrame(function, args, closureEnvironment, closureConstantPool);
            await ExecuteFrameAsync(frame, scopeCancellationToken).ConfigureAwait(false);
            var resultValue = Stack.Count > 0 ? Stack.PopObject() : null;
            return ConvertResultToLangValue(resultValue);
        }
        catch (OperationCanceledException) when (scopeCancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw NormalizeAsyncTaskException(ex);
        }
        finally
        {
            _asyncExecutionState.Value = previousAsyncState;
            VMContext.CurrentVM = previousVm;
        }
    }
}
