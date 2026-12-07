using Old8Lang.AST.Expression;

namespace Old8Lang.AST.Visitor;

public partial class TypeInferenceVisitor
{
    /// <summary>
    /// 管道表达式按 <c>F(left, args)</c> 的调用形式推断返回类型。
    /// </summary>
    public Type VisitPipelineExpression(PipelineExpression node)
    {
        return PipelineCallLowering.Lower(node, node.Left).Accept(this) ?? typeof(object);
    }
}
