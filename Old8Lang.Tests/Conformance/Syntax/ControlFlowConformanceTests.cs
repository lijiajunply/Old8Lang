using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 变量与控制流语法族（SYN-CTL-001..007）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ControlFlowConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-N1",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                counter <- 0
                func bump() -> int {
                    counter <- counter + 1
                    return counter
                }
                a <- bump()
                b <- bump()
                func outer() -> int {
                    local <- 1
                    func inner() -> int {
                        local <- local + 10
                        return local
                    }
                    r <- inner()
                    return r + local
                }
                o <- outer()
                PrintLine($"{a},{b},{counter},{o}")
                """,
            ObservedGlobals = ["counter", "o"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,2,2,22\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["counter"] = ObservedValue.Int(2),
                    ["o"] = ObservedValue.Int(22)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-E1",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                PrintLine(missingVar)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                messageContains: ["missingVar"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["missingVar"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N1",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                _ <- 41
                v <- 10
                alias <- v
                del v
                v <- 20
                PrintLine($"{alias},{v}")
                """,
            ObservedGlobals = ["alias", "v"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,20\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["alias"] = ObservedValue.Int(10),
                    ["v"] = ObservedValue.Int(20)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E1",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                tmp <- 1
                del tmp
                PrintLine(tmp)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "VARIABLE_DELETED_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-003-N1",
            FeatureIds = ["SYN-CTL-003"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func classify(n:int) -> string {
                    if n < 0 {
                        return "neg"
                    } elif n == 0 {
                        return "zero"
                    } else {
                        return "pos"
                    }
                }
                r <- classify(-2) + "," + classify(0) + "," + classify(3)
                nested <- "outer"
                if true {
                    if true { nested <- "inner1" } else { nested <- "inner2" }
                }
                PrintLine($"{r},{nested}")
                """,
            ObservedGlobals = ["r", "nested"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "neg,zero,pos,inner1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.String("neg,zero,pos"),
                    ["nested"] = ObservedValue.String("inner1")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N1",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                score <- 0
                for i <- 1, i <= 5, i++ {
                    score <- score + i
                }
                w <- 0
                while w < 3 {
                    w <- w + 1
                }
                zero <- 0
                for i <- 1, i < 1, i++ { zero <- 1 }
                desc <- 0
                for i <- 3, i > 0, i-- { desc <- desc + i }
                nested <- 0
                for i <- 1, i <= 2, i++ {
                    for j <- 1, j <= 2, j++ { nested <- nested + 1 }
                }
                PrintLine($"{score},{w},{zero},{desc},{nested}")
                """,
            ObservedGlobals = ["score", "nested"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "15,3,0,6,4\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["score"] = ObservedValue.Int(15),
                    ["nested"] = ObservedValue.Int(4)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-N1",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                items <- [10, 20]
                lst <- {30, 40}
                total <- 0
                for item in items { total <- total + item }
                for item in lst { total <- total + item }
                for item in [1~3] { total <- total + item }
                chars <- ""
                for ch in "ab" { chars <- chars + ch }
                dict <- {"a": 1, "b": 2}
                pairSum <- 0
                keyText <- ""
                for k, val in dict {
                    pairSum <- pairSum + val
                    keyText <- keyText + k
                }
                single <- ""
                for pair in dict { single <- single + pair[0] }
                discardCount <- 0
                for _ in items { discardCount <- discardCount + 1 }
                emptyCount <- 0
                for item in [] { emptyCount <- emptyCount + 1 }
                PrintLine($"{total},{chars},{pairSum},{keyText},{single},{discardCount},{emptyCount}")
                """,
            ObservedGlobals = ["total", "discardCount"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "106,ab,3,ab,ab,2,0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["total"] = ObservedValue.Int(106),
                    ["discardCount"] = ObservedValue.Int(2)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-006-N1",
            FeatureIds = ["SYN-CTL-006"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func sw(n:int) -> string {
                    res <- ""
                    switch n {
                        case 1 { res <- "one" }
                        case 2 { res <- "two" }
                        default { res <- "other" }
                    }
                    return res
                }
                s <- ""
                switch "hi" {
                    case "yo" { s <- "no" }
                    case "hi" { s <- "yes" }
                    default { s <- "d" }
                }
                kept <- "keep"
                switch 7 {
                    case 1 { kept <- "one" }
                }
                PrintLine($"{sw(2)},{sw(9)},{s},{kept}")
                """,
            ObservedGlobals = ["s", "kept"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "two,other,yes,keep\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["s"] = ObservedValue.String("yes"),
                    ["kept"] = ObservedValue.String("keep")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-007-N1",
            FeatureIds = ["SYN-CTL-007"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                log <- {}
                for i <- 1, i <= 5, i++ {
                    if i == 4 { break }
                    if i % 2 == 0 { continue }
                    log.Add(i)
                }
                sum <- 0
                for i <- 1, i <= 3, i++ {
                    for j <- 1, j <= 3, j++ {
                        if j == 2 { break }
                        sum <- sum + i * 10 + j
                    }
                }
                func noop() -> void { return }
                func val() -> int { return 7 }
                noop()
                PrintLine($"{log.Count()},{log[0]},{log[1]},{sum},{val()}")
                """,
            ObservedGlobals = ["log", "sum"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,1,3,63,7\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["log"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(3)),
                    ["sum"] = ObservedValue.Int(63)
                })
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ControlFlowContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ControlFlowSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
