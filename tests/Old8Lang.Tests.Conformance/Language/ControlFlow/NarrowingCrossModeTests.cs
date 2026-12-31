namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>可空参数经提前返回与 conjunction 收窄后，三模式均可按非空类型继续计算。</summary>
[Trait("Category", "Conformance")]
public class NarrowingCrossModeTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-OP-011-CN4", "SYN-OP-011:control_flow_narrowing", """
            func addOne(x:int?):int {
                if x == null { return 0 }
                return x + 1
            }
            func both(a:string?, b:string?):int {
                if a == null or b == null { return -1 }
                return a.Length + b.Length
            }
            Assert.Equal(5, addOne(4))
            Assert.Equal(0, addOne(null))
            Assert.Equal(3, both("a", "bc"))
            Assert.Equal(-1, both("a", null))
            PrintLine("ok")
            """, "ok")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Narrowing_AcrossAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
