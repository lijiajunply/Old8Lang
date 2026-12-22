using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// GetEnv 函数 - 获取环境变量
/// </summary>
public sealed class GetEnvFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetEnv", "getEnv"];
    public override string[] ParameterNames => ["key"];

    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var key = results[0].ToDisplayString();

        var value = Environment.GetEnvironmentVariable(key);
        return value != null ? new StringLangValue(value) : new NullLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(string);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 0)
            return null;

        var key = arguments[0]?.ToString();
        if (string.IsNullOrEmpty(key))
            return null;

        return Environment.GetEnvironmentVariable(key);
    }
}
