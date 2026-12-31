using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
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
        if (results[0] is not StringLangValue keyValue)
            throw new TypeError(position, "string", results[0].TypeToString(), "GetEnv 的参数必须是字符串");
        var key = keyValue.Value;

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

        if (arguments[0] is not string key)
            throw new TypeError(new SourcePosition(), "string", arguments[0]?.GetType().Name ?? "null",
                "GetEnv 的参数必须是字符串");
        if (string.IsNullOrEmpty(key))
            return null;

        return Environment.GetEnvironmentVariable(key);
    }
}
