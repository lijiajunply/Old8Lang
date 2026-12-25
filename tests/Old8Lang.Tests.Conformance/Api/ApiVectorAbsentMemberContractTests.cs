namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 清单曾按成员名并集误收的 8 个 Vector 成员：各模式都必须拒绝，真正拥有同名成员的类仍可调用。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiVectorAbsentMemberContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-MOD-VECTOR-ABSENT-N1", "API-MOD-210:normal", """
            import Vector
            a <- Vector.Vector2(3.0, 4.0)
            b <- Vector.Vector3(1.0, 0.0, 0.0)
            c <- Vector.Vector4(3.0, 4.0, 0.0, 0.0)
            d <- Vector.VectorN(1.0, 2.0)
            try { PrintLine(a.ToArray()) } catch e { PrintLine("v2.ToArray rejected") }
            try { PrintLine(Vector.Vector2.Unit(2, 0)) } catch e { PrintLine("v2.Unit rejected") }
            try { PrintLine(b.ToArray()) } catch e { PrintLine("v3.ToArray rejected") }
            try { PrintLine(Vector.Vector3.Unit(3, 0)) } catch e { PrintLine("v3.Unit rejected") }
            try { PrintLine(c.Cross(c)) } catch e { PrintLine("v4.Cross rejected") }
            try { PrintLine(c.ToArray()) } catch e { PrintLine("v4.ToArray rejected") }
            try { PrintLine(Vector.Vector4.Unit(4, 0)) } catch e { PrintLine("v4.Unit rejected") }
            try { PrintLine(d.Cross(d)) } catch e { PrintLine("vn.Cross rejected") }
            PrintLine("v2.Cross=" + a.Cross(Vector.Vector2(1.0, 2.0)).ToStr())
            PrintLine("v3.Cross=" + b.Cross(Vector.Vector3(0.0, 1.0, 0.0)).ToString())
            PrintLine("vn.ToArray=" + d.ToArray().Length.ToStr())
            PrintLine("vn.Unit=" + Vector.VectorN.Unit(2, 0).ToString())
            """,
            "v2.ToArray rejected\nv2.Unit rejected\nv3.ToArray rejected\nv3.Unit rejected\n" +
            "v4.Cross rejected\nv4.ToArray rejected\nv4.Unit rejected\nvn.Cross rejected\n" +
            "v2.Cross=2\nv3.Cross=(0, 0, 1)\nvn.ToArray=2\nvn.Unit=(1, 0)")
            .Also("API-MOD-151:normal", "API-MOD-167:normal", "API-MOD-212:normal")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void VectorAbsentMembers_AreRejectedInAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
