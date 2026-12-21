using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Tests.Runtime.Diagnostics;

/// <summary>
/// S9 手工 AggregateError：构造约束、Errors/Count 快照、Flatten 次序与环检测。
/// 语言侧三模式对照见 <c>Old8Lang.Tests.Backends.Errors.AggregateErrorCrossModeTests</c>。
/// </summary>
public class AggregateErrorS9Tests
{
    private static readonly SourcePosition Pos = new(3, 5, "aggregate.old8");

    private static LangErrorBody Body(string type, string message) =>
        LangErrorFactory.Create(type, [message], [], Pos);

    private static LangErrorBody Aggregate(string message, params LangErrorBody[] members) =>
        LangErrorFactory.Create("AggregateError", [message, members.ToList()], [], Pos);

    [Fact]
    public void Construct_CopiesMemberOrderAndExposesCount()
    {
        var first = Body("ValueError", "a");
        var second = Body("TypeError", "b");
        var agg = Aggregate("many", first, second);

        Assert.Equal(true, agg.IsAggregate);
        Assert.Equal("AggregateError", agg.TypeName);
        Assert.Equal("AGGREGATE_ERROR", agg.ErrorCode);
        Assert.Equal("many", agg.Message);
        Assert.Equal(2, agg.Errors.Count);
        Assert.Same(first, agg.Errors[0]);
        Assert.Same(second, agg.Errors[1]);

        var single = Aggregate("one", first);
        Assert.Equal(true, single.IsAggregate);
        Assert.Single(single.Errors);

        var named = LangErrorFactory.Create("AggregateError", [],
            [new KeyValuePair<string, object?>("message", "named"),
             new KeyValuePair<string, object?>("errors", new List<LangErrorBody> { first })], Pos);
        Assert.Equal("named", named.Message);
        Assert.Single(named.Errors);
    }

