using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>Set(…)：从元素集合构造原生哈希集合的全局入口。</summary>
public sealed class SetFunction : BaseGlobalFunction
{
    public override string[] Names => ["Set"];
    public override string[] ParameterNames => ["values"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager,
        SourcePosition position)
    {
        var arguments = EvaluateParameters(parameters, manager);
        return CreateFromArguments(arguments, null, position);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(SetLangValue);

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var values = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            values.Add(argument is LangValueType langValue ? langValue : IlValueBridge.Wrap(argument));
        return CreateFromArguments(values, null, new SourcePosition());
    }

    /// <summary>按 0/1 个实参与可选显式元素类型创建 Set，统一三模式的参数数量与元素校验。</summary>
    public static SetLangValue CreateFromArguments(IReadOnlyList<LangValueType> arguments, string? elementType,
        SourcePosition position)
    {
        if (arguments.Count == 0)
            return new SetLangValue(position) { ElementType = elementType };
        if (arguments.Count > 1)
            throw new ArgumentError(position, $"Set 期望 0 或 1 个参数，但提供了 {arguments.Count} 个");
        return Create(arguments[0], elementType, position);
    }

    public static SetLangValue Create(LangValueType value, SourcePosition position) =>
        Create(value, null, position);

    public static SetLangValue Create(LangValueType value, string? elementType, SourcePosition position)
    {
        switch (value)
        {
            case SetLangValue set:
                return new SetLangValue(set.Snapshot(), elementType ?? set.ElementType, position);
            case ILangList list:
                return new SetLangValue(list.GetItems(), elementType, position);
            default:
                throw new TypeError(position, "Set 或集合", value.TypeToString(),
                    "Set 的参数必须是 Set、列表或数组");
        }
    }
}
