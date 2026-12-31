using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Tests.Runtime.Diagnostics;

/// <summary>
/// S8 参数检查：宿主值、NaN/无穷、诊断文本与调用点定位。语言侧三模式对照见
/// <c>Old8Lang.Tests.Backends.Errors.ArgumentGuardCrossModeTests</c>。
/// </summary>
public class ArgumentGuardS8Tests
{
    private static SourcePosition Pos => new(7, 3, "guard.old8");

    private static readonly int[] singleIntArgument = [ 1 ];

    private static object? Invoke(string method, params object?[] positional) =>
        LangErrorStaticApi.Invoke("ArgumentError", method, positional, [], Pos);

    private static object? InvokeNamed(string method, params (string Name, object? Value)[] named) =>
        LangErrorStaticApi.Invoke("ArgumentError", method, [],
            [.. named.Select(pair => new KeyValuePair<string, object?>(pair.Name, pair.Value))], Pos);

    private static object? InvokeMixed(string method, object?[] positional,
        params (string Name, object? Value)[] named) =>
        LangErrorStaticApi.Invoke("ArgumentError", method, positional,
            [.. named.Select(pair => new KeyValuePair<string, object?>(pair.Name, pair.Value))], Pos);

    private static ArgumentError AssertArgumentError(Action action, string messageFragment)
    {
        var error = Assert.Throws<ArgumentError>(action);
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(7, error.Position.Line);
        Assert.Equal(3, error.Position.Column);
        Assert.Contains(messageFragment, error.Message);
        return error;
    }

    [Fact]
    public void ThrowIfNull_OnlyNullFails()
    {
        Assert.Null(Invoke("ThrowIfNull", 0));
        Assert.Null(Invoke("ThrowIfNull", false));
        Assert.Null(Invoke("ThrowIfNull", ""));
        Assert.Null(Invoke("ThrowIfNull", Array.Empty<int>()));
        Assert.Null(InvokeNamed("ThrowIfNull", ("value", 42)));
        AssertArgumentError(() => Invoke("ThrowIfNull", (object?)null), "参数不能为 null");
        AssertArgumentError(() => InvokeNamed("ThrowIfNull", ("value", null)), "参数不能为 null");
    }

    [Fact]
    public void ThrowIfEmpty_AcceptsNonEmptyAndRejectsInvalidTypes()
    {
        Assert.Null(Invoke("ThrowIfEmpty", "a"));
        Assert.Null(Invoke("ThrowIfEmpty", " "));
        Assert.Null(Invoke("ThrowIfEmpty", singleIntArgument));
        Assert.Null(Invoke("ThrowIfEmpty", new List<object?> { 1 }));
        Assert.Null(Invoke("ThrowIfEmpty", new Dictionary<string, int> { ["k"] = 1 }));
        Assert.Null(Invoke("ThrowIfEmpty", (1, 2)));

        AssertArgumentError(() => Invoke("ThrowIfEmpty", ""), "参数不能为空");
        AssertArgumentError(() => Invoke("ThrowIfEmpty", Array.Empty<int>()), "参数不能为空");
        AssertArgumentError(() => Invoke("ThrowIfEmpty", new List<object?>()), "参数不能为空");
        AssertArgumentError(() => Invoke("ThrowIfEmpty", new Dictionary<string, int>()), "参数不能为空");
        AssertArgumentError(() => Invoke("ThrowIfEmpty", ValueTuple.Create()), "参数不能为空");
        AssertArgumentError(() => Invoke("ThrowIfEmpty", (object?)null), "参数不能为 null");

        var typeError = Assert.Throws<TypeError>(() => Invoke("ThrowIfEmpty", 42));
        Assert.Equal("TYPE_ERROR", ((Old8Exception)typeError).ErrorCode);
        Assert.Contains("string | array | list | dictionary | tuple", typeError.Message);
    }

