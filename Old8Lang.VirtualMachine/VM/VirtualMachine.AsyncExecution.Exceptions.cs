using System;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private async Task<bool> TryHandleExceptionInlineAsync(VmValue exceptionValue, CallFrame frame,
        FunctionMetadata function, CancellationToken cancellationToken)
    {
        if (function.ExceptionTable.Count == 0)
            return false;
        if (LangErrorRuntime.IsInternalControlSignal(exceptionValue.ToObject()))
            return false;

        int exceptionIP = frame.IP - 1;
        var candidates = function.GetExceptionDispatchCandidates(exceptionIP);
        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            bool inTryBlock = candidate.InTryBlock;
            bool inCatchBlock = candidate.InCatchBlock;
            if (!inTryBlock && !inCatchBlock)
                continue;

            if (inCatchBlock && entry.CatchStart >= 0)
                frame.AbortObjectInitializationsInRange(entry.CatchStart, entry.CatchEnd);
            if (inTryBlock)
                frame.AbortObjectInitializationsInRange(entry.TryStart, entry.TryEnd);

            if (inCatchBlock && entry.FinallyStart >= 0)
            {
                RecordInlineExecutedFinally(frame, entry.FinallyStart);
                var outcome = await ExecuteFinallyBlockAsync(frame, function, entry.FinallyStart, entry.FinallyEnd,
                    cancellationToken, frame.InlineExecutedFinallyStarts).ConfigureAwait(false);
                if (outcome == FinallyBodyOutcome.Transferred)
                {
                    frame.InlineExecutedFinallyStarts = null;
                    return true;
                }

                RecordInlineExecutedFinally(frame, entry.FinallyStart);
                continue;
            }

            var entryType = entry.ExceptionType;
            var matchesType = entryType == CatchFilterRuntime.FilterCatchMarker ||
                              string.IsNullOrEmpty(entryType) ||
                              IsExceptionTypeMatch(exceptionValue.ToObject(), entryType,
                                  ResolveFrameBytecodeFile(frame));
            if (inTryBlock && matchesType)
            {
                if (entry.CatchStart >= 0)
                {
                    if (function.IsGenerator && frame.HasDeferredInstructions)
                        ExecuteDefers(frame);
                    frame.InlineExecutedFinallyStarts = null;
                    TruncateOperandStackToFrameBase(frame);
                    if (entry.ExceptionVariable == ExceptionTableEntry.AsyncScopeCatch)
                        Stack.PushObject(new VmException(exceptionValue.ToObject()));
                    else
                        Stack.Push(NormalizeCatchPayload(exceptionValue));
                    frame.IP = entry.CatchStart;
                    return true;
                }

                if (entry.FinallyStart >= 0)
                {
                    RecordInlineExecutedFinally(frame, entry.FinallyStart);
                    var outcome = await ExecuteFinallyBlockAsync(frame, function, entry.FinallyStart,
                        entry.FinallyEnd, cancellationToken, frame.InlineExecutedFinallyStarts).ConfigureAwait(false);
                    if (outcome == FinallyBodyOutcome.Transferred)
                    {
                        frame.InlineExecutedFinallyStarts = null;
                        return true;
                    }

                    RecordInlineExecutedFinally(frame, entry.FinallyStart);
                }
            }
        }

        return false;
    }

    private async Task<ExceptionDispatchResult> HandleExceptionAsync(Exception exception, CallFrame frame,
        FunctionMetadata function, CancellationToken cancellationToken)
    {
        var state = GetThreadState();
        PrepareExceptionForDispatch(ref exception, state);
        if (function.ExceptionTable.Count == 0)
            return new ExceptionDispatchResult(false, exception);

        var exceptionValue = GetExceptionDispatchValue(exception);
        if (LangErrorRuntime.IsInternalControlSignal(exception) ||
            LangErrorRuntime.IsInternalControlSignal(exceptionValue))
            return new ExceptionDispatchResult(false, exception);

        var executedFinallys = frame.InlineExecutedFinallyStarts ?? [];
        frame.InlineExecutedFinallyStarts = null;

        int exceptionIP = frame.IP - 1;
        var candidates = function.GetExceptionDispatchCandidates(exceptionIP);
        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            bool inTryBlock = candidate.InTryBlock;
            bool inCatchBlock = candidate.InCatchBlock;
            if (!inTryBlock && !inCatchBlock)
                continue;
            if (inCatchBlock && entry.CatchStart >= 0)
                frame.AbortObjectInitializationsInRange(entry.CatchStart, entry.CatchEnd);
            if (inTryBlock)
                frame.AbortObjectInitializationsInRange(entry.TryStart, entry.TryEnd);

            if (inCatchBlock && entry.FinallyStart >= 0)
            {
                if (executedFinallys.Contains(entry.FinallyStart))
                    continue;
                executedFinallys.Add(entry.FinallyStart);
                var outcome = await ExecuteFinallyBlockDuringDispatchAsync(frame, function, entry, state,
                    cancellationToken, executedFinallys).ConfigureAwait(false);
                PrepareExceptionForDispatch(ref exception, state);
                exceptionValue = GetExceptionDispatchValue(exception);
                if (outcome == FinallyBodyOutcome.Transferred)
                {
                    frame.InlineExecutedFinallyStarts = null;
                    ClearHandledRecursionUnwind(state, exception);
                    return new ExceptionDispatchResult(true, exception);
                }
                continue;
            }

            var matchesType = entry.ExceptionType == CatchFilterRuntime.FilterCatchMarker
                ? IsFilterCatchableFailure(exception)
                : IsExceptionTypeMatch(exceptionValue, entry.ExceptionType, ResolveFrameBytecodeFile(frame));
            if (!inTryBlock || !matchesType)
                continue;

            if (entry.CatchStart >= 0)
            {
                frame.InlineExecutedFinallyStarts = null;
                frame.InlineFinallyExceptionIP = null;
                TruncateOperandStackToFrameBase(frame);
                Stack.PushObject(entry.ExceptionVariable == ExceptionTableEntry.AsyncScopeCatch
                    ? exception
                    : exceptionValue is NullLangValue ? null : exceptionValue);
                frame.IP = entry.CatchStart;
                ClearHandledRecursionUnwind(state, exception);
                return new ExceptionDispatchResult(true, exception);
            }

            if (entry.FinallyStart < 0 || executedFinallys.Contains(entry.FinallyStart))
                continue;
            executedFinallys.Add(entry.FinallyStart);
            var finallyOutcome = await ExecuteFinallyBlockDuringDispatchAsync(frame, function, entry, state,
                cancellationToken, executedFinallys).ConfigureAwait(false);
            PrepareExceptionForDispatch(ref exception, state);
            exceptionValue = GetExceptionDispatchValue(exception);
            if (finallyOutcome == FinallyBodyOutcome.Transferred)
            {
                frame.InlineExecutedFinallyStarts = null;
                ClearHandledRecursionUnwind(state, exception);
                return new ExceptionDispatchResult(true, exception);
            }
        }

        frame.InlineExecutedFinallyStarts = executedFinallys.Count > 0 ? executedFinallys : null;
        return new ExceptionDispatchResult(false, exception);
    }

    private async Task<FinallyBodyOutcome> ExecuteFinallyBlockDuringDispatchAsync(CallFrame frame,
        FunctionMetadata function, ExceptionTableEntry entry, ThreadExecutionState state,
        CancellationToken cancellationToken, HashSet<int>? executedFinallys = null)
    {
        var context = state.RecursionUnwind;
        if (context is null)
            return await ExecuteFinallyBlockAsync(frame, function, entry.FinallyStart, entry.FinallyEnd,
                cancellationToken, executedFinallys).ConfigureAwait(false);

        var savedIP = frame.IP;
        var savedInlineExceptionIP = frame.InlineFinallyExceptionIP;
        state.RecursionCleanupDepth++;
        state.RecursionUnwind = null;
        try
        {
            return await ExecuteFinallyBlockAsync(frame, function, entry.FinallyStart, entry.FinallyEnd,
                cancellationToken, executedFinallys).ConfigureAwait(false);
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

    private async Task<FinallyBodyOutcome> ExecuteFinallyBlockAsync(CallFrame frame, FunctionMetadata function,
        int finallyStart, int finallyEnd, CancellationToken cancellationToken,
        HashSet<int>? executedFinallys = null)
    {
        int savedIP = frame.IP;
        frame.IP = finallyStart;
        try
        {
            while (frame.IP >= finallyStart && frame.IP < finallyEnd &&
                   frame.IP < function.Instructions.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var instructionIP = frame.IP;
                var instruction = function.Instructions[instructionIP];
                switch (instruction.OpCode)
                {
                    case OpCode.Return:
                    {
                        if (Stack.Count > 0)
                            Stack.Pop();
                        frame.IP = savedIP;
                        return FinallyBodyOutcome.Completed;
                    }
                    case OpCode.ReturnVoid:
                    {
                        frame.IP = savedIP;
                        return FinallyBodyOutcome.Completed;
                    }
                    case OpCode.Throw:
                    {
                        frame.IP = instructionIP + 1;
                        var exceptionValue = Stack.Pop();
                        NoteThrowPosition(exceptionValue, instruction);
                        MaybePauseOnException(exceptionValue, frame, instruction);
                        if (await TryHandleExceptionInlineAsync(exceptionValue, frame, function, cancellationToken)
                                .ConfigureAwait(false))
                        {
                            if (frame.IP >= finallyStart && frame.IP < finallyEnd)
                            {
                                frame.InlineExecutedFinallyStarts = null;
                                continue;
                            }

                            frame.InlineExecutedFinallyStarts = null;
                            return FinallyBodyOutcome.Transferred;
                        }

                        throw CreateVmException(exceptionValue);
                    }
                    case OpCode.Jump:
                    {
                        frame.IP = instructionIP + 1;
                        var innerTarget = instruction.IntOperand;
                        var innerCache = GetJumpFinallyUnwindCache(function, instruction, instructionIP);
                        if (innerCache.Entries.Length > 0)
                        {
                            var innerOutcome = await ExecuteFinallysForJumpAsync(frame, function, innerCache,
                                innerTarget, cancellationToken, executedFinallys).ConfigureAwait(false);
                            if (innerOutcome.Outcome == JumpUnwindOutcome.Transferred)
                                return FinallyBodyOutcome.Transferred;
                            if (innerOutcome.Outcome == JumpUnwindOutcome.Return)
                            {
                                // 异常传播期间 finally 内的 return 不覆盖正在传播的异常。
                                frame.IP = savedIP;
                                return FinallyBodyOutcome.Completed;
                            }

                            innerTarget = innerOutcome.Target;
                        }

                        if (innerTarget >= finallyStart && innerTarget < finallyEnd)
                        {
                            frame.IP = innerTarget;
                            continue;
                        }

                        // 异常传播期间 finally 内的 break/continue 只结束 finally 体。
                        frame.IP = savedIP;
                        return FinallyBodyOutcome.Completed;
                    }
                    default:
                        frame.IP = instructionIP + 1;
                        await ExecuteInstructionAsync(instruction, frame, cancellationToken).ConfigureAwait(false);
                        await AwaitPendingHostTaskAsync().ConfigureAwait(false);
                        break;
                }
            }

            frame.IP = savedIP;
            return FinallyBodyOutcome.Completed;
        }
        catch
        {
            NativeCalls.TryTakePendingHostTask(out _);
            frame.InlineFinallyExceptionIP ??= frame.IP;
            throw;
        }
    }
}
