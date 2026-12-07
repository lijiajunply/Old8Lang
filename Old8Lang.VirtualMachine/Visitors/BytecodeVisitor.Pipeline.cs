using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.AST.Visitor;

public partial class BytecodeVisitor
{
    private int _pipelineTempCounter;

    /// <summary>
    /// 管道表达式：左值先求值并写入临时局部槽位（只求值一次），
    /// 再以该槽位作为首参调用右侧目标。
    /// </summary>
    public Instruction? VisitPipelineExpression(PipelineExpression node)
    {
        MarkPosition(node);

        node.Left.Accept(this);
        var tempName = $"$pipe_left_{_pipelineTempCounter++}";
        var tempIndex = _compiler.AllocateLocal(tempName);
        Emit(OpCode.StoreLocal, tempIndex);

        var leftRef = new LangId(tempName, position: node.Left.Position);
        PipelineCallLowering.Lower(node, leftRef).Accept(this);
        return null;
    }
}
