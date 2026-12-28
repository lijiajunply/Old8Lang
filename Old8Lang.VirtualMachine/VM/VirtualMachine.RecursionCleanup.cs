using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    private static object? GetExceptionDispatchValue(Exception exception) => exception switch
    {
        // 携带原始语言值的抛出载体（异步任务跨线程还原等）按载荷绑定，
        // 与解释器/IL 的 catch 变量口径一致。
        LangThrownException thrown => UnwrapToVmValue(thrown.GetNativePayload()),
        VmException vmException => vmException.Value,
        _ => exception
    };

    /// <summary>
    /// 若当前异常正是递归展开错误且清理阶段留下了替换异常，则先完成替换再匹配处理器。
    /// </summary>
    private static void PrepareExceptionForDispatch(ref Exception exception, ThreadExecutionState state)
    {
        if (exception is RecursionError recursionError &&
            state.RecursionUnwind is { } unwind &&
            ReferenceEquals(unwind.Error, recursionError))
        {
            if (unwind.PendingCleanupException is { } replacement)
            {
                unwind.PendingCleanupException = null;
                exception = replacement;
                state.RecursionUnwind = replacement is RecursionError replacementRecursion
                    ? new RecursionUnwindContext(replacementRecursion)
                    : null;
            }
        }
        else if (exception is not RecursionError && state.RecursionCleanupDepth == 0)
        {
            state.RecursionUnwind = null;
        }
    }

    /// <summary>
    /// 执行当前帧剩余的语言 finally。外层展开上下文在清理期间暂时挂起，
    /// 清理代码内部的 try/catch、嵌套递归错误和普通异常不会污染它。
    /// </summary>
    private void ExecuteRecursionFinallysSafely(CallFrame frame, FunctionMetadata function)
    {
        var state = GetThreadState();
        var context = state.RecursionUnwind;
        if (context is null) return;

        state.RecursionCleanupDepth++;
        state.RecursionUnwind = null;
        try
        {
            ExecuteRecursionFinallys(frame, function, context);
        }
        finally
        {
            state.RecursionCleanupDepth--;
            state.RecursionUnwind = context;
        }
    }

    private static void MergeInlineExecutedFinallys(CallFrame frame, HashSet<int> executed)
    {
        if (frame.InlineExecutedFinallyStarts is { } pending)
            executed.UnionWith(pending);
        frame.InlineExecutedFinallyStarts = null;
    }

    /// <summary>
    /// 按内层到外层执行当前帧尚未运行的 finally；每个 finally 独立捕获清理异常，
    /// 内层清理抛错后仍继续执行外层 finally，后抛出的外层异常覆盖先前的待替换异常。
    /// </summary>
    private void ExecuteRecursionFinallys(CallFrame frame, FunctionMetadata function, RecursionUnwindContext context)
    {
        if (function.ExceptionTable.Count == 0 || frame.IP <= 0) return;
        var exceptionIp = frame.IP - 1;
        if ((uint)exceptionIp >= (uint)function.Instructions.Count) return;

        var originalIP = frame.IP;
        var originalInlineExceptionIP = frame.InlineFinallyExceptionIP;
        var executed = frame.InlineExecutedFinallyStarts is { } existing
            ? new HashSet<int>(existing)
            : [];
        frame.InlineExecutedFinallyStarts = null;
        var state = GetThreadState();

        foreach (var candidate in function.GetExceptionDispatchCandidates(exceptionIp))
        {
            var entry = candidate.Entry;
            if (!candidate.InTryBlock && !candidate.InCatchBlock) continue;
            if (candidate.InCatchBlock && entry.CatchStart >= 0)
                frame.AbortObjectInitializationsInRange(entry.CatchStart, entry.CatchEnd);
            if (candidate.InTryBlock)
                frame.AbortObjectInitializationsInRange(entry.TryStart, entry.TryEnd);
            if (entry.FinallyStart < 0) continue;
            MergeInlineExecutedFinallys(frame, executed);
            if (executed.Contains(entry.FinallyStart)) continue;
            executed.Add(entry.FinallyStart);

            state.RecursionUnwind = null;
            try
            {
                var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                MergeInlineExecutedFinallys(frame, executed);
                if (outcome == FinallyBodyOutcome.Transferred) return;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                MergeInlineExecutedFinallys(frame, executed);
                state.RecursionUnwind = null;
                context.PendingCleanupException = ex;
                frame.IP = originalIP;
                frame.InlineFinallyExceptionIP = originalInlineExceptionIP;
            }
        }
    }

    /// <summary>
    /// 异常分发阶段（HandleException）执行 finally 时也挂起递归展开上下文，
    /// 使 finally 内调用语言函数仍复用栈预留，并把清理异常交给替换规则。
    /// </summary>
    private FinallyBodyOutcome ExecuteFinallyBlockDuringDispatch(
        CallFrame frame, FunctionMetadata function, ExceptionTableEntry entry, ThreadExecutionState state)
    {
        var context = state.RecursionUnwind;
        if (context is null)
            return ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);

        var savedIP = frame.IP;
        var savedInlineExceptionIP = frame.InlineFinallyExceptionIP;
        state.RecursionCleanupDepth++;
        state.RecursionUnwind = null;
        try
        {
            return ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            state.RecursionUnwind = null;
            frame.IP = savedIP;
            frame.InlineFinallyExceptionIP = savedInlineExceptionIP;
            context.PendingCleanupException = ex;
            return FinallyBodyOutcome.Completed;
        }
        finally
        {
            state.RecursionCleanupDepth--;
            state.RecursionUnwind = context;
        }
    }
}
