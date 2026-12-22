using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Tuple 函数 - 创建空元组
/// </summary>
public sealed class TupleFunction : BaseGlobalFunction
{
    public override string[] Names => ["Tuple", "tuple"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        return new TupleLangValue([], position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(ValueTuple);
    }
    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return new TupleLangValue([]);
    }
}