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
                PrintLine($"{r1},{r2},{r3},{r4}")
                """,
            ObservedGlobals = ["r1", "r2", "r3", "r4"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "sent,100,idle,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.String("sent"),
                    ["r2"] = ObservedValue.Int(100),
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
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N7",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:sync_and_async_completion", "SYN-ERR-004:closure_capture_across_await"],
            ScenarioKind = ScenarioKind.Normal,
            // async 形参在 await 前后保持隔离；交错的两次调用各自保留自己的实参值。
            SourceCode = """
                import Time

                class User {
                    name <- ""
                    func init(n) {
                        this.name <- n
                    }
                    func greet(s) {
                        return this.name + s
                    }
                }

                async func plainDot(u) {
                    Sleep(1)
                    return u.greet("hi ")
                }

                u <- User("outer")
                try {
                    await plainDot(null)
                } catch (e) {
                }
                a <- u.name
                b <- await plainDot(u)
                c <- u.name

                async func echo(value) {
                    Sleep(2)
                    kept <- value
                    Sleep(2)
                    return kept
                }

                outer <- "keep"
                first <- echo("one")
                second <- echo("two")
                r1 <- await first
                r2 <- await second
                PrintLine(a + "," + b + "," + c + "|" + r1 + "," + r2 + "," + outer)
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "outer,outerhi ,outer|one,two,keep\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-002-N3",
            FeatureIds = ["SYN-ERR-002"],
            ScenarioIds = ["SYN-ERR-002:using_without_binding", "SYN-ERR-002:return_inside_using", "SYN-ERR-002:atomic_int_return", "SYN-ERR-002:exception_releases_resource"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                ch <- ChannelCreate()
                result <- 0
                using ch {
                    ChannelSend(ch, 99)
                    result <- ChannelReceive(ch)
                }
                func processWithMutex() {
                    using mutex <- MutexCreate() {
                        MutexLock(mutex)
                        MutexUnlock(mutex)
                        return 88
                    }
                }
                func createAndIncrement() {
                    using counter <- AtomicIntCreate(100) {
                        AtomicIntIncrement(counter)
                        return AtomicIntGet(counter)
                    }
                }
                r1 <- processWithMutex()
                r2 <- createAndIncrement()
                result2 <- 0
                errorCaught <- false
                using counter2 <- AtomicIntCreate(10) {
                    try {
                        AtomicIntIncrement(counter2)
                        result2 <- AtomicIntGet(counter2)
                        throw "Test error"
                    } catch (e) {
                        errorCaught <- true
                    }
                }
                PrintLine($"{result},{r1},{r2},{result2},{errorCaught}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "99,88,101,11,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-002-N4",
            FeatureIds = ["SYN-ERR-002"],
            ScenarioIds = ["SYN-ERR-002:mutex_labels", "SYN-ERR-002:channel_existing_variable", "SYN-ERR-002:readwrite_lock", "SYN-ERR-002:latch_barrier_cancellation", "SYN-ERR-002:nested_semaphore_channel_mutex_dispose_order"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                using mutex <- MutexCreate() {
                    MutexLock(mutex)
                    PrintLine("Locked")
                    MutexUnlock(mutex)
                }
                PrintLine("Disposed")
                using ch <- ChannelCreate() {
                    ChannelSend(ch, 100)
                    val <- ChannelReceive(ch)
                    PrintLine("Value: " + val.ToStr())
                }
                PrintLine("Disposed")
                using rwLock <- ReadWriteLockCreate() {
                    ReadLockAcquire(rwLock)
                    PrintLine("Read lock acquired")
                    ReadLockRelease(rwLock)
                }
                PrintLine("Disposed")
                using latch <- CountDownLatchCreate(1) {
                    CountDownLatchCountDown(latch)
                    CountDownLatchWait(latch)
                    PrintLine("Latch released")
                }
                PrintLine("Disposed")
                using barrier <- CyclicBarrierCreate(1) {
                    CyclicBarrierAwait(barrier)
                    PrintLine("Barrier passed")
                }
                PrintLine("Disposed")
                using cts <- CreateCancellationTokenSource() {
                    Cancel(cts)
                    PrintLine("Cancelled")
                }
                PrintLine("Disposed")
                using mutex2 <- MutexCreate() {
                    using ch2 <- ChannelCreate() {
                        using sem <- SemaphoreCreate(1, 1) {
                            PrintLine("All resources created")
                        }
                        PrintLine("Semaphore disposed")
                    }
                    PrintLine("Channel disposed")
                }
                PrintLine("Mutex disposed")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Locked\nDisposed\nValue: 100\nDisposed\nRead lock acquired\nDisposed\nLatch released\nDisposed\nBarrier passed\nDisposed\nCancelled\nDisposed\nAll resources created\nSemaphore disposed\nChannel disposed\nMutex disposed\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-006-N3",
            FeatureIds = ["SYN-ERR-006"],
            ScenarioIds = ["SYN-ERR-006:receive_ready_channel", "SYN-ERR-006:multiple_receive_first_ready", "SYN-ERR-006:send_in_loop", "SYN-ERR-006:case_block_for_loop", "SYN-ERR-006:dictionary_send", "SYN-ERR-006:exception_in_case", "SYN-ERR-006:empty_case_block", "SYN-ERR-006:switch_in_case", "SYN-ERR-006:return_in_case"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                ch <- ChannelCreate()
                ChannelSend(ch, 42)
                receivedValue <- 0
                r1 <- 0
                select {
                    case val from ch -> {
                        receivedValue <- val
                        r1 <- 1
                    }
                    default -> {
                        r1 <- 2
                    }
                }
                ch1 <- ChannelCreate()
                ch2 <- ChannelCreate()
                ChannelSend(ch1, 100)
                r2 <- 0
                rv2 <- 0
                select {
                    case val from ch1 -> {
                        rv2 <- val
                        r2 <- 1
                    }
                    case val from ch2 -> {
                        rv2 <- val
                        r2 <- 2
                    }
                    default -> {
                        r2 <- 3
                    }
                }
                r3 <- 0
                ch3 <- ChannelCreate()
                for i in [1~3] {
                    select {
                        case ch3 <- i * 10 -> {
                            r3 <- r3 + 1
                        }
                        default -> {
                            r3 <- r3 + 0
                        }
                    }
                }
                r4 <- 0
                ch4 <- ChannelCreate()
                select {
                    case ch4 <- 100 -> {
                        for i in [1~5] {
                            r4 <- r4 + i
                        }
                    }
                }
                r5 <- 0
                ch5 <- ChannelCreate()
                data <- {"key": "value", "number": 123}
                select {
                    case ch5 <- data -> {
                        r5 <- 1
                    }
                    default -> {
                        r5 <- 0
                    }
                }
                r6 <- 0
                errorCaught <- false
                ch6 <- ChannelCreate()
                select {
                    case ch6 <- 100 -> {
                        try {
                            throw "Test error"
                        } catch (e) {
                            errorCaught <- true
                            r6 <- 99
                        }
                    }
                }
                ch7 <- ChannelCreate()
                select {
                    case ch7 <- 100 -> {
                    }
                    default -> {
                    }
                }
                mode <- 2
                r7 <- 0
                ch8 <- ChannelCreate()
                select {
                    case ch8 <- mode -> {
                        switch mode {
                            case 1 {
                                r7 <- 10
                            }
                            case 2 {
                                r7 <- 20
                            }
                            default {
                                r7 <- 30
                            }
                        }
                    }
                }
                func selectReturn() -> int {
                    chx <- ChannelCreate()
                    ChannelSend(chx, 42)
                    select {
                        case val from chx -> {
                            return val
                        }
                        default -> {
                            return 0
                        }
                    }
                }
                r8 <- selectReturn()
                PrintLine($"{r1},{receivedValue},{r2},{rv2},{r3},{r4},{r5},{r6},{errorCaught},{r7},{r8}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,42,1,100,3,15,1,99,true,20,42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-003-N2",
            FeatureIds = ["SYN-ERR-003"],
            ScenarioIds = ["SYN-ERR-003:sees_latest_local_value", "SYN-ERR-003:function_call_defer", "SYN-ERR-003:using_and_defer_order", "SYN-ERR-003:nested_function_defer_order"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                result <- ""
                result2 <- 0
                result3 <- 0
                func test1() -> void {
                    x <- "initial"
                    defer result <- x
                    x <- "modified"
                }
                func test2() -> void {
                    x <- 5
                    defer result2 <- x * 2
                    x <- 10
                }
                func add(a:int, b:int, c:int) -> void {
                    result3 <- a + b + c
                }
                func test3() -> void {
                    defer add(10, 20, 30)
                }
                test1()
                test2()
                test3()
                log <- {}
                func du() -> string {
                    using ch <- ChannelCreate() {
                        defer log.Add("D")
                        log.Add("U")
                    }
                    return "du"
                }
                r <- du()
                func order() -> int {
                    func inner() -> int {
                        defer log.Add("inner-defer")
                        log.Add("inner-body")
                        return 1
                    }
                    defer log.Add("outer-defer")
                    log.Add("outer-start")
                    x <- inner()
                    log.Add("outer-end")
                    return x
                }
                r2 <- order()
                PrintLine($"{result},{result2},{result3}|{r},{r2}|" + log.Count().ToStr() + "|" + log[0] + "," + log[1] + "," + log[2] + "," + log[3] + "," + log[4])
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "modified,20,60|du,1|7|U,D,outer-start,inner-body,inner-defer\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N13",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:closure_capture_across_await"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func inner() -> int {
                    await Task.Delay(5)
                    return 7
                }

                async func beforeAwait() -> int {
                    v:int <- 1
                    bump <- () -> { v <- 42 }
                    t <- inner()
                    r <- await t
                    bump()
                    return (v ?? 0) + r
                }

                async func afterAwait() -> int {
                    v:int <- 1
                    t <- inner()
                    r <- await t
                    bump <- () -> { v <- 40 }
                    bump()
                    return (v ?? 0) + r
                }

                async func layered() -> int {
                    v:int <- 1
                    outer <- () -> {
                        mid <- () -> { v <- v + 10 }
                        mid()
                        return v
                    }
                    t <- inner()
                    r <- await t
                    outer()
                    outer()
                    return (v ?? 0) + r
                }

                async func twoClosures() -> int {
                    v:int <- 0
                    inc <- () -> { v <- v + 1 }
                    read <- () -> v
                    t <- inner()
                    r <- await t
                    inc()
                    inc()
                    return (read() ?? 0) * 10 + r
                }

                async func paramCase(n:int) -> int {
                    bump <- () -> { n <- n + 1 }
                    t <- inner()
                    r <- await t
                    bump()
                    bump()
                    return (n ?? 0) + r
                }

                async func makeCounter() -> function {
                    v:int <- 10
                    return () -> {
                        v <- v + 1
                        return v
                    }
                }

                r1 <- await beforeAwait()
                r2 <- await afterAwait()
                r3 <- await layered()
                r4 <- await twoClosures()
                r5 <- await paramCase(5)
                c <- await makeCounter()
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{c()},{c()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "49,47,28,27,14,11,12\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N8",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func fetchData() -> string {
                    await Task.Delay(5)
                    return "Data from server"
                }

                async func calculateSum(a:int, b:int) -> int {
                    await Task.Delay(5)
                    return a + b
                }

                executed <- false

                async func processData() -> void {
                    await Task.Delay(5)
                    executed <- true
                }

                async func getValue(id:int) -> string {
                    await Task.Delay(5)
                    return "value_" + id.ToStr()
                }

                r1 <- await fetchData()
                r2 <- await calculateSum(10, 20)
                r3 <- await calculateSum(5, 15)
                await processData()
                r4 <- await getValue(1)
                r5 <- await getValue(2)
                r6 <- await getValue(3)
                PrintLine(r1 + "|" + r2.ToStr() + "," + r3.ToStr() + "|" + executed.ToStr())
                PrintLine(r4 + "," + r5 + "," + r6)

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Data from server|30,20|true\nvalue_1,value_2,value_3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N9",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                factor <- 3
                fn <- async (x:int) -> {
                    await Task.Delay(5)
                    return x * factor
                }
                r1 <- await fn(7)

                func makeAsyncAdder(n:int) -> function {
                    return async (x:int) -> {
                        await Task.Delay(5)
                        return x + n
                    }
                }

                add5 <- makeAsyncAdder(5)
                r2 <- await add5(12)
                PrintLine($"{r1},{r2}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "21,17\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N10",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal", "SYN-ERR-004:compound_expr_await"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func processItems(items:list) -> list {
                    results <- {}
                    i <- 0
                    while i < items.Count() {
                        item <- items[i]
                        processed <- item * 2
                        await Task.Delay(2)
                        results.Add(processed)
                        i <- i + 1
                    }
                    return results
                }

                async func step1(data:int) -> int {
                    await Task.Delay(2)
                    return data * 2
                }

                async func step2(data:int) -> int {
                    await Task.Delay(2)
                    return data + 10
                }

                async func step3(data:int) -> string {
                    await Task.Delay(2)
                    return "result_" + data.ToStr()
                }

                async func conditionalOperation(useFast:bool) -> string {
                    if useFast {
                        await Task.Delay(2)
                        return "fast operation"
                    } else {
                        await Task.Delay(5)
                        return "slow operation"
                    }
                }

                async func processArray(data:array) -> list {
                    results <- {}
                    i <- 0
                    while i < data.Length {
                        value <- data[i]
                        processed <- value + 100
                        await Task.Delay(2)
                        results.Add(processed)
                        i <- i + 1
                    }
                    return results
                }

                async func innerAsync(value:int) -> int {
                    await Task.Delay(2)
                    return value * 3
                }

                async func middleAsync(value:int) -> int {
                    innerResult <- await innerAsync(value)
                    await Task.Delay(2)
                    return innerResult + 5
                }

                async func outerAsync(value:int) -> string {
                    middleResult <- await middleAsync(value)
                    await Task.Delay(2)
                    return "final_" + middleResult.ToStr()
                }

                r1 <- await processItems({1, 2, 3, 4, 5})
                s1 <- await step1(5)
                s2 <- await step2(s1)
                s3 <- await step3(s2)
                c1 <- await conditionalOperation(true)
                c2 <- await conditionalOperation(false)
                a1 <- await processArray([1, 2, 3, 4, 5])
                n1 <- await outerAsync(10)
                PrintLine(r1.Join(",") + "|" + s1.ToStr() + "," + s2.ToStr() + "," + s3 + "|" + c1 + "," + c2)
                PrintLine(a1.Join(",") + "|" + n1)

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,4,6,8,10|10,20,result_20|fast operation,slow operation\n101,102,103,104,105|final_35\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N11",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func processDictionary(data:dict) -> dict {
                    results <- {"seed": 0}
                    keys <- {"key1", "key2", "key3"}
                    i <- 0
                    while i < keys.Count() {
                        key <- keys[i]
                        value <- data[key]
                        processed <- value * 10
                        await Task.Delay(2)
                        results[key] <- processed
                        i <- i + 1
                    }
                    return results
                }

                d1 <- await processDictionary({"key1": 5, "key2": 10, "key3": 15})
                PrintLine(d1["key1"].ToStr() + "," + d1["key2"].ToStr() + "," + d1["key3"].ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "50,100,150\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-004-N12",
            FeatureIds = ["SYN-ERR-004"],
            ScenarioIds = ["SYN-ERR-004:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func boolTask() -> bool {
                    await Task.Delay(1)
                    return true
                }

                async func doubleTask() -> double {
                    await Task.Delay(1)
                    return 3.14
                }

                async func charTask() -> char {
                    return 'B'
                }

                async func listTask() -> list {
                    return {10, 20, 30}
                }

                async func dictTask() -> dict {
                    return {"k": 7}
                }

                async func stringTask() -> string {
                    return "abc"
                }

                async func mathTask(n:int) -> double {
                    await Task.Delay(1)
                    return n * 1.5
                }

                async func fib(n:int) -> int {
                    if n <= 1 {
                        return n
                    }
                    a <- await fib(n - 1)
                    b <- await fib(n - 2)
                    return a + b
                }

                ta <- boolTask()
                td <- doubleTask()
                b <- await ta
                d <- await td
                c <- await charTask()
                l <- await listTask()
                m <- await dictTask()
                s <- await stringTask()
                x <- await mathTask(4)
                f <- await fib(5)
                shout <- s + "-" + s
                PrintLine(b.ToStr() + "," + d.ToStr() + "," + c.ToStr())
                PrintLine(l.Join(",") + "|" + m["k"].ToStr() + "|" + s + "|" + x.ToStr() + "|" + f.ToStr())
                PrintLine(shout + "|" + l[1].ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,3.14,B\n10,20,30|7|abc|6|5\nabc-abc|20\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N4",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:early_break_cleanup"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                async func limited(limit:int) {
                    try {
                        i <- 1
                        while true {
                            await Task.Delay(2)
                            if i > limit {
                                break
                            }
                            yield i
                            i <- i + 1
                        }
                    } finally {
                        PrintLine("gen-finally")
                    }
                }

                async func consumeBreak() -> int {
                    sum <- 0
                    async for n in limited(5) {
                        sum <- sum + n
                        if n == 3 {
                            break
                        }
                    }
                    return sum
                }

                async func resourceGen() {
                    PrintLine("open")
                    try {
                        i <- 1
                        while i <= 3 {
                            await Task.Delay(2)
                            yield "rv_" + i.ToStr()
                            i <- i + 1
                        }
                    } finally {
                        PrintLine("closed")
                    }
                }

                async func consumeAll() -> int {
                    n <- 0
                    async for v in resourceGen() {
                        n <- n + 1
                    }
                    return n
                }

                r1 <- await consumeBreak()
                r2 <- await consumeAll()
                PrintLine($"{r1},{r2}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "gen-finally\nopen\nclosed\n6,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N5",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func generateStrings() {
                    items <- {"apple", "banana", "cherry"}
                    i <- 0
                    while i < items.Count() {
                        await Task.Delay(1)
                        yield items[i]
                        i <- i + 1
                    }
                }

                async func consume() -> string {
                    fruits <- {}
                    async for f in generateStrings() {
                        fruits.Add(f)
                    }
                    return fruits.Join(",")
                }

                PrintLine(await consume())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "apple,banana,cherry\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N6",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func fib(count:int) {
                    a <- 0
                    b <- 1
                    i <- 0
                    while i < count {
                        await Task.Delay(1)
                        yield a
                        next <- a + b
                        a <- b
                        b <- next
                        i <- i + 1
                    }
                }

                async func consume() -> string {
                    fibList <- {}
                    async for x in fib(8) {
                        fibList.Add(x)
                    }
                    return fibList.Join(",")
                }

                PrintLine(await consume())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0,1,1,2,3,5,8,13\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N7",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func stateful(start:int) {
                    state <- start
                    iteration <- 0
                    while iteration < 5 {
                        await Task.Delay(1)
                        if state % 2 == 0 {
                            yield state * 2
                        } else {
                            yield state + 10
                        }
                        state <- state + state
                        iteration <- iteration + 1
                    }
                }

                async func consume() -> string {
                    stateList <- {}
                    async for s in stateful(1) {
                        stateList.Add(s)
                    }
                    return stateList.Join(",")
                }

                PrintLine(await consume())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "11,4,8,16,32\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N8",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func innerGen(start:int, count:int) {
                    i <- 0
                    while i < count {
                        await Task.Delay(1)
                        yield start + i
                        i <- i + 1
                    }
                }

                async func outerGen() {
                    async for num in innerGen(10, 3) {
                        await Task.Delay(1)
                        yield num * 2
                    }
                }

                async func run() -> string {
                    nestedList <- {}
                    async for y in outerGen() {
                        nestedList.Add(y)
                    }
                    return nestedList.Join(",")
                }

                PrintLine(await run())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "20,22,24\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N9",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func rangeGenerator(start:int, end:int) {
                    for i in [start~end] {
                        yield i
                    }
                }

                sum <- 0
                async for value in rangeGenerator(5, 10) {
                    sum <- sum + value
                }
                PrintLine(sum.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "45\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N10",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:async_generator_early_exit_cleanup"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                cleanups <- {}
                async func produce() {
                    try {
                        yield 1
                        yield 2
                    } finally {
                        cleanups.Add("c")
                    }
                }
                async func consumeBreak() -> int {
                    async for v in produce() { break }
                    return 0
                }
                await consumeBreak()
                n1 <- cleanups.Count()
                async func consumeFull() -> int {
                    total <- 0
                    async for v in produce() { total <- total + v }
                    return total
                }
                t <- await consumeFull()
                PrintLine(n1.ToStr() + "," + t.ToStr() + "," + cleanups.Count().ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,3,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N11",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:async_generator_declaration_compiles"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                async func agen() -> stream {
                    yield 1
                }
                s <- agen()
                PrintLine("created")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "created\n")
        },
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
