using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Expressions;

/// <summary>
/// LINQ from/join 范围变量解析与主查询体/查询延续子句列表的特征测试。
/// 固定类型注解、子句顺序、延续链与缺少终止子句的错误消息，供实现收敛前后对照。
/// </summary>
[Collection("Sequential")]
public class LinqClauseSharingCharacterizationTests
{
    private static LinqExpression ParseLinq(string code)
    {
        var program = ParserTestHost.Parse($"result <- {code}");
        var set = (SetStatement)program[0];
        return Assert.IsType<LinqExpression>(set.Value);
    }

    [Fact]
    public void FromClause_WithoutTypeAnnotation_UsesSingleIdentifier()
    {
        var expression = ParseLinq("from x in numbers select x");

        Assert.Equal("x", expression.FromClause.RangeVariable);
        Assert.Null(expression.FromClause.TypeAnnotation);
        Assert.Equal(1, expression.FromClause.Position.Line);
        Assert.Equal(10, expression.FromClause.Position.Column);
        Assert.IsType<SelectClause>(expression.TerminationClause);
    }

    [Fact]
    public void FromClause_WithTypeAnnotation_KeepsBothIdentifiers()
    {
        var expression = ParseLinq("from int x in numbers select x");

        Assert.Equal("x", expression.FromClause.RangeVariable);
        Assert.Equal("int", expression.FromClause.TypeAnnotation);
    }

    [Fact]
    public void JoinClause_WithTypeAnnotation_KeepsAnnotation()
    {
        var expression = ParseLinq("from a in xs join int b in ys on a == b select a");

        var join = Assert.IsType<JoinClause>(Assert.Single(expression.BodyClauses));
        Assert.Equal("b", join.RangeVariable);
        Assert.Equal("int", join.TypeAnnotation);
    }

    [Fact]
    public void JoinClause_WithoutTypeAnnotation_HasNullAnnotation()
    {
        var expression = ParseLinq("from a in xs join b in ys on a == b select a");

        var join = Assert.IsType<JoinClause>(Assert.Single(expression.BodyClauses));
        Assert.Equal("b", join.RangeVariable);
        Assert.Null(join.TypeAnnotation);
    }

    [Fact]
    public void QueryBody_PreservesClauseOrderAndTermination()
    {
        var expression = ParseLinq("from x in xs let z <- x + 1 where z > 0 orderby z descending select z");

        Assert.Collection(expression.BodyClauses,
            clause => Assert.IsType<LetClause>(clause),
            clause => Assert.IsType<WhereClause>(clause),
            clause => Assert.IsType<OrderByClause>(clause));
        Assert.IsType<SelectClause>(expression.TerminationClause);
        Assert.Null(expression.Continuation);
    }

    [Fact]
    public void QueryContinuation_ParsesOwnBodyAndNestedContinuation()
    {
        var expression = ParseLinq(
            "from x in xs select x into filtered where filtered > 1 select filtered into g select g");

        var continuation = Assert.IsType<QueryContinuation>(expression.Continuation);
        Assert.Equal("filtered", continuation.Variable);
        Assert.IsType<WhereClause>(Assert.Single(continuation.BodyClauses));
        Assert.IsType<SelectClause>(continuation.TerminationClause);

        var nested = Assert.IsType<QueryContinuation>(continuation.Continuation);
        Assert.Equal("g", nested.Variable);
        Assert.Empty(nested.BodyClauses);
        Assert.IsType<SelectClause>(nested.TerminationClause);
    }

    [Fact]
    public void QueryBody_MissingTermination_ThrowsMainQueryMessage()
    {
        var error = Assert.Throws<SyntaxError>(() => ParseLinq("from x in xs where x > 0"));

        Assert.Contains("LINQ 查询表达式缺少 select 或 group 终止子句", error.Message);
        Assert.Equal(1, error.Position.Line);
    }

    [Fact]
    public void QueryContinuation_WithJoin_ThrowsContinuationMessage()
    {
        var error = Assert.Throws<SyntaxError>(
            () => ParseLinq("from x in xs select x into g join y in ys on x == y select y"));

        Assert.Contains("查询延续中缺少 select 或 group 终止子句", error.Message);
        Assert.Equal(1, error.Position.Line);
    }

    [Fact]
    public void QueryContinuation_WithFrom_ThrowsContinuationMessage()
    {
        var error = Assert.Throws<SyntaxError>(
            () => ParseLinq("from x in xs select x into g from y in ys select y"));

        Assert.Contains("查询延续中缺少 select 或 group 终止子句", error.Message);
    }
}