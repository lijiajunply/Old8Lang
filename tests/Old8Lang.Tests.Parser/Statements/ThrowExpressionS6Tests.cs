using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Statement;

[Collection("Sequential")]
public class ThrowExpressionS6Tests
{
    [Fact]
    public void ParseThrowExpression_S6_NullishCoalescingLastItem_ShapeAndPositions()
    {
        const string code = """
            func f(a) {
                return a ?? throw ValueError("缺失")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var fn = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        var ret = Assert.IsType<ReturnStatement>(fn.Body[0]);
        var op = Assert.IsType<Operation>(ret.Expression);
        Assert.Equal(LangTokenType.NullishCoalescing, op.Opera);
        Assert.Equal("a", Assert.IsType<LangId>(op.Left).IdName);

        var throwExpr = Assert.IsType<ThrowExpression>(op.Right);
        Assert.IsType<CallExpression>(throwExpr.Expression);
        Assert.Null(throwExpr.CauseExpression);
        Assert.False(throwExpr.HasExplicitCause);
        Assert.Equal(2, throwExpr.Position.Line);
        Assert.Equal(16, throwExpr.Position.Column);
        Assert.Equal(0, throwExpr.FromPosition.Line);

        Assert.True(fn.Body.HasThrowExpression);
        Assert.False(fn.Body.HasExplicitCauseThrowExpression);
        // 函数体是独立编译单元：throw 标记不泄漏到程序根块
        Assert.False(program.HasThrowExpression);
    }

    [Fact]
    public void ParseThrowExpression_S6_NullishCoalescingChainIsLeftGrouped()
    {
        const string code = """
            func f(a, b) {
                return a ?? b ?? throw ValueError("缺失")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var ret = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(program.ImportStatements[0]).Body[0]);
        var outer = Assert.IsType<Operation>(ret.Expression);
        Assert.Equal(LangTokenType.NullishCoalescing, outer.Opera);
        Assert.IsType<ThrowExpression>(outer.Right);

        var left = Assert.IsType<Operation>(outer.Left);
        Assert.Equal(LangTokenType.NullishCoalescing, left.Opera);
        Assert.Equal("a", Assert.IsType<LangId>(left.Left).IdName);
        Assert.Equal("b", Assert.IsType<LangId>(left.Right).IdName);
    }

    [Fact]
    public void ParseThrowExpression_S6_MatchAndSwitchResults()
    {
        const string matchCode = """
            func f(x) {
                return match x {
                    case 200 -> "ok"
                    default -> throw StateError("bad")
                }
            }
            """;

        var matchProgram = ParserTestHost.Parse(matchCode);
        var matchRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(matchProgram.ImportStatements[0]).Body[0]);
        var matchExpr = Assert.IsType<MatchExpression>(matchRet.Expression);
        Assert.False(matchExpr.IsSwitchSyntax);
        Assert.Equal(2, matchExpr.Cases.Count);
        Assert.IsType<ThrowExpression>(matchExpr.Cases[1].ResultExpression);
        Assert.True(Assert.IsType<FuncInit>(matchProgram.ImportStatements[0]).Body.HasThrowExpression);

        const string switchCode = """
            func g(x) {
                return switch x {
                    case 200 -> "ok"
                    default -> throw StateError("bad")
                }
            }
            """;

