using System.Text.Json;
using System.Text.RegularExpressions;

namespace Old8Lang.Tests.Conformance.FileBridge;

/// <summary>
/// 共享文件契约桥接：读取 TestFiles/Conformance/manifest.json，转换为 ConformanceCase 走三模式，
/// 并用同一份期望对真实 CLI 结果做验收。清单同时保证辅助资源不会被当作入口执行。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P4Files")]
public class FileConformanceBridgeTests
{
    private static readonly string SuiteRoot = ResourceLocator.ResolveTestFile("Conformance");
    private static readonly FileManifestDocument Manifest = FileManifestDocument.Load(SuiteRoot);
    private static readonly ConformanceRunner FileRunner = new(catalog: null);

    public static IReadOnlyList<ConformanceCase> Cases { get; } = Manifest.BuildCases(SuiteRoot);

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void SharedFiles_PassThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef, FileRunner);
    }

    [Theory]
    [MemberData(nameof(CaseData))]
    public void SharedFiles_PassCliAcceptance(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        foreach (var mode in caseDef.GetTargetModes())
        {
            var raw = OutOfProcessCliAdapter.Execute(caseDef, mode);
            var normalized = CliOutputNormalizer.Normalize(raw);
            var evaluation = ConformanceRunner.EvaluateSingleMode(mode, normalized, caseDef.GetExpectationFor(mode));
            Assert.True(
                evaluation.Passed,
                $"CLI 验收失败 {caseId} [{mode}]:\n- {string.Join("\n- ", evaluation.FailureReasons)}\nstdout: {Escape(normalized.Stdout)}\nstderr: {Escape(normalized.Stderr)}");
        }
    }

    /// <summary>
    /// 目录下每个 .old8 必须恰好是入口或依赖资源；辅助模块不会被文件桥接当成测试执行。
    /// </summary>
    [Fact]
    public void Manifest_RegistersEveryOld8File()
    {
        var entryFiles = Manifest.Entries.Select(e => e.File).ToArray();
        var resourcePaths = Manifest.Resources.Select(r => r.Path).ToArray();

        Assert.Equal(entryFiles.Length, entryFiles.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(resourcePaths.Length, resourcePaths.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(entryFiles.Intersect(resourcePaths, StringComparer.Ordinal));

        foreach (var entryFile in entryFiles)
        {
            Assert.True(File.Exists(Path.Combine(SuiteRoot, entryFile)), $"入口文件不存在: {entryFile}");
        }

        foreach (var resourcePath in resourcePaths)
        {
            Assert.True(File.Exists(Path.Combine(SuiteRoot, resourcePath)), $"资源文件不存在: {resourcePath}");
        }

        var discovered = Directory
            .EnumerateFiles(SuiteRoot, "*.old8", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(SuiteRoot, path).Replace('\\', '/'))
            .ToArray();

        var unregistered = discovered
            .Except(entryFiles, StringComparer.Ordinal)
            .Except(resourcePaths, StringComparer.Ordinal)
            .ToArray();

        Assert.True(unregistered.Length == 0,
            $"以下 .old8 未在 manifest.json 登记为入口或资源: {string.Join(", ", unregistered)}");
    }

    /// <summary>
    /// 每个入口声明的依赖必须出现在资源总表，且入口必须覆盖三个执行模式。
    /// </summary>
    [Fact]
    public void Manifest_ResourcesAndModesAreConsistent()
    {
        var resourcePaths = Manifest.Resources.Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
        var declaredModes = new[] { "Interpreter", "Il", "Vm" };

        foreach (var entry in Manifest.Entries)
        {
            foreach (var resource in entry.Resources)
            {
                Assert.Contains(resource, resourcePaths);
            }

            var modes = entry.Modes.ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.True(modes.SetEquals(declaredModes),
                $"入口 {entry.Id} 的模式声明必须覆盖 {string.Join(", ", declaredModes)}，实际: {string.Join(", ", entry.Modes)}");
        }
    }

    /// <summary>
    /// 文件桥接经 ResourceLocator 从仓库工作树 TestFiles 读取清单，不依赖输出目录复制。
    /// </summary>
    [Fact]
    public void Manifest_IsLocatedUnderRepositoryTestFiles()
    {
        Assert.StartsWith(Path.GetFullPath(ResourceLocator.TestFilesRoot), SuiteRoot, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(SuiteRoot, "manifest.json")));
    }

    private static string Escape(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n");
}

/// <summary>
/// CLI 输出归一化：剥离 ANSI 与 IL/VM 计时横幅，并把非零退出的文本诊断解析回结构化诊断，
/// 从而复用与进程内运行完全相同的 ModeExpectation 评估逻辑。
/// </summary>
internal static class CliOutputNormalizer
{
    private static readonly Regex AnsiPattern = new(@"\x1b\[[0-9;]*m", RegexOptions.Compiled);
    private static readonly Regex BannerPattern = new(@"^-{10,}\s*$", RegexOptions.Compiled);
    private static readonly Regex ErrorCodePattern = new(@"\[([A-Z][A-Z0-9_]+)\]", RegexOptions.Compiled);
    private static readonly Regex PositionParenPattern = new(@"(?:位置|错误位置)\s*[:：][^\r\n]*?\((\d+):(\d+)\)", RegexOptions.Compiled);
    private static readonly Regex PositionColonPattern = new(@"(?:位置|错误位置)\s*[:：][^\r\n]*?:(\d+):(\d+)", RegexOptions.Compiled);
    private static readonly Regex PositionSimplePattern = new(@"(?:位置|错误位置)\s*[:：]\s*(\d+):(\d+)", RegexOptions.Compiled);
    private static readonly Regex ErrorTypePattern = new(@"错误类型\s*[:：]\s*([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Compiled);

    // Release 版 CLI 只打印错误码而不打印 错误类型；按共享契约把错误码映射回异常类型。
    private static readonly Dictionary<string, string> ErrorCodeExceptionTypes = new(StringComparer.Ordinal)
    {
        ["SYNTAX_ERROR"] = "SyntaxError",
        ["NAME_ERROR"] = "NameError",
        ["TYPE_ERROR"] = "TypeError",
        ["INDEX_ERROR"] = "IndexError",
        ["KEY_ERROR"] = "KeyError",
        ["ZERO_DIVISION_ERROR"] = "ZeroDivisionError",
        ["VALUE_ERROR"] = "ValueError",
        ["ATTRIBUTE_ERROR"] = "AttributeError",
        ["ASSERTION_ERROR"] = "AssertionError",
        ["RUNTIME_ERROR"] = "RuntimeError",
        ["COMPILER_ERROR"] = "CompilerException",
        ["MODE_UNSUPPORTED_ERROR"] = "ModeUnsupportedError",
        ["ARGUMENT_ERROR"] = "ArgumentError",
        ["INVALID_OPERATION_ERROR"] = "InvalidOperationError"
    };

    public static ModeExecutionResult Normalize(ModeExecutionResult raw)
    {
        if (raw.Status == ExecutionStatus.Succeeded)
        {
            return raw with { Stdout = NormalizeStdout(raw.Stdout) };
        }

        if (raw.Status != ExecutionStatus.LanguageError)
        {
            return raw;
        }

        var text = AnsiPattern.Replace(raw.Stdout + "\n" + raw.Stderr, "");
        var code = ErrorCodePattern.Match(text);
        var position = PositionParenPattern.Match(text);
        if (!position.Success)
        {
            position = PositionColonPattern.Match(text);
        }

        if (!position.Success)
        {
            position = PositionSimplePattern.Match(text);
        }

        var errorType = ErrorTypePattern.Match(text);
        var messageLine = text
            .Split('\n')
            .FirstOrDefault(line => code.Success && line.Contains($"[{code.Groups[1].Value}]", StringComparison.Ordinal))
            ?? text.Trim();

        return raw with
        {
            Diagnostic = new ObservedDiagnostic
            {
                Stage = CliStageDetector.Detect(raw.Stdout, raw.Stderr, raw.Status == ExecutionStatus.Succeeded),
                ExceptionType = errorType.Success
                    ? errorType.Groups[1].Value
                    : code.Success && ErrorCodeExceptionTypes.TryGetValue(code.Groups[1].Value, out var mappedType)
                        ? mappedType
                        : raw.Diagnostic?.ExceptionType ?? "CliNonZeroExit",
                ErrorCode = code.Success ? code.Groups[1].Value : null,
                Message = messageLine.Trim(),
                Line = position.Success ? int.Parse(position.Groups[1].Value) : null,
                Column = position.Success ? int.Parse(position.Groups[2].Value) : null,
                RawExceptionDetail = text
            }
        };
    }

    private static string NormalizeStdout(string raw)
    {
        var text = AnsiPattern.Replace(raw, "");
        var lines = text.Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        List<string> kept = [];
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.StartsWith("[编译信息]", StringComparison.Ordinal))
            {
                continue;
            }

            if (BannerPattern.IsMatch(line) &&
                index + 1 < lines.Count &&
                lines[index + 1].StartsWith("Parser Build Time", StringComparison.Ordinal))
            {
                break;
            }

            kept.Add(line);
        }

        return kept.Count == 0 ? "" : string.Join('\n', kept) + "\n";
    }
}

