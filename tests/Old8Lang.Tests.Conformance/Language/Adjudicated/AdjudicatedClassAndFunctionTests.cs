namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>类、重载、访问控制、默认参数、名称绑定与推导式。</summary>
/// <remarks>裁定依据见 changes/2026-12-23-语言契约测试体系/design.md §6。预期一律写正确行为，违反的模式单独登记。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedClassAndFunctionTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("CMD-014-GENERIC", "SYN-OOP-005:explicit_instantiation", """
            class Pair<A, B> {
                a:A
            }
            p <- Pair<int, string>()
            PrintLine(p is Pair)
            """, "true")
            .KnownDefect("CMD-014", ExecutionMode.Vm),

        Contract.Ok("CMD-015-OVERLOAD", "SYN-OOP-002:override_dispatch", """
            class A {
                func score(x:int) { return "int" }
            }
            class B : A {
                func score(x:string) { return "string" }
            }
            b <- B()
            PrintLine(b.score(1))
            PrintLine(b.score("s"))
            """, """
            int
            string
            """)
            .KnownDefect("CMD-015", ExecutionMode.Interpreter)
            .KnownDefect("CMD-015", ExecutionMode.Vm),

        Contract.Ok("CMD-021-ASYNC", "SYN-ERR-004:normal", """
            class C {
                async func load() { return 5 }
            }
            c <- C()
            PrintLine(await c.load())
            """, "5")
            .KnownDefect("CMD-021", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-021", ExecutionMode.Vm),

        Contract.Error("CMD-022-PRIVATE", "SYN-OOP-001:private_access_negative", """
            class C {
                private func secret() { return 1 }
            }
            func call(o) {
                PrintLine(o.secret())
            }
            x <- C()
            call(x)
            """, code: "ACCESS_VIOLATION_ERROR", line: 5)
            .KnownDefect("CMD-054", ExecutionMode.Interpreter)
            .KnownDefect("CMD-022", ExecutionMode.Il)
            .KnownDefect("CMD-022", ExecutionMode.Vm),

        Contract.Ok("CMD-040-INTERFACE", "SYN-OOP-003:normal", """
            interface Shape {
                func area():int
            }
            class Sq : Shape {
                func area():int { return 4 }
            }
            func total(x:Shape):int {
                return x.area()
            }
            PrintLine(total(Sq()))
            """, "4")
            .KnownDefect("CMD-040", ExecutionMode.Il),

        Contract.Ok("CMD-044-STATIC", "SYN-OOP-001:this_static_field", """
            base <- 3
            class C {
                static s <- base + 1
            }
            PrintLine(C.s)
            """, "4")
            .KnownDefect("CMD-044", ExecutionMode.Il)
            .KnownDefect("CMD-030", ExecutionMode.Vm),

        Contract.Ok("CMD-045-MIXIN", "SYN-OOP-004:instance_field_isolation", """
            func mk() {
                return 5
            }
            mixin M {
                v <- mk()
            }
            class C : M { }
            PrintLine(C().v)
            """, "5")
            .KnownDefect("CMD-030", ExecutionMode.Vm),

        Contract.Ok("CMD-046-NAMED", "SYN-OOP-005:explicit_instantiation", """
            class Box<T> {
                v:T
                func init(v:T) { this.v <- v }
            }
            PrintLine(Box<int>(v: 3).v)
            """, "3")
            .KnownDefect("CMD-046", ExecutionMode.Vm),

        Contract.Error("CMD-047-ENUM", "SYN-OOP-007:auto_and_explicit_values", """
            enum C { A }
            PrintLine(C.Z)
            """, code: "NAME_ERROR", line: 2)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, "Docs/MODE_SUPPORT.md#il-模式")
            .KnownDefect("CMD-038", ExecutionMode.Interpreter)
            .KnownDefect("CMD-047", ExecutionMode.Il)
            .KnownDefect("CMD-047", ExecutionMode.Vm),

        Contract.Ok("CMD-016-REBIND", "SYN-FN-001:normal", """
            func f(n:int):int { return 1 }
            f <- (n:int) -> 2
            PrintLine(f(0))
            """, "2")
            .KnownDefect("CMD-016", ExecutionMode.Interpreter)
            .KnownDefect("CMD-016", ExecutionMode.Vm),

        Contract.Ok("CMD-017-LOCAL", "SYN-CTL-001:global_vs_local", """
            x <- 1
            func f() {
                x:int <- 7
                return x
            }
            PrintLine(f())
            PrintLine(x)
            """, """
            7
            1
            """)
            .KnownDefect("CMD-017", ExecutionMode.Interpreter)
            .KnownDefect("CMD-017", ExecutionMode.Vm),

        // 推导式中的 lambda 每轮各自捕获，与 for 循环一致。
        Contract.Ok("CMD-019-LIST", "SYN-PAT-003:normal", """
            fs <- [() -> i for i in [1, 2, 3]]
            for f in fs {
                PrintLine(f())
            }
            """, """
            1
            2
            3
            """)
            .KnownDefect("CMD-019", ExecutionMode.Il)
            .KnownDefect("CMD-019", ExecutionMode.Vm),

        Contract.Ok("CMD-019-DICT", "SYN-COL-009:normal", """
            fs <- {i: () -> i for i in [1, 2, 3]}
            PrintLine(fs[1]())
            PrintLine(fs[3]())
            """, """
            1
            3
            """)
            .KnownDefect("CMD-019", ExecutionMode.Il),

        Contract.Ok("CMD-020-INSTANCE", "SYN-PAT-003:normal", """
            class P {
                v <- 1
            }
            ps <- [P() for i in [1, 2]]
            PrintLine(ps[0] is P)
            PrintLine(typeof(ps[0]).Name)
            """, """
            true
            P
            """),

        Contract.Ok("CMD-030-CALL", "SYN-FN-001:named_and_default_args", """
            n <- 0
            func mk() {
                n <- n + 1
                return n
            }
            func f(x <- mk()) { return x }
            PrintLine(f())
            PrintLine(f(9))
            PrintLine(f())
            """, """
            1
            9
            2
            """),

        Contract.Ok("CMD-030-MUTABLE", "SYN-FN-001:named_and_default_args", """
            func f(x <- {}) {
                x.Add(1)
                return x.Count()
            }
            PrintLine(f())
            PrintLine(f())
            """, """
            1
            1
            """),

        Contract.Ok("CMD-030-SCOPE", "SYN-FN-001:named_and_default_args", """
            g <- 10
            func f(x:int <- g) { return x }
            g <- 20
            PrintLine(f())
            """, "20"),

        Contract.Ok("CMD-030-ORDER", "SYN-FN-001:named_and_default_args", """
            func t(s) {
                PrintLine(s)
                return s
            }
            func f(a <- t("a"), b <- t("b")) { return a + b }
            PrintLine(f())
            PrintLine(f("x"))
            """, """
            a
            b
            ab
            b
            xb
            """),

        Contract.Ok("CMD-074-PARAMS", "SYN-FN-001:params_varargs", """
            func add(a:int, b:int <- 2, params rest:array<int>) {
                return a + b + rest.Count()
            }
            PrintLine(add(1))
            PrintLine(add(1, 5, 9))
            """, """
            3
            7
            """)
            .KnownDefect("CMD-074", ExecutionMode.Interpreter)
            .KnownDefect("CMD-074", ExecutionMode.Vm),

        Contract.Undecided("CMD-085-LOCAL-CLASS", "SYN-OOP-001:normal", """
            func f() {
                class R { v <- 3 }
                PrintLine(R().v)
            }
            f()
            """, "函数体内能否声明类？语法文档没有规定，C# 不允许，Python 允许。", "3")
            .ObservedIn(ExecutionMode.Il, ModeExpectation.ExpectError(ExecutionStage.Execute, "NAME_ERROR", expectedLine: 3)),

        Contract.Ok("CMD-030-METHOD", "SYN-FN-001:named_and_default_args", """
            n <- 0
            func mk() {
                n <- n + 1
                return n
            }
            class C {
                func f(x <- mk()) { return x }
            }
            c <- C()
            PrintLine(c.f())
            PrintLine(c.f())
            """, """
            1
            2
            """),

        Contract.Ok("CMD-030-LAMBDA", "SYN-FN-001:named_and_default_args", """
            n <- 0
            func mk() {
                n <- n + 1
                return n
            }
            f <- (x:int <- mk()) -> x
            PrintLine(f())
            PrintLine(f())
            """, """
            1
            2
            """),

        Contract.Error("CMD-031-PARAM", "SYN-FN-001:named_and_default_args", """
            func f(x:int, y:int <- x + 1) {
                return y
            }
            PrintLine(f(4, 5))
            f(4)
            """, code: "NAME_ERROR", line: 1)
            .KnownDefect("CMD-031", ExecutionMode.Il)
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
