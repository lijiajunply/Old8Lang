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
            ScenarioIds = ["SYN-LEX-002:normal", "SYN-LEX-002:unicode"],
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
            ScenarioIds = ["SYN-LEX-003:normal", "SYN-LEX-003:underscore_prefix"],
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
            ScenarioIds = ["SYN-LEX-004:negative_syntax"],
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
            ScenarioIds = ["SYN-LEX-005:normal", "SYN-LEX-005:escape_sequences", "SYN-LEX-005:unicode"],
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
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-C1",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:case_insensitive"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #!ENCODING utf-8
                #!Author Me
                PrintLine("ci-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "ci-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-P1",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:position_restriction"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- 1
                #!encoding utf-8
                PrintLine("pos-ok")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-002-E1",
            FeatureIds = ["SYN-LEX-002"],
            ScenarioIds = ["SYN-LEX-002:eof_without_newline"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "eof.old8",
            SourceCode = """
                x <- 1
                PrintLine("eof-ok")
                // tail-comment
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "eof-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-003-U1",
            FeatureIds = ["SYN-LEX-003"],
            ScenarioIds = ["SYN-LEX-003:unicode"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                变量 <- 1
                名字 <- 2
                PrintLine("uni=" + (变量 + 名字).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "uni=3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-003-X1",
            FeatureIds = ["SYN-LEX-003"],
            ScenarioIds = ["SYN-LEX-003:negative_syntax", "SYN-LEX-003:reserved_keywords"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                if <- 1
                PrintLine(if)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-004-B1",
            FeatureIds = ["SYN-LEX-004"],
            ScenarioIds = ["SYN-LEX-004:boundary_int32_max_min"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                mx <- 2147483647
                mn <- -2147483648
                PrintLine("mx=" + mx.ToStr() + "|" + Type(mx) + "|mn=" + mn.ToStr() + "|" + Type(mn))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "mx=2147483647|Int|mn=-2147483648|Int\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-004-S1",
            FeatureIds = ["SYN-LEX-004"],
            ScenarioIds = ["SYN-LEX-004:scientific_notation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 1e3
                b <- 2.5E-2
                c <- 1.5e+2
                PrintLine("sci=" + a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "sci=1000|0.025|150\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-005-E5",
            FeatureIds = ["SYN-LEX-005"],
            ScenarioIds = ["SYN-LEX-005:empty_string"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                e <- ""
                PrintLine("len=" + Len(e).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "len=0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-005-U1",
            FeatureIds = ["SYN-LEX-005"],
            ScenarioIds = ["SYN-LEX-005:unterminated_negative_syntax"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                s <- "abc
                PrintLine(s)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-006-D1",
            FeatureIds = ["SYN-LEX-006"],
            ScenarioIds = ["SYN-LEX-006:display_format"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine(true)
                PrintLine(false)
                PrintLine(null)
                PrintLine(true.ToStr() + "|" + false.ToStr() + "|" + null.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "true\n" +
                        "false\n" +
                        "null\n" +
                        "true|false|null\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-006-Q1",
            FeatureIds = ["SYN-LEX-006"],
            ScenarioIds = ["SYN-LEX-006:equality_and_null_identity"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("eq=" + (null == null).ToStr())
                PrintLine("ne=" + (null != false).ToStr())
                PrintLine("tn=" + (Type(null) == Type(null)).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "eq=true\n" +
                        "ne=true\n" +
                        "tn=true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-N2",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioIds = ["SYN-LEX-007:nested_expression"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 2
                b <- 3
                PrintLine($"calc={a + b * 2}, sq={a * a}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "calc=8, sq=4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-E2",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioIds = ["SYN-LEX-007:escaped_braces"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine($"lit={{x}}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "lit={x}\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-C2",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioIds = ["SYN-LEX-007:null_and_collection_interpolation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                l <- [1, 2]
                PrintLine($"n={null},l={l}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "n=null,l=[1, 2]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-X1",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioIds = ["SYN-LEX-007:negative_syntax"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- 1
                PrintLine($"{}")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-N2",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioIds = ["SYN-LEX-008:nested_if"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #define A
                #if A
                #define B
                #if B
                PrintLine("nested-ab")
                #else
                PrintLine("no-b")
                #endif
                #else
                PrintLine("no-a")
                #endif
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "nested-ab\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-B2",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioIds = ["SYN-LEX-008:boolean_expr_and_or_not"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #define A
                #define C
                #if A && (C || !C)
                PrintLine("bool-ok")
                #else
                PrintLine("bool-no")
                #endif
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "bool-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-S2",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioIds = ["SYN-LEX-008:disabled_branch_skipped"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #define ON
                #if ON
                PrintLine("on")
                #else
                this is not valid code @@@
                #endif
                PrintLine("skip-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                         "on\n" +
                        "skip-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-X1",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioIds = ["SYN-LEX-008:negative_syntax"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                #define A
                #if A
                PrintLine("x")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-008-N3",
            FeatureIds = ["SYN-LEX-008"],
            ScenarioIds = ["SYN-LEX-008:normal", "SYN-LEX-008:conditional_function"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                #define DEBUG
                func getMode() -> string {
                #if DEBUG
                    return "debug"
                #else
                    return "release"
                #endif
                }
                PrintLine(getMode())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "debug\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-003-U2",
            FeatureIds = ["SYN-LEX-003"],
            ScenarioIds = ["SYN-LEX-003:unicode"],
            ScenarioKind = ScenarioKind.Normal,
            // 非 CJK 的 Unicode 字母（西里尔/阿拉伯/希腊）同样构成合法标识符。
            SourceCode = """
                привет <- 100
                مرحبا <- 200
                σ <- 300
                PrintLine("uni=" + (привет + مرحبا + σ).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "uni=600\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-005-C2",
            FeatureIds = ["SYN-LEX-005"],
            ScenarioIds = ["SYN-LEX-005:unicode"],
            ScenarioKind = ScenarioKind.Boundary,
            // 字符字面量的码点边界：NUL 与 U+FFFF。
            SourceCode = """
                c0 <- '\0'.ToInt()
                cff <- '\uffff'.ToInt()
                PrintLine("char=" + c0.ToStr() + "," + cff.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "char=0,65535\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-007-N3",
            FeatureIds = ["SYN-LEX-007"],
            ScenarioIds = ["SYN-LEX-007:nested_template_unicode_and_members"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                person <- {"name": "Eve", "age": 28}
                arr <- [10, 20]
                u <- "你好"
                emoji <- "👋"
                inner <- $"Hello, {u}"
                result <- $"{inner} World {emoji}"
                n1 <- person["name"]
                n2 <- person["age"]
                PrintLine(result)
                PrintLine($"n={n1},a={n2},arr={arr[1]},m={arr[0] + arr[1]}")
                PrintLine($"lit={{x}}")
                PrintLine($"{person}|{true}|{arr}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hello, 你好 World 👋\nn=Eve,a=28,arr=20,m=30\nlit={x}\n{\"name\": \"Eve\", \"age\": 28}|true|[10, 20]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-N2",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:metadata_directives_matrix"],
            ScenarioKind = ScenarioKind.Normal,
            // 配置文件头选项是进程级静态状态，用子进程隔离避免污染同进程后续用例。
            IsolationLevel = IsolationLevel.OutOfProcess,
            SourceCode = """
                #!encoding utf-8
                #!author 张三
                #!version 2.3.4
                #!date 2026-12-12
                #!description 带 空格 与 符号!@#
                #!author 李四
                // 注释

                x <- 10
                y <- 20
                PrintLine($"{x + y}|{x * y}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "30|200\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-N3",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:config_directives_common"],
            ScenarioKind = ScenarioKind.Normal,
            IsolationLevel = IsolationLevel.OutOfProcess,
            SourceCode = """
                #!debug false
                #!verify-il true
                #!type-inference true
                #!optimize 0
                #!bool-config true
                #!num-config 42
                #!unknown-directive xyz
                a <- 12
                b <- 8
                PrintLine($"{a + b}|{a - b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "20|4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-N4",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:config_directives_edge"],
            ScenarioKind = ScenarioKind.Normal,
            IsolationLevel = IsolationLevel.OutOfProcess,
            SourceCode = """
                #!debug true
                #!type-inference false
                #!optimize 3
                a <- 21
                b <- 2
                PrintLine($"{a * b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-LEX-001-N5",
            FeatureIds = ["SYN-LEX-001"],
            ScenarioIds = ["SYN-LEX-001:config_directives_invalid"],
            ScenarioKind = ScenarioKind.Normal,
            IsolationLevel = IsolationLevel.OutOfProcess,
            SourceCode = """
                #!optimize 999
                #!type-inference debug
                a <- 30
                b <- 12
                PrintLine($"{a - b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "18\n")
        },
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
