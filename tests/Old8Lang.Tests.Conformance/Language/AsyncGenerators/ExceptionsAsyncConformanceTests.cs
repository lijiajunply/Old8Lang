using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 异常、资源管理、延迟执行、异步与 Channel select 语法族（SYN-ERR-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ExceptionsAsyncConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N1",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioIds = ["SYN-ERR-001:normal", "SYN-ERR-001:typed_and_untyped_catch", "SYN-ERR-001:discard_catch_var", "SYN-ERR-001:finally_always_runs", "SYN-ERR-001:nested_rethrow", "SYN-ERR-001:local_var_preserved_in_catch"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                trace <- {}
                try {
                    trace.Add("try")
                    throw "boom"
                } catch (e) {
                    trace.Add("catch:" + e)
                } finally {
                    trace.Add("finally")
                }
                try {
                    throw 42
                } catch (e) {
                    trace.Add("num:" + e.ToStr())
                }
                try {
                    trace.Add("noerr")
                } catch () {
                    trace.Add("bad")
                } finally {
                    trace.Add("f2")
                }
                func override() -> int {
                    try {
                        return 1
                    } finally {
                        return 2
                    }
                }
                func rethrow() -> string {
                    try {
                        try {
                            throw "inner"
                        } catch (e) {
                            throw "outer"
                        }
                    } catch (e) {
                        return "caught-outer"
                    }
                }
                func preserved() -> string {
                    local <- "before"
                    try {
                        throw "x"
                    } catch (e) {
                        local <- local + ":" + e
                    }
                    return local
                }
                r1 <- override()
                r2 <- rethrow()
                r3 <- preserved()
                PrintLine($"{trace.Count()},{trace[0]},{trace[1]},{trace[2]},{trace[3]},{trace[4]},{trace[5]},{r1},{r2},{r3}")
                """,
            ObservedGlobals = ["r1", "r2", "r3"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "6,try,catch:boom,finally,num:42,noerr,f2,2,caught-outer,before:x\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Int(2),
                    ["r2"] = ObservedValue.String("caught-outer"),
                    ["r3"] = ObservedValue.String("before:x")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-002-N1",
            FeatureIds = ["SYN-ERR-002"],
            ScenarioIds = ["SYN-ERR-002:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                trace <- {}
                using ch <- ChannelCreate() {
                    trace.Add("body")
                    ChannelSend(ch, 1)
                }
                using m <- MutexCreate() {
                    MutexLock(m)
                    trace.Add("locked")
                    MutexUnlock(m)
                }
                try {
                    using ch2 <- ChannelCreate() {
                        trace.Add("in-try")
                        throw "boom"
                    }
                } catch (e) {
                    trace.Add("caught:" + e)
                }
                using ch3 <- ChannelCreate() {
                    trace.Add("outer")
                    using inner <- ChannelCreate() {
                        trace.Add("inner")
                    }
                    trace.Add("after-inner")
                }
                PrintLine($"{trace.Count()},{trace[0]},{trace[1]},{trace[2]},{trace[3]},{trace[4]},{trace[5]},{trace[6]}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "7,body,locked,in-try,caught:boom,outer,inner,after-inner\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-003-N1",
            FeatureIds = ["SYN-ERR-003"],
            ScenarioIds = ["SYN-ERR-003:normal", "SYN-ERR-003:lifo_order", "SYN-ERR-003:runs_on_return_and_throw", "SYN-ERR-003:block_and_single_stmt"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                log <- {}
                func normal() -> int {
                    defer { log.Add("d1") }
                    defer log.Add("d2")
                    log.Add("body")
                    return 7
                }
                func throwing() -> int {
                    defer { log.Add("d3") }
                    throw "boom"
                }
                func withBlock() -> int {
                    defer { log.Add("d4") }
                    if true {
                        return 1
                    }
                    return 0
                }
                func withThrow() -> string {
                    defer { log.Add("d5") }
                    try {
                        throw "x"
                    } catch (e) {
                        return "caught:" + e
                    }
                }
                r1 <- normal()
                caught <- ""
                try {
                    r2 <- throwing()
                } catch (e) {
                    caught <- e
                }
                r3 <- withBlock()
                r4 <- withThrow()
                PrintLine($"{r1},{r3},{r4},{caught}|{log.Count()},{log[0]},{log[1]},{log[2]},{log[3]},{log[4]},{log[5]}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "7,1,caught:x,boom|6,body,d2,d1,d3,d4,d5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N1",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal", "SYN-ERR-004:compound_expr_await"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func compute(n:int) -> int {
                    await Task.Delay(1)
                    return n * 2
                }
                async func combine() -> int {
                    a <- await compute(3)
                    b <- await compute(4)
                    sum <- (await compute(1)) + (await compute(2)) + a + b
                    return sum
                }
                async func guarded() -> string {
                    trace <- ""
                    try {
                        trace <- trace + "t"
                        await Task.Delay(1)
                        throw "boom"
                    } catch (e) {
                        trace <- trace + "c:" + e
                    } finally {
                        trace <- trace + "f"
                    }
                    return trace
                }
                t1 <- compute(5)
                v1 <- await t1
                v2 <- await combine()
                v3 <- await guarded()
                PrintLine($"{v1},{v2},{v3}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10,20,tc:boomf\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N1",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal", "SYN-ERR-005:await_and_yield_interleaved", "SYN-ERR-005:multi_var_and_discard_destructure"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func asyncGen() {
                    await Task.Delay(1)
                    yield 1
                    await Task.Delay(1)
                    yield 2
                    yield 3
                }
                async func consume() -> int {
                    total <- 0
                    async for item in asyncGen() {
                        total <- total + item
                    }
                    return total
                }
                async func consumeDict() -> int {
                    total <- 0
                    async for k, v in {"a": 1, "b": 2} {
                        total <- total + v
                    }
                    return total
                }
                t1 <- consume()
                t2 <- consumeDict()
                r1 <- await t1
                r2 <- await t2
                PrintLine($"{r1},{r2}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "6,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-006-N1",
            FeatureIds = ["SYN-ERR-006"],
            ScenarioIds = ["SYN-ERR-006:normal", "SYN-ERR-006:send_and_receive_cases", "SYN-ERR-006:default_non_blocking", "SYN-ERR-006:discard_receive_var"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                ch <- ChannelCreateBounded(1)
                r1 <- ""
                select {
                    case ch <- 100 -> { r1 <- "sent" }
                    default -> { r1 <- "d1" }
                }
                r2 <- 0
                select {
                    case v from ch -> { r2 <- v }
                    default -> { r2 <- -1 }
                }
                r3 <- ""
                select {
                    case v from ch -> { r3 <- "late-recv" }
                    default -> { r3 <- "idle" }
                }
                ChannelSend(ch, 55)
                r4 <- -1
                select {
                    case _ from ch -> { r4 <- 1 }
                    default -> { r4 <- 0 }
                }
                PrintLine($"{r1},{r3},{r4}")
                """,
            ObservedGlobals = ["r1", "r3", "r4"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "sent,idle,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.String("sent"),
                    ["r3"] = ObservedValue.String("idle"),
                    ["r4"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N2",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-001:finally_return_break_continue_precedence"],
            SourceCode = """
                trace <- ""
                for i <- 1, i <= 3, i++ {
                    try {
                        trace <- trace + "b"
                        if i == 2 { throw "x" }
                    } catch (e) {
                        trace <- trace + "c"
                    } finally {
                        if i == 1 { continue }
                        if i == 3 { break }
                    }
                    trace <- trace + "a" + i.ToStr()
                }
                PrintLine(trace)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "bbca2b\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-002-N2",
            FeatureIds = ["SYN-ERR-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-002:discard_binding"],
            SourceCode = """
                using _ <- ChannelCreate() {
                    PrintLine("body")
                }
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "body\ndone\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N2",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-004:eager_start_without_await"],
            SourceCode = """
                log <- ""
                async func work() -> int {
                    log <- log + "start;"
                    await Task.Delay(30)
                    log <- log + "end;"
                    return 1
                }
                t <- work()
                log <- log + "after-call;"
                v <- await t
                PrintLine(log)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "start;after-call;end;\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N3",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-004:sync_and_async_completion"],
            SourceCode = """
                async func q() -> int {
                    return 5
                }
                t <- q()
                await Task.Delay(10)
                PrintLine((await t).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N4",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-004:closure_capture_across_await"],
            SourceCode = """
                async func f() -> int {
                    x <- 1
                    g <- (unused:int) -> x + 1
                    await Task.Delay(1)
                    x <- 5
                    return g(0)
                }
                PrintLine((await f()).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N5",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-004:await_void_vs_null"],
            SourceCode = """
                async func noret() {
                    await Task.Delay(1)
                }
                r <- await noret()
                PrintLine((r == null).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N6",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-004:try_catch_finally_using_await"],
            SourceCode = """
                log <- ""
                async func g() -> string {
                    try {
                        using ch <- ChannelCreate() {
                            await Task.Delay(1)
                            throw "boom"
                        }
                    } catch (e) {
                        return "c:" + e
                    } finally {
                        log <- log + "f"
                    }
                    return "ok"
                }
                r <- await g()
                PrintLine(r + "|" + log)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "c:boom|f\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N2",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-005:multi_var_and_discard_destructure"],
            SourceCode = """
                async func gen() {
                    yield 1
                    yield 2
                }
                async func run() -> int {
                    n <- 0
                    async for _ in gen() {
                        n <- n + 1
                    }
                    return n
                }
                async func run2() -> int {
                    total <- 0
                    async for _, v in {"a": 1, "b": 2} {
                        total <- total + v
                    }
                    return total
                }
                PrintLine((await run()).ToStr() + "," + (await run2()).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N3",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-ERR-005:exception_propagation"],
            SourceCode = """
                async func gen() {
                    yield 1
                    throw "boom"
                    yield 2
                }
                async func run() -> string {
                    total <- 0
                    try {
                        async for x in gen() {
                            total <- total + x
                        }
                    } catch (e) {
                        return "caught:" + e + ":" + total.ToStr()
                    }
                    return "noerr"
                }
                PrintLine(await run())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "caught:boom:1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-006-N2",
            FeatureIds = ["SYN-ERR-006"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = ["SYN-ERR-006:closed_channel_behavior"],
            SourceCode = """
                ch <- ChannelCreate()
                ChannelClose(ch)
                r <- ""
                select {
                    case v from ch -> { r <- "got:" + v.ToStr() }
                    default -> { r <- "closed-default" }
                }
                PrintLine(r)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "closed-default\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N3",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-ERR-001:throw_value_types"],
            SourceCode = """
                trace <- {}
                try {
                    throw true
                } catch (e) {
                    trace.Add("bool:" + e.ToStr())
                }
                try {
                    throw 3.14159
                } catch (e) {
                    trace.Add("double:" + e.ToStr())
                }
                try {
                    throw 'X'
                } catch (e) {
                    trace.Add("char:" + e.ToStr())
                }
                try {
                    throw 42
                } catch (e) {
                    trace.Add("int:" + e.ToStr())
                }
                try {
                    throw "msg"
                } catch (e) {
                    trace.Add("str:" + e.ToStr())
                }
                try {
                    throw "computed:" + (10 / 2).ToStr()
                } catch (e) {
                    trace.Add("expr:" + e)
                }
                PrintLine(trace.Join("|"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "bool:true|double:3.14159|char:X|int:42|str:msg|expr:computed:5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N4",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-ERR-001:propagation_contexts"],
            SourceCode = """
                class Base {
                    public func work() -> int {
                        throw "base-error"
                    }
                }
                class Derived extends Base {
                    public func work() -> int {
                        return super.work()
                    }
                }
                class Maker {
                    func init(v:int) {
                        if v < 0 {
                            throw "bad-ctor"
                        }
                    }
                    func fail() -> int {
                        throw "bad-method"
                    }
                }
                func div0() -> int {
                    return 10 / 0
                }
                func mid() -> int {
                    return div0() + 5
                }
                func rec(n:int) -> int {
                    if n == 0 {
                        throw "bad-rec"
                    }
                    return rec(n - 1)
                }
                trace <- {}
                try {
                    m <- Maker(-1)
                } catch (e) {
                    trace.Add("ctor:" + e)
                }
                m2 <- Maker(1)
                try {
                    x <- m2.fail()
                } catch (e) {
                    trace.Add("method:" + e)
                }
                f <- (x:int) -> {
                    if x < 0 {
                        throw "bad-lambda"
                    }
                    return x
                }
                try {
                    y <- f(-1)
                } catch (e) {
                    trace.Add("lambda:" + e)
                }
                try {
                    switch 2 {
                        case 2 {
                            throw "bad-switch"
                        }
                        default {
                            trace.Add("no")
                        }
                    }
                } catch (e) {
                    trace.Add("switch:" + e)
                }
                try {
                    z <- rec(3)
                } catch (e) {
                    trace.Add("rec:" + e)
                }
                d <- Derived()
                try {
                    q <- d.work()
                } catch (e) {
                    trace.Add("super:" + e)
                }
                try {
                    w <- mid()
                } catch (e) {
                    trace.Add("chain:div")
                }
                arr <- [1, 2, 3]
                try {
                    v <- arr[10]
                } catch (e) {
                    trace.Add("index")
                }
                try {
                    n <- null
                    v2 <- n.nonexistent
                } catch (e) {
                    trace.Add("member")
                }
                count <- 0
                try {
                    for i in [1~5] {
                        count <- count + 1
                        if i == 3 {
                            throw "loop-at-3"
                        }
                    }
                } catch (e) {
                    trace.Add("for:" + e + ":" + count.ToStr())
                }
                try {
                    while true {
                        throw "while"
                    }
                } catch (e) {
                    trace.Add("while:" + e)
                }
                try {
                    try {
                        throw "inner"
                    } catch (e) {
                        throw "outer:" + e
                    }
                } catch (e) {
                    trace.Add("rethrow:" + e)
                }
                try {
                    try {
                        throw "a"
                    } catch (e) {
                        throw e
                    }
                } catch (e) {
                    trace.Add("rethrow-same:" + e)
                }
                PrintLine(trace.Join("|"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "ctor:bad-ctor|method:bad-method|lambda:bad-lambda|switch:bad-switch|rec:bad-rec|super:base-error|chain:div|index|member|for:loop-at-3:3|while:while|rethrow:outer:inner|rethrow-same:a\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N5",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-ERR-001:finally_exception_precedence"],
            SourceCode = """
                trace <- {}
                try {
                    try {
                        trace.Add("t")
                        throw "original"
                    } catch (e) {
                        trace.Add("c:" + e)
                    } finally {
                        trace.Add("f")
                        throw "finally-error"
                    }
                } catch (e) {
                    trace.Add("outer:" + e)
                }
                func retTry() -> string {
                    try {
                        return "from-try"
                    } finally {
                        trace.Add("ft")
                    }
                }
                func retCatch() -> string {
                    try {
                        throw "err"
                    } catch (e) {
                        return "from-catch:" + e
                    } finally {
                        trace.Add("fc")
                    }
                }
                r1 <- retTry()
                r2 <- retCatch()
                log <- {}
                try {
                    try {
                        log.Add("o")
                        try {
                            log.Add("i")
                        } finally {
                            log.Add("if")
                        }
                    } finally {
                        log.Add("of")
                    }
                } catch (e) {
                    log.Add("never")
                }
                i <- 0
                total <- 0
                while i < 3 {
                    try {
                        try {
                            i <- i + 1
                            if i == 2 {
                                throw "x"
                            }
                        } finally {
                            total <- total + i
                        }
                    } catch (e) {
                        trace.Add("loop-catch:" + e)
                    }
                }
                try {
                    try {
                        throw "uncaught"
                    } finally {
                        trace.Add("uf")
                    }
                    trace.Add("after")
                } catch (e) {
                    trace.Add("caught:" + e)
                }
                PrintLine(trace.Join("|") + "#" + r1 + "|" + r2 + "|" + log.Join(",") + "|" + total.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "t|c:original|f|outer:finally-error|ft|fc|loop-catch:x|uf|caught:uncaught#from-try|from-catch:err|o,i,if,of|6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-N6",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-ERR-001:runtime_error_propagation", "SYN-ERR-001:error_tostr_retains_detail"],
            SourceCode = """
                values <- [1, 2, 3]
                try {
                    v <- values[-5]
                } catch (e) {
                    PrintLine("index-retains:" + e.ToStr().Contains("-5").ToStr())
                }
                try {
                    x <- null + 1
                    PrintLine("null-arith:no")
                } catch (e) {
                    PrintLine("null-arith:caught")
                }
                try {
                    d <- {"a": 1}
                    q <- d["missing"]
                    PrintLine("dict-miss:no")
                } catch (e) {
                    PrintLine("dict-miss:caught")
                }
                func risky(input:int) -> string {
                    try {
                        if input == 0 {
                            throw "cannot be zero"
                        }
                        return "success: " + (10 / input).ToStr()
                    } catch (e) {
                        return "error: " + e
                    }
                }
                PrintLine(risky(2))
                PrintLine(risky(0))
                try {
                    throw "unique sentinel"
                } catch (e) {
                    PrintLine("msg-retains:" + e.ToStr().Contains("unique sentinel").ToStr())
                }
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "index-retains:true\nnull-arith:caught\ndict-miss:caught\nsuccess: 5\nerror: cannot be zero\nmsg-retains:true\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ExceptionAsyncContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ExceptionAsyncSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
