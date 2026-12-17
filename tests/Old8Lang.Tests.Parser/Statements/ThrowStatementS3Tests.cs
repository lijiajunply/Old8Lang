using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Syntax;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

[Collection("Sequential")]
public class ThrowStatementS3Tests
{
    [Fact]
    public void ParseThrowStatement_S3_DistinguishesBareNullAndExplicitNullCause()
    {
        const string code = """
            try {
                PrintLine("a")
            } catch (e) {
                throw
            }
            try {
                throw null
            } catch (e) { }
            try {
                throw x from null
            } catch (e) { }
            """;

        var program = ParserTestHost.Parse(code);
        Assert.Equal(3, program.Count);

        var bareTry = Assert.IsType<TryStatement>(program[0]);
        var bare = Assert.IsType<ThrowStatement>(bareTry.CatchClauses[0].Body[0]);
        Assert.True(bare.IsBare);
        Assert.Null(bare.Expression);
        Assert.Null(bare.CauseExpression);
        Assert.False(bare.HasExplicitCause);
        Assert.Equal("throw", bare.ToString());
        Assert.Equal(4, bare.Position.Line);
        Assert.Equal(4, bare.Position.Column);
        Assert.Equal(0, bare.FromPosition.Line);

        var nullTry = Assert.IsType<TryStatement>(program[1]);
        var throwNull = Assert.IsType<ThrowStatement>(nullTry.TryBlock[0]);
        Assert.False(throwNull.IsBare);
        var nullOperand = Assert.IsType<ScalarLiteralExpression>(throwNull.Expression!);
        Assert.Equal(LiteralKind.Null, nullOperand.Kind);
        Assert.Null(throwNull.CauseExpression);
        Assert.False(throwNull.HasExplicitCause);
        Assert.Equal("throw Null", throwNull.ToString());
        Assert.Equal(7, throwNull.Position.Line);
        Assert.Equal(4, throwNull.Position.Column);

        var causeTry = Assert.IsType<TryStatement>(program[2]);
        var withCause = Assert.IsType<ThrowStatement>(causeTry.TryBlock[0]);
        var operand = Assert.IsType<LangId>(withCause.Expression);
        Assert.Equal("x", operand.IdName);
        Assert.Equal(10, operand.Position.Line);
        Assert.Equal(10, operand.Position.Column);
        var cause = Assert.IsType<ScalarLiteralExpression>(withCause.CauseExpression);
        Assert.Equal(LiteralKind.Null, cause.Kind);
        Assert.True(withCause.HasExplicitCause);
        Assert.Equal("throw x from Null", withCause.ToString());
        Assert.Equal(10, withCause.Position.Line);
        Assert.Equal(4, withCause.Position.Column);
        Assert.Equal(10, withCause.FromPosition.Line);
        Assert.Equal(12, withCause.FromPosition.Column);
    }

