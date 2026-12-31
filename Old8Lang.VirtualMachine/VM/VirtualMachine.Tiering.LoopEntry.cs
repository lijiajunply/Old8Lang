using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using OpCode = Old8Lang.Bytecode.Core.OpCode;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 受限的执行中替换（OSR）：纯局部变量循环在回跳达标的那一刻，从循环头继续在编译委托里执行。
/// </summary>
/// <remarks>
/// 编译体与字节码帧共用同一个局部变量数组，且入口处求值栈为空，因此不需要搬运或重建状态。
/// 编译体对每个运算保留类型检查与通用慢路径，没有需要退回字节码的假设，也就没有反向替换。
/// 任一条件不满足都在同一位置继续执行字节码，已执行的指令不会重放。
/// </remarks>
public partial class VirtualMachine
{
    private int _loopEntryBuilds;
    private int _loopEntries;

    /// <summary>
    /// 回跳额度用尽：标记达标。允许替换时返回目标的按位取反值，使字节码内层循环立即退出，
    /// 热路径不必为此增加判断。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int OnBackEdgesExhausted(int target, FunctionTierState? observedTier)
    {
        if (observedTier is null)
        {
            return target;
        }

        observedTier.MarkBackEdgesReady();
        return observedTier.AcceptsLoopEntry ? ~target : target;
    }

    /// <summary>
    /// 恢复真实的循环头位置并尝试替换。返回 true 表示函数已在委托内执行完毕，
    /// 返回值与帧状态同正常返回；返回 false 时调用方从 <see cref="CallFrame.IP"/> 继续执行字节码。
    /// </summary>
    private bool TryFinishInCompiledLoop(CallFrame frame, VmStack stack, FunctionTierState tier)
    {
        frame.IP = ~frame.IP;
        tier.AcceptsLoopEntry = false;
        tier.AddBackEdges(_jitPolicy.BackEdgeThreshold, _jitPolicy.BackEdgeThreshold);
        ShareHeat(tier);
        if (_tiers is not { } tiers || _jitBuilding || !CanEnterCompiledCode() ||
            _loopEntryBuilds >= _jitPolicy.MaxCompiledRoots || !tier.IsVersionCurrent ||
            stack.Count != frame.OperandStackBase || frame.HasDeferredInstructions ||
            !IsPureLocalLoop(tier.Function.GetInstructionArray()) || !HasOnlyScalarLocals(frame))
        {
            return false;
        }

        _loopEntryBuilds++;
        var session = new CompilationSession(_jitPolicy, tiers, tier) { LoopEntry = frame.IP };
        if (BuildTier(tier, session, out _, out _) is not { } compiled)
        {
            return false;
        }

        _compileSuccesses++;
        _compiledInstructions += session.InstructionCount;
        _loopEntries++;
        _delegateExecutions++;
        var definingFile = frame.DefiningFile ?? ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
        frame.LeftReturnValue = compiled.Body(
            compiled, this, frame.Locals, frame.ClosureEnvironment,
            frame.ConstantPool ?? definingFile.ConstantPool, definingFile, out var returnValue);
        if (frame.LeftReturnValue)
        {
            stack.Push(returnValue);
        }

        frame.IP = frame.Function.Instructions.Count;
        return true;
    }

    /// <summary>
    /// 函数体只含局部变量、常量、运算、比较、跳转与返回。调用、全局变量、字段、索引、闭包、对象创建、
    /// 异常与 defer 登记都不在清单内（没有登记时，返回前的 ExecuteDefers 是空操作）；异步、生成器、规约和异常表另由 <see cref="CanCompileFunction"/> 拒绝。
    /// </summary>
    private static bool IsPureLocalLoop(Instruction[] instructions) =>
        Array.TrueForAll(instructions, static instruction => instruction.OpCode is
            OpCode.Nop or OpCode.LoadConst or OpCode.LoadLocal or OpCode.StoreLocal or
            OpCode.LoadNull or OpCode.LoadTrue or OpCode.LoadFalse or OpCode.Pop or OpCode.Dup or
            OpCode.LoadAnnotationCleared or OpCode.MarkAnnotationActive or OpCode.AssertType or
            OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Mod or
            OpCode.AddLocals or OpCode.SubLocals or OpCode.MulLocals or
            OpCode.AddLocalConst or OpCode.SubLocalConst or
            OpCode.Equal or OpCode.NotEqual or OpCode.Greater or OpCode.Less or
            OpCode.GreaterEqual or OpCode.LessEqual or
            OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfTrue or
            OpCode.BranchIfNotEqual or OpCode.BranchIfEqual or OpCode.BranchIfGreaterEqual or
            OpCode.BranchIfGreater or OpCode.BranchIfLessEqual or OpCode.BranchIfLess or
            OpCode.ExecuteDefers or OpCode.Return or OpCode.ReturnVoid);

    /// <summary>只接受标量局部变量：对象可能带运算符重载等用户代码，捕获单元则由闭包共享。</summary>
    private static bool HasOnlyScalarLocals(CallFrame frame)
    {
        foreach (ref readonly var local in frame.Locals.AsSpan(0, frame.Function.LocalCount))
        {
            if (local.Kind is VmValueKind.Object or VmValueKind.UpValue)
            {
                return false;
            }
        }

        return true;
    }
}
