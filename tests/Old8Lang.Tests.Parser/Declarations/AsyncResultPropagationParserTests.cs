using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Declarations;

public class AsyncResultPropagationParserTests
{
    [Theory]
    [InlineData("await read()")]
    [InlineData("(await read())")]
    [InlineData("readSync()")]
    [InlineData("x")]
    public void NamedAsync_ExplicitReturn_ParsesPropagationOperand(string operand)
    {
        var source = $$"""
            async func sample():Result<int, string> {
                value <-? {{operand}}
                return Result<int, string>.Ok(value)
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<AsyncFuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(function.Body.OtherStatements[0]);
        var propagation = Assert.IsType<ResultPropagationExpression>(assignment.Value);
        Assert.Equal(2, propagation.Position.Line);
        var line = source.Replace("\r\n", "\n").Split('\n')[1];
        Assert.Equal(line.IndexOf("<-?", StringComparison.Ordinal), propagation.Position.Column);
        if (operand.Contains("await", StringComparison.Ordinal))
            Assert.IsType<AwaitExpression>(propagation.Operand);
        else if (operand == "x")
            Assert.Equal("x", Assert.IsType<LangId>(propagation.Operand).IdName);
        else
            Assert.IsType<CallExpression>(propagation.Operand);
    }

    [Theory]
    [InlineData("v <-? read()", typeof(CallExpression))]
    [InlineData("v <-? flag ? 1 : 2", typeof(TernaryExpression))]
    [InlineData("v <-? f()?.x", typeof(Operation))]
    [InlineData("v <-? f()?[0]", typeof(NestedIndexExpression))]
    [InlineData("v <-? -1", typeof(ScalarLiteralExpression))]
    public void FullyTypedFunction_AllowsFullExpressionRhs(string body, Type operandType)
    {
        var source = $$"""
            func sample():Result<int, string> {
                {{body}}
                return Result<int, string>.Ok(0)
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(function.Body.OtherStatements[0]);
        var propagation = Assert.IsType<ResultPropagationExpression>(assignment.Value);
        Assert.IsType(operandType, propagation.Operand);
        if (body.EndsWith("f()?.x", StringComparison.Ordinal))
            Assert.Equal(LangTokenType.QuestionDot, Assert.IsType<Operation>(propagation.Operand).Opera);
    }

    [Fact]
    public void TypedTarget_ParsesResultPropagationAssignment()
    {
        const string source = """
            func sample():Result<int, string> {
                value:int <-? read()
                return Result<int, string>.Ok(value)
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(function.Body.OtherStatements[0]);
        Assert.Equal("int", assignment.Id!.AssumptionType);
        var propagation = Assert.IsType<ResultPropagationExpression>(assignment.Value);
        Assert.Equal(2, propagation.Position.Line);
    }

    [Fact]
    public void ForHeader_ResultPropagation_ParsesInInitClause()
    {
        const string source = """
            func sample():Result<int, string> {
                for i <-? init(), i < 3, i++ {
                    PrintLine(i)
                }
                return Result<int, string>.Ok(i)
            }
            """;
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var loop = Assert.IsType<ForStatement>(function.Body.OtherStatements[0]);
        Assert.IsType<ResultPropagationExpression>(loop.Init.Value);
    }

    [Fact]
    public void NegativeLiteral_AfterPropagationOperator_IsSingleNumberToken()
    {
        var tokens = ParserTestHost.Tokenize("v <-? -1");
        Assert.Equal(LangTokenType.ResultPropagationAssignment, tokens[1].Type);
        Assert.Equal("<-?", tokens[1].Value);
        Assert.Equal(LangTokenType.Number, tokens[2].Type);
        Assert.Equal("-1", tokens[2].Value);
    }

    [Theory]
    [InlineData("async func sample() { value <-? read() }", "显式")]
    [InlineData("async func sample() { value <-? await read() }", "显式")]
    [InlineData("async func sample():Result<int, string> { yield 1; value <-? read() }", "生成器")]
    [InlineData("async func sample():Result<int, string> { value <-? read(); yield 1 }", "生成器")]
    [InlineData("async func sample():Result<int, string> { defer { value <-? read() } }", "清理")]
    [InlineData("async func sample():Result<int, string> { try { x <- 1 } finally { value <-? await read() } }", "清理")]
    [InlineData("async func sample():Result<int, string> { f <- () -> { value <-? read() } }", "Lambda")]
    [InlineData("class C { async func sample() { value <-? read() } }", "显式")]
    [InlineData("class C { static async func sample() { value <-? read() } }", "显式")]
    [InlineData("async func sample():Result<int, string> { value <-? read() }", null)]
    public void InvalidContext_ReportsAtPropagation(string source, string? diagnostic)
    {
        if (diagnostic is null)
        {
            var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
            Assert.Single(program.OtherStatements.Concat(program.ImportStatements).OfType<AsyncFuncInit>());
            return;
        }

        var error = Assert.Throws<SyntaxError>(() =>
            new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram());
        Assert.Contains(diagnostic, error.Message);
        Assert.Equal("SYNTAX_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(1, error.Position.Line);
        Assert.Equal(source.IndexOf("<-?", StringComparison.Ordinal), error.Position.Column);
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
                    value <-? Result<int, string>.Ok(2)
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
    public void SyncFunction_AllowsBareAwaitOperandSyntactically()
    {
        const string source = "func sample():Result<int, string> { value <-? await read() }";
        var program = new LangParser.LangParser(ParserTestHost.Tokenize(source), source).ParseProgram();
        var function = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var assignment = Assert.IsType<SetStatement>(Assert.Single(function.Body.OtherStatements));
        Assert.IsType<AwaitExpression>(Assert.IsType<ResultPropagationExpression>(assignment.Value).Operand);
    }
}
