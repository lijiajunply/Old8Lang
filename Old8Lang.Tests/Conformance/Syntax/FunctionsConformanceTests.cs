using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 函数、Lambda、闭包、装饰器、泛型与扩展方法语法族（SYN-FN-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class FunctionsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N1",
            FeatureIds = ["SYN-FN-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func greet(name:string, prefix: "Hi") -> string {
                    return prefix + ", " + name
                }
                func sum(params nums:array<int>) -> int {
                    total <- 0
                    for n in nums { total <- total + n }
                    return total
                }
                func keepSecond(_:int, b:int) -> int { return b }
                func fact(n:int) -> int {
                    if n <= 1 { return 1 }
                    return n * fact(n - 1)
                }
                a <- greet("Alice")
                b <- greet(prefix: "Hello", name: "Bob")
                c <- sum()
                d <- sum(1, 2, 3, 4)
                e <- keepSecond(111, 22)
                f <- fact(5)
                PrintLine($"{a}|{b}|{c}|{d}|{e}|{f}")
                """,
            ObservedGlobals = ["a", "f"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Hi, Alice|Hello, Bob|0|10|22|120\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("Hi, Alice"),
                    ["f"] = ObservedValue.Int(120)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-E1",
            FeatureIds = ["SYN-FN-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func broken(a:int {
                    return a
                }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N1",
            FeatureIds = ["SYN-FN-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                twice <- (n:int) -> n * 2
                add <- (a:int, b:int) -> { return a + b }
                apply <- (f:object, x:int) -> f(x)
                r1 <- twice(21)
                r2 <- apply(twice, 5)
                r3 <- apply((n:int) -> n + 1, 9)
                s <- add(a: 2, b: 3)
                PrintLine($"{r1},{r2},{r3},{s}")
                """,
            ObservedGlobals = ["r1", "s"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,10,10,5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Int(42),
                    ["s"] = ObservedValue.Int(5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N1",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func makeCounter(start:int) -> object {
                    count <- start
                    return () -> {
                        count <- count + 1
                        return count
                    }
                }
                counter <- makeCounter(10)
                a <- counter()
                b <- counter()
                other <- makeCounter(100)
                c <- other()
                func paramCapture(seed:int) -> object {
                    return (delta:int) -> seed + delta
                }
                addSeed <- paramCapture(7)
                d <- addSeed(3)
                PrintLine($"{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["a", "b", "c", "d"],
            CommonExpectation = ModeExpectation.Success(stdout: "11,12,101,10\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N1",
            FeatureIds = ["SYN-FN-004"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func multiply(factor) {
                    return (f) -> {
                        return (x) -> {
                            return f(x) * factor
                        }
                    }
                }
                func plusOne(f) {
                    return (x) -> f(x) + 1
                }
                @multiply(factor: 3)
                @plusOne
                func value(x:int) -> int { return x }
                r <- value(5)
                PrintLine(r)
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "18\n",
                globals: new Dictionary<string, ObservedValue> { ["r"] = ObservedValue.Int(18) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N1",
            FeatureIds = ["SYN-FN-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func identity<T>(value: T) -> T { return value }
                func firstOf<T>(items:list<T>) -> T { return items[0] }
                a <- identity(42)
                b <- identity("ok")
                c <- identity<int>(7)
                d <- firstOf<int>({1, 2, 3})
                PrintLine($"{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["a", "b", "d"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,ok,7,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(42),
                    ["b"] = ObservedValue.String("ok"),
                    ["d"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-006-N1",
            FeatureIds = ["SYN-FN-006"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extension int {
                    func doubled() -> int {
                        return this * 2
                    }
                }
                extension string {
                    func shout() -> string {
                        return this + "!"
                    }
                }
                a <- 21
                b <- "hi"
                PrintLine($"{a.doubled()},{b.shout()}")
                """,
            ObservedGlobals = ["a", "b"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,hi!\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(21),
                    ["b"] = ObservedValue.String("hi")
                })
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void FunctionContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void FunctionSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