/// <summary>共享文件契约清单（manifest.json）的读取与 ConformanceCase 构建。</summary>
internal sealed class FileManifestDocument
{
    public int Version { get; set; }
    public List<FileManifestEntry> Entries { get; set; } = [];
    public List<FileManifestResource> Resources { get; set; } = [];

    public static FileManifestDocument Load(string suiteRoot)
    {
        var path = Path.Combine(suiteRoot, "manifest.json");
        var document = JsonSerializer.Deserialize<FileManifestDocument>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document ?? throw new InvalidOperationException($"无法解析共享文件契约清单: {path}");
    }

    public IReadOnlyList<ConformanceCase> BuildCases(string suiteRoot)
    {
        return [.. Entries.Select(entry => BuildCase(suiteRoot, entry))];
    }

    private static ConformanceCase BuildCase(string suiteRoot, FileManifestEntry entry)
    {
        var source = File.ReadAllText(Path.Combine(suiteRoot, entry.File));
        var preparedSource = PrepareSource(source, entry.LastLineErrorMarker);

        Dictionary<string, string> supportFiles = new(StringComparer.Ordinal);
        foreach (var resource in entry.Resources)
        {
            supportFiles[resource] = File.ReadAllText(Path.Combine(suiteRoot, resource));
        }

        Dictionary<ExecutionMode, ModeExpectation> overrides = new();
        foreach (var (modeName, overrideExpectation) in entry.ModeOverrides)
        {
            var mode = Enum.Parse<ExecutionMode>(modeName, ignoreCase: true);
            overrides[mode] = BuildExpectation(entry.Id, overrideExpectation, isOverride: true);
        }

        return new ConformanceCase
        {
            CaseId = entry.Id,
            // 关联了场景的入口计入特性覆盖；其余入口只以自身 ID 执行，不进入覆盖统计。
            FeatureIds = entry.ScenarioIds.Count == 0 ? [entry.Id] : EntryIdsWithPrefix(entry.ScenarioIds, "SYN-"),
            ApiIds = EntryIdsWithPrefix(entry.ScenarioIds, "API-"),
            ScenarioIds = entry.ScenarioIds,
            ScenarioKind = Enum.Parse<ScenarioKind>(entry.Scenario, ignoreCase: true),
            SourceCode = preparedSource,
            FileName = entry.File,
            SupportFiles = supportFiles,
            ObservedFiles = [.. entry.Expectation.ExpectedFiles.Keys],
            CommonExpectation = BuildExpectation(entry.Id, entry.Expectation, isOverride: false),
            ModeOverrides = overrides,
            EnvironmentDependencies = entry.EnvironmentDependencies,
            Timeout = TimeSpan.FromMilliseconds(entry.TimeoutMs ?? 60_000)
        };
    }

