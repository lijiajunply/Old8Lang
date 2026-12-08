using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 运算符与访问语法族（SYN-OP-001..009）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class OperatorsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 2 + 3 * 4
                b <- (2 + 3) * 4
                c <- 7 / 3
                d <- 7 % 3
                e <- 2.0 ^ 3
                f <- 2.0 ^ 2.0 ^ 3.0
                g <- -5
                h <- 7.0 / 2
                PrintLine($"{a},{b},{c},{d},{e},{f},{g},{h}")
                """,
            ObservedGlobals = ["a", "b", "c", "d", "e", "f", "g", "h"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "14,20,2,1,8,256,-5,3.5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(14),
                    ["b"] = ObservedValue.Int(20),
                    ["c"] = ObservedValue.Int(2),
                    ["d"] = ObservedValue.Int(1),
                    ["e"] = ObservedValue.Double(8.0),
                    ["f"] = ObservedValue.Double(256.0),
                    ["g"] = ObservedValue.Int(-5),
                    ["h"] = ObservedValue.Double(3.5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-E1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- 10
                y <- 0
                z <- x / y
                PrintLine(z)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ZERO_DIVISION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-N1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                r1 <- 3 < 5
                r2 <- 5 >= 5
                r3 <- "ell" in "hello"
                r4 <- 2 in {1, 2, 3}
                r5 <- "a" in {"a": 1}
                r6 <- 42 is int
                r7 <- "s" is string
                r8 <- 3.5 is double
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6},{r7},{r8}")
                """,
            ObservedGlobals = ["r1", "r6", "r8"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "true,true,true,true,true,true,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Bool(true),
                    ["r6"] = ObservedValue.Bool(true),
                    ["r8"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-003-N1",
            FeatureIds = ["SYN-OP-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0

                func bump() -> bool {
                    calls <- calls + 1
                    return true
                }

                a <- false && bump()
                b <- true || bump()
                c <- not false
                d <- 1 < 2 and 2 < 3
                PrintLine($"{calls},{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["calls", "a", "b", "c", "d"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,false,true,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["calls"] = ObservedValue.Int(0),
                    ["a"] = ObservedValue.Bool(false),
                    ["b"] = ObservedValue.Bool(true),
                    ["c"] = ObservedValue.Bool(true),
                    ["d"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-004-N1",
            FeatureIds = ["SYN-OP-004"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                i <- 5
                i++
                afterInc <- i
                i--
                afterDec <- i
                PrintLine($"{afterInc},{afterDec}")
                """,
            ObservedGlobals = ["afterInc", "afterDec"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "6,5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["afterInc"] = ObservedValue.Int(6),
                    ["afterDec"] = ObservedValue.Int(5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-005-N1",
            FeatureIds = ["SYN-OP-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 10 > 5 ? "big" : "small"
                b <- 3 > 5 ? "big" : "small"
                n <- 7
                c <- n % 2 == 0 ? (n > 6 ? "even-large" : "even") : "odd"
                PrintLine($"{a},{b},{c}")
                """,
            ObservedGlobals = ["a", "b", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "big,small,odd\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("big"),
                    ["b"] = ObservedValue.String("small"),
                    ["c"] = ObservedValue.String("odd")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-N1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0

                func fallback() -> string {
                    calls <- calls + 1
                    return "fb"
                }

                present <- "ok"
                missing <- null
                a <- present ?? fallback()
                b <- missing ?? fallback()
                PrintLine($"{a},{b},{calls}")
                """,
            ObservedGlobals = ["a", "b", "calls"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "ok,fb,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("ok"),
                    ["b"] = ObservedValue.String("fb"),
                    ["calls"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-N1",
            FeatureIds = ["SYN-OP-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }

                    public func greet(x:string) -> string {
                        return "hi-" + x
                    }
                }

                u <- User("ann")
                missing <- null
                calls <- 0

                func arg() -> string {
                    calls <- calls + 1
                    return "x"
                }

                n1 <- u.name
                g1 <- u.greet("bob")
                n2 <- missing?.name
                n3 <- missing?.greet(arg())
                n4 <- u?.name
                PrintLine($"{n1},{g1},{n2},{n3},{n4},{calls}")
                """,
            ObservedGlobals = ["n1", "g1", "n2", "n3", "n4", "calls"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "ann,hi-bob,null,null,ann,0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["n1"] = ObservedValue.String("ann"),
                    ["g1"] = ObservedValue.String("hi-bob"),
                    ["n2"] = ObservedValue.Null(),
                    ["n3"] = ObservedValue.Null(),
                    ["n4"] = ObservedValue.String("ann"),
                    ["calls"] = ObservedValue.Int(0)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N1",
            FeatureIds = ["SYN-OP-008"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                arr <- [10, 20, 30]
                first <- arr[0]
                last <- arr[-1]
                arr[1] <- 200
                mid <- arr[1]

                lst <- {1, 2, 3}
                lst[0] <- 9
                lstFirst <- lst[0]

                d <- {"a": 1}
                d["b"] <- 2
                dv <- d["b"]
                PrintLine($"{first},{last},{mid},{lstFirst},{dv}")
                """,
            ObservedGlobals = ["first", "last", "arr", "lst", "dv"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,30,200,9,2\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["first"] = ObservedValue.Int(10),
                    ["last"] = ObservedValue.Int(30),
                    ["arr"] = ObservedValue.Array(ObservedValue.Int(10), ObservedValue.Int(200), ObservedValue.Int(30)),
                    ["lst"] = ObservedValue.List(ObservedValue.Int(9), ObservedValue.Int(2), ObservedValue.Int(3)),
                    ["dv"] = ObservedValue.Int(2)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-E1",
            FeatureIds = ["SYN-OP-008"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                a <- [1, 2, 3]
                x <- a[10]
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INDEX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-N1",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                leftHits <- 0

                func twice(x:int) -> int {
                    return x * 2
                }

                func add(a:int, b:int) -> int {
                    return a + b
                }

                func left() -> int {
                    leftHits <- leftHits + 1
                    return 5
                }

                r1 <- 5 |> twice
                r2 <- 5 |> add(3)
                r3 <- 5 |> add(b: 3)
                r4 <- 5 |> twice |> twice
                r5 <- 1 + 2 |> twice
                r6 <- left() |> twice
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6},{leftHits}")
                """,
            ObservedGlobals = ["r1", "r2", "r3", "r4", "r5", "r6", "leftHits"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,8,8,20,6,10,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Int(10),
                    ["r2"] = ObservedValue.Int(8),
                    ["r3"] = ObservedValue.Int(8),
                    ["r4"] = ObservedValue.Int(20),
                    ["r5"] = ObservedValue.Int(6),
                    ["r6"] = ObservedValue.Int(10),
                    ["leftHits"] = ObservedValue.Int(1)
                })
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void OperatorContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void OperatorSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
