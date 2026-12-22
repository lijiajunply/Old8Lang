using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.ToBool() - 转换为布尔类型
/// </summary>
public class ValueTypeToBoolMethod : BaseValueTypeMethod
{
    public override string[] Names => ["ToBool", "toBool"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type DeclaredReturnType => typeof(BoolLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ConvertToBool(instance);
    }

    public static bool ConvertToBoolHelper(LangValueType type)
    {
        return ConvertToBool(type).Value;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        var result = ConvertToBool(langValue);
        return result.Value;
    }

    private static BoolLangValue ConvertToBool(LangValueType type) => LangValueConversion.ToBool(type);
}
