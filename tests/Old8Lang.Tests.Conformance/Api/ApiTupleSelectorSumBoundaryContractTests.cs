namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 元组带选择器求和（API-INS-254）的单元素边界契约。
/// 文档依据：Docs/API_REFERENCE.md §3.7——Tuple 支持 §3.5 高阶方法，含 Sum(selector) 带选择器重载；
/// 单元素求和结果即选择器返回值，类型与选择器返回值一致，且不修改原元组。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiTupleSelectorSumBoundaryContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-254-B1", "API-INS-254:boundary", """
            t <- (5,)
            sum <- t.Sum((x) -> x * 2)
            PrintLine("sum=" + sum.ToStr() + "|type=" + Type(sum).ToStr() + "|t=" + t.ToStr())
            """, "sum=10|type=Int|t=(5)\n") with
        {
            ObservedGlobals = ["sum"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "sum=10|type=Int|t=(5)\n",
                globals: new Dictionary<string, ObservedValue> { ["sum"] = ObservedValue.Int(10) })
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
