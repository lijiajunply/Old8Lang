using System.Reflection.Emit;
using Old8Lang.AST.Expression;

namespace Old8Lang.AST.Visitor;

public partial class CompilerVisitor
{
    private int _pipelineTempCounter;

    /// <summary>
    /// 管道表达式：左值先求值并存入临时局部变量（只求值一次），
    /// 再以该临时变量作为首参调用右侧目标。
    /// </summary>
    public object? VisitPipelineExpression(PipelineExpression node)
    {
        var leftType = node.Left.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (leftType == typeof(void)) leftType = typeof(object);

        node.Left.Accept(this);
        var tempName = $"$pipe_left_{_pipelineTempCounter++}";
        var temp = ilGenerator.DeclareLocal(leftType);
        ilGenerator.Emit(OpCodes.Stloc, temp);

        local.LocalVar[tempName] = temp;
        local.LocalVarTypes[tempName] = leftType;
        try
        {
            var leftRef = new LangId(tempName, position: node.Left.Position);
            PipelineCallLowering.Lower(node, leftRef).Accept(this);
        }
        finally
        {
            local.LocalVar.Remove(tempName);
            local.LocalVarTypes.Remove(tempName);
        }

        return null;
    }
}
