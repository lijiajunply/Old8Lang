namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>类型约束：形参、返回值、解构、字段、属性与集合元素。</summary>
/// <remarks>裁定依据见 changes/2026-12-23-语言契约测试体系/design.md §6。预期一律写正确行为，违反的模式单独登记。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedTypeTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Error("CMD-001-LAMBDA", "SYN-FN-002:higher_order_pass_return", """
            f <- (a:int) -> a
            PrintLine(f(1))
            f("s")
            """, code: "TYPE_ERROR", line: 3)
            .KnownDefect("CMD-037", ExecutionMode.Il)
            .KnownDefect("CMD-001", ExecutionMode.Vm),

        Contract.Error("CMD-002-LAMBDA", "SYN-FN-002:higher_order_pass_return", """
            func apply(fn, v) {
                return fn(v)
            }
            f <- (a:int) -> a
            PrintLine(apply(f, 1))
            apply(f, "s")
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-037", ExecutionMode.Il)
            .KnownDefect("CMD-002", ExecutionMode.Vm),

        Contract.Error("CMD-002-NAMED", "SYN-FN-002:higher_order_pass_return", """
            func apply(fn, v) {
                return fn(v)
            }
            func g(a:int) {
                return a
            }
            PrintLine(apply(g, 1))
            apply(g, "s")
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-037", ExecutionMode.Il)
            .KnownDefect("CMD-002", ExecutionMode.Vm),

        // 解构写入与直接赋值受同样约束，被拒绝时目标保持原值。
        Contract.Error("CMD-003-TUPLE", "SYN-MOD-012:boundary", """
            type Age <- int where 0 <= value <= 150
            a:Age <- 1
            b:Age <- 2
            (a, b) <- (200, 3)
            """, code: "TYPE_ERROR", line: 4)
            .KnownDefect("CMD-003", ExecutionMode.Il),

        Contract.Error("CMD-003-ARRAY", "SYN-MOD-012:boundary", """
            type Age <- int where 0 <= value <= 150
            a:Age <- 1
            b:Age <- 2
            [a, b] <- [200, 3]
            """, code: "TYPE_ERROR", line: 4)
            .KnownDefect("CMD-038", ExecutionMode.Interpreter)
            .KnownDefect("CMD-003", ExecutionMode.Il),

        Contract.Ok("CMD-003-KEEP", "SYN-MOD-012:boundary", """
            type Age <- int where 0 <= value <= 150
            a:Age <- 1
            b:Age <- 2
            try {
                (a, b) <- (200, 3)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(a)
            """, """
            TYPE_ERROR
            1
            """)
            .KnownDefect("CMD-003", ExecutionMode.Il),

        Contract.Error("CMD-007-NULL", "SYN-MOD-005:type_mismatch_negative", """
            func f():int {
                PrintLine("body")
                return null
            }
            f()
            """, code: "TYPE_ERROR", line: 3)
            .KnownDefect("CMD-007", ExecutionMode.Il),

        Contract.Error("CMD-007-DOUBLE", "SYN-MOD-005:type_mismatch_negative", """
            func f():int {
                PrintLine("body")
                return 3.7
            }
            f()
            """, code: "TYPE_ERROR", line: 3)
            .KnownDefect("CMD-007", ExecutionMode.Interpreter, ExecutionMode.Il),

        Contract.Error("CMD-008-PARAM", "SYN-MOD-005:type_mismatch_negative", """
            func f(x:int) {
                PrintLine(x)
                x <- "s"
                return x
            }
            f(1)
            """, code: "TYPE_ERROR", line: 3)
            .KnownDefect("CMD-008", ExecutionMode.Interpreter)
            .KnownDefect("CMD-008", ExecutionMode.Vm),

        Contract.Ok("CMD-009-LOCAL", "SYN-MOD-005:normal", """
            x:double <- 3
            PrintLine(x / 2)
            """, "1.5")
            .KnownDefect("CMD-009", ExecutionMode.Interpreter)
            .KnownDefect("CMD-009", ExecutionMode.Vm),

        Contract.Ok("CMD-009-PARAM", "SYN-MOD-005:normal", """
            func half(x:double) {
                return x / 2
            }
            PrintLine(half(3))
            """, "1.5")
            .KnownDefect("CMD-009", ExecutionMode.Interpreter)
            .KnownDefect("CMD-009", ExecutionMode.Vm),

        Contract.Error("CMD-010-FIELD", "SYN-OP-009:effect_and_side_effect", """
            class P {
                age:int <- 1
            }
            p <- P()
            p.age +<- "x"
            """, code: "TYPE_ERROR", line: 5)
            .KnownDefect("CMD-038", ExecutionMode.Interpreter)
            .KnownDefect("CMD-010", ExecutionMode.Il),

        Contract.Ok("CMD-010-KEEP", "SYN-OP-009:effect_and_side_effect", """
            class P {
                age:int <- 1
            }
            p <- P()
            try {
                p.age +<- "x"
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(p.age)
            """, """
            TYPE_ERROR
            1
            """)
            .KnownDefect("CMD-010", ExecutionMode.Il),

        Contract.Error("CMD-011-STATIC", "SYN-OOP-001:this_static_field", """
            class C {
                static s:int <- 1
            }
            C.s <- "x"
            """, code: "TYPE_ERROR", line: 4)
            .KnownDefect("CMD-011", ExecutionMode.Interpreter, ExecutionMode.Il),

        Contract.Error("CMD-012-PROPERTY", "SYN-OOP-008:effect_and_side_effect", """
            class C {
                public n:int { get; set; } <- 1
            }
            c <- C()
            c.n <- "x"
            """, code: "TYPE_ERROR", line: 5)
            .KnownDefect("CMD-037", ExecutionMode.Il)
            .KnownDefect("CMD-012", ExecutionMode.Vm),

        Contract.Error("CMD-013-FIELD", "SYN-MOD-005:generic_collection_element_check", """
            class C {
                items:list<int>
                func init() { this.items <- {1} }
            }
            c <- C()
            c.items <- {"x"}
            """, code: "TYPE_ERROR", line: 6)
            .KnownDefect("CMD-013", ExecutionMode.Interpreter),

        Contract.Error("CMD-013-VARIABLE", "SYN-MOD-005:generic_collection_element_check", """
            xs:list<int> <- {1}
            xs <- {"x"}
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-013", ExecutionMode.Interpreter),

        Contract.Ok("CMD-039-FIELD", "SYN-MOD-005:generic_collection_element_check", """
            class C {
                items:list<int> <- {1}
            }
            PrintLine(C().items)
            """, "[1]")
            .KnownDefect("CMD-039", ExecutionMode.VmRoundTrip),

        Contract.Ok("CMD-050-ALIAS", "SYN-MOD-008:normal", """
            type Number <- int
            func f(x:Number):object {
                return x
            }
            PrintLine(typeof(f(3)).Name)
            """, "Int")
            .KnownDefect("CMD-050", ExecutionMode.Il),

        Contract.Error("CMD-051-CLASS", "SYN-MOD-005:type_mismatch_negative", """
            class A {
                v <- 1
            }
            a:A <- A()
            a <- 5
            """, code: "TYPE_ERROR", line: 5)
            .KnownDefect("CMD-051", ExecutionMode.Il),

        Contract.Error("CMD-053-VARIABLE", "SYN-OOP-007:enum_comparison_and_type_name", """
            enum Color { Red, Green }
            x:int <- Color.Green
            """, code: "TYPE_ERROR", line: 2)
            .KnownDefect("CMD-053", ExecutionMode.Il),

        Contract.Error("CMD-053-PARAM", "SYN-OOP-007:enum_comparison_and_type_name", """
            enum Color { Red, Green }
            func f(x:int) {
                return x
            }
            f(Color.Green)
            """, code: "TYPE_ERROR", line: 5)
            .KnownDefect("CMD-053", ExecutionMode.Il)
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
