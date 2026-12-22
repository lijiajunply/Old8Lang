using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;


namespace Old8Lang.InstanceMethods.Implementations.ValueType;

/// <summary>
/// LangValueType.ToInt() - 转换为整数类型
/// </summary>
public class ValueTypeToIntMethod : BaseValueTypeMethod
{
    public override string[] Names => ["ToInt", "toInt"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type DeclaredReturnType => typeof(IntLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        return ConvertToInt(instance);
    }

    public static int ConvertToIntHelper(LangValueType type)
    {
        return ConvertToInt(type).Value;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var langValue = ConvertToLangValueType(instance);
        var result = ConvertToInt(langValue);
        return result.Value;
    }

    private static IntLangValue ConvertToInt(LangValueType type) => LangValueConversion.ToInt(type);
}
