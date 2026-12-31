using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Exceptions.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 执行一个 finally 块体并跟踪其控制流：
    /// return 覆盖待返回值（递归展开其内层 finally），throw 取消待返回值并按正常异常分发处理。
    /// </summary>
    private FinallyBodyOutcome ExecuteFinallyBodyForReturn(
        CallFrame frame,
        FunctionMetadata function,
        int finallyStart,
        int finallyEnd,
        ref PendingReturnState state,
        HashSet<int> executed)
    {
        var savedIP = frame.IP;
        frame.IP = finallyStart;

        try
        {
        while (frame.IP < finallyEnd && frame.IP < function.Instructions.Count)
        {
            var instructionIP = frame.IP;
            var instruction = function.Instructions[instructionIP];

            switch (instruction.OpCode)
            {
                case OpCode.Return:
                {
                    frame.IP = instructionIP + 1;
                    var newValue = Stack.Pop();
                    newValue = CheckReturnValueType(function, instruction, newValue, ResolveFrameBytecodeFile(frame));
                    state.HasValue = true;
                    state.Value = newValue;

                    // 该 return 位于 finally 体内，可能还有更内层的 try/finally 包围它
                    if (!UnwindFinallysForReturn(frame, function, instructionIP, ref state, executed))
                    {
                        return FinallyBodyOutcome.Transferred;
                    }

                    frame.IP = savedIP;
                    return FinallyBodyOutcome.Completed;
                }

                case OpCode.ReturnVoid:
                {
                    frame.IP = instructionIP + 1;
                    state.HasValue = false;
                    state.Value = VmValue.Null;

                    if (!UnwindFinallysForReturn(frame, function, instructionIP, ref state, executed))
                    {
                        return FinallyBodyOutcome.Transferred;
                    }

                    frame.IP = savedIP;
                    return FinallyBodyOutcome.Completed;
                }

                case OpCode.Throw:
                {
                    frame.IP = instructionIP + 1;
                    var exceptionValue = Stack.Pop();
                    NoteThrowPosition(exceptionValue, instruction);
                    MaybePauseOnException(exceptionValue, frame, instruction);

                    if (TryHandleExceptionInline(exceptionValue, frame, function))
                    {
                        // 命中的 catch 仍在本 finally 体内：内部自捕获不打断 finally，
                        // 待返回值保持有效，继续在循环里执行内部 catch。
                        if (frame.IP >= finallyStart && frame.IP < finallyEnd)
                        {
                            frame.InlineExecutedFinallyStarts = null;
                            continue;
                        }

                        // 异常逃出了本 finally（被外层 catch 接管）：finally 内 throw 取消待返回值
                        frame.InlineExecutedFinallyStarts = null;
                        state.HasValue = false;
                        state.Value = VmValue.Null;
                        return FinallyBodyOutcome.Transferred;
                    }

                    // 未被处理：异常取代待返回值继续传播
                    state.HasValue = false;
                    state.Value = VmValue.Null;
                    throw CreateVmException(exceptionValue);
                }

                default:
                    frame.IP = instructionIP + 1;
                    // 执行指令（不捕获异常，让finally块中的异常直接抛出）
                    ExecuteInstruction(instruction, frame);
                    break;
            }
        }

        // 恢复IP（虽然可能不需要，因为异常会继续传播）
        frame.IP = savedIP;
        return FinallyBodyOutcome.Completed;
        }
        catch
        {
            // 记录 finally 内真正抛出异常的指令，避免外帧分派退回 return 指令重入同一 catch
            frame.InlineFinallyExceptionIP ??= frame.IP;
            throw;
        }
    }

    /// <summary>
    /// 执行finally块（异常传播路径）。
    /// 与解释器（C# try/finally）语义一致：异常传播期间 finally 内的 return 不会覆盖
    /// 正在传播的异常，这里只丢弃其返回值以保证求值栈平衡；finally 内的 throw 替换原异常。
    /// </summary>
    private FinallyBodyOutcome ExecuteFinallyBlock(CallFrame frame, FunctionMetadata function, int finallyStart, int finallyEnd)
    {
        // 保存当前IP
        int savedIP = frame.IP;

        // 跳转到finally块
        frame.IP = finallyStart;

        try
        {
        while (frame.IP < finallyEnd && frame.IP < function.Instructions.Count)
        {
            var instructionIP = frame.IP;
            var instruction = function.Instructions[instructionIP];

            switch (instruction.OpCode)
            {
                case OpCode.Return:
                {
                    if (Stack.Count > 0)
                    {
                        Stack.Pop();
                    }

                    // 异常传播路径上 finally 内的 return 不覆盖原异常，但会结束 finally 体
                    frame.IP = savedIP;
                    return FinallyBodyOutcome.Completed;
                }

                case OpCode.ReturnVoid:
                {
                    // 同 Return：结束 finally 体，原异常继续传播
                    frame.IP = savedIP;
                    return FinallyBodyOutcome.Completed;
                }

                case OpCode.Throw:
                {
                    frame.IP = instructionIP + 1;
                    var exceptionValue = Stack.Pop();
                    NoteThrowPosition(exceptionValue, instruction);
                    MaybePauseOnException(exceptionValue, frame, instruction);
                    if (TryHandleExceptionInline(exceptionValue, frame, function))
                    {
                        // 命中的 catch 仍在本 finally 体内：内部自捕获，原异常继续传播，继续执行内部 catch
                        if (frame.IP >= finallyStart && frame.IP < finallyEnd)
                        {
                            frame.InlineExecutedFinallyStarts = null;
                            continue;
                        }

                        // 新异常已交由 finally 外的 catch 处理，不再恢复原 IP
                        frame.InlineExecutedFinallyStarts = null;
                        return FinallyBodyOutcome.Transferred;
                    }

                    throw CreateVmException(exceptionValue);
                }

                default:
                    frame.IP = instructionIP + 1;
                    // 执行指令（不捕获异常，让finally块中的异常直接抛出）
                    ExecuteInstruction(instruction, frame);
                    break;
            }
        }

        // 恢复IP（虽然可能不需要，因为异常会继续传播）
        frame.IP = savedIP;
        return FinallyBodyOutcome.Completed;
        }
        catch
        {
            frame.InlineFinallyExceptionIP ??= frame.IP;
            throw;
        }
    }

    /// <summary>break/continue（编译为 Jump）展开 finally 之后的去向。</summary>
    private enum JumpUnwindOutcome
    {
        /// <summary>跳转照常执行（所需 finally 已展开）</summary>
        Jump,

        /// <summary>finally 内的 return 覆盖了本次跳转，调用方应以 pending 结束当前函数</summary>
        Return,

        /// <summary>finally 内的 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块</summary>
        Transferred
    }

    /// <summary>
    /// 取该跳转指令的 finally 展开缓存（首次访问时扫描异常表，之后复用）。
    /// 缓存挂在 <see cref="Instruction.InlineCache"/> 上，避免循环体内的跳转反复扫描异常表。
    /// </summary>
    private static JumpFinallyUnwindCache GetJumpFinallyUnwindCache(
        FunctionMetadata function,
        Instruction instruction,
        int fromIP)
    {
        if (function.ExceptionTable.Count == 0)
        {
            return JumpFinallyUnwindCache.None;
        }

        if (instruction.InlineCache is JumpFinallyUnwindCache cache)
        {
            return cache;
        }

        cache = BuildJumpFinallyUnwindCache(function, fromIP);
        instruction.InlineCache = cache;
        return cache;
    }

    /// <summary>判断该跳转是否会离开缓存中任一带 finally 的保护区。</summary>
    private static bool JumpLeavesFinallyRegion(JumpFinallyUnwindCache cache, int target)
    {
        var entries = cache.Entries;
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            // 目标仍在该 try/catch/finally 区域内：没有离开保护区，不需要展开
            if (target < entry.TryStart || target >= entry.FinallyEnd)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 收集某条指令所在 try/catch 区域中带 finally 的异常表条目（异常表顺序即内层到外层）。
    /// </summary>
    private static JumpFinallyUnwindCache BuildJumpFinallyUnwindCache(FunctionMetadata function, int fromIP)
    {
        var candidates = function.GetExceptionDispatchCandidates(fromIP);
        if (candidates.Length == 0)
        {
            return JumpFinallyUnwindCache.None;
        }

        var entries = new List<ExceptionTableEntry>(candidates.Length);
        foreach (var candidate in candidates)
        {
            if ((!candidate.InTryBlock && !candidate.InCatchBlock) || candidate.Entry.FinallyStart < 0)
            {
                continue;
            }

            entries.Add(candidate.Entry);
        }

        return entries.Count == 0 ? JumpFinallyUnwindCache.None : new JumpFinallyUnwindCache([.. entries]);
    }

    /// <summary>
    /// break/continue（编译为 Jump）离开 try/catch 区域前派发尚未执行的 finally 块（内层优先），
    /// 与 return/throw 的展开路径保持一致：finally 内的 return 覆盖本次跳转，throw 取代本次跳转。
    /// </summary>
    /// <returns>
    /// <see cref="JumpUnwindOutcome.Jump"/>：按 <paramref name="target"/> 继续跳转；
    /// <see cref="JumpUnwindOutcome.Return"/>：应以 <paramref name="pending"/> 结束当前函数；
    /// <see cref="JumpUnwindOutcome.Transferred"/>：finally 内的 throw 已被本帧 catch 接管，frame.IP 已改指 catch 块。
    /// </returns>
    private JumpUnwindOutcome ExecuteFinallysForJump(
        CallFrame frame,
        FunctionMetadata function,
        JumpFinallyUnwindCache cache,
        ref int target,
        out PendingReturnState pending)
    {
        pending = new PendingReturnState { HasValue = false, Value = VmValue.Null };
        if (cache.Entries.Length == 0)
        {
            return JumpUnwindOutcome.Jump;
        }

        // 已执行过的 finally 起点：finally 体内嵌套跳转/return 递归展开时，
        // 外层 finally 会先被内层递归执行一次，外层循环必须跳过，避免重复执行
        var executed = new HashSet<int>();
        return UnwindFinallysForJumpCore(frame, function, cache.Entries, ref target, ref pending, executed);
    }

    private JumpUnwindOutcome UnwindFinallysForJumpCore(
        CallFrame frame,
        FunctionMetadata function,
        ExceptionTableEntry[] entries,
        ref int target,
        ref PendingReturnState pending,
        HashSet<int> executed)
    {
        foreach (var entry in entries)
        {
            // 目标仍在本 try/catch/finally 区域内：没有离开保护区，不展开
            if (target >= entry.TryStart && target < entry.FinallyEnd)
            {
                continue;
            }

            if (!executed.Add(entry.FinallyStart))
            {
                continue;
            }

            var outcome = ExecuteFinallyBodyForJump(frame, function, entry, ref target, ref pending, executed);
            if (outcome != JumpUnwindOutcome.Jump)
            {
                return outcome;
            }
        }

        return JumpUnwindOutcome.Jump;
    }

    /// <summary>
    /// 执行一个 finally 块体（break/continue 展开路径），跟踪其内部的控制流：
    /// return 覆盖待跳转状态（并递归展开其外层 finally），throw 按正常异常分发处理，
    /// 嵌套的 break/continue 以自身目标覆盖原目标。
    /// </summary>
    private JumpUnwindOutcome ExecuteFinallyBodyForJump(
        CallFrame frame,
        FunctionMetadata function,
        ExceptionTableEntry entry,
        ref int target,
        ref PendingReturnState pending,
        HashSet<int> executed)
    {
        var finallyStart = entry.FinallyStart;
        var finallyEnd = entry.FinallyEnd;
        var savedIP = frame.IP;
        frame.IP = finallyStart;

        try
        {
        while (frame.IP < finallyEnd && frame.IP < function.Instructions.Count)
        {
            var instructionIP = frame.IP;
            var instruction = function.Instructions[instructionIP];

            switch (instruction.OpCode)
            {
                case OpCode.Return:
                {
                    frame.IP = instructionIP + 1;
                    var newValue = Stack.Pop();
                    newValue = CheckReturnValueType(function, instruction, newValue, ResolveFrameBytecodeFile(frame));
                    pending.HasValue = true;
                    pending.Value = newValue;

                    if (!UnwindFinallysForReturn(frame, function, instructionIP, ref pending, executed))
                    {
                        return JumpUnwindOutcome.Transferred;
                    }

                    frame.IP = savedIP;
                    return JumpUnwindOutcome.Return;
                }

                case OpCode.ReturnVoid:
                {
                    frame.IP = instructionIP + 1;
                    pending.HasValue = false;
                    pending.Value = VmValue.Null;

                    if (!UnwindFinallysForReturn(frame, function, instructionIP, ref pending, executed))
                    {
                        return JumpUnwindOutcome.Transferred;
                    }

                    frame.IP = savedIP;
                    return JumpUnwindOutcome.Return;
                }

                case OpCode.Throw:
                {
                    frame.IP = instructionIP + 1;
                    var exceptionValue = Stack.Pop();
                    NoteThrowPosition(exceptionValue, instruction);
                    MaybePauseOnException(exceptionValue, frame, instruction);

                    if (TryHandleExceptionInline(exceptionValue, frame, function))
                    {
                        // 命中的 catch 仍在本 finally 体内：内部自捕获，继续执行 finally
                        if (frame.IP >= finallyStart && frame.IP < finallyEnd)
                        {
                            frame.InlineExecutedFinallyStarts = null;
                            continue;
                        }

                        // 异常逃出了本 finally（被外层 catch 接管）：不再恢复原 IP
                        frame.InlineExecutedFinallyStarts = null;
                        return JumpUnwindOutcome.Transferred;
                    }

                    // 未被处理：异常取代本次跳转继续传播
                    throw CreateVmException(exceptionValue);
                }

                case OpCode.Jump:
                {
                    // finally 体内的 break/continue：先按新目标展开更外层 finally，
                    // 再用新目标覆盖本次跳转（共享 executed，避免重复执行外层 finally）
                    frame.IP = instructionIP + 1;
                    var innerTarget = instruction.IntOperand;
                    var innerCache = GetJumpFinallyUnwindCache(function, instruction, instructionIP);
                    if (innerCache.Entries.Length > 0)
                    {
                        var innerOutcome = UnwindFinallysForJumpCore(
                            frame, function, innerCache.Entries, ref innerTarget, ref pending, executed);
                        if (innerOutcome != JumpUnwindOutcome.Jump)
                        {
                            frame.IP = savedIP;
                            return innerOutcome;
                        }
                    }

                    if (innerTarget >= finallyStart && innerTarget < finallyEnd)
                    {
                        // 新目标仍在本 finally 内（例如 finally 体内的循环）
                        frame.IP = innerTarget;
                        continue;
                    }

                    frame.IP = savedIP;
                    target = innerTarget;
                    return JumpUnwindOutcome.Jump;
                }

                default:
                    frame.IP = instructionIP + 1;
                    // 执行指令（不捕获异常，让finally块中的异常直接抛出）
                    ExecuteInstruction(instruction, frame);
                    break;
            }
        }

        frame.IP = savedIP;
        return JumpUnwindOutcome.Jump;
        }
        catch
        {
            frame.InlineFinallyExceptionIP ??= frame.IP;
            throw;
        }
    }

    /// <summary>
    /// 校验 return 值是否匹配函数声明的返回类型（快慢路径与 finally 内 return 共用），
    /// 并在返回函数值时附加声明中的函数类型签名。
    /// </summary>
    private VmValue CheckReturnValueType(FunctionMetadata function, Instruction instruction, VmValue returnValue,
        BytecodeFile? definingFile = null)
    {
        if (string.IsNullOrEmpty(function.ReturnType) ||
            function.ReturnType == "void")
        {
            return returnValue;
        }

        returnValue = CoerceDoubleVmValue(function.ReturnType, returnValue);
        if (!CheckTypeMatchInContext(function.ReturnType, returnValue,
                instruction.SourceFile, definingFile ?? _bytecodeFile))
        {
            var actualType = GetValueTypeName(returnValue);
            throw new TypeError(
                GetPosition(instruction),
                function.ReturnType,
                actualType,
                $"函数 '{function.Name}' 返回值类型不匹配"
            );
        }

        TypeAliasRuntime.ValidateValueAt(function.ReturnType,
            StructuralPatternRuntime.ToLangValue(returnValue.ToObject()),
            GetPosition(instruction), $"函数 '{function.Name}' 返回值");
        if (returnValue.Kind == VmValueKind.Object)
        {
            NativeNullableListTypeStore.RegisterValidated(returnValue.ObjectRef, function.ReturnType);
            NativeListElementAnnotationStore.RegisterValidated(returnValue.ObjectRef, function.ReturnType);
        }

        return TryAttachFunctionSignature(returnValue, function.ReturnType, out var annotatedValue)
            ? annotatedValue
            : returnValue;
    }

    /// <summary>
    /// 检查异常类型是否匹配
    /// </summary>
    private static bool IsFilterCatchableFailure(Exception exception)
    {
        if (LangErrorRuntime.IsInternalControlSignal(exception))
        {
            return false;
        }

        return exception is Old8Exception or LangThrownException or VmException;
    }
}
