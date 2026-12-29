namespace Old8Lang.Tests.Conformance.Language.PatternsQuery;

/// <summary>模式匹配、推导式、查询与生成器。</summary>
[Trait("Category", "Conformance")]
public class PatternContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-PAT-001-CE1", "SYN-PAT-001:no_match_error", """
            try {
                y <- switch 3 { case 1 -> "a" }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Error("SYN-PAT-001-CE2", "SYN-PAT-001:no_match_error", """
            x <- 3
            PrintLine(switch x {
                case 1 -> "a"
            })
            """, code: "INVALID_OPERATION_ERROR", line: 2)
            .KnownDefect("CMD-058", ExecutionMode.Vm),

        Contract.Ok("SYN-PAT-001-CN1", "SYN-PAT-001:binding_scope_isolation", """
            v <- "outer"
            r <- switch 5 {
                case v -> v + 1
            }
            PrintLine(r)
            PrintLine(v)
            """, """
            6
            outer
            """),

        Contract.Error("SYN-PAT-002-CE1", "SYN-PAT-002:negative", """
            x <- [1]
            y <- switch x {
                case [a, ..b, ..c] -> a
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-PAT-002-CN1", "SYN-PAT-002:shadowed_outer_and_captured_var", """
            a <- "outer"
            func f() {
                a <- "local"
                g <- () -> a
                r <- switch (1, 2) {
                    case (a, b) -> a + b
                }
                return r.ToStr() + a + g()
            }
            PrintLine(f())
            """, "3locallocal"),

        Contract.Ok("SYN-PAT-002-CN2", "SYN-PAT-002:shadowed_outer_and_captured_var", """
            a <- "outer"
            r <- switch (1, 2) {
                case (a, b) -> a + b
            }
            PrintLine(r)
            PrintLine(a)
            """, """
            3
            outer
            """),

        Contract.Error("SYN-PAT-003-CE1", "SYN-PAT-003:negative", """
            PrintLine("start")
            x <- [y for y]
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-PAT-003-CE2", "SYN-PAT-003:negative", """
            PrintLine("start")
            x <- [y for y in 5]
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-058", ExecutionMode.Il),

        Contract.Ok("SYN-PAT-004-CE1", "SYN-PAT-004:negative", """
            s <- (y - "a" for y in [1])
            PrintLine("created")
            try {
                s.ToList()
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            created
            INVALID_OPERATION_ERROR
            """),

        Contract.Error("SYN-PAT-004-CE2", "SYN-PAT-004:negative", """
            PrintLine("start")
            x <- (y for y)
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-PAT-005-CE1", "SYN-PAT-005:negative", """
            PrintLine("start")
            x <- from y in [1, 2]
            PrintLine(x)
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-PAT-006-CE1", "SYN-PAT-006:negative", """
            func gen() {
                yield 1
                x <- [1][5]
            }
            try {
                for x in gen() { PrintLine(x) }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            1
            INDEX_ERROR
            """),

        Contract.Error("SYN-PAT-006-CE2", "SYN-PAT-006:negative", """
            func gen() {
                yield
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Error("CMD-063-YIELD", "SYN-PAT-006:negative", """
            PrintLine("start")
            yield 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse)
            .KnownDefect("CMD-063", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-063", ExecutionMode.Vm)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Patterns_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
