using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 原文嵌入 DSL 块（SYN-MOD-007）的三模式公共行为契约。
/// </summary>
/// <remarks>
/// 测试宿主由 <see cref="IsolatedHostFactory"/> 装配：echo/stats/diag 三个插件与 TestDsl 导出模块。
/// </remarks>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class DslConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-N1",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioIds =
            [
                "SYN-MOD-007:normal",
                "SYN-MOD-007:raw_fidelity",
                "SYN-MOD-007:result_typing"
            ],
            ScenarioKind = ScenarioKind.Normal,
            // 插件必须收到逐字符保真的正文；结果包装由所属插件模块按身份解包。
            SourceCode = "import TestDsl\n" +
                         "piece <- dsl echo \"\"\"\n" +
                         "line1\n" +
                         "// 不是注释 # 不是指令\n" +
                         "\"引号\" \\ 反斜杠\n" +
                         "\"\"\"\n" +
                         "text <- TestDsl.PayloadText(piece)\n" +
                         "PrintLine(text + \"|\" + TestDsl.PluginOf(piece))\n",
            CommonExpectation = ModeExpectation.Success(
                stdout: "line1\n// 不是注释 # 不是指令\n\"引号\" \\ 反斜杠\n|test.echo\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-N2",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioIds =
            [
                "SYN-MOD-007:conditional_compilation",
                "SYN-MOD-007:execution_timing"
            ],
            ScenarioKind = ScenarioKind.SideEffect,
            // 未命中分支整块跳过（其中插件会抛错）；循环体每次迭代都重新求值。
            SourceCode = "import TestDsl\n" +
                         "count <- 0\n" +
                         "if false {\n" +
                         "    bad <- dsl diag \"\"\"\n" +
                         "throw:clr\n" +
                         "\"\"\"\n" +
                         "}\n" +
                         "lengths <- {}\n" +
                         "for i <- 1, i <= 2, i++ {\n" +
                         "    piece <- dsl stats \"\"\"\n" +
                         "ab\n" +
                         "\"\"\"\n" +
                         "    lengths.Add(TestDsl.PayloadLength(piece))\n" +
                         "}\n" +
                         "PrintLine(lengths.Count().ToStr() + \":\" + lengths[0].ToStr() + \",\" + lengths[1].ToStr())\n",
            CommonExpectation = ModeExpectation.Success(stdout: "2:3,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-N3",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-007:result_typing"],
            // 第二个插件返回各自的领域负载，证明核心没有针对首个插件的特例。
            SourceCode = "import TestDsl\n" +
                         "piece <- dsl stats \"\"\"\n" +
                         "ab\n" +
                         "cd\n" +
                         "\"\"\"\n" +
                         "PrintLine(TestDsl.PluginOf(piece) + \":\" + TestDsl.PayloadKind(piece) + \":\" + TestDsl.PayloadLength(piece).ToStr())\n",
            CommonExpectation = ModeExpectation.Success(stdout: "test.stats:stats:6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-E1",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-007:diagnostics"],
            // 插件报告的正文行列映射回源文件：正文第 2 行 + 前缀在第 1 行 -> 源文件第 3 行。
            SourceCode = "_ <- dsl diag \"\"\"\n" +
                         "throw:plugin\n" +
                         "\"\"\"\n" +
                         "PrintLine(\"unreachable\")\n",
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TEST_DSL_SYNTAX",
                messageContains: ["插件报告正文第 2 行错误"],
                expectedLine: 3)
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-E2",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-007:unused_result", "SYN-MOD-007:plugin_failure"],
            // 结果未被使用的 DSL 仍要执行：插件抛出的宿主异常统一包装为 DSL_EXECUTION_FAILED。
            SourceCode = "_ <- dsl diag \"\"\"\n" +
                         "throw:clr\n" +
                         "\"\"\"\n" +
                         "PrintLine(\"after\")\n",
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "DSL_EXECUTION_FAILED",
                messageContains: ["测试插件内部错误"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-E3",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-007:missing_plugin"],
            // 宿主未注册的 DSL id 在求值期报 DSL_PLUGIN_NOT_FOUND，且不退回其他后端。
            SourceCode = "_ <- dsl missing \"\"\"\n" +
                         "body\n" +
                         "\"\"\"\n",
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "DSL_PLUGIN_NOT_FOUND",
                messageContains: ["未找到 DSL 'missing'"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-E4",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-007:invalid_result"],
            // 插件返回空结果不是语言级 null，必须报 DSL_INVALID_RESULT。
            SourceCode = "_ <- dsl diag \"\"\"\n" +
                         "return:null\n" +
                         "\"\"\"\n",
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "DSL_INVALID_RESULT",
                messageContains: ["插件返回了空结果"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-007-E5",
            FeatureIds = ["SYN-MOD-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-007:negative_syntax"],
            // 关闭行引号数量必须与开启行相同。
            SourceCode = "piece <- dsl echo \"\"\"\nbody\n\"\"\"\"\n",
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["未闭合"])
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void DslContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void DslSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
