namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>集成官方模块后登记的缺陷。编号与依据见 design.md §6。</summary>
[Trait("Category", "Conformance")]
public class AdjudicatedHostCallTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("CMD-097-SHADOW", "SYN-PAT-003:normal", """
            i <- 10
            xs <- [i * 2 for i in [1, 2, 3]]
            PrintLine(xs[2])
            PrintLine(i)
            func f() {
                k <- 7
                ys <- [k for k in [1, 2]]
                return k + ys[1]
            }
            PrintLine(f())
            """, """
            6
            10
            9
            """)
            .KnownDefect("CMD-097", ExecutionMode.Vm),

        Contract.Ok("CMD-098-IF", "SYN-CTL-003:normal", """
            func f(g) { return g() }
            if f(() -> 1) == 1 {
                PrintLine("then")
            } else {
                PrintLine("else")
            }
            """, "then"),

        Contract.Ok("CMD-099-TUPLE", "API-MOD-278:boundary", """
            import Serialization
            PrintLine(Serialization.MsgPackToJson((1, 2, 3, 4, 5, 6, 7, 8)))
            """, "[1,2,3,4,5,6,7,8]")
            .KnownDefect("CMD-099", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-099", ExecutionMode.Vm),

        Contract.Ok("CMD-100-KEEP", "API-MOD-328:normal", """
            import Net
            response <- Net.WebApiResponse(201, "x")
            try {
                response.Status <- 500
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(response.Status)
            """, """
            ATTRIBUTE_ERROR
            201
            """)
            .KnownDefect("CMD-100", ExecutionMode.Interpreter),

        Contract.Error("CMD-100-WRITE", "API-MOD-328:invalid_args_negative", """
            import Net
            response <- Net.WebApiResponse(201, "x")
            response.Status <- 500
            """, "ATTRIBUTE_ERROR", 3)
            .KnownDefect("CMD-100", ExecutionMode.Interpreter),

        Contract.Ok("CMD-101-NAMED", "API-MOD-278:import_alias_and_selective", """
            import { MsgPackToJson } from Serialization
            PrintLine(MsgPackToJson(1))
            PrintLine(MsgPackToJson(obj: 1))
            """, """
            1
            1
            """)
            .KnownDefect("CMD-101", ExecutionMode.Vm)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Adjudicated(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
