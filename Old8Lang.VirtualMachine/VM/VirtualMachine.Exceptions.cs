using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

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
        var state = GetThreadState();
        var savedUnwinding = state.RecursionUnwinding;
        var savedPending = state.PendingRecursionCleanupException;
        state.RecursionCleanupDepth++;
        try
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
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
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
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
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
        finally
        {
            state.RecursionCleanupDepth--;
            state.RecursionUnwinding = savedUnwinding;
            state.PendingRecursionCleanupException = savedPending;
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
            Debugging.DebugValueAccess.Format(exceptionObject));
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
                        // Preserve generator behavior; ordinary defers belong to frame exit.
                        if (function.IsGenerator && frame.HasDeferredInstructions)
                            ExecuteDefers(frame);

                        // 已交给本帧 catch：此前探测执行的 finally 不会再由慢路径消费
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
                        var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                        if (outcome == FinallyBodyOutcome.Transferred)
                        {
                            frame.InlineExecutedFinallyStarts = null;
                            return true;
                        }

                        RecordInlineExecutedFinally(frame, entry.FinallyStart);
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
    /// 递归错误是否应由当前帧的语言 catch 接管；仅 finally 的清理留给 ExecuteFrame 的 finally 执行，
    /// 避免每层 catch 后重抛消耗宿主栈。
    /// </summary>
    private static bool HasRecursionLanguageCatch(FunctionMetadata function, int exceptionIp)
    {
        if (function.ExceptionTable.Count == 0 || (uint)exceptionIp >= (uint)function.Instructions.Count)
            return false;
        foreach (var candidate in function.GetExceptionDispatchCandidates(exceptionIp))
        {
            if (!candidate.InTryBlock || candidate.Entry.CatchStart < 0) continue;
            var type = candidate.Entry.ExceptionType;
            if (type == CatchFilterRuntime.FilterCatchMarker || string.IsNullOrEmpty(type) ||
                LangErrorTypes.IsSameOrSubtype("RecursionError", type))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 递归错误展开期间执行当前帧尚未运行的语言 finally（异常传播路径不进入 catch 分支）。
    /// </summary>
    private void ExecuteRecursionFinallys(CallFrame frame, FunctionMetadata function)
    {
        if (function.ExceptionTable.Count == 0 || frame.IP <= 0) return;
        var exceptionIp = frame.IP - 1;
        if ((uint)exceptionIp >= (uint)function.Instructions.Count) return;
        var alreadyExecuted = frame.InlineExecutedFinallyStarts;
        frame.InlineExecutedFinallyStarts = null;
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
            var outcome = ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
            if (outcome == FinallyBodyOutcome.Transferred) return;
        }
    }

    /// <summary>
    /// 处理异常 - 查找并执行匹配的异常处理器
    /// </summary>
    /// <returns>如果找到并处理了异常返回true，否则返回false</returns>
    private bool HandleException(Exception exception, CallFrame frame, FunctionMetadata function)
    {
        var state = GetThreadState();
        if (exception is RecursionError && state.PendingRecursionCleanupException is { } replacement)
        {
            exception = replacement;
            state.PendingRecursionCleanupException = null;
            state.RecursionUnwinding = false;
        }

        if (function.ExceptionTable.Count == 0)
        {
            return false;
        }

        // 提取真实的异常对象
        object? exceptionValue = exception switch
        {
            // 携带原始语言值的抛出载体（异步任务跨线程还原等）按载荷绑定，
            // 与解释器/IL 的 catch 变量口径一致。
            LangThrownException thrown => UnwrapToVmValue(thrown.GetNativePayload()),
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
                        // async scope 需要按异常身份区分 await 传播与独立抛错。
                        Stack.PushObject(entry.ExceptionVariable == ExceptionTableEntry.AsyncScopeCatch
                            ? exception
                            : exceptionValue is NullLangValue ? null : exceptionValue);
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

    private bool IsExceptionTypeMatch(object? exceptionValue, string? expectedType,
        BytecodeFile? definingFile = null) =>
        VmExceptionTypeMatcher.IsMatch(
            _bytecodeFile,
            (instance, expected, file) => TryMatchBusinessExceptionType(instance, expected, null, file),
            exceptionValue,
            expectedType,
            definingFile);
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
