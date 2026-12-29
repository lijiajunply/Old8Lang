namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>自增、三元、空合并、安全访问、链式比较、类型收窄、<c>comptime</c> 与词法边界。</summary>
[Trait("Category", "Conformance")]
public class OperatorContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-OP-004-CE1", "SYN-OP-004:non_numeric_negative", """
            x <- null
            try {
                x++
                PrintLine("accepted")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("SYN-OP-004-CN1", "SYN-OP-004:precedence_with_mul", """
            func f() {
                a <- 2
                b <- 3
                c <- a * b++
                PrintLine(c)
                PrintLine(b)
                d <- b-- * a
                PrintLine(d)
            }
            f()
            """, """
            6
            4
            8
            """),

        Contract.Error("SYN-OP-005-CE1", "SYN-OP-005:negative", """
            PrintLine("start")
            x <- true ? 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("CMD-062-CONDITION", "SYN-OP-005:negative", """
            PrintLine("start")
            x <- 5
            y <- x ? 1 : 2
            """, code: "TYPE_ERROR", line: 3)
            .KnownDefect("CMD-062", ExecutionMode.Interpreter)
            .KnownDefect("CMD-058", ExecutionMode.Il)
            .KnownDefect("CMD-062", ExecutionMode.Vm),

        Contract.Error("SYN-OP-006-CE1", "SYN-OP-006:negative", """
            PrintLine("start")
            x <- 1 ??
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OP-007-CE1", "SYN-OP-007:single_hop_protection", """
            class A { b <- null }
            a <- A()
            try {
                x <- a?.b.c
            } catch e {
                PrintLine(e.ErrorCode)
            }
            b <- null
            PrintLine(b?.c)
            """, """
            NULL_REFERENCE_ERROR
            null
            """),

        Contract.Ok("SYN-OP-008-CN1", "SYN-OP-008:newline_bracket_ambiguity", """
            a <- [1, 2]
            b <- a
            [c, d] <- [3, 4]
            PrintLine(b)
            PrintLine(c)
            """, """
            [1, 2]
            3
            """),

        Contract.Ok("SYN-OP-010-CN1", "SYN-OP-010:normal", """
            PrintLine(0 <= 3 < 10)
            PrintLine(5 > 5 >= 1)
            PrintLine(1 < 2 < 3 < 3)
            """, """
            true
            false
            false
            """),

        Contract.Ok("SYN-OP-010-CN2", "SYN-OP-010:short_circuit_side_effect", """
            n <- 0
            func next(x) {
                n <- n + 1
                return x
            }
            PrintLine(3 < 2 < next(9))
            PrintLine(n)
            PrintLine(0 <= next(3) < 10)
            PrintLine(n)
            """, """
            false
            0
            true
            1
            """),

        Contract.Error("SYN-OP-010-CE1", "SYN-OP-010:negative_syntax", """
            PrintLine("start")
            x <- 1 < 2 > 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OP-011-CN1", "SYN-OP-011:normal", """
            func f(x:string?):int {
                if x is not null {
                    return x.Length()
                }
                return 0
            }
            PrintLine(f("abc"))
            PrintLine(f(null))
            """, """
            3
            0
            """),

        Contract.Ok("SYN-OP-011-CN2", "SYN-OP-011:control_flow_narrowing", """
            func f(x:int | string):string {
                if x is int {
                    return (x + 1).ToStr()
                }
                return x + "!"
            }
            PrintLine(f(1))
            PrintLine(f("a"))
            """, """
            2
            a!
            """),

        Contract.Ok("SYN-OP-011-CN3", "SYN-OP-011:control_flow_narrowing", """
            func f(x:string?):int {
                if x == null { return -1 }
                return x.Length()
            }
            PrintLine(f("ab"))
            PrintLine(f(null))
            """, """
            2
            -1
            """),

        Contract.Error("SYN-OP-011-CE1", "SYN-OP-011:negative_syntax", """
            x <- 1
            if x is not {
                PrintLine("a")
            }
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OP-012-CN1", "SYN-OP-012:normal", """
            func half():int -> 10 / 2
            PrintLine(comptime half())
            PrintLine(1 + comptime 2)
            PrintLine(comptime (1 + 2) * 2)
            """, """
            5
            3
            6
            """),

        Contract.Error("SYN-OP-012-CE1", "SYN-OP-012:negative_syntax", """
            g <- 1
            x <- comptime g + 1
            """, code: "COMPILE_TIME_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-OP-012-CE2", "SYN-OP-012:negative_syntax", """
            PrintLine("start")
            x <- comptime PrintLine("a")
            """, code: "COMPILE_TIME_ERROR", line: 2, stage: ExecutionStage.Parse),

        // 同名函数的函数体不同时，折叠结果不能串用。
        (Contract.Ok("SYN-OP-012-CN2", "SYN-OP-012:cache_invalidation", """
            import { fromLib } from "./lib.old8"
            func half():int -> 14 / 2
            PrintLine(comptime half())
            PrintLine(fromLib())
            """, """
            7
            5
            """) with
            {
                SupportFiles = new Dictionary<string, string>
                {
                    ["lib.old8"] = """
                        func half():int -> 10 / 2
                        func fromLib():int -> comptime half()
                        """
                }
            })
            .KnownDefect("CMD-089", ExecutionMode.Interpreter),

        Contract.Error("SYN-LEX-002-CE1", "SYN-LEX-002:negative", """
            PrintLine("start")
            # comment
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-LEX-008-CN1", "SYN-LEX-008:cli_define_flag", """
            #if FEATURE_A
            PrintLine("on")
            #else
            PrintLine("off")
            #endif
            """, "on")
            .ThroughCli("-D", "FEATURE_A"),

        Contract.Error("SYN-LEX-006-CE1", "SYN-LEX-006:negative", """
            PrintLine("start")
            true <- 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-LEX-009-CN1", "SYN-LEX-009:normal", """
            type <- 1
            value <- 2
            scope <- 3
            get <- 4
            result <- 5
            PrintLine(type + value + scope + get + result)
            """, "15"),

        Contract.Ok("SYN-LEX-009-CN2", "SYN-LEX-009:case_insensitive_convention", """
            IsClass <- 2
            Type <- 3
            PrintLine(IsClass + Type)
            """, "5"),

        Contract.Error("SYN-LEX-009-CE1", "SYN-LEX-009:case_insensitive_convention", """
            IF true {
                PrintLine("x")
            }
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Error("SYN-LEX-009-CE2", "SYN-LEX-009:diagnostic_function_misspelling", """
            class C {
                function f() { return 1 }
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-LEX-009-CE3", "SYN-LEX-009:negative", """
            PrintLine("start")
            record <- 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-LEX-009-CE4", "SYN-LEX-009:negative", """
            PrintLine("start")
            required <- 1
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void OperatorsAndLexical_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
