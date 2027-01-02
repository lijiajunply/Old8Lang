using System.Globalization;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 小数值
/// </summary>
/// <param name="doubleValue"></param>
/// <param name="position"></param>
public partial class DoubleLangValue(double doubleValue = 0, SourcePosition position = default)
    : LangValueType(position), IPoolable, ILiteralSyntax
{
    public double Value = doubleValue;

    /// <inheritdoc />
    public object LiteralValue => Value;

    public LiteralKind Kind => LiteralKind.Double;

    public override LangValueType Plus(LangValueType otherLangValueType)
    {
        if (otherLangValueType is EnumLangValue enumVal)
            otherLangValueType = IntLangValue.Create(enumVal.Value);
        if (otherLangValueType is StringLangValue)
        {
            // 字符串拼接：数字 + 字符串 = 字符串
            return new StringLangValue(Value + otherLangValueType.ToDisplayString());
        }

        if (otherLangValueType is not IntLangValue and not DoubleLangValue)
            throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的加法操作");

        var result = Value + double.Parse(otherLangValueType.ToString(), CultureInfo.InvariantCulture);
        return Create(result);
    }

    public override LangValueType Minus(LangValueType otherLangValueType)
    {
        if (otherLangValueType is EnumLangValue enumVal)
            otherLangValueType = IntLangValue.Create(enumVal.Value);
        if (otherLangValueType is not IntLangValue and not DoubleLangValue)
            throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的减法操作");

        var result = Value - double.Parse(otherLangValueType.ToString(), CultureInfo.InvariantCulture);
        return Create(result);
    }

    public override LangValueType Times(LangValueType otherLangValueType)
    {
        if (otherLangValueType is EnumLangValue enumVal)
            otherLangValueType = IntLangValue.Create(enumVal.Value);
        if (otherLangValueType is not IntLangValue and not DoubleLangValue)
            throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的乘法操作");

        var result = Value * double.Parse(otherLangValueType.ToString(), CultureInfo.InvariantCulture);
        return Create(result);
    }

    public override LangValueType Divide(LangValueType otherLangValueType) =>
        Divide(otherLangValueType, Position);

    public LangValueType Divide(LangValueType otherLangValueType, SourcePosition operationPosition)
    {
        if (otherLangValueType is EnumLangValue enumVal)
            otherLangValueType = IntLangValue.Create(enumVal.Value);
        if (otherLangValueType is IntLangValue intValue)
        {
            if (intValue.Value == 0)
            {
                throw new ZeroDivisionError(ResolveOperationPosition(operationPosition));
            }

            return Create(Value / intValue.Value);
        }

        if (otherLangValueType is DoubleLangValue doubleValue)
        {
            if (doubleValue.Value == 0.0)
            {
                throw new ZeroDivisionError(ResolveOperationPosition(operationPosition));
            }

            return Create(Value / doubleValue.Value);
        }

        throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的除法操作");
    }

    public override LangValueType Mod(LangValueType otherLangValueType) =>
        Mod(otherLangValueType, Position);

    public LangValueType Mod(LangValueType otherLangValueType, SourcePosition operationPosition)
    {
        if (otherLangValueType is EnumLangValue enumVal)
            otherLangValueType = IntLangValue.Create(enumVal.Value);
        double divisor;
        if (otherLangValueType is IntLangValue intValue)
        {
            if (intValue.Value == 0)
            {
                throw new ZeroDivisionError(ResolveOperationPosition(operationPosition));
            }

            divisor = intValue.Value;
        }
        else if (otherLangValueType is DoubleLangValue doubleValue)
        {
            if (doubleValue.Value == 0.0)
            {
                throw new ZeroDivisionError(ResolveOperationPosition(operationPosition));
            }

            divisor = doubleValue.Value;
        }
        else
        {
            throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的取模操作");
        }

        var result = Value % divisor;
        if (double.IsNaN(result))
        {
            throw new OverflowError(this, "浮点数取模产生NaN");
        }
        // Allow infinity values as they are mathematically valid
        return Create(result);
    }

    private SourcePosition ResolveOperationPosition(SourcePosition operationPosition) =>
        operationPosition.Line > 0 ? operationPosition : Position;

    public override LangValueType Power(LangValueType otherLangValueType)
    {
        double exponent;
        if (otherLangValueType is IntLangValue intValue)
        {
            exponent = intValue.Value;
        }
        else if (otherLangValueType is DoubleLangValue doubleValue)
        {
            exponent = doubleValue.Value;
        }
        else
        {
            throw new InvalidOperationError(this, $"不支持浮点数与类型 '{otherLangValueType.GetType().Name}' 的幂运算");
        }

        if (Value == 0 && exponent < 0)
            throw new ZeroDivisionError(ResolveOperationPosition(Position));
        var result = Math.Pow(Value, exponent);
        if (double.IsNaN(result))
        {
            throw new OverflowError(this, "浮点数幂运算产生NaN");
        }
        // Allow infinity values as they are mathematically valid
        return Create(result);
    }


    public override bool Less(LangValueType? otherValue)
    {
        if (otherValue is DoubleLangValue d)
            return Value < d.Value;
        if (otherValue is IntLangValue i)
            return Value < i.Value;
        throw new InvalidOperationError(this, $"不支持与 {otherValue?.TypeToString()} 类型进行比较");
    }

    public override bool Greater(LangValueType? otherValue)
    {
        if (otherValue is DoubleLangValue d)
            return Value > d.Value;
        if (otherValue is IntLangValue i)
            return Value > i.Value;
        throw new InvalidOperationError(this, $"不支持与 {otherValue?.TypeToString()} 类型进行比较");
    }

    public override bool LessEqual(LangValueType? otherValue)
    {
        if (otherValue is DoubleLangValue d)
            return Value <= d.Value;
        if (otherValue is IntLangValue i)
            return Value <= i.Value;
        throw new InvalidOperationError(this, $"不支持与 {otherValue?.TypeToString()} 类型进行比较");
    }

    public override bool GreaterEqual(LangValueType? otherValue)
    {
        if (otherValue is DoubleLangValue d)
            return Value >= d.Value;
        if (otherValue is IntLangValue i)
            return Value >= i.Value;
        throw new InvalidOperationError(this, $"不支持与 {otherValue?.TypeToString()} 类型进行比较");
    }

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public override bool Equal(LangValueType? otherValueType)
    {
        if (otherValueType is DoubleLangValue b)
            return Value == b.Value;
        if (otherValueType is IntLangValue i)
            return Value == i.Value;
        return false;
    }

    public override object GetValue() => Value;

    protected override LangValueType ConverseCore(LangValueType otherLangValueType, Runtime.Contracts.IRuntimeContext context)
    {
        if (otherLangValueType is not TypeLangValue value)
            throw new TypeError(this, "TypeValue", otherLangValueType.GetType().Name);

        return value.Value switch
        {
            "Int" or "int" => IntLangValue.Create((int)Value),
            "Bool" or "bool" => BoolLangValue.Create(Value > 0),
            "String" or "string" => StringLangValue.Create(Value.ToString(CultureInfo.InvariantCulture)),
            "char" or "Char" => throw new TypeError(this, "char", $"无法将 double 转换为 char"),
            "Double" or "double" => this,
            _ => throw new TypeError(this, $"不支持的类型转换: {GetType().Name} 到 {value.Value}")
        };
    }

    /// <summary>
    /// 重置对象状态，使其可以被复用
    /// </summary>
    public void Reset()
    {
        Value = 0;
        // Position是只读属性，无法修改
    }

    /// <summary>
    /// 从对象池获取DoubleLangValue实例
    /// </summary>
    /// <param name="value">小数值</param>
    /// <param name="position">源码位置</param>
    /// <returns>DoubleLangValue实例</returns>
    public static DoubleLangValue Create(double value, SourcePosition position = default)
    {
        var instance = ObjectPoolManager.Instance.DoublePool.Get();
        instance.Value = value;
        instance.Position = position;
        return instance;
    }

    /// <summary>
    /// 将实例归还到对象池
    /// </summary>
    public void ReturnToPool()
    {
        ObjectPoolManager.Instance.DoublePool.Return(this);
    }
}