    [Fact]
    public void Construct_RejectsEmptyWrongShapesAndNonErrorMembers()
    {
        Assert.Throws<ValueError>(() => Aggregate("m"));
        Assert.Throws<ValueError>(() => Aggregate("m", []));
        Assert.Throws<ArgumentError>(() => LangErrorFactory.Create("AggregateError", ["m"], [], Pos));
        Assert.Throws<ArgumentError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", new List<LangErrorBody>(), 3], [], Pos));
        Assert.Throws<ArgumentError>(() =>
            LangErrorFactory.Create("AggregateError", [],
                [new KeyValuePair<string, object?>("errors", new List<LangErrorBody>())], Pos));
        Assert.Throws<ArgumentError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", new List<LangErrorBody>()],
                [new KeyValuePair<string, object?>("errors", new List<LangErrorBody>())], Pos));

        var notList = Assert.Throws<TypeError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", 1], [], Pos));
        Assert.Contains("list", notList.Message);
        var notError = Assert.Throws<TypeError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", new List<object?> { 1, 2 }], [], Pos));
        Assert.Contains("error", notError.Message);
        Assert.Throws<TypeError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", "abc"], [], Pos));
        Assert.Throws<TypeError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", new Dictionary<string, int> { ["k"] = 1 }], [], Pos));
    }

    [Fact]
    public void Construct_DoesNotEnumerateNonIndexableSequences()
    {
        var sequence = new CountingSequence(Body("ValueError", "lazy"));
        var error = Assert.Throws<TypeError>(() =>
            LangErrorFactory.Create("AggregateError", ["m", sequence], [], Pos));
        Assert.Contains("list", error.Message);
        Assert.Equal(0, sequence.MoveNextCalls);
    }

    [Fact]
    public void Errors_ReturnsIndependentSnapshot_AndPayloadRoundTrips()
    {
        var first = Body("ValueError", "a");
        var agg = Aggregate("many", first, Body("TypeError", "b"));
        var capture = new CapturedLangError(agg, null);

        var snapshot = Assert.IsType<List<LangErrorBody>>(
            LangErrorAccess.ReadProperty(capture, "Errors").Value);
        snapshot.Clear();
        var again = Assert.IsType<List<LangErrorBody>>(
            LangErrorAccess.ReadProperty(capture, "Errors").Value);
        Assert.Equal(2, again.Count);
        Assert.Equal(2, agg.Errors.Count);

        var count = LangErrorAccess.ReadProperty(capture, "Count");
        Assert.Equal(LangErrorMemberKind.Int, count.Kind);
        Assert.Equal(2, count.Value);
    }

    [Fact]
    public void Diagnostics_RenderManualMembersIndependently()
    {
        var agg = Aggregate("many", Body("ValueError", "a"), Body("TypeError", "b"));
        var capture = new CapturedLangError(agg, null);

        var text = LangErrorAccess.Format(capture);
        Assert.Contains("[0] ValueError [VALUE_ERROR] a", text);
        Assert.Contains("[1] TypeError [TYPE_ERROR] b", text);

        var dict = LangErrorAccess.ToDict(capture);
        var errors = Assert.IsType<List<object?>>(dict["Errors"]);
        Assert.Equal(2, errors.Count);
        var first = Assert.IsType<Dictionary<string, object?>>(errors[0]);
        var second = Assert.IsType<Dictionary<string, object?>>(errors[1]);
        Assert.Equal("ValueError", first["Type"]);
        Assert.Equal("VALUE_ERROR", first["ErrorCode"]);
        Assert.Equal("a", first["Message"]);
        Assert.Equal("TypeError", second["Type"]);
        Assert.Equal("b", second["Message"]);
    }

    [Fact]
    public void Flatten_DepthFirstKeepsOrderDuplicatesAndLeavesOriginal()
    {
        var v1 = Body("ValueError", "v1");
        var v2 = Body("ValueError", "v2");
        var t1 = Body("TypeError", "t1");
        var inner = Aggregate("inner", v1, v2);
        var outer = Aggregate("outer", inner, t1, v1);
        var outerCapture = new CapturedLangError(outer, null);

        var flat = LangErrorAccess.ReadOrInvoke(outerCapture, "Flatten", [], Pos);
        Assert.Equal(LangErrorMemberKind.Capture, flat.Kind);
        var flatCapture = Assert.IsType<CapturedLangError>(flat.Value);
        Assert.Equal(true, flatCapture.Body.IsAggregate);
        Assert.Equal("outer", flatCapture.Body.Message);
        Assert.Equal(4, flatCapture.Body.Errors.Count);
        Assert.Same(v1, flatCapture.Body.Errors[0]);
        Assert.Same(v2, flatCapture.Body.Errors[1]);
        Assert.Same(t1, flatCapture.Body.Errors[2]);
        Assert.Same(v1, flatCapture.Body.Errors[3]);

        Assert.Equal(3, outer.Errors.Count);
        Assert.Same(inner, outer.Errors[0]);
        Assert.Equal(2, inner.Errors.Count);
    }

    [Fact]
    public void Flatten_DetectsCycleOnCurrentPath()
    {
        var root = Aggregate("root",
            LangErrorFactory.Create("ValueError", ["leaf"], [], Pos));
        var cycle = Aggregate("cycle", root);
        cycle.Errors.Add(cycle);

        var error = Assert.Throws<ValueError>(() =>
            LangErrorAccess.ReadOrInvoke(new CapturedLangError(cycle, null), "Flatten", [], Pos));
        Assert.Contains("循环引用", error.Message);

        cycle.Errors.RemoveAt(cycle.Errors.Count - 1);
        var flat = Assert.IsType<CapturedLangError>(
            LangErrorAccess.ReadOrInvoke(new CapturedLangError(cycle, null), "Flatten", [], Pos).Value);
        Assert.Single(flat.Body.Errors);
        Assert.Equal("leaf", flat.Body.Errors[0].Message);
    }

    [Fact]
    public void CatchHierarchy_MatchesExceptionOnly()
    {
        Assert.Equal(true, LangErrorTypes.IsSameOrSubtype("AggregateError", "AggregateError"));
        Assert.Equal(true, LangErrorTypes.IsSameOrSubtype("AggregateError", "Exception"));
        Assert.Equal(false, LangErrorTypes.IsSameOrSubtype("AggregateError", "RuntimeError"));
        Assert.Equal(false, LangErrorTypes.IsSameOrSubtype("ValueError", "AggregateError"));
    }

    private sealed class CountingSequence(LangErrorBody item) : IEnumerable<object?>
    {
        public int MoveNextCalls { get; private set; }

        public IEnumerator<object?> GetEnumerator()
        {
            MoveNextCalls++;
            yield return item;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}