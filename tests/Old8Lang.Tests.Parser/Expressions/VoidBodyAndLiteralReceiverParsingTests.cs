using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Expression;

/// <summary>
/// 两处语法边界的解析契约：lambda / 函数体内的裸 <c>void</c> 归一为 void 字面量；
/// 字面量接收者可直接接成员访问（<c>42.ToStr()</c>）。
/// </summary>
[Collection("Sequential")]
public class VoidBodyAndLiteralReceiverParsingTests
{
    private static SetStatement ParseSingleAssignment(string code)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new LangParser.LangParser(tokens, code);
        var program = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(program, code);
        return Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
    }

    [Fact]
    public void EmptyLambdaWithVoidBody_ProducesVoidLiteralReturn()
    {
        var assignment = ParseSingleAssignment("doNothing <- () -> void");
        var lambda = Assert.IsType<LambdaExpression>(assignment.Value);

        var returnStatement = Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body.OtherStatements));
        var literal = Assert.IsType<ScalarLiteralExpression>(returnStatement.Expression);
        Assert.Equal(LiteralKind.Void, literal.Kind);
    }

    [Fact]
    public void BlockLambdaWithReturnVoid_ProducesVoidLiteralReturn()
    {
        var assignment = ParseSingleAssignment("f <- () -> { return void }");
        var lambda = Assert.IsType<LambdaExpression>(assignment.Value);

        var returnStatement = Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body.OtherStatements));
        var literal = Assert.IsType<ScalarLiteralExpression>(returnStatement.Expression);
        Assert.Equal(LiteralKind.Void, literal.Kind);
    }

    [Fact]
    public void IntLiteralReceiver_ParsesAsMemberCall()
    {
        var assignment = ParseSingleAssignment("x <- 42.ToStr()");

        var member = Assert.IsType<Operation>(assignment.Value);
        Assert.Equal(LangTokenType.Dot, member.Opera);

        var receiver = Assert.IsType<ScalarLiteralExpression>(member.Left);
        Assert.Equal(LiteralKind.Int, receiver.Kind);
        Assert.Equal(42, receiver.LiteralValue);

        var call = Assert.IsType<CallExpression>(member.Right);
        Assert.Equal("ToStr", call.Id.IdName);
        Assert.Empty(call.Arguments);
    }

    [Fact]
    public void DoubleLiteralReceiver_ParsesAsMemberCall()
    {
        var assignment = ParseSingleAssignment("x <- 1.5.ToStr()");

        var member = Assert.IsType<Operation>(assignment.Value);
        var receiver = Assert.IsType<ScalarLiteralExpression>(member.Left);
        Assert.Equal(LiteralKind.Double, receiver.Kind);
        Assert.Equal(1.5, receiver.LiteralValue);

        var call = Assert.IsType<CallExpression>(member.Right);
        Assert.Equal("ToStr", call.Id.IdName);
    }

    [Fact]
    public void TrailingDotDoubleLiteral_StillParsesAsFloat()
    {
        var assignment = ParseSingleAssignment("x <- 1.");

        var literal = Assert.IsType<ScalarLiteralExpression>(assignment.Value);
        Assert.Equal(LiteralKind.Double, literal.Kind);
        Assert.Equal(1.0, literal.LiteralValue);
    }
}
