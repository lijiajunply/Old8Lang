using Old8Lang.Debugging;

namespace Old8Lang.Tests.Runtime.Debugging;

/// <summary>
/// 调试表达式求值器测试：覆盖 M1 要求的括号/优先级/短路/索引/切片/成员/is/in/插值与只读约束。
/// </summary>
public class DebugExpressionEvaluatorTests
{
    private static Dictionary<string, object?> CreateVariables() => new()
    {
        ["a"] = 3L,
        ["b"] = 4L,
        ["total"] = 7L,
        ["flag"] = false,
        ["s"] = "ok!",
        ["arr"] = new List<object?> { 1L, 2L, 3L },
        ["dict"] = new Dictionary<object, object?> { ["k"] = "v" }
    };

    private static object? Eval(string expression, Dictionary<string, object?>? variables = null)
    {
        var provider = new DictionaryDebugVariableProvider(variables ?? CreateVariables());
        var succeeded = DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out var result, out var error);
        Assert.Equal(true, succeeded);
        return result;
    }

    [Theory]
    [InlineData("10 - 3 - 2", 5L)]
    [InlineData("10 - (3 - 2)", 9L)]
    [InlineData("2 + 3 * 4", 14L)]
    [InlineData("(2 + 3) * 4", 20L)]
    [InlineData("10 / 3", 3L)]
    [InlineData("7 % 4", 3L)]
    [InlineData("2 ^ 10", 1024L)]
    [InlineData("-5 + 2", -3L)]
    public void Arithmetic_ShouldRespectPrecedenceAndAssociativity(string expression, long expected)
    {
        Assert.Equal(expected, Convert.ToInt64(Eval(expression)));
    }

    [Theory]
    [InlineData("(a + b) * 2 > 10", true)]
    [InlineData("(a + b) * 2 > 10 && !flag", true)]
    [InlineData("(a + b) * 2 > 10 && flag", false)]
    [InlineData("a > b || flag", false)]
    [InlineData("a > b || !flag", true)]
    [InlineData("a is int", true)]
    [InlineData("a is not string", true)]
    [InlineData("a is string", false)]
    [InlineData("s is string", true)]
    [InlineData("flag is bool", true)]
    public void BooleanAndTypeExpressions_ShouldEvaluate(string expression, bool expected)
    {
        Assert.Equal(expected, Eval(expression));
    }

    [Fact]
    public void IndexingSliceAndMembers_ShouldEvaluate()
    {
        Assert.Equal(3L, Convert.ToInt64(Eval("arr[-1]")));
        Assert.Equal("v", Eval("dict[\"k\"]"));
        Assert.Equal(true, (bool)Eval("s.StartsWith(\"ok\")")!);
        Assert.Equal("k!", Eval("s.Substring(1, 2)"));
        Assert.Equal("OK!", Eval("s.ToUpper()"));
        Assert.Equal(3L, Convert.ToInt64(Eval("Len(arr)")));
        Assert.Equal(3L, Convert.ToInt64(Eval("arr.Count()")));
        Assert.Equal(true, (bool)Eval("dict.ContainsKey(\"k\")")!);
        Assert.Equal(true, (bool)Eval("\"bc\" in \"abcd\"")!);

        var slice = Assert.IsAssignableFrom<IReadOnlyList<object?>>(Eval("arr[1:3]"));
        Assert.Equal(new object?[] { 2L, 3L }, slice);
    }

    [Theory]
    [InlineData("null ?? 5", 5L)]
    [InlineData("true ? 1 : 2", 1L)]
    [InlineData("false ? 1 : 2", 2L)]
    public void ConditionalExpressions_ShouldEvaluate(string expression, long expected)
    {
        Assert.Equal(expected, Convert.ToInt64(Eval(expression)));
    }

    [Fact]
    public void SafeMemberAccess_ShouldShortCircuitOnNullReceiver()
    {
        Assert.Equal("OK!", Eval("s?.ToUpper()"));
        Assert.Equal("k!", Eval("s?.Substring(1, 2)"));

        var variables = CreateVariables();
        variables["none"] = null;
        Assert.Null(Eval("none?.ToUpper()", variables));
        Assert.Equal(5L, Convert.ToInt64(Eval("none?.ToUpper() ?? 5", variables)));
    }

    [Fact]
    public void CollectionContains_NullDictionaryKeyIsFalseAndNullListElementMatches()
    {
        var variables = CreateVariables();
        variables["arr"] = new List<object?> { null };
        Assert.Equal(false, Eval("null in dict", variables));
        Assert.Equal(false, Eval("dict.ContainsKey(null)", variables));
        Assert.Equal(false, Eval("dict.ContainsKey(\"missing\")", variables));
        Assert.Equal(true, Eval("dict.ContainsKey(\"k\")", variables));
        Assert.Equal(true, Eval("null in arr", variables));
    }

    [Fact]
    public void StringLiteralEscapes_ShouldBeDecoded()
    {
        Assert.Equal("a\"b", Eval("\"a\\\"b\""));
    }

    [Fact]
    public void StringTemplate_ShouldInterpolate()
    {
        Assert.Equal("total=7", Eval("$\"total={total}\""));
    }

    [Theory]
    [InlineData("1 +")]
    [InlineData("(1 + 2")]
    [InlineData("Foo(1)")]
    [InlineData("missing + 1")]
    public void InvalidOrUnsafeExpressions_ShouldFail(string expression)
    {
        var provider = new DictionaryDebugVariableProvider(CreateVariables());
        var succeeded = DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out _, out var error);

        Assert.Equal(false, succeeded);
        Assert.Equal(false, string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void SuccessfulNullResult_RemainsDistinctFromEvaluationFailure()
    {
        var provider = new DictionaryDebugVariableProvider(CreateVariables());
        Assert.Equal(true, DebugExpressionEvaluator.Shared.TryEvaluate("null", provider, out var result, out var error));
        Assert.Null(result);
        Assert.Null(error);

        Assert.Equal(false, DebugExpressionEvaluator.Shared.TryEvaluate("missing + 1", provider, out _, out error));
        Assert.Equal(false, string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Evaluator_ShouldNotMutateVariables()
    {
        var variables = CreateVariables();
        var provider = new DictionaryDebugVariableProvider(variables);

        Assert.Equal(true, DebugExpressionEvaluator.Shared.TryEvaluate("a + 1", provider, out var result, out _));
        Assert.Equal(4L, Convert.ToInt64(result));
        Assert.Equal(3L, variables["a"]);
    }
}