        var switchProgram = ParserTestHost.Parse(switchCode);
        var switchRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(switchProgram.ImportStatements[0]).Body[0]);
        var switchExpr = Assert.IsType<MatchExpression>(switchRet.Expression);
        Assert.True(switchExpr.IsSwitchSyntax);
        Assert.IsType<ThrowExpression>(switchExpr.Cases[1].ResultExpression);
    }

    [Fact]
    public void ParseThrowExpression_S6_TernaryBranches()
    {
        const string code = """
            func f(enabled) {
                return enabled ? "on" : throw StateError("off")
            }
            func g(c) {
                return c ? throw StateError("y") : throw StateError("n")
            }
            """;

        var program = ParserTestHost.Parse(code);

        var fRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(program.ImportStatements[0]).Body[0]);
        var fTernary = Assert.IsType<TernaryExpression>(fRet.Expression);
        Assert.IsType<ScalarLiteralExpression>(fTernary.TrueExpression);
        Assert.IsType<ThrowExpression>(fTernary.FalseExpression);
        Assert.True(Assert.IsType<FuncInit>(program.ImportStatements[0]).Body.HasThrowExpression);

        var gRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(program.ImportStatements[1]).Body[0]);
        var gTernary = Assert.IsType<TernaryExpression>(gRet.Expression);
        Assert.IsType<ThrowExpression>(gTernary.TrueExpression);
        Assert.IsType<ThrowExpression>(gTernary.FalseExpression);
    }

    [Fact]
    public void ParseThrowExpression_S6_ExplicitCauseAndFromPosition()
    {
        const string code = """
            func f(v) {
                return v ?? throw ValueError("a") from ValueError("b")
            }
            """;

        var program = ParserTestHost.Parse(code);
        var fn = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        var ret = Assert.IsType<ReturnStatement>(fn.Body[0]);
        var op = Assert.IsType<Operation>(ret.Expression);
        var throwExpr = Assert.IsType<ThrowExpression>(op.Right);
        Assert.True(throwExpr.HasExplicitCause);
        Assert.IsType<CallExpression>(throwExpr.CauseExpression);
        Assert.Equal(2, throwExpr.FromPosition.Line);
        Assert.Equal(38, throwExpr.FromPosition.Column);

        Assert.True(fn.Body.HasThrowExpression);
        Assert.True(fn.Body.HasExplicitCauseThrowExpression);
        Assert.False(program.HasExplicitCauseThrowExpression);
    }

    [Fact]
    public void ParseThrowExpression_S6_LambdaBodiesTrackOwnFlags()
    {
        const string code = """
            func outer() {
                f <- () -> {
                    x <- null
                    return x ?? throw ValueError("in")
                }
                g <- () -> 1 ?? throw ValueError("expr")
                return 1
            }
            """;

        var program = ParserTestHost.Parse(code);
        var outer = Assert.IsType<FuncInit>(program.ImportStatements[0]);
        var firstSet = Assert.IsType<SetStatement>(outer.Body[0]);
        var blockLambda = Assert.IsType<LambdaExpression>(firstSet.Value);
        Assert.True(blockLambda.Body.HasThrowExpression);

        var secondSet = Assert.IsType<SetStatement>(outer.Body[1]);
        var expressionLambda = Assert.IsType<LambdaExpression>(secondSet.Value);
        Assert.True(expressionLambda.Body.HasThrowExpression);

        // 函数作用域是标记屏障：lambda 内的 throw 不污染外层函数与根块
        Assert.False(outer.Body.HasThrowExpression);
        Assert.False(program.HasThrowExpression);
    }

    [Fact]
    public void ParseThrowExpression_S6_TopLevelBlocksTrackFlags()
    {
        const string code = """
            try {
                PrintLine(null ?? throw ValueError("t"))
            } catch (e) { }
            try {
                PrintLine(null ?? throw ValueError("t2") from ValueError("c"))
            } catch (e) { }
            """;

        var program = ParserTestHost.Parse(code);
        Assert.True(program.HasThrowExpression);
        Assert.True(program.HasExplicitCauseThrowExpression);

        var firstTry = Assert.IsType<TryStatement>(program[0]);
        Assert.True(firstTry.TryBlock.HasThrowExpression);
        Assert.False(firstTry.TryBlock.HasExplicitCauseThrowExpression);

        var secondTry = Assert.IsType<TryStatement>(program[1]);
        Assert.True(secondTry.TryBlock.HasThrowExpression);
        Assert.True(secondTry.TryBlock.HasExplicitCauseThrowExpression);
    }

    [Theory]
    [InlineData("func f() {\n    return null ?? throw x ?? y\n}", "不能直接接")]
    [InlineData("func f(c) {\n    return c ? throw a ?? b : 1\n}", "不能直接接")]
    [InlineData("func f() {\n    return null ?? throw e from c ?? d\n}", "from 原因")]
    [InlineData("x <- throw ValueError(\"e\")", "throw 表达式只能出现在")]
    [InlineData("func f() {\n    return null ?? throw\n}", "throw 表达式缺少要抛出的值")]
    [InlineData("func f() {\n    return null ?? throw e from a from b\n}", "throw 只能指定一次 from 原因")]
    public void ParseThrowExpression_S6_ControlledPositionRejections(string code, string messagePart)
    {
        var error = Assert.Throws<SyntaxError>(() => ParserTestHost.Parse(code));
        Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
        Assert.Contains(messagePart, error.Message);
    }

    [Fact]
    public void ParseThrowExpression_S6_ParenthesizedPayloadAndCauseAreAccepted()
    {
        const string code = """
            func f(a, c, d) {
                return a ?? throw (c ?? d)
            }
            func g(c, d) {
                return null ?? throw ValueError("x") from (c ?? d)
            }
            """;

        var program = ParserTestHost.Parse(code);

        var fRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(program.ImportStatements[0]).Body[0]);
        var fOp = Assert.IsType<Operation>(fRet.Expression);
        var fThrow = Assert.IsType<ThrowExpression>(fOp.Right);
        Assert.IsType<Operation>(fThrow.Expression);

        var gRet = Assert.IsType<ReturnStatement>(Assert.IsType<FuncInit>(program.ImportStatements[1]).Body[0]);
        var gOp = Assert.IsType<Operation>(gRet.Expression);
        var gThrow = Assert.IsType<ThrowExpression>(gOp.Right);
        Assert.True(gThrow.HasExplicitCause);
        Assert.IsType<Operation>(gThrow.CauseExpression);
    }
}