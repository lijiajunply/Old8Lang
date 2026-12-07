using Old8Lang.AST.Expression;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Visitor;

public partial class InterpreterVisitor
{
    /// <summary>
    /// 管道表达式：先对左侧求值一次，再按 <c>F(left, args)</c> 形式调用右侧目标。
    /// </summary>
    public LangValueType VisitPipelineExpression(PipelineExpression node)
    {
        var leftValue = node.Left.Accept(this);
        // 左侧只求值一次：把已求值结果包成直接返回该值的表达式，
        // 否则生成器会被再次步进、元组/字典/数组字面量会被重新求值。
        var lowering = PipelineCallLowering.Lower(node, new ValueExpression(leftValue));
        return lowering.Accept(this);
    }
}
