using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Dictionary;

/// <summary>
/// Dictionary.IsEmpty() - 检查字典是否为空
/// </summary>
public class DictIsEmptyMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsEmpty", "isEmpty"];
    public override Type TargetType => typeof(DictionaryLangValue);
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var dict = (DictionaryLangValue)instance;
        return new BoolLangValue(dict.Value.Count == 0);
    }

    public static bool IsEmptyHelper(Dictionary<object, object> dict)
    {
        return dict.Count == 0;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(bool);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is Dictionary<object, object> dict)
        {
            return dict.Count == 0;
        }
        throw new ArgumentException("实例必须是 Dictionary 类型");
    }
}
