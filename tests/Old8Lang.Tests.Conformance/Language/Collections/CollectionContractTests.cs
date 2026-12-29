namespace Old8Lang.Tests.Conformance.Language.Collections;

/// <summary>集合字面量、解构、命名元组、字典推导式与展开。</summary>
[Trait("Category", "Conformance")]
public class CollectionContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Error("SYN-COL-001-CE1", "SYN-COL-001:negative", """
            PrintLine("start")
            x <- {"a": 1, 2}
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-COL-007-CE1", "SYN-COL-007:insufficient_elements_atomic_negative", """
            h <- 0
            t <- 0
            try {
                [h, t, ..r] <- [9]
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(h)
            """, """
            INVALID_OPERATION_ERROR
            0
            """),

        Contract.Ok("SYN-COL-008-CN1", "SYN-COL-008:duplicate_name_last_wins", """
            t <- (a: 1, a: 2)
            PrintLine(t.a)
            """, "2"),

        Contract.Error("SYN-COL-008-CE1", "SYN-COL-008:negative_syntax", """
            x <- 1
            t <- (a: 1, b:)
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-COL-009-CN1", "SYN-COL-009:normal", """
            squares <- {x: x * x for x in [1, 2, 3]}
            PrintLine(squares[2])
            PrintLine(squares.Count())
            """, """
            4
            3
            """),

        Contract.Ok("SYN-COL-009-CN2", "SYN-COL-009:effect_and_side_effect", """
            n <- 0
            func v(x) {
                n <- n + 1
                return x
            }
            d <- {x: v(x) for x in [1, 2, 3, 4] if x % 2 == 0}
            PrintLine(d.Count())
            PrintLine(n)
            """, """
            2
            2
            """),

        Contract.Error("SYN-COL-009-CE1", "SYN-COL-009:negative_syntax", """
            x <- 1
            d <- {x: x * x for in [1]}
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-COL-010-CN1", "SYN-COL-010:normal", """
            a <- {"x": 1, "y": 2}
            b <- {"y": 9}
            m <- {...a, "n": 5, ...b}
            PrintLine(m["x"])
            PrintLine(m["y"])
            PrintLine(m["n"])
            """, """
            1
            9
            5
            """),

        Contract.Ok("SYN-COL-010-CN2", "SYN-COL-010:effect_and_side_effect", """
            a <- {"x": 1}
            m <- {...a, "k": 2}
            m["x"] <- 7
            PrintLine(a["x"])
            PrintLine(a.Count())
            """, """
            1
            1
            """),

        Contract.Error("SYN-COL-010-CE1", "SYN-COL-010:negative_syntax", """
            a <- {"x": 1}
            m <- {..., "k": 1}
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-COL-010-CE2", "SYN-COL-010:effect_and_side_effect", """
            a <- {"x": 1}
            m <- {...a, "k": 1, ...null}
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-058", ExecutionMode.Vm)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Collections_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
