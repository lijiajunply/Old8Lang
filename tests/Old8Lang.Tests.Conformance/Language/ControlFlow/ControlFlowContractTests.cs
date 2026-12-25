namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>条件、循环、跳转与循环不变量。</summary>
[Trait("Category", "Conformance")]
public class ControlFlowContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-CTL-003-CE1", "SYN-CTL-003:non_bool_condition_negative", """
            try {
                if 1 { PrintLine("then") }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-CTL-003-CE2", "SYN-CTL-003:non_bool_condition_negative", """
            x <- 1
            if x {
                PrintLine("then")
            }
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-058", ExecutionMode.Il),

        Contract.Ok("SYN-CTL-004-CE1", "SYN-CTL-004:negative", """
            try {
                while 1 { PrintLine("x") }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-CTL-004-CE2", "SYN-CTL-004:negative", """
            PrintLine("start")
            for i <- 0, i < 3 {
                PrintLine(i)
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-CTL-005-CE1", "SYN-CTL-005:negative", """
            try {
                for x in 5 { PrintLine(x) }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-CTL-005-CE2", "SYN-CTL-005:negative", """
            PrintLine("start")
            for x in 5 {
                PrintLine(x)
            }
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-058", ExecutionMode.Il),

        Contract.Error("SYN-CTL-006-CE1", "SYN-CTL-006:negative", """
            x <- 1
            switch x {
                case {
                    PrintLine("a")
                }
            }
            """, code: "SYNTAX_ERROR", line: 6, stage: ExecutionStage.Parse),

        Contract.Error("SYN-CTL-007-CE1", "SYN-CTL-007:outside_loop_or_func_negative", """
            PrintLine("start")
            break
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-CTL-007-CE2", "SYN-CTL-007:outside_loop_or_func_negative", """
            PrintLine("start")
            continue
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-CTL-008-CN1", "SYN-CTL-008:normal", """
            i <- 0
            while i < 3
                invariant { 0 <= i and i <= 3 }
            {
                i <- i + 1
            }
            PrintLine(i)
            """, "3"),

        Contract.Ok("SYN-CTL-008-CN2", "SYN-CTL-008:reentrancy", """
            func run(n:int):int {
                i <- 0
                while i < n
                    invariant { 0 <= i and i <= n }
                {
                    i <- i + 1
                    if i == 2 { continue }
                    if n > 2 and i == 3 { break }
                    run(n - 1)
                }
                return i
            }
            PrintLine(run(4))
            """, "3"),

        Contract.Error("SYN-CTL-008-CE1", "SYN-CTL-008:negative_syntax", """
            i <- 0
            while i < 3
                invariant i < 3
            {
                i <- i + 1
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Error("SYN-CTL-008-CE2", "SYN-CTL-008:normal", """
            func run():int {
                i <- 0
                while i < 3
                    invariant { i <= 2 }
                {
                    i <- i + 1
                }
                return i
            }
            run()
            """, code: "INVARIANT_ERROR", line: 4)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ControlFlow_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
