using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Declarations;

/// <summary>
/// 具名函数统一使用 func，返回类型只写参数列表后的 :T，表达式体用 -> 引出单个表达式。
/// </summary>
public class FuncLessMethodReturnTypeTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new Old8Lang.LangParser.LangParser(tokens, code);
        var program = parser.ParseProgram();
        ParserTestAssertions.AssertParsed(program, code);
        return program;
    }

    [Theory]
    [InlineData("class A { func greet() { return 1 } }")]
    [InlineData("class A { func greet():int { return 1 } }")]
    [InlineData("class A { public func greet():int { return 1 } }")]
    [InlineData("class A { private func getAge():int { return 1 } }")]
    [InlineData("func add(a, b):int { return a + b }")]
    [InlineData("func square(x:int):int -> x * x")]
    public void Declaration_WithFuncAndPostfixReturnType_Parses(string code)
    {
        _ = Parse(code);
    }

    [Theory]
    [InlineData("class A { public func items():list<int> { return {1} } }")]
    [InlineData("class A { public func name():string { return \"x\" } }")]
    [InlineData("class A { public func init(a:int) { } }")]
    public void Declaration_WithComplexReturnType_Parses(string code)
    {
        _ = Parse(code);
    }

    [Theory]
    [InlineData("class A { greet() -> int { return 1 } }")]
    [InlineData("class A { public greet() -> int { return 1 } }")]
    [InlineData("add(a, b) -> int { return a + b }")]
    public void RemovedFuncLessAndArrowReturnSyntax_IsRejected(string code)
    {
        Assert.ThrowsAny<SyntaxError>(() => ParserTestHost.Parse(code));
    }

    [Fact]
    public void Declaration_PostfixReturnType_ReturnTypeIsRecorded()
    {
        var program = Parse("func add(a, b):int { return a + b }");
        var func = FindFunction(program, "add");
        Assert.Equal("int", Assert.IsType<LangId>(func.Syntax.Id).AssumptionType);
    }

    [Fact]
    public void Declaration_ExpressionBody_ReturnTypeIsRecorded()
    {
        var program = Parse("func square(x:int):int -> x * x");
        var func = FindFunction(program, "square");
        Assert.Equal("int", Assert.IsType<LangId>(func.Syntax.Id).AssumptionType);
        Assert.True(func.Syntax.IsExpressionBody);
    }

    private static FuncInit FindFunction(BlockStatement program, string name) =>
        program.ImportStatements
            .Concat(program.OtherStatements)
            .OfType<FuncInit>()
            .Single(func => func.Syntax.Id is { } id && id.IdName == name);
}
