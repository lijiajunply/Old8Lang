using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Expressions;

/// <summary>
/// switch 表达式解析测试：覆盖赋值、返回、实参、嵌套、括号表达式语句、旧块语句兼容与混写报错定位。
/// </summary>
[Collection("Sequential")]
public class SwitchExpressionParserTests
{
    private static BlockStatement Parse(string code)
    {
        var tokens = ParserTestHost.Tokenize(code);
        var parser = new Old8Lang.LangParser.LangParser(tokens, code);
        return parser.ParseProgram();
    }

    [Fact]
    public void ParseProgram_SwitchExpressionInAssignment_ProducesMatchExpression()
    {
        var code = """
            result <- switch value {
                case 0 -> "zero"
                case n:int if n > 0 -> "positive"
                default -> "other"
            }
            """;

        var program = Parse(code);
        var setStmt = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var matchExpr = Assert.IsType<MatchExpression>(setStmt.Value);

        Assert.True(matchExpr.IsSwitchSyntax);
        Assert.Equal("switch", matchExpr.Position.TokenValue);
        Assert.Equal(1, matchExpr.Position.Line);
        Assert.Equal(3, matchExpr.Cases.Count);
        Assert.True(matchExpr.Cases[2].IsWildcard);
    }

    [Fact]
    public void ParseProgram_SwitchExpressionInReturnAndArgument_ParsesCorrectly()
    {
        var code = """
            func describe(v:int) -> string {
                return switch v {
                    case 1 -> "one"
                    case _ -> "other"
                }
            }
            PrintLine(switch 2 { case 2 -> "two" default -> "x" })
            """;

        var program = Parse(code);
        var funcDecl = Assert.IsType<FuncInit>(Assert.Single(program.ImportStatements));
        var returnStmt = Assert.IsType<ReturnStatement>(Assert.Single(funcDecl.Body.OtherStatements));
        var returnMatch = Assert.IsType<MatchExpression>(returnStmt.Expression);
        Assert.True(returnMatch.IsSwitchSyntax);

        var runStmt = Assert.IsType<FuncRunStatement>(Assert.Single(program.OtherStatements));
        var callExpr = Assert.IsType<CallExpression>(runStmt.Expression);
        var argMatch = Assert.IsType<MatchExpression>(Assert.Single(callExpr.Arguments));
        Assert.True(argMatch.IsSwitchSyntax);
    }

    [Fact]
    public void ParseProgram_NestedSwitchAndObjectPatterns_ParsesCorrectly()
    {
        var code = """
            r <- switch x {
                case {name: n, age: a} if a >= 18 -> switch n {
                    case "admin" -> "super"
                    default -> "user:" + n
                }
                case [head, ..tail] -> "list"
                case [1~10] -> "range"
                case (a, b) -> "tuple"
                default -> "none"
            }
            """;

        var program = Parse(code);
        var setStmt = Assert.IsType<SetStatement>(Assert.Single(program.OtherStatements));
        var outer = Assert.IsType<MatchExpression>(setStmt.Value);
        Assert.True(outer.IsSwitchSyntax);
        Assert.Equal(5, outer.Cases.Count);

        var inner = Assert.IsType<MatchExpression>(outer.Cases[0].ResultExpression);
        Assert.True(inner.IsSwitchSyntax);
        Assert.Equal(2, inner.Cases.Count);
    }

    [Fact]
    public void ParseProgram_ParenthesizedSwitchExpressionStatement_ProducesFuncRunStatement()
    {
        var code = """
            (switch value {
                case 1 -> PrintLine("one")
                default -> PrintLine("other")
            })
            """;

        var program = Parse(code);
        var stmt = Assert.IsType<FuncRunStatement>(Assert.Single(program.OtherStatements));
        var matchExpr = Assert.IsType<MatchExpression>(stmt.Expression);
        Assert.True(matchExpr.IsSwitchSyntax);
        Assert.Equal(2, matchExpr.Cases.Count);
    }

    [Fact]
    public void ParseProgram_StatementPositionSwitch_RemainsSwitchStatement()
    {
        var code = """
            switch x {
                case 1 {
                    PrintLine("one")
                }
                default {
                    PrintLine("other")
                }
            }
            """;

        var program = Parse(code);
        var switchStmt = Assert.IsType<SwitchStatement>(Assert.Single(program.OtherStatements));
        Assert.Single(switchStmt.SwitchCaseList);
        Assert.NotNull(switchStmt.DefaultBlockStatement);
    }

    [Fact]
    public void ParseProgram_SwitchExpressionMixingBlockCase_ThrowsSyntaxErrorAtBrace()
    {
        var code = """
            r <- switch x {
                case 1 -> "one"
                case 2 { PrintLine("two") }
            }
            """;

        var ex = Assert.ThrowsAny<SyntaxError>(() => Parse(code));
        Assert.Equal(3, ex.Position.Line);
    }

    [Fact]
    public void ParseProgram_SwitchExpressionMixingBlockDefault_ThrowsSyntaxErrorAtBrace()
    {
        var code = """
            r <- switch x {
                case 1 -> "one"
                default { PrintLine("other") }
            }
            """;

        var ex = Assert.ThrowsAny<SyntaxError>(() => Parse(code));
        Assert.Equal(3, ex.Position.Line);
    }

    [Fact]
    public void ParseProgram_SwitchStatementMixingArrowCase_ThrowsSyntaxErrorAtArrow()
    {
        var code = """
            switch x {
                case 1 { PrintLine("one") }
                case 2 -> "two"
            }
            """;

        var ex = Assert.ThrowsAny<SyntaxError>(() => Parse(code));
        Assert.Equal(3, ex.Position.Line);
    }

    [Fact]
    public void ParseProgram_SwitchStatementMixingArrowDefault_ThrowsSyntaxErrorAtArrow()
    {
        var code = """
            switch x {
                case 1 { PrintLine("one") }
                default -> "other"
            }
            """;

        var ex = Assert.ThrowsAny<SyntaxError>(() => Parse(code));
        Assert.Equal(3, ex.Position.Line);
    }

    [Fact]
    public void ParseProgram_SwitchExpressionEmptyCases_ThrowsSyntaxError()
    {
        var code = """
            r <- switch x {
            }
            """;

        Assert.ThrowsAny<SyntaxError>(() => Parse(code));
    }
}
