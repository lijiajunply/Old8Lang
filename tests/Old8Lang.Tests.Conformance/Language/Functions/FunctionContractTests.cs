namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>闭包、装饰器、泛型、扩展方法、函数类型与函数规约。</summary>
[Trait("Category", "Conformance")]
public class FunctionContractTests
{
    private const string StageDifference = "Docs/MODE_SUPPORT.md#il-模式";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-FN-003-CE1", "SYN-FN-003:negative", """
            func outer() {
                n:int <- 1
                f <- () -> { n <- "s" }
                f()
                return n
            }
            try {
                PrintLine(outer())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-FN-004-CE1", "SYN-FN-004:negative", """
            PrintLine("start")
            @
            func f() { return 1 }
            """, code: "SYNTAX_ERROR", line: 3, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-004-CE2", "SYN-FN-004:negative", """
            @missing
            func f() {
                return 1
            }
            f()
            """, code: "NAME_ERROR", line: 1)
            .StageIn(ExecutionMode.Il, ExecutionStage.Compile, StageDifference),

        Contract.Ok("SYN-FN-005-CE1", "SYN-FN-005:negative", """
            func f<T>(x:T):T { return x }
            try {
                f<int>("s")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-FN-005-CE2", "SYN-FN-005:negative", """
            func f<T>(x:T):T { return x }
            PrintLine(f<int>(1))
            f<int>("s")
            """, code: "TYPE_ERROR", line: 3),

        Contract.Error("SYN-FN-006-CE1", "SYN-FN-006:negative", """
            extension int func Twice():int { return this * 2 }
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-007-CE1", "SYN-FN-007:negative_syntax", """
            func f(x:int):int
                requires x > 0
            {
                return x
            }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-007-CE2", "SYN-FN-007:normal", """
            func f(x:int):int
                requires { x > 0 }
            {
                return x
            }
            PrintLine(f(1))
            f(0)
            """, code: "PRECONDITION_ERROR", line: 2),

        Contract.Error("SYN-FN-007-CE3", "SYN-FN-007:normal", """
            func f(x:int):int
                ensures { result > x }
            {
                return x
            }
            f(0)
            """, code: "POSTCONDITION_ERROR", line: 2),

        Contract.Ok("SYN-FN-008-CN1", "SYN-FN-008:normal", """
            class Box<T <- string> {
                public value:T
            }
            b <- Box()
            b.value <- "d"
            PrintLine(b.value)
            bi <- Box<int>()
            bi.value <- 5
            PrintLine(bi.value)
            """, """
            d
            5
            """),

        Contract.Ok("SYN-FN-008-CN2", "SYN-FN-008:type_inference", """
            func identity<T <- int>(x:T):T -> x
            PrintLine(identity(9))
            PrintLine(identity("s"))
            """, """
            9
            s
            """),

        Contract.Error("SYN-FN-008-CE1", "SYN-FN-008:negative_syntax", """
            PrintLine("start")
            class Box<T <- > { public value:T }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-008-CE2", "SYN-FN-008:negative_syntax", """
            PrintLine("start")
            class Box<T <- int, U> { public value:T }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-FN-009-CN1", "SYN-FN-009:normal", """
            type Fn <- (int) -> string
            func apply(f:Fn, x:int):string -> f(x)
            func good(x:int):string -> x.ToStr()
            PrintLine(apply(good, 12))
            """, "12"),

        Contract.Error("SYN-FN-009-CE1", "SYN-FN-009:negative_syntax", """
            PrintLine("start")
            func take(f:(int ->) int) { return 1 }
            """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-FN-009-CE2", "SYN-FN-009:callback_validation", """
            type Fn <- (int) -> string
            func apply(f:Fn, x:int):string {
                return f(x)
            }
            func bad(x:string):string -> x
            try {
                apply(bad, 1)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "TYPE_ERROR"),

        Contract.Error("SYN-FN-009-CE3", "SYN-FN-009:callback_validation", """
            func one(x:int):int -> x
            func take(f:(int, int) -> int):int {
                return f(1, 2)
            }
            take(one)
            """, code: "TYPE_ERROR", line: 5)
            .KnownDefect("CMD-037", ExecutionMode.Il),

        Contract.Ok("SYN-FN-010-CN1", "SYN-FN-010:normal", """
            class Counter {
                private count:int <- 0
                public func add(x:int):int
                    requires { x >= 0 }
                    ensures { result == old(this.count) + x }
                {
                    this.count <- this.count + x
                    return this.count
                }
            }
            c <- Counter()
            PrintLine(c.add(3))
            PrintLine(c.add(4))
            """, """
            3
            7
            """),

        Contract.Error("SYN-FN-010-CE1", "SYN-FN-010:negative_syntax", """
            func f(x:int):int
                ensures { result == old(x) }
            {
                return x
            }
            f(1)
            """, code: "CONTRACT_DECLARATION_ERROR", line: 2, stage: ExecutionStage.Parse),

        Contract.Error("SYN-FN-010-CE2", "SYN-FN-010:normal", """
            class Counter {
                private count:int <- 0
                public func add(x:int):int
                    ensures { result == old(this.count) + x }
                {
                    this.count <- this.count + x + 1
                    return this.count
                }
            }
            c <- Counter()
            c.add(3)
            """, code: "POSTCONDITION_ERROR", line: 4)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Functions_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
