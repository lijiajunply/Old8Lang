namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 元组带选择器聚合的 CMD-093 独立正例：回调参数按普通值传入，四模式结果一致。
/// 覆盖字符串 <c>Length()</c> 选择器的 Sum/Average/Min/Max 与数值取反选择器的 Min，
/// 精确断言标准输出、返回值类型与原元组不变；不吞异常，不登记等待或已知缺陷。
/// 依据 Docs/API_REFERENCE.md §3.7 与 changes/2026-12-23-语言契约测试体系/design.md 的 CMD-093 裁定。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiTupleSelectorCallbackContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-254-C3", "API-INS-254:normal", """
            t <- ("abcd", "abcd")
            sum <- t.Sum((x) -> x.Length())
            PrintLine("sum=" + sum.ToStr() + "|type=" + Type(sum).ToStr() + "|t=" + t.ToStr())
            """, "sum=8|type=Int|t=(\"abcd\", \"abcd\")\n")
            .Also("API-INS-254:return_value_and_side_effect") with
        {
            ObservedGlobals = ["sum", "t"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "sum=8|type=Int|t=(\"abcd\", \"abcd\")\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["sum"] = ObservedValue.Int(8),
                    ["t"] = ObservedValue.Tuple(ObservedValue.String("abcd"), ObservedValue.String("abcd"))
                })
        },

        Contract.Ok("API-INS-255-C3", "API-INS-255:normal", """
            t <- ("abcd", "abcd")
            avg <- t.Average((x) -> x.Length())
            PrintLine("avg=" + avg.ToStr() + "|type=" + Type(avg).ToStr() + "|t=" + t.ToStr())
            """, "avg=4|type=Double|t=(\"abcd\", \"abcd\")\n")
            .Also("API-INS-255:return_value_and_side_effect") with
        {
            ObservedGlobals = ["avg", "t"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "avg=4|type=Double|t=(\"abcd\", \"abcd\")\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["avg"] = ObservedValue.Double(4.0),
                    ["t"] = ObservedValue.Tuple(ObservedValue.String("abcd"), ObservedValue.String("abcd"))
                })
        },

        Contract.Ok("API-INS-256-C3", "API-INS-256:normal", """
            t <- ("abcd", "abcd")
            min <- t.Min((x) -> x.Length())
            PrintLine("min=" + min.ToStr() + "|type=" + Type(min).ToStr() + "|t=" + t.ToStr())
            """, "min=4|type=Int|t=(\"abcd\", \"abcd\")\n")
            .Also("API-INS-256:return_value_and_side_effect") with
        {
            ObservedGlobals = ["min", "t"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "min=4|type=Int|t=(\"abcd\", \"abcd\")\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["min"] = ObservedValue.Int(4),
                    ["t"] = ObservedValue.Tuple(ObservedValue.String("abcd"), ObservedValue.String("abcd"))
                })
        },

        Contract.Ok("API-INS-257-C3", "API-INS-257:normal", """
            t <- ("abcd", "abcd")
            max <- t.Max((x) -> x.Length())
            PrintLine("max=" + max.ToStr() + "|type=" + Type(max).ToStr() + "|t=" + t.ToStr())
            """, "max=4|type=Int|t=(\"abcd\", \"abcd\")\n")
            .Also("API-INS-257:return_value_and_side_effect") with
        {
            ObservedGlobals = ["max", "t"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "max=4|type=Int|t=(\"abcd\", \"abcd\")\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["max"] = ObservedValue.Int(4),
                    ["t"] = ObservedValue.Tuple(ObservedValue.String("abcd"), ObservedValue.String("abcd"))
                })
        },

        Contract.Ok("CMD-093-NEGATE-C2", "SYN-FN-002:higher_order_pass_return", """
            t <- (4, 5)
            min <- t.Min((x) -> -x)
            PrintLine("min=" + min.ToStr() + "|type=" + Type(min).ToStr() + "|t=" + t.ToStr())
            """, "min=-5|type=Int|t=(4, 5)\n") with
        {
            ObservedGlobals = ["min", "t"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "min=-5|type=Int|t=(4, 5)\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["min"] = ObservedValue.Int(-5),
                    ["t"] = ObservedValue.Tuple(ObservedValue.Int(4), ObservedValue.Int(5))
                })
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ApiTupleSelectorCallback_MatchesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
