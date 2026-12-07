using Old8Lang.LangParser;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 管道调用降级：把 <c>left |&gt; 目标(参数)</c> 改写成与手写调用完全同形的 AST。
/// </summary>
/// <remarks>
/// 点链目标必须降级为 <c>Operation(receiver, ., CallExpression(method, [left, ...]))</c>，
/// 即方法调用形态；若只把点链当作函数值再调用，接收者绑定会丢失（<c>this</c> 未定义）。
/// </remarks>
public static class PipelineCallLowering
{
    /// <summary>构造等价的调用表达式。</summary>
    public static LangExpression Lower(PipelineExpression node, LangExpression left)
    {
        switch (node.Right)
        {
            case CallExpression idCall:
                return new CallExpression(idCall.Id, InsertLeft(idCall.Arguments, left),
                    idCall.NamedArguments, idCall.Position);
            case LangId id:
                return new CallExpression(id, [left], position: node.Position);
            case FunctionCallExpression call:
                return new FunctionCallExpression(call.FunctionExpression, InsertLeft(call.Arguments, left),
                    call.NamedArguments, call.Position);
            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } member
                when member.Right is not null:
                return LowerMemberCall(member, left, node.Position);
            default:
                throw new InvalidOperationException($"不支持的管道右侧表达式：{node.Right}");
        }
    }

    private static Operation LowerMemberCall(Operation member, LangExpression left, SourcePosition position)
    {
        var call = member.Right switch
        {
            LangId id => new CallExpression(id, [left], position: position),
            CallExpression idCall => new CallExpression(idCall.Id, InsertLeft(idCall.Arguments, left),
                idCall.NamedArguments, idCall.Position),
            _ => throw new InvalidOperationException($"不支持的管道点链目标：{member.Right}")
        };

        return new Operation(member.Left, member.Opera, call, member.Position);
    }

    private static List<LangExpression> InsertLeft(List<LangExpression> arguments, LangExpression left)
    {
        var result = new List<LangExpression>(arguments.Count + 1) { left };
        result.AddRange(arguments);
        return result;
    }
}
