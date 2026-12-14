using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;
using Xunit;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 3B 的后缀边界：普通调用、声明、调用结果赋值与跨行块必须保持原有分流。
/// </summary>
[Collection("Sequential")]
public class CallDeclarationBoundaryTests
{
    private static IEnumerable<OldStatement> TopLevel(BlockStatement program) =>
        program.ImportStatements.Concat(program.OtherStatements);

    [Theory]
    [InlineData("PrintLine(42)")]
    [InlineData("PrintLine(x + 1)")]
    [InlineData("worker.Run()")]
    [InlineData("foo(1) |> bar()")]
    public void CallStatements_RemainFuncRunStatements(string code)
    {
        var program = ParserTestHost.Parse(code);

        Assert.IsType<FuncRunStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void FuncLessBlockDeclaration_RemainsFuncInit()
    {
        var program = ParserTestHost.Parse("add(a, b) { return a + b }");

        Assert.IsType<FuncInit>(TopLevel(program).Single());
    }

    [Fact]
    public void CallResultMemberAssignment_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("f().x <- 1");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void CallResultIndexAssignment_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("f()[0] <- 2");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void CallResultMemberTypedAssignment_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("f().x: int <- 1");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void CallInvocationResultMemberAssignment_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("getObj()(1).x <- 1");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void CallInvocationResultIndexAssignment_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("getArr()(1)[0] <- 2");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Fact]
    public void SafeMemberAccessAssignment_KeepsDedicatedDiagnostic()
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse("foo()?.bar <- 1"));

        Assert.Equal("?.", error.Position.TokenValue);
        Assert.Equal(5, error.Position.Column);
        Assert.Contains("安全成员访问", error.OriginalMessage);
    }

    [Fact]
    public void CallFollowedByNewLineBlock_RemainsCallPlusBlock()
    {
        var code = """
            PrintLine(42)
            {
                PrintLine(1)
            }
            """;

        var program = ParserTestHost.Parse(code);

        Assert.Collection(program.OtherStatements,
            first => Assert.IsType<FuncRunStatement>(first),
            second => Assert.IsType<BlockStatement>(second));
    }

    [Fact]
    public void DeclarationAcrossLines_RemainsFuncInit()
    {
        var code = """
            add(a, b)
            {
                return a + b
            }
            """;

        var program = ParserTestHost.Parse(code);

        Assert.IsType<FuncInit>(TopLevel(program).Single());
    }

    [Fact]
    public void UnbalancedCall_ThrowsSyntaxError()
    {
        Assert.Throws<SyntaxError>(() => ParserTestHost.Parse("PrintLine(1"));
    }

    [Fact]
    public void CallWithReturnTypeAnnotation_RemainsSetStatement()
    {
        var program = ParserTestHost.Parse("foo(): int <- 2");

        Assert.IsType<SetStatement>(program.OtherStatements.Single());
    }

    [Theory]
    [InlineData("foo(1): 2 <- 3")]
    [InlineData("foo(1):")]
    public void CallFollowedByColonWithoutIdentifier_KeepsColonDiagnostic(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal(":", error.Position.TokenValue);
        Assert.Equal(6, error.Position.Column);
    }

    [Theory]
    [InlineData("foo(1) |> bar() <- 2", 16)]
    [InlineData("foo().x |> bar <- 2", 15)]
    public void CallFollowedByPipelineAndAssignment_KeepsAssignmentDiagnostic(string code, int column)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));

        Assert.Equal("<-", error.Position.TokenValue);
        Assert.Equal(column, error.Position.Column);
    }
}