    [Fact]
    public void ThrowIfNegative_HandlesZeroNegativeZeroNaNAndInfinity()
    {
        Assert.Null(Invoke("ThrowIfNegative", 0));
        Assert.Null(Invoke("ThrowIfNegative", 0L));
        Assert.Null(Invoke("ThrowIfNegative", -0.0));
        Assert.Null(Invoke("ThrowIfNegative", 1.5));
        Assert.Null(Invoke("ThrowIfNegative", double.PositiveInfinity));

        AssertArgumentError(() => Invoke("ThrowIfNegative", -1), "参数不能为负数");
        AssertArgumentError(() => Invoke("ThrowIfNegative", -1.5), "参数不能为负数");
        AssertArgumentError(() => Invoke("ThrowIfNegative", double.NegativeInfinity), "参数不能为负数");
        AssertArgumentError(() => Invoke("ThrowIfNegative", double.NaN), "NaN");

        Assert.Throws<TypeError>(() => Invoke("ThrowIfNegative", true));
        Assert.Throws<TypeError>(() => Invoke("ThrowIfNegative", "1"));
    }

    [Fact]
    public void ThrowIfOutOfRange_HandlesClosedBoundsNaNAndInfinity()
    {
        Assert.Null(Invoke("ThrowIfOutOfRange", 1, 1, 3));
        Assert.Null(Invoke("ThrowIfOutOfRange", 3, 1, 3));
        Assert.Null(Invoke("ThrowIfOutOfRange", 2, 2, 2));
        Assert.Null(Invoke("ThrowIfOutOfRange", 1.5, 1, 3));
        Assert.Null(InvokeNamed("ThrowIfOutOfRange", ("value", 2), ("min", 1), ("max", 3)));
        Assert.Null(Invoke("ThrowIfOutOfRange", double.PositiveInfinity, 0.0, double.PositiveInfinity));

        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 0, 1, 3), "超出允许范围");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 4, 1, 3), "超出允许范围");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 3.5, 1, 3), "超出允许范围");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", double.NegativeInfinity, 0.0, 1.0),
            "超出允许范围");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, 3, 1), "最小值不能大于最大值");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, 3.0, 1.0), "最小值不能大于最大值");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 1.0, double.PositiveInfinity, 0.0),
            "最小值不能大于最大值");

        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", double.NaN, 1, 3), "NaN");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, double.NaN, 3), "NaN");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, 1, double.NaN), "NaN");

        Assert.Throws<TypeError>(() => Invoke("ThrowIfOutOfRange", "2", 1, 3));
        Assert.Throws<TypeError>(() => Invoke("ThrowIfOutOfRange", 2, true, 3));
        Assert.Throws<TypeError>(() => Invoke("ThrowIfOutOfRange", 2, 1, null));
    }

    [Fact]
    public void Guards_ReportMissingExtraUnknownConflictAndDuplicates()
    {
        AssertArgumentError(() => Invoke("ThrowIfNull"), "缺少必需参数 'value'");
        AssertArgumentError(() => Invoke("ThrowIfNull", 1, 2), "最多接受 1 个参数");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, 1), "缺少必需参数 'max'");
        AssertArgumentError(() => Invoke("ThrowIfOutOfRange", 2, 1, 3, 9), "最多接受 3 个参数");
        AssertArgumentError(() => InvokeNamed("ThrowIfNull", ("bad", 1)), "不存在参数 'bad'");
        AssertArgumentError(() => InvokeNamed("ThrowIfOutOfRange", ("value", 2), ("min", 1), ("max", 3),
            ("max", 4)), "重复");
        AssertArgumentError(() => InvokeNamed("ThrowIfOutOfRange", ("value", 2), ("min", 1), ("max", 3),
            ("value", 2)), "重复");
        AssertArgumentError(() => InvokeMixed("ThrowIfNull", [1], ("value", 2)), "同时按位置和命名提供");

        var unknown = Assert.Throws<AttributeError>(() => Invoke("NoSuchGuard", 1));
        Assert.Equal("ATTRIBUTE_ERROR", ((Old8Exception)unknown).ErrorCode);
        Assert.Contains("NoSuchGuard", unknown.Message);
    }

    [Fact]
    public void Guards_ReturnNullWithoutTouchingPayload()
    {
        var payload = new long[1024];
        Assert.Null(Invoke("ThrowIfEmpty", payload));
        Assert.Null(Invoke("ThrowIfOutOfRange", 10, 0, 100));

        var error = AssertArgumentError(() => Invoke("ThrowIfEmpty", Array.Empty<long>()), "参数不能为空");
        Assert.DoesNotContain("System.Int64", error.Message);
        Assert.DoesNotContain("[]", error.Message);
    }
}