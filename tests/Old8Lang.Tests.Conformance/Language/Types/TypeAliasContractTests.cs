namespace Old8Lang.Tests.Conformance.Language.Types;

/// <summary>透明别名、强类型别名、字面量联合、精化类型与 DSL 块。</summary>
[Trait("Category", "Conformance")]
public class TypeAliasContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-MOD-007-CE1", "SYN-MOD-007:negative", """"
            try {
                x <- dsl missing """
                    a
                    """
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """", "DSL_PLUGIN_NOT_FOUND"),

        Contract.Error("SYN-MOD-004-CE1", "SYN-MOD-004:negative", """
            extern "pymodule:math" {
                sqrt(x:double):double
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        // IL 按文档拒绝动态脚本 extern；托管与脚本 extern 目前都不能写入字节码。
        (Contract.Ok("SYN-MOD-004-CN1", "SYN-MOD-004:env_dependency_python_js", """
            extern "js:{{TEMP_DIR}}/utils.js" {
                func twice(x:double):double
            }
            PrintLine(twice(2.0))
            """, "4") with
            {
                EnvironmentDependencies = ["js_runtime"],
                SupportFiles = new Dictionary<string, string> { ["utils.js"] = "function twice(x) { return x * 2; }" },
                ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
                {
                    [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(ExecutionStage.Compile,
                        "Docs/MODE_SUPPORT.md#il-模式", "INVALID_OPERATION_ERROR", expectedLine: 1)
                }
            })
            .KnownDefect("CMD-084", ExecutionMode.VmRoundTrip),

        Contract.Ok("SYN-MOD-008-CN1", "SYN-MOD-008:normal", """
            type UserId <- int
            type Id2 <- UserId
            func f(x:Id2):UserId -> x + 1
            PrintLine(f(1))
            """, "2"),

        Contract.Error("SYN-MOD-008-CE1", "SYN-MOD-008:negative_syntax", """
            PrintLine("start")
            type UserId <-
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-MOD-008-CE2", "SYN-MOD-008:negative_syntax", """
            type A <- B
            type B <- A
            x:A <- 1
            """, code: "CONTRACT_DECLARATION_ERROR", line: 1, stage: ExecutionStage.Parse),

        (Contract.Ok("SYN-MOD-008-CN2", "SYN-MOD-008:cross_module_identity", """
            import { Id as AId, makeA } from "./a.old8"
            import { Id as BId, makeB } from "./b.old8"
            func fa(x:AId):int -> x + 1
            func fb(x:BId):int -> x.Value
            PrintLine(fa(makeA()))
            PrintLine(fb(makeB()))
            """, """
            6
            9
            """) with
            {
                SupportFiles = new Dictionary<string, string>
                {
                    ["a.old8"] = """
                        type Id <- int
                        func makeA():Id -> 5
                        """,
                    ["b.old8"] = """
                        distinct Id <- int
                        func makeB():Id -> Id(9)
                        """
                }
            }),

        Contract.Ok("SYN-MOD-009-CN1", "SYN-MOD-009:normal", """
            distinct OrderId <- int
            a <- OrderId(7)
            PrintLine(a == OrderId(7))
            PrintLine(a.Value)
            """, """
            true
            7
            """),

        Contract.Error("SYN-MOD-009-CE1", "SYN-MOD-009:negative_syntax", """
            PrintLine("start")
            distinct OrderId int
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        (Contract.Ok("SYN-MOD-009-CE2", "SYN-MOD-009:cross_module_identity", """
            import { Id as AId, makeA } from "./a.old8"
            import { Id as BId, makeB } from "./b.old8"
            func fa(x:AId):int -> x + 1
            func fb(x:BId):int -> x.Value
            try {
                fa(makeB())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            try {
                fb(5)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            TYPE_ERROR
            TYPE_ERROR
            """) with
            {
                SupportFiles = new Dictionary<string, string>
                {
                    ["a.old8"] = """
                        type Id <- int
                        func makeA():Id -> 5
                        """,
                    ["b.old8"] = """
                        distinct Id <- int
                        func makeB():Id -> Id(9)
                        """
                }
            }),

        Contract.Error("SYN-MOD-009-CE3", "SYN-MOD-009:normal", """
            distinct OrderId <- int
            func take(x:OrderId):int -> x.Value
            PrintLine(take(OrderId(2)))
            take(1)
            """, code: "TYPE_ERROR", line: 4)
            .KnownDefect("CMD-037", ExecutionMode.Il),

        Contract.Ok("SYN-MOD-010-CN1", "SYN-MOD-010:normal", """
            type State <- "on" | "off"
            s:State <- "on"
            PrintLine(s)
            s <- "off"
            PrintLine(s)
            """, """
            on
            off
            """),

        Contract.Ok("SYN-MOD-010-CN2", "SYN-MOD-010:exhaustiveness", """
            type State <- "on" | "off"
            func f(s:State):string {
                return switch s {
                    case "on" -> "1"
                    case "off" -> "0"
                }
            }
            PrintLine(f("on") + f("off"))
            """, "10"),

        Contract.Error("SYN-MOD-010-CE1", "SYN-MOD-010:negative_syntax", """
            PrintLine("start")
            type State <- "on" |
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-MOD-010-CE2", "SYN-MOD-010:normal", """
            type State <- "on" | "off"
            s:State <- "on"
            s <- "broken"
            """, code: "TYPE_ERROR", line: 3),

        Contract.Ok("SYN-MOD-012-CN1", "SYN-MOD-012:normal", """
            type Age <- int where 0 <= value <= 150
            a:Age <- 30
            a <- 31
            PrintLine(a)
            """, "31"),

        Contract.Error("SYN-MOD-012-CE1", "SYN-MOD-012:negative_syntax", """
            PrintLine("start")
            type Age <- int where
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-MOD-012-CE2", "SYN-MOD-012:negative_syntax", """
            PrintLine("start")
            type Age <- int where f(value)
            """, code: "CONTRACT_DECLARATION_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-MOD-012-CN2", "SYN-MOD-012:boundary", """
            type Age <- int where 0 <= value <= 150
            a:Age <- 0
            PrintLine(a)
            a <- 150
            PrintLine(a)
            for v in [-1, 151] {
                try {
                    a <- v
                } catch e {
                    PrintLine(e.ErrorCode)
                }
            }
            PrintLine(a)
            """, """
            0
            150
            TYPE_ERROR
            TYPE_ERROR
            150
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TypeAliases_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