    [Theory]
    [InlineData("func invalid() {\n    throw\n}", 2, 4)]
    [InlineData("try { PrintLine(\"x\") } catch (e) {\n    func invalid() {\n        throw\n    }\n}", 3, 8)]
    [InlineData("try { PrintLine(\"x\") } catch (e) {\n    f <- () -> {\n        throw\n    }\n}", 3, 8)]
    [InlineData("try { PrintLine(\"x\") } catch (e) {\n    f <- async () -> {\n        throw\n    }\n}", 3, 8)]
    [InlineData("func f() {\n    try { PrintLine(\"x\") } catch (e) {\n        defer {\n            throw\n        }\n    }\n}", 4, 12)]
    [InlineData("try { PrintLine(\"x\") } finally {\n    throw\n}", 2, 4)]
    [InlineData("try {\n    throw\n} catch (e) { }", 2, 4)]
    public void ParseThrowStatement_S3_BareRejectedWithoutActiveCatch(string code, int line, int column)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Equal(line, error.Position.Line);
        Assert.Equal(column, error.Position.Column);
        Assert.Contains("裸 throw", error.Message);
    }

    [Fact]
    public void ParseThrowStatement_S3_BareAllowedInNestedConstructsInsideCatch()
    {
        const string code = """
            try {
                throw "outer"
            } catch (e) {
                if true {
                    for i in [1] {
                        try {
                            throw "inner"
                        } catch (inner) {
                            throw
                        }
                    }
                }
                try {
                    PrintLine("work")
                } finally {
                    throw
                }
                throw
            }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        var catchBlock = tryStmt.CatchClauses[0].Body;
        var ifStmt = Assert.IsType<IfStatement>(catchBlock[0]);
        var forStmt = Assert.IsType<ForInStatement>(ifStmt.Children.First().Block[0]);
        var innerTry = Assert.IsType<TryStatement>(forStmt.Body[0]);
        var innerThrow = Assert.IsType<ThrowStatement>(innerTry.CatchClauses[0].Body[0]);
        Assert.True(innerThrow.IsBare);
        var finallyTry = Assert.IsType<TryStatement>(catchBlock[1]);
        var finallyThrow = Assert.IsType<ThrowStatement>(finallyTry.FinallyBlock![0]);
        Assert.True(finallyThrow.IsBare);
        var outerThrow = Assert.IsType<ThrowStatement>(catchBlock[2]);
        Assert.True(outerThrow.IsBare);
    }

    [Fact]
    public void ParseThrowStatement_S3_FromClauseAndBareSemicolonSeparatesStatements()
    {
        const string code = """
            try {
                throw "x"
            } catch (e) {
                throw x from e // trailing comment
                PrintLine("after1")
                throw;
                PrintLine("after2")
                throw
                    "multiline"
                throw
                    x + 1
            }
            """;

        var program = ParserTestHost.Parse(code);
        var tryStmt = Assert.IsType<TryStatement>(program[0]);
        var block = tryStmt.CatchClauses[0].Body;
        Assert.Equal(6, block.Count);

        Assert.Equal("throw x from e", block[0].ToString());
        Assert.IsType<FuncRunStatement>(block[1]);
        Assert.Equal("throw", block[2].ToString());
        Assert.IsType<FuncRunStatement>(block[3]);
        Assert.Equal("throw \"multiline\"", block[4].ToString());
        Assert.Equal(8, block[4].Position.Line);
        Assert.Equal("throw x+1", block[5].ToString()!.Replace(" + ", "+"));
        Assert.Equal(10, block[5].Position.Line);
    }

    [Theory]
    [InlineData("try {} catch (e) {\n    throw from e\n}", 2, 10, "缺少要抛出的表达式")]
    [InlineData("try {} catch (e) {\n    throw x from\n}", 2, 12, "缺少原因表达式")]
    [InlineData("try {} catch (e) {\n    throw x from; PrintLine(\"after\")\n}", 2, 12, "缺少原因表达式")]
    [InlineData("try {} catch (e) {\n    throw x from e from f\n}", 2, 19, "只能指定一次")]
    public void ParseThrowStatement_S3_FromDiagnosticsPointAtFrom(
        string code, int line, int column, string messagePart)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Equal(line, error.Position.Line);
        Assert.Equal(column, error.Position.Column);
        Assert.Contains(messagePart, error.Message);
    }

    [Fact]
    public void ParseThrowStatement_S3_KeepsExistingFromStructures()
    {
        const string code = """
            import { value as v } from "./mod.old8"
            try {
                throw v from null
            } catch (e) { }
            """;

        var program = ParserTestHost.Parse(code);
        Assert.Single(program.ImportStatements);
        Assert.Single(program.OtherStatements);
        Assert.IsType<TryStatement>(program.OtherStatements[0]);
    }

    [Theory]
    [InlineData("x <- 1 + throw ValueError(\"x\")")]
    [InlineData("try { throw \"x\" } catch (e) { x <- 1 + throw }")]
    [InlineData("f <- () -> throw e")]
    [InlineData("try { throw \"x\" } catch (e) where throw { }")]
    public void ParseThrowStatement_S3_UnsupportedThrowExpressionPositionsRejected(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
    }
}
