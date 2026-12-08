using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 词法与预处理语法族（SYN-LEX-001..008）公共行为契约：解释 / IL / VM 三模式独立预期。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class LexicalConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-N1",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "header.old8",
            SourceCode = """
                #!encoding utf-8
                #!author conformance
                #!version 1.0.0
                PrintLine("header-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "header-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-002-N1",
            FeatureIds = ["SYN-LEX-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                // 单行注释：中文与 emoji 不影响词法
                /// 文档注释（不参与执行）
                x <- 1 // 行尾注释
                /// 另一个文档注释
                y <- 2
                PrintLine($"comments-ok-{x + y}") // 结束注释无换行
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "comments-ok-3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-003-N1",
            FeatureIds = ["SYN-LEX-003"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                _name <- 1
                __ <- 2
                _ <- 99
                x1 <- _name + __
                PrintLine($"ids={x1}")
                """,
            ObservedGlobals = ["x1"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "ids=3\n",
                globals: new Dictionary<string, ObservedValue> { ["x1"] = ObservedValue.Int(3) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-003-E1",
            FeatureIds = ["SYN-LEX-003"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                _ <- 1
                PrintLine(_)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                messageContains: ["_"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["_"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-004-N1",
            FeatureIds = ["SYN-LEX-004"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                i <- 2147483647
                z <- 0
                nd <- -2147483647
                sci <- 1.5e3
                frac <- 3.25
                PrintLine($"num={i},{z},{nd},{sci},{Type(sci)},{frac}")
                """,
            ObservedGlobals = ["i", "sci", "frac"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "num=2147483647,0,-2147483647,1500,Double,3.25\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["i"] = ObservedValue.Int(2147483647),
                    ["sci"] = ObservedValue.Double(1500.0),
                    ["frac"] = ObservedValue.Double(3.25)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-004-E1",
            FeatureIds = ["SYN-LEX-004"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- 0x12
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-005-N1",
            FeatureIds = ["SYN-LEX-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- "line1\nline2\tTAB\\slash\"quote"
                u <- "你好A"
                c <- 'A'
                nl <- '\n'
                tab <- '\t'
                PrintLine($"strlen={Len(s)},{Len(u)},{c},{c.ToInt()},{nl.ToInt()},{tab.ToInt()}")
                """,
            ObservedGlobals = ["s", "u", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "strlen=27,3,A,65,10,9\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["s"] = ObservedValue.String("line1\nline2\tTAB\\slash\"quote"),
                    ["u"] = ObservedValue.String("你好A"),
                    ["c"] = ObservedValue.Char('A')
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-006-N1",
            FeatureIds = ["SYN-LEX-006"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                b <- true
                f <- false
                n <- null
                PrintLine($"bn={Type(b)},{Type(f)},{Type(n)},{b},{f}")
                """,
            ObservedGlobals = ["b", "f", "n"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "bn=Bool,Bool,Null,true,false\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["b"] = ObservedValue.Bool(true),
                    ["f"] = ObservedValue.Bool(false),
                    ["n"] = ObservedValue.Null()
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-N1",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                name <- "old8"
                score <- 7
                tpl <- $"name={name},score={score},calc={score * 2}"
                PrintLine(tpl)
                """,
            ObservedGlobals = ["tpl"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "name=old8,score=7,calc=14\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["tpl"] = ObservedValue.String("name=old8,score=7,calc=14")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-N1",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #define DEBUG
                #define FEATURE_A
                #undef DEBUG
                #define RELEASE

                #if DEBUG
                PrintLine("debug-on")
                #elif RELEASE && FEATURE_A
                PrintLine("release-a")
                #else
                PrintLine("none")
                #endif

                #if !FEATURE_B
                PrintLine("no-feature-b")
                #else
                PrintLine("feature-b")
                #endif
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "release-a\nno-feature-b\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void LexicalContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void LexicalSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
