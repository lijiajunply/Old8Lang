using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// switch 表达式（与 match 等价）三模式行为契约测试。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class SwitchExpressionConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-SW1",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioIds = ["SYN-PAT-001:normal", "SYN-PAT-001:guard_true_false"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func bucketSwitch(v:int) -> string {
                    return switch v {
                        case 0 -> "zero"
                        case [1~3] -> "small"
                        case n:int if n > 100 -> "big"
                        case n:int -> "int:" + n.ToStr()
                        default -> "other"
                    }
                }
                func bucketMatch(v:int) -> string {
                    return match v {
                        case 0 -> "zero"
                        case [1~3] -> "small"
                        case n:int if n > 100 -> "big"
                        case n:int -> "int:" + n.ToStr()
                        default -> "other"
                    }
                }
                eq <- bucketSwitch(0) == bucketMatch(0) && bucketSwitch(2) == bucketMatch(2) && bucketSwitch(50) == bucketMatch(50) && bucketSwitch(200) == bucketMatch(200)
                PrintLine(bucketSwitch(0) + "," + bucketSwitch(2) + "," + bucketSwitch(50) + "," + bucketSwitch(200) + "," + eq.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "zero,small,int:50,big,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-SW2",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioIds = ["SYN-PAT-001:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                evalCount:int <- 0
                sideEffect:int <- 0
                func target(x:int) -> int {
                    evalCount <- evalCount + 1
                    return x
                }
                func arm(tag:int) -> string {
                    sideEffect <- sideEffect + tag
                    return "arm:" + tag.ToStr()
                }
                outer:int <- 99
                r1:string <- switch target(2) {
                    case 1 -> arm(10)
                    case 2 -> arm(20)
                    default -> arm(30)
                }
                r2:int <- switch 5 {
                    case outer:int if outer > 0 -> outer + 1
                    default -> 0
                }
                (switch 1 {
                    case 1 -> arm(1)
                    default -> arm(100)
                })
                stmtOut:string <- ""
                switch 2 {
                    case 1 { stmtOut <- "one" }
                    case 2 { stmtOut <- "two" }
                    default { stmtOut <- "def" }
                }
                PrintLine($"{r1},{evalCount},{sideEffect},{r2},{outer},{stmtOut}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "arm:20,1,21,6,99,two\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-SW3",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioIds = ["SYN-PAT-002:normal", "SYN-PAT-002:empty_and_rest_list", "SYN-PAT-002:guard_with_structural_pattern"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name:string
                    public age:int
                }
                p <- Person()
                p.name <- "Ann"
                p.age <- 21
                rObj:string <- switch p {
                    case {name: n, age: a} if a >= 18 -> switch n {
                        case "Ann" -> "adult:Ann"
                        default -> "adult:" + n
                    }
                    default -> "minor"
                }
                rList:string <- switch [1, 2, 3] {
                    case [] -> "empty"
                    case [h, ..t] -> h.ToStr() + "/" + t.Count().ToStr()
                    default -> "other"
                }
                rTuple:string <- switch (4, 5) {
                    case (a, b) -> (a + b).ToStr()
                    default -> "0"
                }
                PrintLine($"{rObj}|{rList}|{rTuple}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "adult:Ann|1/2|9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-SW4-ERR",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioIds = ["SYN-PAT-001:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                r:string <- switch 99 {
                    case 1 -> "one"
                    case 2 -> "two"
                }
                PrintLine(r)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                messageContains: ["匹配"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-SW5-MIX-ERR",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioIds = ["SYN-PAT-001:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                r <- switch 1 {
                    case 1 -> "one"
                    case 2 { PrintLine("two") }
                }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                messageContains: ["不能混写"])
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void SwitchExpressionContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void SwitchExpressionSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
