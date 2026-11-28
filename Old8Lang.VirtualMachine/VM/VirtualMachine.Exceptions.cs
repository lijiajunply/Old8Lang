using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行所有 defer 块（按 LIFO 顺序）
    /// </summary>
    private void ExecuteDefers(CallFrame frame)
    {
        // 按 LIFO 顺序执行所有 defer 块
        while (frame.TryPopDefer(out int deferStartPos))
        {
            // 保存当前 IP
            int savedIP = frame.IP;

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

            // 恢复 IP（继续执行原来的代码）
            frame.IP = savedIP;
        }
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

            var exceptionIp = frame.IP - 1;
            foreach (var candidate in function.GetExceptionDispatchCandidates(exceptionIp))
            {
                var entry = candidate.Entry;
                if (!candidate.InTryBlock || entry.CatchStart < 0)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(entry.ExceptionType) ||
                    IsExceptionTypeMatch(rawValue, entry.ExceptionType))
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
                // 异常发生在 catch 块中且有 finally：先执行 finally，继续查找外层处理器
                if (inCatchBlock && entry.FinallyStart >= 0)
                {
                    ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                    continue;
                }

                if (inTryBlock &&
                    (string.IsNullOrEmpty(entry.ExceptionType) || IsExceptionTypeMatch(exceptionValue.ToObject(), entry.ExceptionType)))
                {
                    if (entry.CatchStart >= 0)
                    {
                        // 执行当前帧的 defers（与 ExecuteFrameLoop catch 路径保持一致）
                        if (frame.HasDeferredInstructions)
                            ExecuteDefers(frame);

                        Stack.Push(exceptionValue);
                        frame.IP = entry.CatchStart;
                        return true;
                    }

                    if (entry.FinallyStart >= 0)
                    {
                        ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                        continue;
                    }
                }
            }
        }

        return false;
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
        object? exceptionValue = exception;
        if (exception is VmException vmException)
        {
            exceptionValue = vmException.Value;
        }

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
                // 如果异常发生在catch块中，且有finally块，先执行finally块
                if (inCatchBlock && entry.FinallyStart >= 0)
                {
                    // 执行finally块
                    ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);
                    // finally块执行完后，继续查找外层的异常处理器
                    continue;
                }

                // 如果异常发生在try块中，检查异常类型是否匹配
                if (inTryBlock && IsExceptionTypeMatch(exceptionValue, entry.ExceptionType))
                {
                    // 如果有catch块，跳转到catch块
                    if (entry.CatchStart >= 0)
                    {
                        // 将异常对象压入栈
                        Stack.PushObject(exceptionValue);
                        frame.IP = entry.CatchStart;
                        return true;
                    }
                    // 如果没有catch块但有finally块（如using语句或try-finally），执行finally块后重新抛出异常
                    else if (entry.FinallyStart >= 0)
                    {
                        // 执行finally块
                        ExecuteFinallyBlock(frame, function, entry.FinallyStart, entry.FinallyEnd);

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
    /// 执行finally块
    /// </summary>
    private void ExecuteFinallyBlock(CallFrame frame, FunctionMetadata function, int finallyStart, int finallyEnd)
    {
        // 保存当前IP
        int savedIP = frame.IP;

        // 跳转到finally块
        frame.IP = finallyStart;

        // 执行finally块中的指令
        while (frame.IP < finallyEnd && frame.IP < function.Instructions.Count)
        {
            var instruction = function.Instructions[frame.IP];
            frame.IP++;

            // 执行指令（不捕获异常，让finally块中的异常直接抛出）
            ExecuteInstruction(instruction, frame);
        }

        // 恢复IP（虽然可能不需要，因为异常会继续传播）
        frame.IP = savedIP;
    }

    /// <summary>
    /// 检查异常类型是否匹配
    /// </summary>
    private bool IsExceptionTypeMatch(object? exceptionValue, string? expectedType)
    {
        // 如果没有指定异常类型，匹配所有异常
        if (string.IsNullOrEmpty(expectedType))
            return true;

        if (exceptionValue == null)
            return false;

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
