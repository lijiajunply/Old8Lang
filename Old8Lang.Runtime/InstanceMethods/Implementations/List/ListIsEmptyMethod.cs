using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.InstanceMethods.Implementations.List;

/// <summary>
/// List.IsEmpty() - 检查列表是否为空
/// </summary>
public class ListIsEmptyMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsEmpty", "isEmpty"];
    public override Type TargetType => typeof(ListLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var list = (ListLangValue)instance;
        return new BoolLangValue(list.Values.Count == 0);
    }

    public static bool IsEmptyHelper(System.Collections.ICollection list)
    {
        return list.Count == 0;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(bool);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is List<object?> list)
        {
            return list.Count == 0;
        }

        throw new ArgumentException("实例必须是 List<object?> 类型");
    }
}
