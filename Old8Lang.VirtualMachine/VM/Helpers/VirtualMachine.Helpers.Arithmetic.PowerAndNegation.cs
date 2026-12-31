using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.Arithmetic.</summary>
public partial class VirtualMachine
{

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object PowSlow(object? a, object? b)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            var result = TryCallOperatorMethod(objA, "_pow", b);
            if (result != null)
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _pow: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Power(bValue);
            }
            catch (InvalidOperationError)
            {
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _pow: " + anyA.ClassId.IdName);
            }
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return langValueA.Power(bValue);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行幂运算: {ex.Message}");
            }
        }

        double da = ToDouble(a);
        double db = ToDouble(b);
        return Math.Pow(da, db);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Neg(VmValue a) => Neg(a, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Neg(VmValue a, Instruction instruction) => Neg(a, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Neg(VmValue a, SourcePosition position) => Neg(a, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Neg(VmValue a, Instruction? instruction, SourcePosition position)
    {
        if (a.Kind == VmValueKind.Int)
        {
            if (a.AsInt == int.MinValue)
                throw new OverflowError(ResolveOverflowPosition(instruction, position), "整数取负");
            return VmValue.FromInt(-a.AsInt);
        }
        if (a.Kind == VmValueKind.Double) return VmValue.FromDouble(-a.AsDouble);
        if (a.Kind == VmValueKind.Long) return VmValue.FromLong(-a.AsLong);
        return VmValue.FromObject(NegSlow(a.ToObject()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object? NegSlow(object? a)
    {
        if (a is BytecodeObjectInstance objA)
        {
            if (TryCallUnaryOperatorMethod(objA, "_neg", out var result))
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _neg: " + objA.ClassName);
        }

        if (a is AnyLangValue anyA)
        {
            return anyA.Negate();
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 执行取反");
    }
}
