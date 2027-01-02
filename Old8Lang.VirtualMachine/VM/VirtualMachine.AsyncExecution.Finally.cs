using Old8Lang.AST.Expression;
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
    private sealed class PendingReturnBox
    {
        public PendingReturnState State;
    }

    private readonly record struct ExceptionDispatchResult(bool Handled, Exception Exception);

    private readonly record struct JumpAsyncResult(JumpUnwindOutcome Outcome, int Target, PendingReturnState Pending);

    /// <summary>
    /// 异步执行上下文下的单条指令入口：await 与控制流/抛错走真异步路径，
    /// 保证 try/finally 中出现的 await 不会被同步阻塞等待。
    /// </summary>
    private ValueTask ExecuteInstructionAsync(Instruction instruction, CallFrame frame, CancellationToken cancellationToken)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Await:
            case OpCode.AwaitUncancellable:
                return new ValueTask(ExecuteAwaitAsync(instruction, frame, cancellationToken));
            case OpCode.Return:
                return new ValueTask(ExecuteReturnAsync(instruction, frame, cancellationToken));
            case OpCode.ReturnVoid:
                return new ValueTask(ExecuteReturnVoidAsync(frame, cancellationToken));
            case OpCode.Jump:
                return new ValueTask(ExecuteJumpAsync(instruction, frame, cancellationToken));
            case OpCode.Throw:
                return new ValueTask(ExecuteThrowAsync(instruction, frame, cancellationToken));
            default:
                // 普通指令不能在独立 async 方法里执行：ExecutionContext 的写回会丢失，
                // 导致错误处理器栈或时钟覆盖等 AsyncLocal 状态在下一帧指令失效。
                ExecuteInstruction(instruction, frame);
                return ValueTask.CompletedTask;
        }
    }

    private async Task ExecuteReturnAsync(Instruction instruction, CallFrame frame, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(frame.Function.ReturnType) && frame.Function.ReturnType != "void")
        {
            var returnValue = Stack.Count > 0 ? Stack.Peek() : VmValue.Null;
            var checkedValue = CheckReturnValueType(frame.Function, instruction, returnValue,
                ResolveFrameBytecodeFile(frame));
            if (Stack.Count > 0 && !checkedValue.Equals(returnValue))
            {
                Stack.PopDiscard();
                Stack.Push(checkedValue);
            }
        }

        var box = new PendingReturnBox { State = new PendingReturnState { HasValue = true, Value = Stack.Pop() } };
        if (frame.Function.ExceptionTable.Count > 0 &&
            !await ExecuteFinallyBlocksForReturnAsync(frame, frame.Function, box, cancellationToken).ConfigureAwait(false))
            return;

        if (box.State.HasValue)
            Stack.Push(box.State.Value);
        frame.LeftReturnValue = box.State.HasValue;
        frame.IP = frame.Function.Instructions.Count;
    }

    private async Task ExecuteReturnVoidAsync(CallFrame frame, CancellationToken cancellationToken)
    {
        var box = new PendingReturnBox { State = new PendingReturnState { HasValue = false, Value = VmValue.Null } };
        if (frame.Function.ExceptionTable.Count > 0 &&
            !await ExecuteFinallyBlocksForReturnAsync(frame, frame.Function, box, cancellationToken).ConfigureAwait(false))
            return;

        if (box.State.HasValue)
            Stack.Push(box.State.Value);
        frame.LeftReturnValue = box.State.HasValue;
        frame.IP = frame.Function.Instructions.Count;
    }

    private async Task ExecuteJumpAsync(Instruction instruction, CallFrame frame, CancellationToken cancellationToken)
    {
        var jumpTarget = instruction.IntOperand;
        var finallyCache = GetJumpFinallyUnwindCache(frame.Function, instruction, frame.IP - 1);
        if (finallyCache.Entries.Length > 0 && JumpLeavesFinallyRegion(finallyCache, jumpTarget))
        {
            var outcome = await ExecuteFinallysForJumpAsync(frame, frame.Function, finallyCache, jumpTarget,
                cancellationToken).ConfigureAwait(false);
            if (outcome.Outcome == JumpUnwindOutcome.Return)
            {
                if (outcome.Pending.HasValue)
                    Stack.Push(outcome.Pending.Value);
                frame.LeftReturnValue = outcome.Pending.HasValue;
                frame.IP = frame.Function.Instructions.Count;
                return;
            }

            if (outcome.Outcome == JumpUnwindOutcome.Transferred)
                return;
            jumpTarget = outcome.Target;
        }

        frame.IP = jumpTarget;
    }

    private async Task ExecuteThrowAsync(Instruction instruction, CallFrame frame, CancellationToken cancellationToken)
    {
        var exceptionValue = Stack.Pop();
        NoteThrowPosition(exceptionValue, instruction);
        MaybePauseOnException(exceptionValue, frame, instruction);
        if (await TryHandleExceptionInlineAsync(exceptionValue, frame, frame.Function, cancellationToken).ConfigureAwait(false))
            return;
        throw CreateVmException(exceptionValue);
    }

    private async Task<bool> ExecuteFinallyBlocksForReturnAsync(CallFrame frame, FunctionMetadata function,
        PendingReturnBox box, CancellationToken cancellationToken)
    {
        if (function.ExceptionTable.Count == 0)
            return true;

        var executed = new HashSet<int>();
        return await UnwindFinallysForReturnAsync(frame, function, frame.IP - 1, box, executed, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> UnwindFinallysForReturnAsync(CallFrame frame, FunctionMetadata function, int fromIP,
        PendingReturnBox box, HashSet<int> executed, CancellationToken cancellationToken)
    {
        var candidates = function.GetExceptionDispatchCandidates(fromIP);
        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            if ((!candidate.InTryBlock && !candidate.InCatchBlock) || entry.FinallyStart < 0)
                continue;
            if (!executed.Add(entry.FinallyStart))
                continue;

            var outcome = await ExecuteFinallyBodyForReturnAsync(frame, function, entry.FinallyStart,
                entry.FinallyEnd, box, executed, cancellationToken).ConfigureAwait(false);
            if (outcome == FinallyBodyOutcome.Transferred)
                return false;
        }

        return true;
    }

    private async Task<FinallyBodyOutcome> ExecuteFinallyBodyForReturnAsync(CallFrame frame, FunctionMetadata function,
        int finallyStart, int finallyEnd, PendingReturnBox box, HashSet<int> executed,
        CancellationToken cancellationToken)
    {
        var savedIP = frame.IP;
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
                        frame.IP = instructionIP + 1;
                        var newValue = Stack.Pop();
                        newValue = CheckReturnValueType(function, instruction, newValue, ResolveFrameBytecodeFile(frame));
                        box.State = new PendingReturnState { HasValue = true, Value = newValue };
                        if (!await UnwindFinallysForReturnAsync(frame, function, instructionIP, box, executed,
                                cancellationToken).ConfigureAwait(false))
                            return FinallyBodyOutcome.Transferred;
                        frame.IP = savedIP;
                        return FinallyBodyOutcome.Completed;
                    }
                    case OpCode.ReturnVoid:
                    {
                        frame.IP = instructionIP + 1;
                        box.State = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                        if (!await UnwindFinallysForReturnAsync(frame, function, instructionIP, box, executed,
                                cancellationToken).ConfigureAwait(false))
                            return FinallyBodyOutcome.Transferred;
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
                            box.State = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                            return FinallyBodyOutcome.Transferred;
                        }

                        box.State = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                        throw CreateVmException(exceptionValue);
                    }
                    case OpCode.Jump:
                    {
                        frame.IP = instructionIP + 1;
                        var innerTarget = instruction.IntOperand;
                        var innerCache = GetJumpFinallyUnwindCache(function, instruction, instructionIP);
                        if (innerCache.Entries.Length > 0)
                        {
                            var innerOutcome = await UnwindFinallysForJumpCoreAsync(frame, function,
                                innerCache.Entries, innerTarget, box, executed, cancellationToken).ConfigureAwait(false);
                            if (innerOutcome.Outcome == JumpUnwindOutcome.Transferred)
                                return FinallyBodyOutcome.Transferred;
                            if (innerOutcome.Outcome == JumpUnwindOutcome.Return)
                            {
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

                        // finally 内的 break/continue 不覆盖待返回状态。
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

    private async Task<JumpAsyncResult> ExecuteFinallysForJumpAsync(CallFrame frame, FunctionMetadata function,
        JumpFinallyUnwindCache cache, int target, CancellationToken cancellationToken,
        HashSet<int>? executed = null)
    {
        var box = new PendingReturnBox();
        if (cache.Entries.Length == 0)
            return new JumpAsyncResult(JumpUnwindOutcome.Jump, target, box.State);

        executed ??= new HashSet<int>();
        return await UnwindFinallysForJumpCoreAsync(frame, function, cache.Entries, target, box, executed,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<JumpAsyncResult> UnwindFinallysForJumpCoreAsync(CallFrame frame, FunctionMetadata function,
        ExceptionTableEntry[] entries, int target, PendingReturnBox box, HashSet<int> executed,
        CancellationToken cancellationToken)
    {
        foreach (var entry in entries)
        {
            if (target >= entry.TryStart && target < entry.FinallyEnd)
                continue;
            if (!executed.Add(entry.FinallyStart))
                continue;

            var outcome = await ExecuteFinallyBodyForJumpAsync(frame, function, entry, target, box, executed,
                cancellationToken).ConfigureAwait(false);
            if (outcome.Outcome != JumpUnwindOutcome.Jump)
                return outcome;
            target = outcome.Target;
        }

        return new JumpAsyncResult(JumpUnwindOutcome.Jump, target, box.State);
    }

    private async Task<JumpAsyncResult> ExecuteFinallyBodyForJumpAsync(CallFrame frame, FunctionMetadata function,
        ExceptionTableEntry entry, int target, PendingReturnBox box, HashSet<int> executed,
        CancellationToken cancellationToken)
    {
        var finallyStart = entry.FinallyStart;
        var finallyEnd = entry.FinallyEnd;
        var savedIP = frame.IP;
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
                        frame.IP = instructionIP + 1;
                        var newValue = Stack.Pop();
                        newValue = CheckReturnValueType(function, instruction, newValue,
                            ResolveFrameBytecodeFile(frame));
                        box.State = new PendingReturnState { HasValue = true, Value = newValue };
                        if (!await UnwindFinallysForReturnAsync(frame, function, instructionIP, box, executed,
                                cancellationToken).ConfigureAwait(false))
                            return new JumpAsyncResult(JumpUnwindOutcome.Transferred, target, box.State);
                        frame.IP = savedIP;
                        return new JumpAsyncResult(JumpUnwindOutcome.Return, target, box.State);
                    }
                    case OpCode.ReturnVoid:
                    {
                        frame.IP = instructionIP + 1;
                        box.State = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                        if (!await UnwindFinallysForReturnAsync(frame, function, instructionIP, box, executed,
                                cancellationToken).ConfigureAwait(false))
                            return new JumpAsyncResult(JumpUnwindOutcome.Transferred, target, box.State);
                        frame.IP = savedIP;
                        return new JumpAsyncResult(JumpUnwindOutcome.Return, target, box.State);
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
                            return new JumpAsyncResult(JumpUnwindOutcome.Transferred, target, box.State);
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
                            var innerOutcome = await UnwindFinallysForJumpCoreAsync(frame, function,
                                innerCache.Entries, innerTarget, box, executed, cancellationToken).ConfigureAwait(false);
                            if (innerOutcome.Outcome != JumpUnwindOutcome.Jump)
                            {
                                if (innerOutcome.Outcome == JumpUnwindOutcome.Return)
                                    frame.IP = savedIP;
                                return innerOutcome;
                            }
                            innerTarget = innerOutcome.Target;
                        }

                        if (innerTarget >= finallyStart && innerTarget < finallyEnd)
                        {
                            frame.IP = innerTarget;
                            continue;
                        }

                        frame.IP = savedIP;
                        return new JumpAsyncResult(JumpUnwindOutcome.Jump, innerTarget, box.State);
                    }
                    default:
                        frame.IP = instructionIP + 1;
                        await ExecuteInstructionAsync(instruction, frame, cancellationToken).ConfigureAwait(false);
                        await AwaitPendingHostTaskAsync().ConfigureAwait(false);
                        break;
                }
            }

            frame.IP = savedIP;
            return new JumpAsyncResult(JumpUnwindOutcome.Jump, target, box.State);
        }
        catch
        {
            NativeCalls.TryTakePendingHostTask(out _);
            frame.InlineFinallyExceptionIP ??= frame.IP;
            throw;
        }
    }
}
