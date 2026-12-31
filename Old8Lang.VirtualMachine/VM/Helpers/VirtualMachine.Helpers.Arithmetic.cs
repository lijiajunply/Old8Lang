using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 算术运算（类型化热路径 + 动态/重载慢路径）
/// </summary>
public partial class VirtualMachine
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Add(VmValue a, VmValue b) => Add(a, b, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Add(VmValue a, VmValue b, Instruction instruction) => Add(a, b, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Add(VmValue a, VmValue b, SourcePosition position) => Add(a, b, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Add(VmValue a, VmValue b, Instruction? instruction, SourcePosition position)
    {
        // 极热路径：32 位整数加法，溢出时按 C4 报 OVERFLOW_ERROR
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            long fastResult = (long)a.AsInt + b.AsInt;
            if (fastResult is > int.MaxValue or < int.MinValue)
                throw new OverflowError(ResolveOverflowPosition(instruction, position), "整数加法");

            return VmValue.FromInt((int)fastResult);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsDouble + b.AsDouble);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsInt + b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Int)
            return VmValue.FromDouble(a.AsDouble + b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsLong + b.AsLong);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsInt + b.AsLong);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Int)
            return VmValue.FromLong(a.AsLong + b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsLong + b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Long)
            return VmValue.FromDouble(a.AsDouble + b.AsLong);

        return VmValue.FromObject(AddSlow(a.ToObject(), b.ToObject(), ResolveOverflowPosition(instruction, position)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledAdd(Instruction instruction, VmValue a, VmValue b) => Add(a, b, instruction);

    private static SourcePosition ResolveOverflowPosition(Instruction? instruction, SourcePosition position) =>
        instruction is not null ? GetPosition(instruction) : position;

    private static VmValue NormalizeEnumOperand(VmValue value) =>
        value.Kind == VmValueKind.Object && value.AsObject is EnumLangValue enumValue
            ? VmValue.FromInt(enumValue.Value)
            : value;

    private static LangValueType PlusLang(LangValueType left, LangValueType right, SourcePosition position) =>
        left is IntLangValue intLeft ? intLeft.Plus(right, position) : left.Plus(right);

    private static LangValueType MinusLang(LangValueType left, LangValueType right, SourcePosition position) =>
        left is IntLangValue intLeft ? intLeft.Minus(right, position) : left.Minus(right);

    private static LangValueType TimesLang(LangValueType left, LangValueType right, SourcePosition position) =>
        left is IntLangValue intLeft ? intLeft.Times(right, position) : left.Times(right);

    private static LangValueType DivideLang(LangValueType left, LangValueType right, SourcePosition position) =>
        left is IntLangValue intLeft ? intLeft.Divide(right, position) : left.Divide(right);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Sub(VmValue a, VmValue b) => Sub(a, b, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Sub(VmValue a, VmValue b, Instruction instruction) => Sub(a, b, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Sub(VmValue a, VmValue b, SourcePosition position) => Sub(a, b, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Sub(VmValue a, VmValue b, Instruction? instruction, SourcePosition position)
    {
        // 极热路径：32 位整数减法，溢出按 C4 报 OVERFLOW_ERROR
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            long fastResult = (long)a.AsInt - b.AsInt;
            if (fastResult is > int.MaxValue or < int.MinValue)
                throw new OverflowError(ResolveOverflowPosition(instruction, position), "整数减法");

            return VmValue.FromInt((int)fastResult);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsDouble - b.AsDouble);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsInt - b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Int)
            return VmValue.FromDouble(a.AsDouble - b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsLong - b.AsLong);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsInt - b.AsLong);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Int)
            return VmValue.FromLong(a.AsLong - b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsLong - b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Long)
            return VmValue.FromDouble(a.AsDouble - b.AsLong);

        return VmValue.FromObject(SubSlow(a.ToObject(), b.ToObject(), ResolveOverflowPosition(instruction, position)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledSub(Instruction instruction, VmValue a, VmValue b) => Sub(a, b, instruction);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mul(VmValue a, VmValue b) => Mul(a, b, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mul(VmValue a, VmValue b, Instruction instruction) => Mul(a, b, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mul(VmValue a, VmValue b, SourcePosition position) => Mul(a, b, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mul(VmValue a, VmValue b, Instruction? instruction, SourcePosition position)
    {
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            long fastResult = (long)a.AsInt * b.AsInt;
            if (fastResult is > int.MaxValue or < int.MinValue)
                throw new OverflowError(ResolveOverflowPosition(instruction, position), "整数乘法");

            return VmValue.FromInt((int)fastResult);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsDouble * b.AsDouble);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsInt * b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Int)
            return VmValue.FromDouble(a.AsDouble * b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsLong * b.AsLong);

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Long)
            return VmValue.FromLong(a.AsInt * b.AsLong);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Int)
            return VmValue.FromLong(a.AsLong * b.AsInt);

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Double)
            return VmValue.FromDouble(a.AsLong * b.AsDouble);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Long)
            return VmValue.FromDouble(a.AsDouble * b.AsLong);

        return VmValue.FromObject(MulSlow(a.ToObject(), b.ToObject(), ResolveOverflowPosition(instruction, position)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledMul(Instruction instruction, VmValue a, VmValue b) => Mul(a, b, instruction);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Div(VmValue a, VmValue b) => Div(a, b, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Div(VmValue a, VmValue b, Instruction instruction) => Div(a, b, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Div(VmValue a, VmValue b, SourcePosition position) => Div(a, b, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Div(VmValue a, VmValue b, Instruction? instruction, SourcePosition position)
    {
        a = NormalizeEnumOperand(a);
        b = NormalizeEnumOperand(b);
        var errorPosition = ResolveOverflowPosition(instruction, position);
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            if (b.AsInt == 0)
                throw new ZeroDivisionError(errorPosition);
            if (a.AsInt == int.MinValue && b.AsInt == -1)
                throw new OverflowError(errorPosition, "整数除法");
            return VmValue.FromInt(a.AsInt / b.AsInt);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Double)
        {
            if (b.AsDouble == 0.0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsDouble / b.AsDouble);
        }

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Double)
        {
            if (b.AsDouble == 0.0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsInt / b.AsDouble);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Int)
        {
            if (b.AsInt == 0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsDouble / b.AsInt);
        }

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Long)
        {
            if (b.AsLong == 0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromLong(a.AsLong / b.AsLong);
        }

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Long)
        {
            if (b.AsLong == 0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromLong(a.AsInt / b.AsLong);
        }

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Int)
        {
            if (b.AsInt == 0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromLong(a.AsLong / b.AsInt);
        }

        if (a.Kind == VmValueKind.Long && b.Kind == VmValueKind.Double)
        {
            if (b.AsDouble == 0.0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsLong / b.AsDouble);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Long)
        {
            if (b.AsLong == 0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsDouble / b.AsLong);
        }

        return VmValue.FromObject(DivSlow(a.ToObject(), b.ToObject(), errorPosition));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mod(VmValue a, VmValue b) => Mod(a, b, null, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mod(VmValue a, VmValue b, Instruction instruction) => Mod(a, b, instruction, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mod(VmValue a, VmValue b, SourcePosition position) => Mod(a, b, null, position);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Mod(VmValue a, VmValue b, Instruction? instruction, SourcePosition position)
    {
        a = NormalizeEnumOperand(a);
        b = NormalizeEnumOperand(b);
        var errorPosition = ResolveOverflowPosition(instruction, position);
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            if (b.AsInt == 0)
                throw new ZeroDivisionError(errorPosition);
            return a.AsInt == int.MinValue && b.AsInt == -1
                ? VmValue.FromInt(0)
                : VmValue.FromInt(a.AsInt % b.AsInt);
        }

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Double)
        {
            if (b.AsDouble == 0.0)
                throw new ZeroDivisionError(errorPosition);
            return VmValue.FromDouble(a.AsDouble % b.AsDouble);
        }

        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Double)
            return ModMixed(a.AsInt, b.AsDouble, errorPosition);

        if (a.Kind == VmValueKind.Double && b.Kind == VmValueKind.Int)
            return ModMixed(a.AsDouble, b.AsInt, errorPosition);

        return VmValue.FromObject(ModSlow(a.ToObject(), b.ToObject()));
    }

    /// <summary>int 与 double 混合取模；除数为零时报语言级除零错误并指向操作位置。</summary>
    private static VmValue ModMixed(double dividend, double divisor, SourcePosition position)
    {
        if (divisor == 0.0)
            throw new ZeroDivisionError(position);

        return VmValue.FromDouble(dividend % divisor);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VmValue Pow(VmValue a, VmValue b, Instruction instruction)
    {
        a = NormalizeEnumOperand(a);
        b = NormalizeEnumOperand(b);
        var errorPosition = ResolveOverflowPosition(instruction, default);
        var zeroBase = a.Kind switch
        {
            VmValueKind.Int => a.AsInt == 0,
            VmValueKind.Long => a.AsLong == 0,
            VmValueKind.Double => a.AsDouble == 0.0,
            _ => false
        };
        var negativeExponent = b.Kind switch
        {
            VmValueKind.Int => b.AsInt < 0,
            VmValueKind.Long => b.AsLong < 0,
            VmValueKind.Double => b.AsDouble < 0.0,
            _ => false
        };
        if (zeroBase && negativeExponent)
            throw new ZeroDivisionError(errorPosition);

        // 整型底数与指数：结果为整数时保持 int，与解释器/IL 的类型契约一致。
        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
        {
            if (b.AsInt >= 0)
            {
                try { return VmValue.FromInt(Old8Lang.Runtime.CheckedIntegerPower.Calculate(a.AsInt, b.AsInt)); }
                catch (OverflowException) { throw new OverflowError(errorPosition, "整数幂运算"); }
            }
            var intResult = Math.Pow(a.AsInt, b.AsInt);
            if (double.IsNaN(intResult) || double.IsInfinity(intResult))
                throw new OverflowError(errorPosition, "整数幂运算");

            if (intResult == Math.Truncate(intResult) &&
                intResult >= int.MinValue && intResult <= int.MaxValue)
                return VmValue.FromInt((int)intResult);
            return VmValue.FromDouble(intResult);
        }

        if (a.Kind is VmValueKind.Int or VmValueKind.Double or VmValueKind.Long &&
            b.Kind is VmValueKind.Int or VmValueKind.Double or VmValueKind.Long)
        {
            return VmValue.FromDouble(Math.Pow(a.ToDoubleValue(), b.ToDoubleValue()));
        }

        return VmValue.FromObject(PowSlow(a.ToObject(), b.ToObject()));
    }
}

