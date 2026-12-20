using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 带注解检查的整数局部写回融合描述：仅描述静态指令布局与槽位，
    /// 不保存任何宿主变量值，可挂在共享字节码指令上跨虚拟机实例复用。
    /// </summary>
    private sealed class IntegerWriteBackFusionHint(IntegerWriteBackOperation operation, int destination, int sourceOrConstant)
    {
        public readonly IntegerWriteBackOperation Operation = operation;
        public readonly int Destination = destination;
        public readonly int SourceOrConstant = sourceOrConstant;
    }

    private enum IntegerWriteBackOperation : byte
    {
        AddLocals,
        SubLocals,
        MulLocals,
        AddLocalConst,
        SubLocalConst
    }

    /// <summary>名单态标记：该指令站点不满足融合条件，避免重复分析。</summary>
    private static readonly object NoIntegerWriteBackFusion = new();

    /// <summary>
    /// 尝试构建并缓存整数局部写回融合计划。
    /// 保持原始指令与跳转偏移不变，仅在运行时环境完全满足条件时跳过
    /// LoadAnnotationCleared / JumpIfTrue / AssertType / StoreLocal 守卫序列。
    /// </summary>
    private static object? GetOrBuildIntegerWriteBackFusionHint(
        FunctionMetadata function,
        Instruction[] instructions,
        int index,
        Instruction arithmetic)
    {
        var cached = arithmetic.VmFusionHint;
        if (cached is not null)
        {
            return cached;
        }

        var built = TryBuildIntegerWriteBackFusionHint(function, instructions, index, arithmetic)
                    ?? NoIntegerWriteBackFusion;
        arithmetic.VmFusionHint = built;
        return built;
    }

    private static IntegerWriteBackFusionHint? TryBuildIntegerWriteBackFusionHint(
        FunctionMetadata function,
        Instruction[] instructions,
        int index,
        Instruction arithmetic)
    {
        if (arithmetic.OpCode is not (OpCode.AddLocals or OpCode.SubLocals or OpCode.MulLocals
            or OpCode.AddLocalConst or OpCode.SubLocalConst))
        {
            return null;
        }

        if (index + 4 >= instructions.Length)
        {
            return null;
        }

        int destination;
        int sourceOrConstant;
        IntegerWriteBackOperation operation;
        switch (arithmetic.OpCode)
        {
            case OpCode.AddLocals:
                operation = IntegerWriteBackOperation.AddLocals;
                destination = (arithmetic.IntOperand >> 16) & 0xFFFF;
                sourceOrConstant = arithmetic.IntOperand & 0xFFFF;
                break;
            case OpCode.SubLocals:
                operation = IntegerWriteBackOperation.SubLocals;
                destination = (arithmetic.IntOperand >> 16) & 0xFFFF;
                sourceOrConstant = arithmetic.IntOperand & 0xFFFF;
                break;
            case OpCode.MulLocals:
                operation = IntegerWriteBackOperation.MulLocals;
                destination = (arithmetic.IntOperand >> 16) & 0xFFFF;
                sourceOrConstant = arithmetic.IntOperand & 0xFFFF;
                break;
            case OpCode.AddLocalConst:
                operation = IntegerWriteBackOperation.AddLocalConst;
                destination = (arithmetic.IntOperand >> 16) & 0xFFFF;
                sourceOrConstant = arithmetic.IntOperand & 0xFFFF;
                break;
            case OpCode.SubLocalConst:
                operation = IntegerWriteBackOperation.SubLocalConst;
                destination = (arithmetic.IntOperand >> 16) & 0xFFFF;
                sourceOrConstant = arithmetic.IntOperand & 0xFFFF;
                break;
            default:
                return null;
        }

        var cleared = instructions[index + 1];
        if (cleared.OpCode != OpCode.LoadAnnotationCleared ||
            cleared.Operand is not int clearedLocal ||
            clearedLocal != destination)
        {
            return null;
        }

        var jump = instructions[index + 2];
        if (jump.OpCode != OpCode.JumpIfTrue ||
            jump.IntOperand != index + 4)
        {
            return null;
        }

        var assertType = instructions[index + 3];
        if (assertType.OpCode != OpCode.AssertType ||
            assertType.Operand is not object?[] { Length: >= 2 } assertOperands ||
            assertOperands[0] is not string typeName ||
            !typeName.Equals("int", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var store = instructions[index + 4];
        if (store.OpCode != OpCode.StoreLocal ||
            store.IntOperand != destination)
        {
            return null;
        }

        // 融合序列必须没有外部入口（p+2 自己的条件跳转除外）或异常边界。
        for (int i = 0; i < instructions.Length; i++)
        {
            var candidate = instructions[i];
            if (IsJumpOpCode(candidate.OpCode) || candidate.OpCode == OpCode.Defer)
            {
                int target = candidate.IntOperand;
                if (target >= index + 1 && target <= index + 4 &&
                    !(i == index + 2 && target == index + 4))
                {
                    return null;
                }
            }
        }

        foreach (var entry in function.ExceptionTable)
        {
            if (IsBoundaryInRange(entry.TryStart, index, index + 4) ||
                IsBoundaryInRange(entry.TryEnd, index, index + 4) ||
                IsBoundaryInRange(entry.CatchStart, index, index + 4) ||
                IsBoundaryInRange(entry.CatchEnd, index, index + 4) ||
                IsBoundaryInRange(entry.FinallyStart, index, index + 4) ||
                IsBoundaryInRange(entry.FinallyEnd, index, index + 4))
            {
                return null;
            }
        }

        return new IntegerWriteBackFusionHint(operation, destination, sourceOrConstant);
    }

    private static bool IsBoundaryInRange(int boundary, int startInclusive, int endInclusive)
    {
        return boundary >= startInclusive && boundary <= endInclusive;
    }

    private static bool IsJumpOpCode(OpCode op) => op is
        OpCode.Jump or
        OpCode.JumpIfFalse or
        OpCode.JumpIfFalseStrict or
        OpCode.JumpIfTrue or
        OpCode.BranchIfNotEqual or
        OpCode.BranchIfEqual or
        OpCode.BranchIfGreaterEqual or
        OpCode.BranchIfGreater or
        OpCode.BranchIfLessEqual or
        OpCode.BranchIfLess;

    /// <summary>
    /// 尝试直接执行已融合的整数写回序列。只有目标槽位与操作数都是直接 32 位整数，
    /// 且宽整数结果仍落在 Int32 范围内时才提交写槽并跳过 4 条守卫/写回指令。
    /// 溢出、动态值、闭包共享单元等情况在修改局部槽或求值栈前返回 false 交回原指令。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryExecuteIntegerWriteBackFusion(
        IntegerWriteBackFusionHint hint,
        VmValue[] locals,
        ConstantPool constantPool,
        ref int ip)
    {
        int destination = hint.Destination;
        if ((uint)destination >= (uint)locals.Length)
        {
            return false;
        }

        var destinationValue = locals[destination];
        if (destinationValue.Kind != VmValueKind.Int)
        {
            return false;
        }

        long result;
        if (hint.Operation is IntegerWriteBackOperation.AddLocalConst or IntegerWriteBackOperation.SubLocalConst)
        {
            var constant = constantPool.GetConstantValue(hint.SourceOrConstant);
            if (constant.Kind != VmValueKind.Int)
            {
                return false;
            }

            result = hint.Operation == IntegerWriteBackOperation.AddLocalConst
                ? (long)destinationValue.AsInt + constant.AsInt
                : (long)destinationValue.AsInt - constant.AsInt;
        }
        else
        {
            int source = hint.SourceOrConstant;
            if ((uint)source >= (uint)locals.Length)
            {
                return false;
            }

            var sourceValue = locals[source];
            if (sourceValue.Kind != VmValueKind.Int)
            {
                return false;
            }

            result = hint.Operation switch
            {
                IntegerWriteBackOperation.AddLocals => (long)destinationValue.AsInt + sourceValue.AsInt,
                IntegerWriteBackOperation.SubLocals => (long)destinationValue.AsInt - sourceValue.AsInt,
                _ => (long)destinationValue.AsInt * sourceValue.AsInt
            };
        }

        if (result > int.MaxValue || result < int.MinValue)
        {
            return false;
        }

        locals[destination] = VmValue.FromInt((int)result);
        ip += 4;
        return true;
    }
}
