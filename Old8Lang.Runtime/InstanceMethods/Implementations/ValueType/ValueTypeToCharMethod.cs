using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.ToChar() - 转换为字符类型
/// </summary>
public class ValueTypeToCharMethod : BaseValueTypeMethod
{
    public override string[] Names => ["ToChar", "toChar"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type DeclaredReturnType => typeof(CharLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ConvertToChar(instance);
    }

    public static char ConvertToCharHelper(LangValueType type)
    {
        return ConvertToChar(type).Value;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(char);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        var result = ConvertToChar(langValue);
        return result.Value;
    }

    private static CharLangValue ConvertToChar(LangValueType type) => LangValueConversion.ToChar(type);
}
