using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.Value;

/// <summary>强类型别名的运行时值：保留模块声明身份与底层不可变标量，不隐式参与底层运算。</summary>
public sealed partial class DistinctValueLangValue(
    string typeIdentity,
    string typeName,
    LangValueType baseValue,
    SourcePosition position = default) : LangValueType(position)
{
    public string TypeIdentity { get; } = typeIdentity;
    public string TypeName { get; } = typeName;
    public LangValueType BaseValue { get; } = baseValue;

    public override bool Equal(LangValueType? otherValueType) =>
        otherValueType is DistinctValueLangValue other &&
        string.Equals(TypeIdentity, other.TypeIdentity, StringComparison.Ordinal) &&
        BaseValue.Equal(other.BaseValue);

    public override bool Equals(object? obj) =>
        obj is DistinctValueLangValue other && Equal(other);

    public override int GetHashCode() =>
        HashCode.Combine(StringComparer.Ordinal.GetHashCode(TypeIdentity),
            BaseValue.GetValue()?.GetHashCode() ?? 0);

    public override LangValueType Dot(LangExpression dotExpression, Old8Lang.Interpreter.VariateManager manager)
    {
        if (dotExpression is LangId { IdName: "Value" })
            return BaseValue;
        if (dotExpression is LangId id)
            throw new AttributeError(this, id.IdName, TypeName);
        throw new InvalidOperationError(this, $"强类型别名 '{TypeName}' 只支持读取只读成员 'Value'");
    }

    public override object? GetValue() => BaseValue.GetValue();

    public override string ToString() => $"{TypeName}({BaseValue.ToDisplayString()})";

    public override string TypeToString() => TypeName;
}
