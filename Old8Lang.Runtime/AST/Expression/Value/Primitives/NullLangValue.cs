using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// Null值
/// </summary>
/// <param name="position">位置</param>
public partial class NullLangValue(SourcePosition position = default) : LangValueType(position), ILiteralSyntax
{

    /// <inheritdoc />
    public object? LiteralValue => null;

    public LiteralKind Kind => LiteralKind.Null;

    /// <summary>
    /// 单例实例，用于减少对象创建
    /// </summary>
    public static readonly NullLangValue Instance = new();

    /// <summary>
    /// 语言显示形式与字面量一致（小写 null）。类型名仍是 <c>Null</c>（<c>TypeToString</c>）。
    /// </summary>
    public override string ToString() => "null";

    public override bool Equal(LangValueType? otherValueType)
    {
        return otherValueType is NullLangValue;
    }

    protected override LangValueType ConverseCore(LangValueType otherLangValueType, Runtime.Contracts.IRuntimeContext context)
    {
        if (otherLangValueType is not TypeLangValue value)
            throw new TypeError(this, "TypeValue", otherLangValueType.GetType().Name);

        return value.Value switch
        {
            "Bool" or "bool" => BoolLangValue.Create(false, Position),
            "String" or "string" => StringLangValue.Create("null", Position),
            "Int" or "int" => IntLangValue.Create(0, Position),
            "Double" or "double" => DoubleLangValue.Create(0.0, Position),
            "Char" or "char" => CharLangValue.Create('\0', Position),
            _ => throw new TypeError(this, "不支持的类型转换")
        };
    }

    public override object? GetValue() => null;

    /// <summary>
    /// null 接收者的成员/方法访问统一报 <see cref="NullReferenceError"/>（ToStr() 仍返回 "null"）。
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is Instance { Ids.Count: 0 } instance && instance.Id.IdName == "ToStr")
        {
            return StringLangValue.Create("null", Position);
        }

        var memberName = dotExpression switch
        {
            Instance instanceExpression => instanceExpression.Id.IdName,
            LangId id => id.IdName,
            _ => "成员"
        };

        throw new NullReferenceError(Position, memberName);
    }

}
