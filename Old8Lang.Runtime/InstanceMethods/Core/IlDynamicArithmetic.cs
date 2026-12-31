using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using LangObject = Old8Lang.Runtime.LangObject;
using System.Globalization;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 模式下静态类型为 <c>object</c> 的操作数的运行期算术运算助手。
/// </summary>
/// <remarks>
/// 未注解的函数参数、类方法参数或动态集合元素在 IL 中静态类型为 <c>object</c>。
/// 此前直接按 <c>int</c> 拆箱会导致 <c>double</c> / <c>string</c> 等实参抛 <see cref="InvalidCastException"/>；
/// 这里按语言值语义分派并还原为原生值（<c>int</c> / <c>double</c> / <c>string</c> 等）。
/// </remarks>
public static class IlDynamicArithmetic
{
    public static object? Add(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._add(right);
        }

        if (left is int li && right is int ri)
        {
            try
            {
                return checked(li + ri);
            }
            catch (OverflowException)
            {
                return (double)li + ri;
            }
        }

        if ((left is int or double) && (right is int or double))
        {
            return Convert.ToDouble(left, CultureInfo.InvariantCulture) + Convert.ToDouble(right, CultureInfo.InvariantCulture);
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Plus(IlValueBridge.Wrap(right)));
    }

    /// <summary>
    /// 面向 <c>int &lt;- int + object</c> 热路径（如累加动态集合元素）的无装箱加法助手。
    /// 当右操作数为 <c>int</c> 时直接执行整数加法，零装箱零分配；否则回退到完整动态加法语义。
    /// </summary>
    public static int AddIntObjectToInt(int left, object? right)
    {
        if (right is int ri)
        {
            return checked(left + ri);
        }

        return (int)IlValueBridge.CoerceDynamic(Add(left, right), typeof(int))!;
    }

    /// <summary>
    /// 面向 <c>int &lt;- object + int</c> 热路径的无装箱加法助手。
    /// </summary>
    public static int AddObjectIntToInt(object? left, int right)
    {
        if (left is int li)
        {
            return checked(li + right);
        }

        return (int)IlValueBridge.CoerceDynamic(Add(left, right), typeof(int))!;
    }

    public static object? Subtract(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._sub(right);
        }

        if (left is int li && right is int ri)
        {
            try
            {
                return checked(li - ri);
            }
            catch (OverflowException)
            {
                return (double)li - ri;
            }
        }

        if ((left is int or double) && (right is int or double))
        {
            return Convert.ToDouble(left, CultureInfo.InvariantCulture) - Convert.ToDouble(right, CultureInfo.InvariantCulture);
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Minus(IlValueBridge.Wrap(right)));
    }

    public static object? Multiply(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._mul(right);
        }

        if (left is int li && right is int ri)
        {
            try
            {
                return checked(li * ri);
            }
            catch (OverflowException)
            {
                return (double)li * ri;
            }
        }

        if ((left is int or double) && (right is int or double))
        {
            return Convert.ToDouble(left, CultureInfo.InvariantCulture) * Convert.ToDouble(right, CultureInfo.InvariantCulture);
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Times(IlValueBridge.Wrap(right)));
    }

    public static object? Divide(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._div(right);
        }

        if (left is int li && right is int ri)
        {
            if (ri == 0)
            {
                throw new ZeroDivisionError(new SourcePosition());
            }

            if (li == int.MinValue && ri == -1)
            {
                throw new OverflowError(new SourcePosition(), "整数除法");
            }

            return li / ri;
        }

        if ((left is int or double) && (right is int or double))
        {
            var rd = Convert.ToDouble(right, CultureInfo.InvariantCulture);
            if (rd == 0.0)
            {
                throw new ZeroDivisionError(new SourcePosition());
            }

            return Convert.ToDouble(left, CultureInfo.InvariantCulture) / rd;
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Divide(IlValueBridge.Wrap(right)));
    }

    public static object? Modulo(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._mod(right);
        }

        if (left is int li && right is int ri)
        {
            if (ri == 0)
            {
                throw new ZeroDivisionError(new SourcePosition());
            }

            if (li == int.MinValue && ri == -1) return 0;
            return li % ri;
        }

        if ((left is int or double) && (right is int or double))
        {
            var rd = Convert.ToDouble(right, CultureInfo.InvariantCulture);
            if (rd == 0.0)
            {
                throw new ZeroDivisionError(new SourcePosition());
            }

            return Convert.ToDouble(left, CultureInfo.InvariantCulture) % rd;
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Mod(IlValueBridge.Wrap(right)));
    }

    public static object? Power(object? left, object? right)
    {
        if (left is LangObject langObj)
        {
            return langObj._pow(right);
        }

        if (left is int li && right is int ri)
        {
            if (li == 0 && ri < 0)
                throw new ZeroDivisionError(new SourcePosition());
            if (ri >= 0)
            {
                try { return Old8Lang.Runtime.CheckedIntegerPower.Calculate(li, ri); }
                catch (OverflowException) { throw new OverflowError(new SourcePosition(), "整数幂运算"); }
            }
            var intResult = Math.Pow(li, ri);
            if (double.IsNaN(intResult) || double.IsInfinity(intResult))
                throw new OverflowError(new SourcePosition(), "整数幂运算");
            return intResult;
        }

        if ((left is int or double) && (right is int or double))
        {
            var ld = Convert.ToDouble(left, CultureInfo.InvariantCulture);
            var rd = Convert.ToDouble(right, CultureInfo.InvariantCulture);
            if (ld == 0.0 && rd < 0.0)
                throw new ZeroDivisionError(new SourcePosition());
            var powResult = Math.Pow(ld, rd);
            if (double.IsNaN(powResult))
                throw new OverflowError(new SourcePosition(), "浮点数幂运算产生NaN");
            return powResult;
        }

        return IlValueBridge.Unwrap(IlValueBridge.Wrap(left).Power(IlValueBridge.Wrap(right)));
    }

    public static object? Negate(object? operand)
    {
        return operand switch
        {
            LangObject langObj => langObj._neg(),
            int i => -i,
            double d => -d,
            long l => -l,
            float f => -f,
            IntLangValue iv => -iv.Value,
            DoubleLangValue dv => -dv.Value,
            _ => throw new InvalidOperationError(new SourcePosition(), "一元负号运算符只支持整数、浮点数或定义了 _neg 方法的类")
        };
    }
}
