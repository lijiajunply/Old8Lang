using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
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
        var alreadyExecuted = frame.InlineExecutedFinallyStarts;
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
            if (alreadyExecuted is not null && alreadyExecuted.Contains(entry.FinallyStart)) continue;

            state.RecursionUnwind = null;
            try
            {
                var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                if (outcome == FinallyBodyOutcome.Transferred) return;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                state.RecursionUnwind = null;
                context.PendingCleanupException = ex;
                frame.IP = originalIP;
                frame.InlineFinallyExceptionIP = originalInlineExceptionIP;
            }
        }
    }
}
