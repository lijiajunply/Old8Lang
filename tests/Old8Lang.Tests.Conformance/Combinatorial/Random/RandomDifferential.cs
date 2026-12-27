namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>一次随机对比中某个模式的失败。</summary>
/// <param name="Seed">重现用的种子。</param>
/// <param name="Mode">失败的模式。</param>
/// <param name="KnownDefects">触及的已登记缺陷；为空表示新问题。</param>
/// <param name="Program">新问题为缩小后的程序，已知缺陷为原程序。</param>
/// <param name="Expected">预期输出。</param>
/// <param name="Actual">实际输出或错误。</param>
internal sealed record RandomFailure(
    int Seed, ExecutionMode Mode, IReadOnlyList<string> KnownDefects, RandomProgram Program, string Expected, string Actual);

/// <summary>随机程序的多模式对比：预期由 <see cref="ProgramEvaluator"/> 给出，不以任何模式为准。</summary>
internal sealed class RandomDifferential(
    IReadOnlyList<ExecutionMode> modes,
    Func<RandomProgram, ExecutionMode, string> observe,
    IReadOnlyDictionary<string, ExecutionMode[]>? violators = null)
{
    /// <summary>已登记缺陷在哪些模式中出现。缺陷修复后从这里移除，否则它会继续掩盖同类失败。</summary>
    private static readonly IReadOnlyDictionary<string, ExecutionMode[]> Violators = new Dictionary<string, ExecutionMode[]>
    {
        [ProgramEvaluator.Overflow] = [], // CMD-025 已修复
        [ProgramEvaluator.LogicPrecedence] = [.. Enum.GetValues<ExecutionMode>()],
        [ProgramEvaluator.LiteralIndex] = [.. Enum.GetValues<ExecutionMode>()]
    };

    private readonly IReadOnlyDictionary<string, ExecutionMode[]> _violators = violators ?? Violators;

    public IReadOnlyList<RandomFailure> Run(int seed)
    {
        var program = ProgramGenerator.Generate(seed);
        var expectation = ProgramEvaluator.Evaluate(program)!;
        List<RandomFailure> failures = [];
        foreach (var mode in modes)
        {
            if (observe(program, mode) is var actual && actual == expectation.Output)
            {
                continue;
            }

            string[] known = [.. KnownDefects(expectation, mode)];
            if (known.Length > 0)
            {
                failures.Add(new RandomFailure(seed, mode, known, program, expectation.Output, actual));
                continue;
            }

            var smallest = ProgramShrinker.Shrink(program, candidate => IsNewFailure(candidate, mode));
            failures.Add(new RandomFailure(seed, mode, [], smallest,
                ProgramEvaluator.Evaluate(smallest)!.Output, observe(smallest, mode)));
        }

        return failures;
    }

    /// <summary>缩小时不能滑向已登记的缺陷。</summary>
    private bool IsNewFailure(RandomProgram program, ExecutionMode mode)
    {
        var expectation = ProgramEvaluator.Evaluate(program)!;
        return !KnownDefects(expectation, mode).Any() && observe(program, mode) != expectation.Output;
    }

    private IEnumerable<string> KnownDefects(Expectation expectation, ExecutionMode mode) =>
        expectation.Hazards.Where(hazard => _violators[hazard].Contains(mode)).Order(StringComparer.Ordinal);

    /// <summary>用真实后端执行；失败时返回错误码与消息，供比较和诊断。</summary>
    public static RandomDifferential ForBackends(IReadOnlyDictionary<ExecutionMode, IBackendAdapter> adapters) =>
        new([.. adapters.Keys], (program, mode) =>
        {
            var result = adapters[mode].Execute(new ConformanceCase
            {
                CaseId = "RANDOM",
                FeatureIds = ["RANDOM"],
                ScenarioKind = ScenarioKind.Normal,
                SourceCode = program.Render(),
                CommonExpectation = ModeExpectation.Success("")
            });
            return result.Status == ExecutionStatus.Succeeded
                ? result.Stdout
                : $"{result.Stdout}<{result.Status} {result.Diagnostic?.ErrorCode}: {result.Diagnostic?.Message}>";
        });

    /// <summary>写入重现信息，返回文件路径。</summary>
    public static string WriteArtifact(RandomFailure failure, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"seed-{failure.Seed}-{failure.Mode}.old8");
        static string Comment(string text) => string.Join('\n', text.TrimEnd('\n').Split('\n').Select(line => "//   " + line));
        File.WriteAllText(path, $"""
            // 随机对比失败，已缩小。重现：O8_RANDOM_SEED={failure.Seed} O8_RANDOM_COUNT=1
            // 模式：{failure.Mode}
            // 预期：
            {Comment(failure.Expected)}
            // 实际：
            {Comment(failure.Actual)}
            {failure.Program.Render()}

            """);
        return path;
    }
}
