using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 异步关闭生成器的非阻塞入口：展开挂起点 finally 并移除状态表项。
    /// </summary>
    public async Task<Exception?> CloseAsyncGeneratorAsync(int asyncGeneratorId,
        CancellationToken cancellationToken = default)
    {
        if (!_asyncGenerators.Remove(asyncGeneratorId, out var asyncGeneratorState))
        {
            return null;
        }

        var previousAsyncState = _asyncExecutionState.Value;
        var ownsAsyncState = previousAsyncState is null;
        if (ownsAsyncState) _asyncExecutionState.Value = new ThreadExecutionState();
        var state = GetThreadState();
        var savedOuterUnwind = state.RecursionUnwind;
        Exception? cleanupError = null;
        RecursionUnwindContext? cleanupUnwind = null;
        state.RecursionUnwind = null;
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        try
        {
            if (asyncGeneratorState.Status == GeneratorStatus.Suspended)
            {
                asyncGeneratorState.RestoreState(out var ip, out var locals, out var stack);
                await AbortSuspendedGeneratorAsync(asyncGeneratorState.Function, null, asyncGeneratorId, ip, locals,
                    stack, asyncGeneratorState.ConstantPool, asyncGeneratorState.ClosureEnvironment,
                    asyncGeneratorState.DeferredActions, asyncGeneratorState.DeferredStarts, cancellationToken)
                    .ConfigureAwait(false);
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
            VMContext.CurrentVM = previousVm;
            if (ownsAsyncState) _asyncExecutionState.Value = previousAsyncState;
        }

        state.RecursionUnwind = cleanupError is null
            ? savedOuterUnwind
            : cleanupError is RecursionError recursionError
                ? cleanupUnwind ?? new RecursionUnwindContext(recursionError)
                : null;
        return cleanupError;
    }

    /// <summary>
    /// 在挂起点异步展开异步生成器尚未执行的 finally（内层在外层之前），不阻塞线程。
    /// </summary>
    private async Task AbortSuspendedGeneratorAsync(
        FunctionMetadata function,
        int? generatorId,
        int? asyncGeneratorId,
        int ip,
        object?[] locals,
        VmValue[] stack,
        ConstantPool? constantPool = null,
        ClosureEnvironment? closureEnvironment = null,
        List<object>? deferredActions = null,
        List<int>? deferredStarts = null,
        CancellationToken cancellationToken = default)
    {
        EnsureVmStackSpace(function);

        var frame = new CallFrame(function, function.LocalCount)
        {
            IP = ip,
            GeneratorId = generatorId,
            AsyncGeneratorId = asyncGeneratorId,
            ConstantPool = constantPool ?? _bytecodeFile.ConstantPool,
            ClosureEnvironment = closureEnvironment,
            IsAsyncExecutionFrame = true
        };
        RestoreLocalsFromObjects(locals, frame.Locals);
        frame.RestoreDeferredActions(deferredActions);
        frame.RestoreDeferStarts(deferredStarts);

        var callerStack = Stack.SnapshotBottomToTop();
        Stack.RestoreFromBottom(stack);
        frame.OperandStackBase = 0;

        CallStack.Push(frame);
        try
        {
            try
            {
                var box = new PendingReturnBox
                {
                    State = new PendingReturnState { HasValue = false, Value = VmValue.Null }
                };
                if (function.ExceptionTable.Count > 0)
                {
                    var executed = new HashSet<int>();
                    await UnwindFinallysForReturnAsync(frame, function, Math.Max(0, ip - 1), box, executed,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ExecuteDefers(frame);
            }
        }
        finally
        {
            frame.IsAsyncExecutionFrame = false;
            CallStack.Pop();
            Stack.RestoreFromBottom(callerStack);
        }
    }

}
