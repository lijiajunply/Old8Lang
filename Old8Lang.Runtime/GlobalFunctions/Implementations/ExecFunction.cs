using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Exec 函数 - 动态执行代码字符串
/// </summary>
public sealed class ExecFunction : BaseGlobalFunction
{
    public override string[] Names => ["Exec", "exec"];
    public override string[] ParameterNames => ["code"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        
        if (results[0] is not StringLangValue execStringValue)
            throw new TypeError(parameters[0], "StringValue", results[0].GetType().Name);
            
        var statement = manager.Interpreter.Build(code: execStringValue.Value);
        statement.Accept(RuntimeVisitors.CreateInterpreter(manager));
        return new VoidLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }
    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments[0] is not string)
            throw new TypeError(new SourcePosition(), "string", arguments[0]?.GetType().Name ?? "null",
                "Exec 的参数必须是字符串");
        // VM / IL 模式下不支持动态执行，合法字符串参数为无操作。
        return null;
    }
}