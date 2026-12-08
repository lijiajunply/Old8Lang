using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 模式匹配、推导式、LINQ 查询与同步生成器语法族（SYN-PAT-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class PatternQueryConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-N1",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func bucket(v) -> string {
                    return match v {
                        case "hi" -> "greeting"
                        case s:string -> "str:" + s
                        case 0 -> "zero"
                        case [1~3] -> "small"
                        default -> "other"
                    }
                }
                func size(v:int) -> string {
                    return match v {
                        case n:int if n > 100 -> "big"
                        case n:int -> "int"
                        default -> "other"
                    }
                }
                b0 <- bucket(0)
                b2 <- bucket(2)
                b7 <- bucket(7)
                bhi <- bucket("hi")
                byo <- bucket("yo")
                s500 <- size(500)
                s50 <- size(50)
                PrintLine($"{b0},{b2},{b7},{bhi},{byo},{s500},{s50}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "zero,small,other,greeting,str:yo,big,int\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-N1",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name:string
                    public age:int
                }
                func classify(v) -> string {
                    return match v {
                        case [] -> "empty"
                        case [only] -> "one:" + only.ToStr()
                        case [head, ..tail] -> "head:" + head.ToStr() + "/" + tail.Count().ToStr()
                        case (a, b) -> "tuple:" + (a + b).ToStr()
                        case {name: n, age: a} if a >= 18 -> "adult:" + n
                        case {name: n} -> "minor:" + n
                        default -> "other"
                    }
                }
                p1 <- Person()
                p1.name <- "Ann"
                p1.age <- 20
                p2 <- Person()
                p2.name <- "Bob"
                p2.age <- 10
                r0 <- classify([])
                r1 <- classify([9])
                r2 <- classify([1, 2, 3])
                r3 <- classify((3, 4))
                r4 <- classify(p1)
                r5 <- classify(p2)
                r6 <- classify({"age": 5})
                PrintLine($"{r0},{r1},{r2},{r3},{r4},{r5},{r6}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "empty,one:9,head:1/2,tuple:7,adult:Ann,minor:Bob,other\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-003-N1",
            FeatureIds = ["SYN-PAT-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                nums <- [1, 2, 3, 4]
                a <- [x * 2 for x in nums if x % 2 == 0]
                empty <- [x for x in []]
                multi <- [x * 10 + y for x in [1, 2] for y in [3, 4] if x + y >= 5]
                nested <- [[y for y in [1, 2]] for x in [0, 1]]
                side <- 0
                func tick() {
                    side <- side + 1
                    return side
                }
                eager <- [tick() for x in [1, 2, 3]]
                PrintLine($"{a.Length},{a[0]},{a[1]}|{empty.Length}|{multi.Length},{multi[0]},{multi[2]}|{nested.Length},{nested[1][1]}|{side},{eager[2]}")
                """,
            ObservedGlobals = ["a", "multi"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,4,8|0|3,14,24|2,2|3,3\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.List(ObservedValue.Int(4), ObservedValue.Int(8)),
                    ["multi"] = ObservedValue.List(ObservedValue.Int(14), ObservedValue.Int(23), ObservedValue.Int(24))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-N1",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0
                func big() {
                    calls <- calls + 1
                    return [1, 2, 3]
                }
                seq <- (x * 2 for x in big() if x != 2)
                createdCalls <- calls
                vals <- ToList(seq)
                afterCalls <- calls
                factor <- 10
                seq2 <- (x * factor for x in [1, 2])
                factor <- 100
                res2 <- ToList(seq2)
                again <- ToList(seq)
                PrintLine($"{createdCalls},{afterCalls},{vals[0]},{vals[1]},{vals.Length},{res2[0]},{res2[1]},{again.Length},{again[1]}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,1,2,6,2,100,200,2,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-E1",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func gen() {
                    for i in [1, 2] {
                        yield i
                    }
                }
                g <- gen()
                seq <- (x for x in g)
                first <- ToList(seq)
                second <- ToList(seq)
                PrintLine($"{first.Length},{second.Length}")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["单次来源"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-N1",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                nums <- {5, 1, 4, 2, 3}
                res <- from x in nums
                       let sq <- x * x
                       where x > 2
                       orderby x ascending
                       select sq
                keys <- from n in {1, 2, 3, 4, 5, 6}
                        where n > 1
                        group n by n % 3 into g
                        orderby g["Key"] ascending
                        select g["Key"]
                gc <- from n in {1, 2, 3, 4, 5, 6}
                      group n by n % 3 into g
                      orderby g["Key"] ascending
                      select g["Values"].Count()
                joined <- from c in {1, 2, 3}
                          join i in {1, 1, 2, 2, 2, 3} on c == i
                          select c
                empty <- from x in {}
                         where x > 0
                         select x
                PrintLine($"{res.Count()},{res[0]},{res[2]}|{keys.Count()},{keys[0]},{keys[2]}|{gc.Count()},{gc[0]},{gc[1]},{gc[2]}|{joined.Count()},{joined[0]},{joined[5]}|{empty.Count()}")
                """,
            ObservedGlobals = ["res", "empty"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "3,9,25|3,0,2|3,2,2,2|6,1,3|0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["res"] = ObservedValue.List(ObservedValue.Int(9), ObservedValue.Int(16), ObservedValue.Int(25)),
                    ["empty"] = ObservedValue.List()
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N1",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func genNumbers(n:int) {
                    i <- 1
                    while i <= n {
                        yield i * 10
                        i <- i + 1
                    }
                }
                collected <- {}
                for v in genNumbers(5) {
                    collected.Add(v)
                    if v == 30 { break }
                }
                func genNested() {
                    for i <- 1, i <= 2, i++ {
                        for j <- 1, j <= 2, j++ {
                            yield i * 10 + j
                        }
                    }
                }
                inner <- ToList(genNested())
                trace <- {}
                func withCleanup() {
                    try {
                        yield 1
                        yield 2
                    } finally {
                        trace.Add("fin")
                    }
                }
                partial <- {}
                for v in withCleanup() {
                    partial.Add(v)
                    break
                }
                PrintLine($"{collected.Count()},{collected[2]},{inner.Length},{inner[3]},{partial.Count()},{trace.Count()},{trace[0]}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,30,4,22,1,1,fin\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void PatternQueryContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void PatternQuerySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
