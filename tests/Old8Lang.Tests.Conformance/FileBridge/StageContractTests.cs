using System.Text.Json;
using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.FileBridge;

/// <summary>
/// R-STAGE：Python CLI runner 与 C# 文件桥接共用同一份阶段契约向量。
/// 任一端出现 Unknown、阶段错位或代码/类型/行号不一致都必须失败。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P4Files")]
public class StageContractTests
{
    private static readonly string SuiteRoot = Path.Combine(AppContext.BaseDirectory, "TestFiles", "Conformance");
    private static readonly string[] ContractStages = ["Parse", "Compile", "Execute"];

    [Fact]
    public void StageVectors_MatchSharedCliContract()
    {
        var document = LoadVectors();
        Assert.NotEmpty(document.Vectors);
        Assert.Equal(document.Vectors.Count, document.Vectors.Select(v => v.Id).Distinct(StringComparer.Ordinal).Count());

        var stages = document.Vectors.Select(v => v.ExpectedStage).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var stage in ContractStages)
        {
            Assert.Contains(stage, stages);
        }

        foreach (var vector in document.Vectors)
        {
            var caseDef = new ConformanceCase
            {
                CaseId = vector.Id,
                FeatureIds = ["P4-STAGE"],
                ScenarioKind = ScenarioKind.Normal,
                SourceCode = vector.Source,
                CommonExpectation = ModeExpectation.Success()
            };

            var raw = OutOfProcessCliAdapter.Execute(caseDef, Enum.Parse<ExecutionMode>(vector.Mode, ignoreCase: false));
            var normalized = CliOutputNormalizer.Normalize(raw);

            if (!vector.ExpectFailure)
            {
                Assert.True(normalized.Status == ExecutionStatus.Succeeded,
                    $"{vector.Id}: 预期成功，实际 {normalized.Status}。stdout={normalized.Stdout} stderr={normalized.Stderr}");
                Assert.Equal(ExecutionStage.Execute, CliStageDetector.Detect(normalized.Stdout, normalized.Stderr, true));
                continue;
            }

            Assert.True(normalized.Status == ExecutionStatus.LanguageError,
                $"{vector.Id}: 预期语言错误，实际 {normalized.Status}。stdout={normalized.Stdout} stderr={normalized.Stderr}");
            var diagnostic = Assert.IsType<ObservedDiagnostic>(normalized.Diagnostic);
            Assert.Equal(vector.ExpectedStage, diagnostic.Stage.ToString());

            if (!string.IsNullOrWhiteSpace(vector.ExpectedErrorCode))
            {
                Assert.Equal(vector.ExpectedErrorCode, diagnostic.ErrorCode);
            }

            if (!string.IsNullOrWhiteSpace(vector.ExpectedExceptionType))
            {
                Assert.Equal(vector.ExpectedExceptionType, diagnostic.ExceptionType);
            }

            if (vector.ExpectedLine is { } expectedLine)
            {
                Assert.Equal(expectedLine, diagnostic.Line);
            }

            if (!string.IsNullOrWhiteSpace(vector.MessageContains))
            {
                var haystack = diagnostic.Message + "\n" + (diagnostic.RawExceptionDetail ?? "");
                Assert.Contains(vector.MessageContains, haystack, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void CliStageDetector_ClassifiesMarkersAndRejectsUnknown()
    {
        Assert.Equal(ExecutionStage.Parse,
            CliStageDetector.Detect("命令执行错误: [SYNTAX_ERROR] 语法错误", "", false));
        Assert.Equal(ExecutionStage.Parse,
            CliStageDetector.Detect("错误类型: SyntaxError", "", false));
        Assert.Equal(ExecutionStage.Compile,
            CliStageDetector.Detect("[编译错误] 错误类型: CompilerException", "", false));
        Assert.Equal(ExecutionStage.Compile,
            CliStageDetector.Detect("at Old8Lang.Bytecode.Compiler.BytecodeCompiler.Compile()", "", false));
        Assert.Equal(ExecutionStage.Compile,
            CliStageDetector.Detect("字节码编译失败: [MODE_UNSUPPORTED_ERROR] VM 模式不支持 GUI 入口", "", false));
        Assert.Equal(ExecutionStage.Execute,
            CliStageDetector.Detect("虚拟机执行错误: [NAME_ERROR] 名称未定义", "", false));
        Assert.Equal(ExecutionStage.Execute,
            CliStageDetector.Detect("at Old8Lang.Bytecode.VM.VirtualMachine.ExecuteFrameLoop()", "", false));
        Assert.Equal(ExecutionStage.Execute,
            CliStageDetector.Detect("错误类型: NameError", "", false));
        Assert.Equal(ExecutionStage.Unknown,
            CliStageDetector.Detect("something went wrong", "", false));
        Assert.Equal(ExecutionStage.Execute,
            CliStageDetector.Detect("", "", true));
    }

    [Fact]
    public void WrongDeclaredStage_IsRejectedOnRealParseError()
    {
        var manifest = FileManifestDocument.Load(SuiteRoot);
        var entry = manifest.Entries.First(e => e.Expectation.Kind == "error" && e.Expectation.Stage == "Parse");
        var caseDef = manifest.BuildCases(SuiteRoot).Single(c => c.CaseId == entry.Id);
        var raw = OutOfProcessCliAdapter.Execute(caseDef, ExecutionMode.Interpreter);
        var normalized = CliOutputNormalizer.Normalize(raw);

        var correct = ConformanceRunner.EvaluateSingleMode(ExecutionMode.Interpreter, normalized, caseDef.CommonExpectation);
        Assert.True(correct.Passed,
            $"正确阶段预期应通过 ({entry.Id}): {string.Join("; ", correct.FailureReasons)}\nstdout={normalized.Stdout}\nstderr={normalized.Stderr}");

        var wrong = ModeExpectation.ExpectError(
            stage: ExecutionStage.Compile,
            errorCode: entry.Expectation.ErrorCode,
            exceptionTypeName: entry.Expectation.ExceptionType,
            expectedLine: entry.Expectation.Line);
        var mutation = ConformanceRunner.EvaluateSingleMode(ExecutionMode.Interpreter, normalized, wrong);
        Assert.False(mutation.Passed, $"把真实 Parse 错误的预期阶段改成 Compile 必须失败 ({entry.Id})");
        Assert.Contains(mutation.FailureReasons, reason => reason.Contains("错误阶段不匹配"));
    }

    [Fact]
    public void ManifestErrorStages_AreWithinSharedContract()
    {
        var manifest = FileManifestDocument.Load(SuiteRoot);
        foreach (var entry in manifest.Entries.Where(e => e.Expectation.Kind == "error"))
        {
            Assert.Contains(entry.Expectation.Stage, ContractStages);
        }
    }

    private static StageVectorDocument LoadVectors()
    {
        var path = Path.Combine(SuiteRoot, "stage-vectors.json");
        Assert.True(File.Exists(path), $"缺少阶段契约向量: {path}");
        var document = JsonSerializer.Deserialize<StageVectorDocument>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(document);
        return document!;
    }

    private sealed class StageVectorDocument
    {
        public int SchemaVersion { get; set; }
        public List<StageVector> Vectors { get; set; } = [];
    }

    private sealed class StageVector
    {
        public string Id { get; set; } = "";
        public string Mode { get; set; } = "Interpreter";
        public string Source { get; set; } = "";
        public bool ExpectFailure { get; set; }
        public string ExpectedStage { get; set; } = "Execute";
        public string? ExpectedErrorCode { get; set; }
        public string? ExpectedExceptionType { get; set; }
        public int? ExpectedLine { get; set; }
        public string? MessageContains { get; set; }
    }
}
