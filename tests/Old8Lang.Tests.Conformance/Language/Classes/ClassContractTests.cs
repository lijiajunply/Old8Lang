namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>继承、接口、mixin、运算符重载、属性、初始化器、record、union 与不变量。</summary>
[Trait("Category", "Conformance")]
public class ClassContractTests
{
    private const string StageDifference = "Docs/MODE_SUPPORT.md#il-模式";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Error("SYN-OOP-002-CE1", "SYN-OOP-002:negative", """
            PrintLine("start")
            class B : { }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-OOP-002-CE2", "SYN-OOP-002:negative", """
            class A { func f() { return 1 } }
            class B : A { }
            b <- B()
            PrintLine(b.f())
            b.g()
            """, code: "METHOD_NOT_FOUND_ERROR", line: 5)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, StageDifference),

        // 接口方法没有实现时应拒绝实例化；目前四种执行都接受，到调用时才报错。
        Contract.Error("CMD-060-MISSING", "SYN-OOP-003:missing_implementation_negative", """
            interface Shape {
                func area():int
            }
            class Sq : Shape { }
            s <- Sq()
            """, code: "TYPE_ERROR", line: 4)
            .KnownDefect("CMD-060", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-060", ExecutionMode.Vm),

        Contract.Ok("SYN-OOP-003-CE1", "SYN-OOP-003:missing_implementation_negative", """
            interface S { func area():int }
            class Q : S { }
            try {
                q <- Q()
                PrintLine(q.area())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "METHOD_NOT_FOUND_ERROR"),

        Contract.Error("CMD-061-MIXIN", "SYN-OOP-004:negative", """
            mixin M {
                func f() { return 1 }
            }
            m <- M()
            """, code: "NAME_ERROR", line: 4)
            .KnownDefect("CMD-061", ExecutionMode.Interpreter),

        Contract.Error("CMD-061-INTERFACE", "SYN-OOP-003:normal", """
            interface S {
                func area():int
            }
            s <- S()
            """, code: "NAME_ERROR", line: 4)
            .KnownDefect("CMD-061", ExecutionMode.Interpreter),

        Contract.Error("SYN-OOP-004-CE1", "SYN-OOP-004:negative", """
            PrintLine("start")
            mixin M(x) { }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-004-CE2", "SYN-OOP-004:instance_field_isolation", """
            mixin M { n:int <- 1 }
            class C : M { }
            c <- C()
            try {
                c.n <- "x"
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(c.n)
            """, """
            TYPE_ERROR
            1
            """),

        Contract.Ok("SYN-OOP-006-CE1", "SYN-OOP-006:negative", """
            class P {
                v <- 1
                func _add(o) { throw ValueError("no") }
            }
            try {
                c <- P() + P()
            } catch e:ValueError {
                PrintLine(e.Message)
            }
            """, "no"),

        Contract.Error("SYN-OOP-008-CE1", "SYN-OOP-008:negative_syntax", """
            class C {
                public n:int { gett; set; }
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-009-CN1", "SYN-OOP-009:empty_block", """
            class C { public n:int { get; set; } <- 4 }
            c <- C() { }
            PrintLine(c.n)
            """, "4"),

        Contract.Ok("SYN-OOP-009-CN2", "SYN-OOP-009:generic_type", """
            class Box<T> { public v:T }
            b <- Box<int>() { v <- 5 }
            PrintLine(b.v)
            """, "5"),

        Contract.Error("SYN-OOP-009-CE1", "SYN-OOP-009:negative_syntax", """
            class C {
                public n:int { get; set; } <- 4
            }
            c <- C() { n <- }
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-010-CN1", "SYN-OOP-010:boundary", """
            record Empty() {}
            PrintLine(Empty() == Empty())
            record P(x:int, y:int) {}
            p <- P(1, 2)
            q <- p with { }
            PrintLine(p == q)
            """, """
            true
            true
            """),

        Contract.Error("SYN-OOP-010-CE1", "SYN-OOP-010:negative_syntax", """
            PrintLine("start")
            record P(x:int, y:int
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-OOP-010-CE2", "SYN-OOP-010:negative_syntax", """
            PrintLine("start")
            record P(x:int, x:int) {}
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-011-CN1", "SYN-OOP-011:exhaustiveness", """
            union S {
                A
                B(n:int)
            }
            func f(s:S):int {
                return switch s {
                    case S.A -> 0
                    case S.B(n) -> n
                }
            }
            PrintLine(f(S.A) + f(S.B(4)))
            """, "4"),

        Contract.Error("SYN-OOP-011-CE1", "SYN-OOP-011:negative_syntax", """
            PrintLine("start")
            union S {
                A(
            }
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-012-CN1", "SYN-OOP-012:reentrancy", """
            class C {
                private n:int <- 0
                invariant { this.n >= 0 }
                public func a(x:int):int {
                    this.n <- x
                    return this.b()
                }
                public func b():int {
                    this.n <- this.n + 1
                    return this.n
                }
            }
            c <- C()
            PrintLine(c.a(3))
            """, "4"),

        Contract.Error("SYN-OOP-012-CE1", "SYN-OOP-012:reentrancy", """
            class C {
                private n:int <- 0
                invariant { this.n >= 0 }
                public func a():int {
                    this.n <- -1
                    this.b()
                    return this.n
                }
                public func b():int {
                    this.n <- 1
                    return this.n
                }
            }
            c <- C()
            PrintLine(c.a())
            """, code: "INVARIANT_ERROR", line: 3),

        Contract.Error("SYN-OOP-012-CE2", "SYN-OOP-012:negative_syntax", """
            class C {
                private n:int <- 0
                invariant this.n >= 0
            }
            """, code: "SYNTAX_ERROR", line: 4, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-OOP-013-CN1", "SYN-OOP-013:normal", """
            record U(age:int) {
                invariant { this.age >= 0 }
            }
            u <- U(5)
            v <- u with { age <- 6 }
            PrintLine(v.age)
            """, "6"),

        Contract.Error("SYN-OOP-013-CE1", "SYN-OOP-013:boundary", """
            record U(age:int) {
                invariant { this.age >= 0 }
            }
            PrintLine(U(0).age)
            U(-1)
            """, code: "INVARIANT_ERROR", line: 2),

        Contract.Error("SYN-OOP-013-CE2", "SYN-OOP-013:boundary", """
            record U(age:int) {
                invariant { this.age >= 0 }
            }
            u <- U(0)
            v <- u with { age <- -1 }
            """, code: "INVARIANT_ERROR", line: 2),

        Contract.Error("SYN-OOP-013-CE3", "SYN-OOP-013:negative_syntax", """
            record U(age:int) {
                invariant this.age >= 0
            }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Classes_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
