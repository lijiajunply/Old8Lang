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
