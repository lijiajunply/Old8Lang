namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>语法清单曾以文字记录、复测后不再出现的缺陷；保留用例防止回归。</summary>
[Trait("Category", "Conformance")]
public class RetiredDefectTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-RETIRED-001", "SYN-OP-002:is_type_narrowing", """
            func f(x) {
                g <- () -> {
                    if x is n:int { return n + 1 }
                    return -1
                }
                return g()
            }
            PrintLine(f(4))
            PrintLine(f("a"))
            """, """
            5
            -1
            """),

        Contract.Ok("SYN-RETIRED-002", "SYN-CTL-001:const_readonly_negative", """
            a:const <- 1
            b <- 0
            try {
                (a, b) <- (2, 3)
            } catch e {
                PrintLine("rejected")
            }
            try {
                [a, b] <- [2, 3]
            } catch e {
                PrintLine("rejected")
            }
            PrintLine(a)
            """, """
            rejected
            rejected
            1
            """),

        Contract.Ok("SYN-RETIRED-003", "SYN-CTL-001:shadowing_and_writeback", """
            func id(v) { return v }
            x <- id(1)
            f <- () -> { x <- null }
            f()
            PrintLine(x)
            y <- id(2)
            y <- null
            PrintLine(y)
            """, """
            null
            null
            """),

        Contract.Ok("SYN-RETIRED-004", "SYN-CTL-001:shadowing_and_writeback", """
            func f() {
                x:int <- 1
                g <- () -> { x <- "s" }
                try { g() } catch e { PrintLine(e.ErrorCode) }
                if true {
                    try { x <- "t" } catch e { PrintLine(e.ErrorCode) }
                }
                return x
            }
            PrintLine(f())
            """, """
            TYPE_ERROR
            TYPE_ERROR
            1
            """),

        Contract.Ok("SYN-RETIRED-005", "SYN-CTL-001:shadowing_and_writeback", """
            func bad() {
                x:int <- 1
                x <- "s"
                return 5
            }
            func safe() {
                try { return bad() } catch e { return 7 }
            }
            PrintLine("v" + (1 + safe()).ToStr())
            """, "v8"),

        Contract.Ok("SYN-RETIRED-006", "SYN-CTL-002:del_clears_annotation", """
            func f(p:int?) {
                del p
                p <- null
                return p
            }
            PrintLine(f(1))
            """, "null"),

        Contract.Ok("SYN-RETIRED-007", "SYN-CTL-002:del_clears_annotation", """
            x:int? <- 1
            f <- () -> { x <- null }
            del x
            f()
            PrintLine(x)
            """, "null"),

        Contract.Ok("SYN-RETIRED-008", "SYN-FN-003:nested_closure_isolation", """
            func a() {
                func h() { return 1 }
                return h()
            }
            func b() {
                func h() { return 2 }
                return h()
            }
            PrintLine(a() + b() * 10)
            """, "21"),

        Contract.Ok("SYN-RETIRED-009", "SYN-FN-003:nested_closure_isolation", """
            class C {
                v <- 3
                func m() {
                    func inner() { return this.v }
                    return inner()
                }
            }
            PrintLine(C().m())
            """, "3"),

        Contract.Ok("SYN-RETIRED-010", "SYN-PAT-001:binding_scope_isolation", """
            n <- 100
            r <- switch 5 {
                case n:int if n > 3 -> n
                default -> 0
            }
            PrintLine(r)
            PrintLine(n)
            """, """
            5
            100
            """),

        Contract.Ok("SYN-RETIRED-011", "SYN-PAT-001:binding_scope_isolation", """
            func f(v) {
                r <- switch 9 { case v -> v }
                return r * 100 + v
            }
            PrintLine(f(1))
            """, "901"),

        Contract.Ok("SYN-RETIRED-012", "SYN-PAT-001:guard_true_false", """
            r <- switch "s" {
                case n:int if n > 3 -> "int"
                default -> "none"
            }
            PrintLine(r)
            """, "none"),

        // 守卫内的 await 现在由解析器统一拒绝，并提示改写方式。
        Contract.Error("SYN-RETIRED-013", "SYN-PAT-001:guard_await_negative_syntax", """
            async func ok(x) { return x > 3 }
            async func main() {
                return switch 5 {
                    case n:int if await ok(n) -> "y"
                    default -> "n"
                }
            }
            PrintLine(await main())
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-RETIRED-014", "SYN-ERR-004:closure_capture_across_await", """
            class R { v <- 1 }
            g <- R()
            async func f() {
                local <- g
                await Task.Delay(1)
                g <- R()
                return local.v
            }
            PrintLine(await f())
            """, "1"),

        Contract.Ok("SYN-RETIRED-015", "SYN-ERR-004:closure_capture_across_await", """
            async func s() { return 4 }
            f <- () -> { return await s() }
            PrintLine(f())
            """, "4"),

        Contract.Ok("SYN-RETIRED-016", "SYN-ERR-004:closure_capture_across_await", """
            async func f() {
                n <- 1
                g <- () -> { n <- n + 1 }
                await Task.Delay(1)
                g()
                return n
            }
            PrintLine(await f())
            """, "2"),

        Contract.Ok("SYN-RETIRED-017", "SYN-MOD-005:nullable_value_and_ref_null_contract", """
            xs:list<int> <- null
            PrintLine(xs)
            """, "null"),

        Contract.Ok("SYN-RETIRED-018", "SYN-MOD-006:dict_to_class_conversion", """
            class P { name <- "x" }
            name <- "global"
            p <- {"name": "dict"} as P
            PrintLine(p.name)
            PrintLine(name)
            """, """
            dict
            global
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void RetiredDefect_StaysFixed(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
