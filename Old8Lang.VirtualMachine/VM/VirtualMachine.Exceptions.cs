using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行所有 defer（按 LIFO 顺序）。
    /// </summary>
    /// <remarks>
    /// 闭包形式的 defer 在独立调用帧中执行，单个动作的异常只打印到 stderr，
    /// 不中断其余动作、也不向调用方传播（与解释模式一致）。
    /// 旧的「内联指令块」defer 仅用于兼容已序列化的字节码，同样做异常隔离。
    /// </remarks>
    private void ExecuteDefers(CallFrame frame)
    {
        while (frame.TryPopDeferredAction(out var action))
        {
            var stackDepth = Stack.Count;
            try
            {
                switch (action)
                {
                    case ClosureValue closure:
                        CallClosureFunction(closure.Function, [], closure.CapturedVariables, closure.ConstantPool);
                        break;
                    case FunctionMetadata function:
                        CallFunction(function, []);
                        break;
                }
            }
            catch (Exception ex)
            {
                ReportDeferFailure(ex);
            }
            finally
            {
                while (Stack.Count > stackDepth)
                {
                    Stack.PopDiscard();
                }
            }
        }

        // 按 LIFO 顺序执行所有 defer 块
        while (frame.TryPopDefer(out int deferStartPos))
        {
            // 保存当前 IP
            int savedIP = frame.IP;
            try
            {
                // 跳转到 defer 块的起始位置
                frame.IP = deferStartPos;

                // 执行 defer 块（直到遇到 ReturnVoid）
                while (frame.IP < frame.Function.Instructions.Count)
                {
                    var instruction = frame.Function.Instructions[frame.IP];
                    frame.IP++;

                    // 执行指令
                    ExecuteInstruction(instruction, frame);

                    // 如果遇到 ReturnVoid，说明 defer 块执行完毕
                    if (instruction.OpCode == OpCode.ReturnVoid)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                ReportDeferFailure(ex);
            }
            finally
            {
                // 恢复 IP（继续执行原来的代码）
                frame.IP = savedIP;
            }
        }
    }

    /// <summary>把 defer 执行中的异常打印到 stderr（不传播，其余 defer 继续执行）。</summary>
    private static void ReportDeferFailure(Exception exception)
    {
        if (exception is Old8Exception old8Exception)
        {
            Console.Error.WriteLine(LifecycleRuntime.DeferExceptionPrefix + old8Exception.FriendlyMessage);
            return;
        }

        LifecycleRuntime.ReportDeferFailure(exception);
    }

    /// <summary>
    /// 在 throw 点按调试器的 caught/uncaught 配置决定是否暂停（两条 Throw 执行路径共用）。
    /// </summary>
    private void MaybePauseOnException(VmValue exceptionValue, CallFrame frame, Instruction instruction)
    {
        var debugger = Debugger;
        if (debugger is null ||
            (!debugger.StopOnCaughtExceptions && !debugger.StopOnUncaughtExceptions))
        {
            return;
        }

        var caught = IsExceptionCaughtInStack(frame, exceptionValue);
        if ((!caught || !debugger.StopOnCaughtExceptions) &&
            (caught || !debugger.StopOnUncaughtExceptions))
        {
            return;
        }

        var exceptionObject = exceptionValue.ToObject();
        debugger.ReportException(
            exceptionObject,
            Old8Lang.Debugging.DebugValueAccess.Format(exceptionObject));
        DebugPaused?.Invoke(this, frame, instruction);
    }

    /// <summary>
    /// 判断异常是否会被当前调用栈（含调用者帧）中的某个 catch 捕获。
    /// 仅用于调试器的 caught/uncaught 分类，不产生副作用。
    /// </summary>
    private bool IsExceptionCaughtInStack(CallFrame throwFrame, VmValue exceptionValue)
    {
        var rawValue = exceptionValue.ToObject();
        for (var frame = throwFrame; frame is not null; frame = frame.Caller)
        {
            var function = frame.Function;
            if (function.ExceptionTable.Count == 0)
            {
                continue;
            }

            var frameDefiningFile = ResolveFrameBytecodeFile(frame);
            var exceptionIp = frame.IP - 1;
            foreach (var candidate in function.GetExceptionDispatchCandidates(exceptionIp))
            {
                var entry = candidate.Entry;
                if (!candidate.InTryBlock || entry.CatchStart < 0)
                {
                    continue;
                }

                if (entry.ExceptionType == CatchFilterRuntime.FilterCatchMarker ||
                    string.IsNullOrEmpty(entry.ExceptionType) ||
                    IsExceptionTypeMatch(rawValue, entry.ExceptionType, frameDefiningFile))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 内联异常分发 - 当 throw 指令的异常能被当前帧捕获时，直接跳转到 catch 块，
    /// 完全跳过 new VmException + .NET 异常机制（快速路径，零装箱）。
    /// </summary>
    /// <returns>如果在当前帧内处理了异常返回 true，否则返回 false（需走跨帧慢路径）</returns>
    private bool TryHandleExceptionInline(VmValue exceptionValue, CallFrame frame, FunctionMetadata function)
    {
        if (function.ExceptionTable.Count == 0)
            return false;

        if (LangErrorRuntime.IsInternalControlSignal(exceptionValue.ToObject()))
            return false;

        // frame.IP 已经 +1（在 ExecuteFrameLoop 中 frame.IP++ 发生在 ExecuteInstruction 之前）
        int exceptionIP = frame.IP - 1;

        var candidates = function.GetExceptionDispatchCandidates(exceptionIP);

        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            bool inTryBlock = candidate.InTryBlock;
            bool inCatchBlock = candidate.InCatchBlock;

            if (inTryBlock || inCatchBlock)
            {
                // 异常离开受保护区间后，区间内尚未完成的构造不能继续保持 init-only 写权限。
                if (inCatchBlock && entry.CatchStart >= 0)
                    frame.AbortObjectInitializationsInRange(entry.CatchStart, entry.CatchEnd);
                if (inTryBlock)
                    frame.AbortObjectInitializationsInRange(entry.TryStart, entry.TryEnd);

                // 异常发生在 catch 块中且有 finally：先执行 finally，继续查找外层处理器
                if (inCatchBlock && entry.FinallyStart >= 0)
                {
                    RecordInlineExecutedFinally(frame, entry.FinallyStart);
                    var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                    if (outcome == FinallyBodyOutcome.Transferred)
                    {
                        frame.InlineExecutedFinallyStarts = null;
                        return true;
                    }

                    // finally 体内嵌套分发可能清理过记录，这里补回本次真正执行过的起点
                    RecordInlineExecutedFinally(frame, entry.FinallyStart);
                    continue;
                }

                var entryType = entry.ExceptionType;
                var matchesType = entryType == CatchFilterRuntime.FilterCatchMarker ||
                                  string.IsNullOrEmpty(entryType) ||
                                  IsExceptionTypeMatch(exceptionValue.ToObject(), entryType, ResolveFrameBytecodeFile(frame));
                if (inTryBlock && matchesType)
                {
                    if (entry.CatchStart >= 0)
                    {
                        // 执行当前帧的 defers（与 ExecuteFrameLoop catch 路径保持一致）
                        if (frame.HasDeferredInstructions)
                            ExecuteDefers(frame);

                        // 已交给本帧 catch：此前探测执行的 finally 不会再由慢路径消费
                        frame.InlineExecutedFinallyStarts = null;
                        TruncateOperandStackToFrameBase(frame);
                        Stack.Push(NormalizeCatchPayload(exceptionValue));
                        frame.IP = entry.CatchStart;
                        return true;
                    }

                    if (entry.FinallyStart >= 0)
                    {
                        RecordInlineExecutedFinally(frame, entry.FinallyStart);
                        var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                        if (outcome == FinallyBodyOutcome.Transferred)
                        {
                            frame.InlineExecutedFinallyStarts = null;
                            return true;
                        }

                        RecordInlineExecutedFinally(frame, entry.FinallyStart);
                        continue;
                    }
                }
            }
        }

        return false;
    }

    private static void RecordInlineExecutedFinally(CallFrame frame, int finallyStart)
    {
        frame.InlineExecutedFinallyStarts ??= [];
        frame.InlineExecutedFinallyStarts.Add(finallyStart);
    }

    /// <summary>
    /// 异常被本帧 catch 捕获前，把共享求值栈截断回帧入口深度。
    /// </summary>
    /// <remarks>
    /// 语言级语句（try/catch 语句）进入时求值栈在本帧内是空的，因此 catch 块入口只应看到
    /// 一个待绑定的异常对象。若守卫/返回类型检查等指令在抛出前压入过临时值（例如待写入值或
    /// 待返回值的副本），展开到 catch 后它们会滞留在调用方已压入的操作数之上，导致
    /// <c>f(1, thrower())</c> 这类内联调用读到错位实参。这里按帧基准统一截断，
    /// 不针对单个指令做补偿，所有抛出路径都受同一规则约束。
    /// </remarks>
    private static VmValue NormalizeCatchPayload(VmValue value) =>
        value.Kind == VmValueKind.Object && value.ObjectRef is NullLangValue
            ? VmValue.Null
            : value;

    /// <summary>
    /// 反射读取属性的值，并把被 <see cref="System.Reflection.TargetInvocationException"/> 包裹的语言异常
    /// 还原为原始异常，避免语言层 try/catch 绑定到反射包装器。
    /// </summary>
    private static object? GetReflectedPropertyValue(System.Reflection.PropertyInfo property, object? instance)
    {
        try
        {
            return property.GetValue(instance);
        }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private void TruncateOperandStackToFrameBase(CallFrame frame)
    {
        var floor = frame.OperandStackBase;
        while (Stack.Count > floor)
        {
            Stack.PopDiscard();
        }
    }

    /// <summary>
    /// 处理异常 - 查找并执行匹配的异常处理器
    /// </summary>
    /// <returns>如果找到并处理了异常返回true，否则返回false</returns>
    private bool HandleException(Exception exception, CallFrame frame, FunctionMetadata function)
    {
        if (function.ExceptionTable.Count == 0)
        {
            return false;
        }

        // 提取真实的异常对象
        object? exceptionValue = exception switch
        {
            // 携带原始语言值的抛出载体（异步任务跨线程还原等）按载荷绑定，
            // 与解释器/IL 的 catch 变量口径一致。
            Old8Lang.Compiler.Helpers.LangThrownException thrown => UnwrapToVmValue(thrown.GetNativePayload()),
            VmException vmException => vmException.Value,
            _ => exception
        };

        if (LangErrorRuntime.IsInternalControlSignal(exception) ||
            LangErrorRuntime.IsInternalControlSignal(exceptionValue))
        {
            return false;
        }

        // 内联快速路径可能已经执行过部分 finally（探测后未找到本帧 catch）。
        // 这里消费该记录，避免同一个 finally 被慢路径重复执行。
        var alreadyExecutedFinallys = frame.InlineExecutedFinallyStarts;
        frame.InlineExecutedFinallyStarts = null;

        // 获取异常发生时的指令位置（已经+1了，所以要-1）
        int exceptionIP = frame.IP - 1;

        // 获取候选处理器（按异常表顺序，使用 FunctionMetadata 内缓存减少热路径扫描开销）。
        var candidates = function.GetExceptionDispatchCandidates(exceptionIP);

        // 遍历候选处理器，查找匹配项（从内到外，顺序与异常表一致）
        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            bool inTryBlock = candidate.InTryBlock;
            bool inCatchBlock = candidate.InCatchBlock;

            if (inTryBlock || inCatchBlock)
            {
                if (inCatchBlock && entry.CatchStart >= 0)
                    frame.AbortObjectInitializationsInRange(entry.CatchStart, entry.CatchEnd);
                if (inTryBlock)
                    frame.AbortObjectInitializationsInRange(entry.TryStart, entry.TryEnd);

                // 如果异常发生在catch块中，且有finally块，先执行finally块
                if (inCatchBlock && entry.FinallyStart >= 0)
                {
                    if (alreadyExecutedFinallys is not null &&
                        alreadyExecutedFinallys.Contains(entry.FinallyStart))
                    {
                        continue;
                    }

                    // 执行finally块
                    var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                    if (outcome == FinallyBodyOutcome.Transferred)
                    {
                        return true;
                    }

                    // finally块执行完后，继续查找外层的异常处理器
                    continue;
                }

                // 如果异常发生在try块中，检查异常类型是否匹配
                var matchesType = entry.ExceptionType == CatchFilterRuntime.FilterCatchMarker
                    ? IsFilterCatchableFailure(exception)
                    : IsExceptionTypeMatch(exceptionValue, entry.ExceptionType, ResolveFrameBytecodeFile(frame));
                if (inTryBlock && matchesType)
                {
                    // 如果有catch块，跳转到catch块
                    if (entry.CatchStart >= 0)
                    {
                        // 截断异常发生前压入的临时值，再把异常对象压入栈供 catch 绑定
                        TruncateOperandStackToFrameBase(frame);
                        Stack.PushObject(exceptionValue is NullLangValue ? null : exceptionValue);
                        frame.IP = entry.CatchStart;
                        return true;
                    }
                    // 如果没有catch块但有finally块（如using语句或try-finally），执行finally块后重新抛出异常
                    else if (entry.FinallyStart >= 0)
                    {
                        if (alreadyExecutedFinallys is not null &&
                            alreadyExecutedFinallys.Contains(entry.FinallyStart))
                        {
                            continue;
                        }

                        // 执行finally块
                        var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                        if (outcome == FinallyBodyOutcome.Transferred)
                        {
                            return true;
                        }

                        // finally块执行完后，继续查找外层的异常处理器
                        // 不返回true，让异常继续向外传播
                        continue;
                    }
                }
            }
        }

        // 如果没有找到任何匹配的处理器，返回false
        return false;
    }

    /// <summary>
    /// 待返回状态：return 展开 finally 期间由调用方显式携带，返回值不留在共享求值栈上。
    /// finally 内的 return 覆盖它，finally 内的 throw 取消它。
    /// </summary>
    private struct PendingReturnState
    {
        public bool HasValue;
        public VmValue Value;
    }

    private enum FinallyBodyOutcome
    {
        /// <summary>finally 正常执行完（可能已覆盖待返回值）</summary>
        Completed,

        /// <summary>finally 内 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块</summary>
        Transferred
    }

    /// <summary>
    /// return/return-void 退出前执行当前指令所在区域的 finally 块（内层在外层之前）。
    /// 没有这一步，循环体内 return 会跳过迭代器释放等清理逻辑。
    /// 调用方必须先把待返回值从求值栈弹出放进 <paramref name="state"/>，
    /// 这样 finally 体内 return/throw 不会把值残留在共享栈上。
    /// </summary>
    /// <returns>true 表示仍应以 state 中的待返回值结束函数；false 表示 finally 内的 throw
    /// 已被本帧 catch 捕获，frame.IP 已指向 catch 块，调用方应继续执行而不是返回。</returns>
    private bool ExecuteFinallyBlocksForReturn(CallFrame frame, FunctionMetadata function, ref PendingReturnState state)
    {
        if (function.ExceptionTable.Count == 0)
        {
            return true;
        }

        // 已执行过的 finally 起点：finally 体内嵌套 return 递归展开时，
        // 外层 finally 会先被内层递归执行一次，外层循环必须跳过，避免重复执行
        var executed = new HashSet<int>();
        return UnwindFinallysForReturn(frame, function, frame.IP - 1, ref state, executed);
    }

    private bool UnwindFinallysForReturn(
        CallFrame frame,
        FunctionMetadata function,
        int fromIP,
        ref PendingReturnState state,
        HashSet<int> executed)
    {
        var candidates = function.GetExceptionDispatchCandidates(fromIP);
        foreach (var candidate in candidates)
        {
            var entry = candidate.Entry;
            if ((!candidate.InTryBlock && !candidate.InCatchBlock) || entry.FinallyStart < 0)
            {
                continue;
            }

            if (!executed.Add(entry.FinallyStart))
            {
                continue;
            }

            var outcome = ExecuteFinallyBodyForReturn(
                frame, function, entry.FinallyStart, entry.FinallyEnd, ref state, executed);
            if (outcome == FinallyBodyOutcome.Transferred)
            {
                return false;
            }
        }

        return true;
    }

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
                    CheckReturnValueType(function, instruction, newValue, ResolveFrameBytecodeFile(frame));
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
                    throw new VmException(exceptionValue.ToObject());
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

                    throw new VmException(exceptionValue.ToObject());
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
                    CheckReturnValueType(function, instruction, newValue, ResolveFrameBytecodeFile(frame));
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
                    throw new VmException(exceptionValue.ToObject());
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
    /// 校验 return 值是否匹配函数声明的返回类型（快慢路径与 finally 内 return 共用）。
    /// </summary>
    private void CheckReturnValueType(FunctionMetadata function, Instruction instruction, VmValue returnValue,
        BytecodeFile? definingFile = null)
    {
        if (!string.IsNullOrEmpty(function.ReturnType) &&
            function.ReturnType != "void" &&
            !CheckTypeMatchInContext(function.ReturnType, returnValue,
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

        return exception is Old8Exception or Old8Lang.Compiler.Helpers.LangThrownException or VmException;
    }

    private bool IsExceptionTypeMatch(object? exceptionValue, string? expectedType,
        BytecodeFile? definingFile = null)
    {
        // 如果没有指定异常类型，匹配所有异常
        if (string.IsNullOrEmpty(expectedType))
            return true;

        if (exceptionValue == null)
            return false;

        if (exceptionValue is Old8Exception codedException &&
            string.Equals(codedException.ErrorCode, expectedType, StringComparison.Ordinal))
        {
            return true;
        }

        if (exceptionValue is BytecodeObjectInstance businessInstance)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessInstance, expectedType, null, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        if (LangErrorBridge.GetErrorCapture(exceptionValue) is { } sharedCapture)
        {
            if (LangErrorTypes.IsLegacyCatchAll(expectedType))
                return true;
            return LangErrorTypes.IsSameOrSubtype(sharedCapture.Body.TypeName, expectedType);
        }

        // 1. 检查 BytecodeObjectInstance
        if (exceptionValue is BytecodeObjectInstance instance)
        {
            // 检查类名
            if (instance.ClassName == expectedType)
                return true;

            // 检查继承关系
            var classMetadata = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == instance.ClassName);
            while (classMetadata != null && !string.IsNullOrEmpty(classMetadata.BaseClassName))
            {
                if (classMetadata.BaseClassName == expectedType)
                    return true;

                classMetadata = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == classMetadata.BaseClassName);
            }

            // 检查接口实现
            // 从 ClassMetadata 中获取接口信息
            if (classMetadata != null)
            {
                // 检查直接实现的接口
                if (classMetadata.InterfaceNames.Contains(expectedType))
                    return true;

                // 检查 ImplementsInterfaces（备用字段）
                if (classMetadata.ImplementsInterfaces.Contains(expectedType))
                    return true;

                // 检查父类实现的接口
                var currentClass = classMetadata;
                while (currentClass != null && !string.IsNullOrEmpty(currentClass.BaseClassName))
                {
                    currentClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                    if (currentClass != null)
                    {
                        if (currentClass.InterfaceNames.Contains(expectedType) ||
                            currentClass.ImplementsInterfaces.Contains(expectedType))
                            return true;
                    }
                }
            }

            // 也检查实例的 Interfaces 属性（如果已经被填充）
            if (instance.Interfaces.Contains(expectedType))
                return true;

            return false;
        }

        // 2. 检查 .NET 异常类型
        if (exceptionValue is Exception ex)
        {
            if (ex is Old8Exception exOld8 &&
                string.Equals(exOld8.ErrorCode, expectedType, StringComparison.Ordinal))
            {
                return true;
            }

            // 获取异常的类型名称
            string actualType = ex.GetType().Name;

            // 精确匹配
            if (actualType == expectedType)
                return true;

            // 匹配完整类型名称
            if (ex.GetType().FullName == expectedType)
                return true;

            // 检查继承关系
            Type? currentType = ex.GetType();
            while (currentType != null)
            {
                if (currentType.Name == expectedType || currentType.FullName == expectedType)
                    return true;
                currentType = currentType.BaseType;
            }

            // 特殊情况：如果是 "Exception"，匹配所有 Exception
            if (expectedType == "Exception")
                return true;
        }

        // 3. 字符串异常匹配 (如果 expectedType 是 "string" 或具体值?)
        // Old8Lang 中通常不建议用字符串作为异常类型，但为了兼容性
        if (exceptionValue is string str && expectedType == "string")
            return true;

        return false;
    }
}
/// <summary>
/// 异常处理器 - 跟踪try-catch-finally块
/// </summary>
internal class ExceptionHandler
{
    public int CatchIP { get; set; }
    public int FinallyIP { get; set; }
    public int EndIP { get; set; }
    public bool InFinally { get; set; }
}
