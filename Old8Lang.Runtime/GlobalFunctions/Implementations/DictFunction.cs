using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Dict 函数 - 创建空字典
/// </summary>
public sealed class DictFunction : BaseGlobalFunction
{
    public override string[] Names => ["Dict", "dict"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        return new DictionaryLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(Dictionary<object, object>);
    }
    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        // VM 模式下字典字面量统一表示为 Dictionary<object, object>，Dict() 保持一致
        return new Dictionary<object, object>();
    }
}