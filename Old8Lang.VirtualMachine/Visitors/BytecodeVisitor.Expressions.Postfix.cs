using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 后缀自增/自减表达式
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitPostfixUpdateExpression(PostfixUpdateExpression node)
    {
        MarkPosition(node);

        // 先取旧值并校验为数值，再存到临时槽；随后走与普通赋值一致的写入路径完成自增/自减，最后压回旧值。
        node.Target.Accept(this);
        Emit(OpCode.CallNative, new object[] { 1, "__validate_postfix" });
        int oldValueLocal = _compiler.AllocateLocal();
        Emit(OpCode.StoreLocal, oldValueLocal);

        var target = new LangId(node.Target.IdName, position: node.Target.Position);
        var one = new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.Int, 1, node.Position));
        var updated = new Operation(
            target,
            node.IsIncrement ? LangTokenType.Plus : LangTokenType.Minus,
            one,
            node.Position);
        new SetStatement(
            new LangId(node.Target.IdName, position: node.Target.Position),
            updated,
            node.Position).Accept(this);

        Emit(OpCode.LoadLocal, oldValueLocal);
        _compiler.FreeLocal(oldValueLocal);
        return null;
    }
}
