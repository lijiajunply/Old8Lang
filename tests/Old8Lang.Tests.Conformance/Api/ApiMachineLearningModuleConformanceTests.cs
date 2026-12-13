using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// MachineLearning 模块方法（API-MOD-260..272）公共行为契约。上下文初始化、CSV 加载、数据拆分、
/// 训练→评估→保存→加载完整链均可由语言侧执行；训练产物是不透明 MlModelHandle。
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-ML004-N1",
            ApiIds = [
                "API-MOD-260", "API-MOD-261", "API-MOD-262", "API-MOD-265", "API-MOD-266",
                "API-MOD-268", "API-MOD-269", "API-MOD-270", "API-MOD-271", "API-MOD-272"
            ],
            ScenarioIds = [
                "API-MOD-260:normal", "API-MOD-261:normal", "API-MOD-262:normal", "API-MOD-265:normal",
                "API-MOD-266:normal", "API-MOD-268:normal", "API-MOD-269:normal", "API-MOD-270:normal",
                "API-MOD-271:normal", "API-MOD-272:normal"
            ],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            // ML.NET 训练链在满并发档下可能远超默认 10s；隔离运行约 0.6s，按粗阈值放宽。
            Timeout = TimeSpan.FromSeconds(60),
            SourceCode = """
                import MachineLearning
                import File
                csv <- "Feature1,Feature2,Feature3,Feature4,Label\n0,0,0,0,1\n1,1,2,3,0\n2,2,4,1,1\n3,0,6,4,0\n4,1,1,2,1\n0,2,3,0,0\n1,0,5,3,1\n2,1,0,1,0\n3,2,2,4,1\n4,0,4,2,0\n0,1,6,0,1\n1,2,1,3,0\n2,0,3,1,1\n3,1,5,4,0\n4,2,0,2,1\n0,0,2,0,0\n1,1,4,3,1\n2,2,6,1,0\n3,0,1,4,1\n4,1,3,2,0\n0,2,5,0,1\n1,0,0,3,0\n2,1,2,1,1\n3,2,4,4,0\n4,0,6,2,1\n0,1,1,0,0\n1,2,3,3,1\n2,0,5,1,0\n3,1,0,4,1\n4,2,2,2,0\n0,0,4,0,1\n1,1,6,3,0\n2,2,1,1,1\n3,0,3,4,0\n4,1,5,2,1\n0,2,0,0,0\n1,0,2,3,1\n2,1,4,1,0\n3,2,6,4,1\n4,0,1,2,0\n"
                File.FileWrite("o8conf-ml-chain.csv", csv)
                MachineLearning.InitMlContext(0)
                data <- MachineLearning.LoadDataFromCsv("o8conf-ml-chain.csv")
                parts <- MachineLearning.SplitData(data, 0.25)
                PrintLine("parts=" + parts.Length.ToStr())
                model <- MachineLearning.TrainLogisticRegression(parts[0], "Label")
                m <- MachineLearning.EvaluateBinaryClassification(model, parts[1], "Label")
                PrintLine("eval-binary-ok")
                MachineLearning.SaveModel(model, parts[0], "o8conf-ml-chain.zip")
                restored <- MachineLearning.LoadModel("o8conf-ml-chain.zip")
                m2 <- MachineLearning.EvaluateBinaryClassification(restored, parts[1], "Label")
                PrintLine("load-eval-ok")
                fm <- MachineLearning.TrainFastTreeClassification(parts[0], "Label", 5, 5)
                fm2 <- MachineLearning.EvaluateBinaryClassification(fm, parts[1], "Label")
                PrintLine("fasttree-cls-ok")
                rm <- MachineLearning.TrainSdcaRegression(parts[0], "Label")
                rm2 <- MachineLearning.EvaluateRegression(rm, parts[1], "Label")
                PrintLine("sdca-reg-ok")
                ftr <- MachineLearning.TrainFastTreeRegression(parts[0], "Label", 5, 5)
                ftr2 <- MachineLearning.EvaluateRegression(ftr, parts[1], "Label")
                PrintLine("fasttree-reg-ok")
                km <- MachineLearning.TrainKMeans(parts[0], 2)
                cm <- MachineLearning.EvaluateClustering(km, parts[1])
                PrintLine("kmeans-ok")
                File.DeleteFile("o8conf-ml-chain.csv")
                File.DeleteFile("o8conf-ml-chain.zip")
                PrintLine("ml-chain-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "parts=2\neval-binary-ok\nload-eval-ok\nfasttree-cls-ok\n" +
                        "sdca-reg-ok\nfasttree-reg-ok\nkmeans-ok\nml-chain-done\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-ML005-N1",
            ApiIds = [
                "API-MOD-260", "API-MOD-261", "API-MOD-262", "API-MOD-265", "API-MOD-266",
                "API-MOD-268", "API-MOD-269", "API-MOD-270", "API-MOD-271", "API-MOD-272"
            ],
            ScenarioIds = [
                "API-MOD-260:import_alias_and_selective", "API-MOD-261:import_alias_and_selective",
                "API-MOD-262:import_alias_and_selective", "API-MOD-265:import_alias_and_selective",
                "API-MOD-266:import_alias_and_selective", "API-MOD-268:import_alias_and_selective",
                "API-MOD-269:import_alias_and_selective", "API-MOD-270:import_alias_and_selective",
                "API-MOD-271:import_alias_and_selective", "API-MOD-272:import_alias_and_selective"
            ],
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            // 同 ML004：满并发下训练链的 IL 执行可超过默认 10s。
            Timeout = TimeSpan.FromSeconds(60),
            SourceCode = """
                import MachineLearning as ML
                import File
                csv <- "Feature1,Feature2,Feature3,Feature4,Label\n0,0,0,0,1\n1,1,2,3,0\n2,2,4,1,1\n3,0,6,4,0\n4,1,1,2,1\n0,2,3,0,0\n1,0,5,3,1\n2,1,0,1,0\n3,2,2,4,1\n4,0,4,2,0\n0,1,6,0,1\n1,2,1,3,0\n2,0,3,1,1\n3,1,5,4,0\n4,2,0,2,1\n0,0,2,0,0\n1,1,4,3,1\n2,2,6,1,0\n3,0,1,4,1\n4,1,3,2,0\n0,2,5,0,1\n1,0,0,3,0\n2,1,2,1,1\n3,2,4,4,0\n4,0,6,2,1\n0,1,1,0,0\n1,2,3,3,1\n2,0,5,1,0\n3,1,0,4,1\n4,2,2,2,0\n0,0,4,0,1\n1,1,6,3,0\n2,2,1,1,1\n3,0,3,4,0\n4,1,5,2,1\n0,2,0,0,0\n1,0,2,3,1\n2,1,4,1,0\n3,2,6,4,1\n4,0,1,2,0\n"
                File.FileWrite("o8conf-ml-alias-chain.csv", csv)
                ML.InitMlContext(0)
                data <- ML.LoadDataFromCsv("o8conf-ml-alias-chain.csv")
                parts <- ML.SplitData(data, 0.25)
                PrintLine("parts=" + parts.Length.ToStr())
                model <- ML.TrainLogisticRegression(parts[0], "Label")
                m <- ML.EvaluateBinaryClassification(model, parts[1], "Label")
                PrintLine("eval-binary-ok")
                ML.SaveModel(model, parts[0], "o8conf-ml-alias-chain.zip")
                restored <- ML.LoadModel("o8conf-ml-alias-chain.zip")
                m2 <- ML.EvaluateBinaryClassification(restored, parts[1], "Label")
                PrintLine("load-eval-ok")
                fm <- ML.TrainFastTreeClassification(parts[0], "Label", 5, 5)
                fm2 <- ML.EvaluateBinaryClassification(fm, parts[1], "Label")
                PrintLine("fasttree-cls-ok")
                rm <- ML.TrainSdcaRegression(parts[0], "Label")
                rm2 <- ML.EvaluateRegression(rm, parts[1], "Label")
                PrintLine("sdca-reg-ok")
                ftr <- ML.TrainFastTreeRegression(parts[0], "Label", 5, 5)
                ftr2 <- ML.EvaluateRegression(ftr, parts[1], "Label")
                PrintLine("fasttree-reg-ok")
                km <- ML.TrainKMeans(parts[0], 2)
                cm <- ML.EvaluateClustering(km, parts[1])
                PrintLine("kmeans-ok")
                File.DeleteFile("o8conf-ml-alias-chain.csv")
                File.DeleteFile("o8conf-ml-alias-chain.zip")
                PrintLine("ml-alias-chain-done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "parts=2\neval-binary-ok\nload-eval-ok\nfasttree-cls-ok\n" +
                        "sdca-reg-ok\nfasttree-reg-ok\nkmeans-ok\nml-alias-chain-done\n")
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

    [Fact]
    public void MachineLearningSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
