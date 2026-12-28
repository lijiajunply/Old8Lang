using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Tests.Parser.Declarations;

public class AsyncResultPropagationParserTests
{
    [Theory]
    [InlineData("(await read())")]
    [InlineData("readSync()")]
    [InlineData("x")]
    public void NamedAsync_ExplicitReturn_ParsesPropagationOperand(string operand)
    {
        var source = $$"""
            async func sample():Result<int, string> {
                value <- {{operand}}?
                return Result<int, string>.Ok(value)
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<AsyncFuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(function.Body.OtherStatements[0]);
        var propagation = Assert.IsType<ResultPropagationExpression>(assignment.Value);
        Assert.Equal(2, propagation.Position.Line);
        if (operand.StartsWith('('))
            Assert.IsType<AwaitExpression>(propagation.Operand);
        else if (operand == "x")
            Assert.Equal("x", Assert.IsType<LangId>(propagation.Operand).IdName);
        else
            Assert.IsType<CallExpression>(propagation.Operand);
    }

    [Theory]
    [InlineData("async func sample():Result<int, string> { value <- await read()? }", "括号")]
    [InlineData("async func sample() { value <- read()? }", "显式")]
    [InlineData("async func sample() { value <- await read()? }", "显式")]
    [InlineData("async func sample():Result<int, string> { yield 1; value <- read()? }", "生成器")]
    [InlineData("async func sample():Result<int, string> { value <- read()?; yield 1 }", "生成器")]
    [InlineData("async func sample():Result<int, string> { defer { value <- read()? } }", "清理")]
    [InlineData("async func sample():Result<int, string> { try { x <- 1 } finally { value <- await read()? } }", "清理")]
    [InlineData("async func sample():Result<int, string> { f <- () -> { value <- read()? } }", "Lambda")]
    [InlineData("class C { async func sample():Result<int, string> { value <- read()? } }", "异步方法")]
    [InlineData("class C { async func sample():Result<int, string> { value <- await read()? } }", "异步方法")]
    public void InvalidContext_ReportsAtPropagation(string source, string diagnostic)
    {
        var error = Assert.Throws<SyntaxError>(() =>
            new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram());
        Assert.Contains(diagnostic, error.Message);
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(1, error.Position.Line);
        Assert.Equal(source.IndexOf('?'), error.Position.Column);
    }

    [Theory]
    [InlineData("value <- item ?? fallback")]
    [InlineData("value <- item?.name")]
    [InlineData("value <- items?[0]")]
    [InlineData("value:string? <- null")]
    [InlineData("value <- condition ?\n first : second")]
    public void OtherQuestionForms_DoNotBecomePropagation(string source)
    {
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var assignment = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        Assert.IsNotType<ResultPropagationExpression>(assignment.Value);
    }

    [Fact]
    public void NestedNamedAsyncFunction_HasIndependentGeneratorFrame()
    {
        const string source = """
            async func outer():int {
                yield 1
                async func nested():Result<int, string> {
                    value <- Result<int, string>.Ok(2)?
                    return Result<int, string>.Ok(value)
                }
                yield 2
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var outer = Assert.IsType<AsyncFuncInit>(Assert.Single(program.ImportStatements));
        var nested = Assert.IsType<AsyncFuncInit>(Assert.Single(outer.Body.ImportStatements));
        Assert.IsType<ResultPropagationExpression>(Assert.IsType<SetStatement>(nested.Body.OtherStatements[0]).Value);
    }

    [Fact]
    public void ExistingSyncFunctionAwaitParsing_IsUnchanged()
    {
        const string source = "func sample():Result<int, string> { value <- await read()? }";
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(Assert.Single(function.Body.OtherStatements));
        Assert.IsType<AwaitExpression>(Assert.IsType<ResultPropagationExpression>(assignment.Value).Operand);
    }
}
