using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.ToDouble() - 转换为浮点数类型
/// </summary>
public class ValueTypeToDoubleMethod : BaseValueTypeMethod
{
    public override string[] Names => ["ToDouble", "toDouble"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type DeclaredReturnType => typeof(DoubleLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ConvertToDouble(instance);
    }

    public static double ConvertToDoubleHelper(LangValueType type)
    {
        return ConvertToDouble(type).Value;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(double);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        var result = ConvertToDouble(langValue);
        return result.Value;
    }

    private static DoubleLangValue ConvertToDouble(LangValueType type) => LangValueConversion.ToDouble(type);
}
