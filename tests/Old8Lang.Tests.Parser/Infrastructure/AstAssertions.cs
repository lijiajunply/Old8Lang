using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;

namespace Old8Lang.Tests.Parser.Infrastructure;

/// <summary>显式 AST 结构与源位置断言。</summary>
public static class AstAssertions
{
    public static T SingleStatement<T>(BlockStatement block) where T : OldStatement
    {
        Assert.Equal(1, block.Count);
        return Assert.IsType<T>(block[0]);
    }

    public static T Expression<T>(LangExpression expression) where T : LangExpression =>
        Assert.IsType<T>(expression);

    public static void Position(IOldLangTree node, int line, int column = -1)
    {
        Assert.Equal(line, node.Position.Line);
        if (column >= 0) Assert.Equal(column, node.Position.Column);
    }
}
