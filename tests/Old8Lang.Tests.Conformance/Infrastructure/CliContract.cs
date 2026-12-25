using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 命令行契约：在独立进程中依次运行真实的 Old8Lang.App，逐步核对退出码、标准输出、标准错误和产物文件。
/// 用于执行模式契约表达不了的内容：命令行参数，以及只能经 <c>check</c> 命令观察的规约导出。
/// 放进公开静态的 <c>Cases</c> 集合，经 <see cref="VerifyAsync"/> 执行；证据的模式记为 <see cref="Mode"/>。
/// </summary>
public sealed partial record CliContract(string CaseId, params CliStep[] Steps)
{
    public const string Mode = "Cli";

    /// <summary>覆盖的场景，格式为 <c>入口:维度</c>。</summary>
    public required IReadOnlyList<string> ScenarioIds { get; init; }

    /// <summary>运行前写入工作目录的文件，键为相对路径。</summary>
    public IReadOnlyDictionary<string, string> Files { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<string> EntryIds => [.. ScenarioIds.Select(s => s.Split(':', 2)[0]).Distinct()];

    public string[] AssertionIds =>
        [.. Steps.SelectMany((step, i) => step.AssertionNames.Select(name => $"step{i + 1}.{name}"))];

    /// <summary>执行全部步骤并写入证据；任何一项不符都失败。</summary>
    public async Task VerifyAsync()
    {
        Assert.Equal([], Validate());
        var directory = Directory.CreateTempSubdirectory("old8-cli-").FullName;
        var assertions = new List<AssertionResult>();
        var started = DateTime.UtcNow;
        try
        {
            foreach (var (name, content) in Files)
            {
                var path = Path.Combine(directory, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, content.ReplaceLineEndings("\n"));
            }

            for (var i = 0; i < Steps.Length; i++)
            {
                assertions.AddRange(await Steps[i].RunAsync(directory, $"step{i + 1}"));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        EvidenceRecorder.RecordCli(this, assertions, DateTime.UtcNow - started);
        var failures = string.Join("\n", assertions.Where(a => a.Status != AssertionStatus.Passed).Select(a => a.Detail));
        if (failures.Length > 0)
        {
            Assert.Fail($"命令行契约 {CaseId} 未通过：\n{failures}");
        }
    }

    /// <summary>执行前检查：场景须属于命令行，且声明的维度确实由步骤验证。</summary>
    public IReadOnlyList<string> Validate()
    {
        List<string> errors = [];
        if (ScenarioIds.Count == 0 || !ScenarioIds.All(ScenarioPattern().IsMatch))
        {
            errors.Add($"{CaseId}: 场景须为 API-CLI 条目，或语法条目的 static_check_export；执行模式的行为用 Contract 编写。");
        }

        if (Steps.Length == 0 || Steps.Any(s => s.Stdout.Count == 0 && s.ExactStdout is null))
        {
            errors.Add($"{CaseId}: 每一步都须断言标准输出，不能只看退出码。");
        }

        if (ScenarioIds.Any(s => s.EndsWith(":arg_validation_negative", StringComparison.Ordinal)) &&
            Steps.All(s => s.ExitCode == 0))
        {
            errors.Add($"{CaseId}: 参数校验须包含以非零退出码结束的步骤。");
        }

        if (ScenarioIds.Any(s => s.EndsWith(":exit_code", StringComparison.Ordinal)) &&
            Steps.Select(s => s.ExitCode == 0).Distinct().Count() < 2)
        {
            errors.Add($"{CaseId}: 退出码须同时验证成功和失败。");
        }

        return errors;
    }

    public static IEnumerable<object[]> Rows(IReadOnlyList<CliContract> cases) => cases.Select(c => new object[] { c.CaseId, c });

    [GeneratedRegex(@"\A(?:API-CLI-\d+:[a-z0-9_]+|SYN-[A-Z]+-\d+:static_check_export)\z")]
    private static partial Regex ScenarioPattern();
}

/// <summary>一次命令行调用及其预期。标准错误默认须为空。</summary>
public sealed partial record CliStep(int ExitCode, params string[] Arguments)
{
    /// <summary>运行工作目录中的 .NET 程序集，而不是 Old8Lang.App。</summary>
    public string? Assembly { get; init; }

    public string StandardInput { get; init; } = "";

    /// <summary>标准输出中须依次出现的片段。</summary>
    public IReadOnlyList<string> Stdout { get; init; } = [];

    /// <summary>标准输出须逐字一致。</summary>
    public string? ExactStdout { get; init; }

    /// <summary>标准输出中不得出现的片段。</summary>
    public IReadOnlyList<string> NotInStdout { get; init; } = [];

    /// <summary>标准错误须逐字一致。</summary>
    public string Stderr { get; init; } = "";

    /// <summary>运行后须存在的文件；值为 null 时只要求非空，否则内容须一致（.json 按结构比较）。</summary>
    public IReadOnlyDictionary<string, string?> Produces { get; init; } = new Dictionary<string, string?>();

    /// <summary>运行后不得存在的文件。</summary>
    public IReadOnlyList<string> Absent { get; init; } = [];

    internal IEnumerable<string> AssertionNames =>
        Produces.Count + Absent.Count > 0 ? ["exit_code", "stdout", "stderr", "files"] : ["exit_code", "stdout", "stderr"];

    internal async Task<IReadOnlyList<AssertionResult>> RunAsync(string directory, string prefix)
    {
        var home = Path.Combine(directory, ".home");
        Directory.CreateDirectory(home);
        var program = Assembly is null ? BuildArtifactLocator.AppAssemblyPath : Path.Combine(directory, Assembly);
        var result = await ProcessRunner.RunAsync("dotnet", [program, .. Arguments], directory, StandardInput,
            TimeSpan.FromSeconds(60), new Dictionary<string, string?>
            {
                // 不读写用户目录，也不访问网络。
                ["HOME"] = home,
                ["USERPROFILE"] = home,
                ["O8_IL_CACHE_DIR"] = Path.Combine(home, "il-cache"),
                ["OLD8LANG_TEMPLATES_HOME"] = Path.Combine(home, "templates"),
                ["OLD8LANG_REGISTRY"] = "http://127.0.0.1:9",
                ["OLD8LANG_API_KEY"] = null,
                ["OLD8_ENV"] = null
            });
        var stdout = Normalize(result.StandardOutput);
        var stderr = Normalize(result.StandardError);
        var command = $"[{prefix}] {Assembly ?? "Old8Lang.App"} {string.Join(' ', Arguments)}";

        AssertionResult Check(string name, string expected, string actual, string? problem) => new()
        {
            AssertionId = $"{prefix}.{name}",
            Status = problem is null ? AssertionStatus.Passed : AssertionStatus.Failed,
            Stage = ExecutionStage.Observe,
            Expected = expected,
            Actual = actual,
            Detail = problem is null ? null : $"{command}: {problem}\n--- stdout ---\n{stdout}--- stderr ---\n{stderr}"
        };

        List<AssertionResult> results =
        [
            Check("exit_code", $"{ExitCode}", result.TimedOut ? "超时" : $"{result.ExitCode}",
                result.TimedOut || result.ExitCode != ExitCode ? $"退出码应为 {ExitCode}，实际为 {(result.TimedOut ? "超时" : result.ExitCode)}" : null),
            Check("stdout", ExactStdout ?? string.Join(" … ", Stdout), stdout, StdoutProblem(stdout)),
            Check("stderr", Stderr, stderr, stderr == Stderr ? null : "标准错误不符")
        ];
        if (Produces.Count + Absent.Count > 0)
        {
            var problems = string.Join("；", FileProblems(directory));
            results.Add(Check("files", string.Join(", ", Produces.Keys.Concat(Absent.Select(f => $"无 {f}"))), problems,
                problems.Length == 0 ? null : problems));
        }

        return results;
    }

    internal string? StdoutProblem(string stdout)
    {
        if (ExactStdout is not null && stdout != ExactStdout)
        {
            return "标准输出不符";
        }

        var position = 0;
        foreach (var fragment in Stdout)
        {
            var found = stdout.IndexOf(fragment, position, StringComparison.Ordinal);
            if (found < 0)
            {
                return $"标准输出缺少“{fragment}”，或顺序不符";
            }

            position = found + fragment.Length;
        }

        return NotInStdout.FirstOrDefault(f => stdout.Contains(f, StringComparison.Ordinal)) is { } unexpected
            ? $"标准输出不应出现“{unexpected}”"
            : null;
    }

    internal IEnumerable<string> FileProblems(string directory)
    {
        foreach (var (name, expected) in Produces)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                yield return $"{name} 不存在或为空";
            }
            else if (expected is not null && !SameContent(name, expected, File.ReadAllText(path)))
            {
                yield return $"{name} 内容不符：{File.ReadAllText(path)}";
            }
        }

        foreach (var name in Absent.Where(name => File.Exists(Path.Combine(directory, name))))
        {
            yield return $"{name} 不应存在";
        }
    }

    private static bool SameContent(string name, string expected, string actual) =>
        name.EndsWith(".json", StringComparison.Ordinal)
            ? JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual))
            : expected.ReplaceLineEndings("\n") == actual.ReplaceLineEndings("\n");

    private static string Normalize(string text) => AnsiPattern().Replace(text, "").ReplaceLineEndings("\n");

    [GeneratedRegex(@"\x1b\[[0-9;]*m")]
    private static partial Regex AnsiPattern();
}
