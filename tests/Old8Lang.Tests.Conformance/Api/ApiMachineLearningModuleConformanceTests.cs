using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// MachineLearning 模块方法（API-MOD-260..272）公共行为契约。上下文初始化、CSV 加载与数据拆分为
/// 可精确断言部分；训练返回的 ITransformer 经模块桥接退化为 List&lt;object&gt;，评估与保存链单列缺陷。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiMachineLearningModuleConformanceTests
{
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-ML001-N1",
            ApiIds = ["API-MOD-263", "API-MOD-264", "API-MOD-267"],
            ScenarioIds = Dims([263, 264, 267], "normal"),
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import MachineLearning
                import File
                csv <- "Feature1,Feature2,Feature3,Feature4,Label\n1,0,0,0,1\n0,1,0,0,2\n1,1,0,0,3\n0,0,1,0,4\n1,0,1,0,5\n0,1,1,0,6\n1,0,0,1,7\n0,1,0,1,8\n"
                File.FileWrite("o8conf-ml.csv", csv)
                MachineLearning.InitMlContext(42)
                data <- MachineLearning.LoadDataFromCsv("o8conf-ml.csv")
                parts <- MachineLearning.SplitData(data, 0.5)
                PrintLine("parts=" + parts.Length.ToStr())
                File.DeleteFile("o8conf-ml.csv")
                PrintLine("ml-load-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "parts=2\nml-load-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-ML002-N1",
            ApiIds = [
                "API-MOD-263", "API-MOD-264", "API-MOD-267"
            ],
            ScenarioIds = [
                "API-MOD-263:import_alias_and_selective", "API-MOD-264:import_alias_and_selective",
                "API-MOD-267:import_alias_and_selective"
            ],
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import MachineLearning as ML
                import { SplitData } from MachineLearning
                import File
                csv <- "Feature1,Feature2,Feature3,Feature4,Label\n1,0,0,0,1\n0,1,0,0,2\n1,1,0,0,3\n0,0,1,0,4\n1,0,1,0,5\n0,1,1,0,6\n1,0,0,1,7\n0,1,0,1,8\n"
                File.FileWrite("o8conf-ml-alias.csv", csv)
                ML.InitMlContext(42)
                data <- ML.LoadDataFromCsv("o8conf-ml-alias.csv")
                parts <- SplitData(data, 0.5)
                PrintLine("parts=" + parts.Length.ToStr())
                File.DeleteFile("o8conf-ml-alias.csv")
                PrintLine("ml-alias-ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "parts=2\n" + "ml-alias-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-ML003-N1",
            ApiIds = [
                "API-MOD-263", "API-MOD-264", "API-MOD-267"
            ],
            ScenarioIds = [
                "API-MOD-263:boundary", "API-MOD-264:boundary", "API-MOD-267:boundary"
            ],
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import MachineLearning
                import File
                MachineLearning.InitMlContext(0)
                File.FileWrite("o8conf-ml-bnd.csv", "Feature1,Feature2,Feature3,Feature4,Label\n1,0,0,0,1\n")
                d <- MachineLearning.LoadDataFromCsv("o8conf-ml-bnd.csv")
                p <- MachineLearning.SplitData(d, 0.5)
                PrintLine("parts=" + p.Length.ToStr())
                File.DeleteFile("o8conf-ml-bnd.csv")
                PrintLine("ml-bnd-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "parts=2\n" + "ml-bnd-done\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void MachineLearningModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// 训练与评估链的宿主缺陷：分类训练要求 Boolean 标签但 DynamicData 提供 Single 标签；
    /// 训练返回的 ITransformer 被转换为 List&lt;object&gt;，无法再用于评估、保存或加载验证。
    /// </summary>
    [Fact]
    public void TrainAndEvaluateEntries_AreDeclaredKnownDefects()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-260"] = "EvaluateBinaryClassification：训练产物退化为 List<object>，无合法 ITransformer 可评估。",
            ["API-MOD-261"] = "EvaluateClustering：同上，训练产物无法作为 ITransformer 传回。",
            ["API-MOD-262"] = "EvaluateRegression：同上。",
            ["API-MOD-265"] = "LoadModel：模型文件依赖 SaveModel 产物，保存链不可达。",
            ["API-MOD-266"] = "SaveModel：需要合法 ITransformer 实参，训练产物已退化。",
            ["API-MOD-268"] = "TrainFastTreeClassification：标签列期望 Boolean，而 CSV 加载器提供 Single。",
            ["API-MOD-269"] = "TrainFastTreeRegression：训练不抛异常，但返回的 ITransformer 退化为 List<object>。",
            ["API-MOD-270"] = "TrainKMeans：同上，返回的 ITransformer 退化为 List<object>。",
            ["API-MOD-271"] = "TrainLogisticRegression：标签列期望 Boolean，而 CSV 加载器提供 Single。",
            ["API-MOD-272"] = "TrainSdcaRegression：训练不抛异常，但返回的 ITransformer 退化为 List<object>。"
        };
        Assert.Equal(10, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Any(declared.ContainsKey));
    }

    [Fact]
    public void MachineLearningSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