    private static string[] EntryIdsWithPrefix(IEnumerable<string> scenarioIds, string prefix) =>
        [.. scenarioIds
            .Select(id => id.Split(':', 2)[0])
            .Where(id => id.StartsWith(prefix, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// 末行 error 标记是测试元数据：替换为空行并保留原始行号，避免标记本身被解析执行。
    /// </summary>
    private static string PrepareSource(string source, bool stripMarker)
    {
        var normalized = source.Replace("\r\n", "\n");
        if (!stripMarker)
        {
            return normalized;
        }

        var lines = normalized.Split('\n').ToList();
        var index = lines.Count - 1;
        while (index >= 0 && lines[index].Length == 0)
        {
            index--;
        }

        if (index >= 0 && Regex.IsMatch(lines[index], @"^\s*(?://\s*)?error\s*$", RegexOptions.IgnoreCase))
        {
            lines[index] = "";
        }

        return string.Join('\n', lines);
    }

    private static ModeExpectation BuildExpectation(string entryId, FileManifestExpectation expectation, bool isOverride)
    {
        if (string.Equals(expectation.Kind, "success", StringComparison.OrdinalIgnoreCase))
        {
            if (isOverride)
            {
                throw new InvalidOperationException($"入口 {entryId} 的 modeOverrides 不支持 success 预期。");
            }

            Func<ModeExecutionResult, string?>? verifier = null;
            if (!string.IsNullOrWhiteSpace(expectation.CompletionMarker))
            {
                var marker = expectation.CompletionMarker;
                verifier = execution => VerifyCompletionMarker(execution.Stdout, marker);
            }

            return ModeExpectation.Success(
                stdout: expectation.Stdout,
                files: expectation.ExpectedFiles,
                differenceDocAnchor: expectation.DifferenceDocAnchor,
                customVerifier: verifier);
        }

        if (string.Equals(expectation.Kind, "error", StringComparison.OrdinalIgnoreCase))
        {
            var stage = Enum.Parse<ExecutionStage>(expectation.Stage ?? "Parse", ignoreCase: true);
            return ModeExpectation.ExpectError(
                stage: stage,
                errorCode: expectation.ErrorCode,
                exceptionTypeName: expectation.ExceptionType,
                messageContains: expectation.MessageContains,
                expectedLine: expectation.Line,
                differenceDocAnchor: expectation.DifferenceDocAnchor);
        }

        if (string.Equals(expectation.Kind, "unsupported", StringComparison.OrdinalIgnoreCase))
        {
            var stage = Enum.Parse<ExecutionStage>(expectation.Stage ?? "Compile", ignoreCase: true);
            return ModeExpectation.ExpectUnsupported(
                stage: stage,
                differenceDocAnchor: expectation.DifferenceDocAnchor
                    ?? throw new InvalidOperationException($"入口 {entryId} 的 unsupported 预期缺少 differenceDocAnchor。"),
                errorCode: expectation.ErrorCode,
                exceptionTypeName: expectation.ExceptionType,
                messageContains: expectation.MessageContains,
                expectedLine: expectation.Line);
        }

        throw new InvalidOperationException($"入口 {entryId} 的 expectation.kind 必须是 success、error 或 unsupported。");
    }

    private static string? VerifyCompletionMarker(string stdout, string marker)
    {
        var lines = stdout.TrimEnd('\n').Split('\n');
        if (lines.Length == 0 || !string.Equals(lines[^1], marker, StringComparison.Ordinal))
        {
            return $"完成标记 '{marker}' 未出现在 stdout 最后一行，实际输出: \"{stdout.Replace("\n", "\\n")}\"";
        }

        var occurrences = lines.Count(line => string.Equals(line, marker, StringComparison.Ordinal));
        return occurrences == 1
            ? null
            : $"完成标记 '{marker}' 应恰好出现 1 次，实际出现 {occurrences} 次。";
    }
}

internal sealed class FileManifestEntry
{
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    public List<string> ScenarioIds { get; set; } = [];
    public List<string> Modes { get; set; } = [];
    public string Scenario { get; set; } = "Normal";
    public List<string> EnvironmentDependencies { get; set; } = [];
    public int? TimeoutMs { get; set; }
    public List<string> Resources { get; set; } = [];
    public bool LastLineErrorMarker { get; set; }
    public FileManifestExpectation Expectation { get; set; } = new();
    public Dictionary<string, FileManifestExpectation> ModeOverrides { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class FileManifestResource
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Note { get; set; } = "";
}

internal sealed class FileManifestExpectation
{
    public string Kind { get; set; } = "success";
    public string? Stdout { get; set; }
    public string? CompletionMarker { get; set; }
    public Dictionary<string, string> ExpectedFiles { get; set; } = new(StringComparer.Ordinal);
    public string? Stage { get; set; }
    public string? ErrorCode { get; set; }
    public string? ExceptionType { get; set; }
    public int? Line { get; set; }
    public List<string> MessageContains { get; set; } = [];
    public string? DifferenceDocAnchor { get; set; }
}
