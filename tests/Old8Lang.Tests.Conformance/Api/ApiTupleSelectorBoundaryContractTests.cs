namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 元组带选择器聚合（API-INS-255..257）的单元素边界契约。
/// 文档依据：Docs/API_REFERENCE.md §3.7——Tuple 支持 §3.5 高阶方法，含
/// Average(selector) / Min(selector) / Max(selector) 带选择器重载。
/// 空元组/null 选择器负例存在跨模式行号缺失与错误码分裂缺陷，保留原证据作为阻塞项。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiTupleSelectorBoundaryContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-255-B1", "API-INS-255:boundary", """
            t <- (5,)
            avg <- t.Average((x) -> x * 2)
            PrintLine("avg=" + avg.ToStr() + "|type=" + Type(avg).ToStr() + "|t=" + t.ToStr())
            """, "avg=10|type=Double|t=(5)\n") with
        {
            ObservedGlobals = ["avg"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "avg=10|type=Double|t=(5)\n",
                globals: new Dictionary<string, ObservedValue> { ["avg"] = ObservedValue.Double(10) })
        },

        Contract.Ok("API-INS-256-B1", "API-INS-256:boundary", """
            t <- (5,)
            min <- t.Min((x) -> x * 2)
            PrintLine("min=" + min.ToStr() + "|type=" + Type(min).ToStr() + "|t=" + t.ToStr())
            """, "min=10|type=Int|t=(5)\n") with
        {
            ObservedGlobals = ["min"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "min=10|type=Int|t=(5)\n",
                globals: new Dictionary<string, ObservedValue> { ["min"] = ObservedValue.Int(10) })
        },

        Contract.Ok("API-INS-257-B1", "API-INS-257:boundary", """
            t <- (5,)
            max <- t.Max((x) -> x * 2)
            PrintLine("max=" + max.ToStr() + "|type=" + Type(max).ToStr() + "|t=" + t.ToStr())
            """, "max=10|type=Int|t=(5)\n") with
        {
            ObservedGlobals = ["max"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "max=10|type=Int|t=(5)\n",
                globals: new Dictionary<string, ObservedValue> { ["max"] = ObservedValue.Int(10) })
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
