using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Syntax;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// union 合成 init 的内部构造守卫：校验封闭标签、负载类型/槽位与重复初始化。
/// 仅供合成 init 调用，不属于用户 API。
/// </summary>
public sealed class UnionInitGuardFunction : BaseGlobalFunction
{
    public override string[] Names => [UnionRuntimeSyntax.InitGuardFunctionName];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => -1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var values = EvaluateParameters(parameters, manager);
        UnionRuntime.ValidateUnionInitCall(
            values[0],
            [.. values.Skip(1).Cast<object?>()],
            position);
        return new BoolLangValue(true);
    }

    public static bool GuardIl(object?[] arguments)
    {
        if (arguments.Length == 0)
            throw new Error.TypeError(default(SourcePosition), "union 构造守卫缺少实例参数");
        var instance = arguments[0];
        var rest = arguments.Length > 1 ? arguments[1..] : [];
        UnionRuntime.ValidateUnionInitCall(instance, rest, default);
        return true;
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters) => typeof(bool);

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 0)
            throw new Error.TypeError(default(SourcePosition), "union 构造守卫缺少实例参数");
        var rest = arguments.Length > 1 ? arguments[1..] : [];
        UnionRuntime.ValidateUnionInitCall(arguments[0], rest, default);
        return true;
    }
}
