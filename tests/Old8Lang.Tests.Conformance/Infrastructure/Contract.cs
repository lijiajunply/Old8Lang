using System.Text.RegularExpressions;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 新语法与 API 行为用例的统一入口。默认执行解释器、IL、VM 与 VM 字节码往返；
/// 用例放进公开静态的 <c>Cases</c> 集合，经 <see cref="ConformanceHarness.Verify"/> 执行。
/// </summary>
public static class Contract
{
    /// <summary>正常例：输出必须逐字一致。</summary>
    /// <param name="caseId">用例编号，全套件唯一。</param>
    /// <param name="scenarioId">覆盖的场景，格式为 <c>入口:维度</c>，如 <c>SYN-OP-013:normal</c>。</param>
    /// <param name="source">Old8Lang 源码。</param>
    /// <param name="output">预期输出；末尾换行可省略。</param>
    public static ConformanceCase Ok(string caseId, string scenarioId, string source, string output)
    {
        var expected = output.ReplaceLineEndings("\n");
        return ConformanceCase.CreateContract(caseId, scenarioId, ScenarioKind.Normal, source,
            ModeExpectation.Success(stdout: expected.EndsWith('\n') ? expected : expected + "\n"));
    }

    /// <summary>负例：错误码、行号与阶段都必须一致。各模式阶段不同时用 <see cref="ConformanceCase.StageIn"/> 声明。</summary>
    /// <param name="caseId">用例编号，全套件唯一。</param>
    /// <param name="scenarioId">覆盖的场景，格式为 <c>入口:维度</c>。</param>
    /// <param name="source">Old8Lang 源码。</param>
    /// <param name="code">错误码，如 <c>TYPE_ERROR</c>。</param>
    /// <param name="line">报错行号，从 1 开始。</param>
    /// <param name="stage">报错阶段，默认为执行期。</param>
    public static ConformanceCase Error(string caseId, string scenarioId, string source, string code, int line,
        ExecutionStage stage = ExecutionStage.Execute) =>
        ConformanceCase.CreateContract(caseId, scenarioId, ScenarioKind.Error, source,
            ModeExpectation.ExpectError(stage, errorCode: code, expectedLine: line));

    /// <summary>
    /// 待裁定：正确行为尚未确定，只记录各模式的当前输出，不断言谁对。输出变化时失败；单独计数，不算覆盖。
    /// 其他模式的输出用 <see cref="ConformanceCase.ObservedIn"/> 声明。
    /// </summary>
    /// <param name="caseId">用例编号，全套件唯一。</param>
    /// <param name="scenarioId">相关场景，格式为 <c>入口:维度</c>。</param>
    /// <param name="source">Old8Lang 源码。</param>
    /// <param name="question">需要维护者回答的问题。</param>
    /// <param name="output">当前输出。</param>
    public static ConformanceCase Undecided(string caseId, string scenarioId, string source, string question,
        string output) =>
        ConformanceCase.CreateUndecided(Ok(caseId, scenarioId, source, output), question);
}

public sealed partial record ConformanceCase
{
    /// <summary>由 <see cref="Contract"/> 创建，执行前按契约入口规则校验；<c>with</c> 修改后仍然有效。</summary>
    public bool IsContract { get; private init; }

    /// <summary>不执行字节码往返的理由。</summary>
    public string? RoundTripExemption { get; private init; }

    /// <summary>按模式登记的缺陷编号；其余模式仍须通过。</summary>
    public IReadOnlyDictionary<ExecutionMode, string> DefectsByMode { get; private init; } =
        new Dictionary<ExecutionMode, string>();

    public IReadOnlyList<ExecutionMode> KnownDefectModes => [.. DefectsByMode.Keys];

    /// <summary>等待清洁基线的模式及对应缺陷编号，见 <see cref="AwaitVm"/>。</summary>
    public IReadOnlyDictionary<ExecutionMode, string> AwaitingByMode { get; private init; } =
        new Dictionary<ExecutionMode, string>();

    /// <summary>追加在脚本路径之后的命令行参数，只对独立进程执行有效。</summary>
    public IReadOnlyList<string> CliArguments { get; private init; } = [];

    /// <summary>待裁定的问题；非空时用例只记录现状。</summary>
    public string? OpenQuestion { get; private init; }

    internal static ConformanceCase CreateContract(string caseId, string scenarioId, ScenarioKind kind,
        string source, ModeExpectation expectation)
    {
        var entryId = scenarioId.Split(':', 2)[0];
        var isApi = entryId.StartsWith("API-", StringComparison.Ordinal);
        return new ConformanceCase
        {
            CaseId = caseId,
            FeatureIds = isApi ? [] : [entryId],
            ApiIds = isApi ? [entryId] : [],
            ScenarioIds = [scenarioId],
            ScenarioKind = kind,
            SourceCode = source,
            CommonExpectation = expectation,
            IncludeVmRoundTrip = true,
            IsContract = true
        };
    }

    /// <summary>同一段程序还覆盖的其他场景；每一项都须由断言的输出证明。</summary>
    public ConformanceCase Also(params string[] scenarioIds)
    {
        string[] scenarios = [.. ScenarioIds, .. scenarioIds];
        string[] entries = [.. scenarios.Select(s => s.Split(':', 2)[0]).Distinct()];
        return this with
        {
            ScenarioIds = scenarios,
            FeatureIds = [.. entries.Where(id => !id.StartsWith("API-", StringComparison.Ordinal))],
            ApiIds = [.. entries.Where(id => id.StartsWith("API-", StringComparison.Ordinal))]
        };
    }

    /// <summary>
    /// 登记已知缺陷：预期仍写正确行为，只有列出的模式可以失败，且失败表现须与
    /// <c>known-defects.json</c> 的 <c>conformanceEntries</c> 一致。列出 VM 时包含字节码往返。
    /// 不同模式违反原因不同时可多次调用。
    /// </summary>
    public ConformanceCase KnownDefect(string defectId, ExecutionMode mode, params ExecutionMode[] otherModes)
    {
        var defects = new Dictionary<ExecutionMode, string>(DefectsByMode);
        foreach (var item in (ExecutionMode[])[mode, .. otherModes])
        {
            defects[item] = defectId;
        }

        return this with { KnownDefectLink = KnownDefectLink ?? defectId, DefectsByMode = defects };
    }

    /// <summary>
    /// VM 与字节码往返违反契约，但 VM 分层任务尚未合入，失败表现还会变化，暂不能登记到 known-defects.json。
    /// 两种模式照常执行并留下证据，但不影响用例结论；对应场景仍计为缺口，严格档失败。
    /// VM 合入后改为 <see cref="KnownDefect"/>，并删除本方法。
    /// </summary>
    public ConformanceCase AwaitVm(string defectId) => Await(defectId, ExecutionMode.Vm, ExecutionMode.VmRoundTrip);

    /// <summary>同 <see cref="AwaitVm"/>，但只有字节码往返违反契约，VM 直接执行仍须通过。</summary>
    public ConformanceCase AwaitRoundTrip(string defectId) => Await(defectId, ExecutionMode.VmRoundTrip);

    private ConformanceCase Await(string defectId, params ExecutionMode[] modes) => this with
    {
        AwaitingByMode = new Dictionary<ExecutionMode, string>(modes.ToDictionary(m => m, _ => defectId))
    };

    public bool IsAwaitingIn(ExecutionMode mode) => AwaitingByMode.ContainsKey(mode);

    internal static ConformanceCase CreateUndecided(ConformanceCase caseDef, string question) =>
        caseDef with { OpenQuestion = question };

    /// <summary>待裁定用例中，某模式的当前表现与共同记录不同。</summary>
    public ConformanceCase ObservedIn(ExecutionMode mode, ModeExpectation current)
    {
        if (OpenQuestion is null)
        {
            throw new InvalidOperationException($"用例 '{CaseId}' 不是待裁定用例，不能记录各模式的现状。");
        }

        return this with
        {
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>(ModeOverrides)
            {
                [mode] = current with { DifferenceDocAnchor = $"待裁定: {OpenQuestion}" }
            }
        };
    }

    /// <summary>用命令行程序在独立进程中执行，可附加参数（如 <c>-D FLAG</c>）；也用于可能终止进程的程序。</summary>
    public ConformanceCase ThroughCli(params string[] arguments) => this with
    {
        IsolationLevel = IsolationLevel.OutOfProcess,
        Timeout = TimeSpan.FromSeconds(30),
        CliArguments = arguments
    };

    /// <summary>关闭字节码往返，须写明理由。</summary>
    public ConformanceCase WithoutRoundTrip(string reason) =>
        this with { IncludeVmRoundTrip = false, RoundTripExemption = reason };

    /// <summary>新语法开发期：按 语法 → 解释 → IL → VM 推进，前一级失败则后续标为 Blocked。</summary>
    public ConformanceCase Staged() => this with { Policy = ExecutionPolicy.StagedGate };

    /// <summary>声明某模式在其他阶段报同一错误；错误码和行号不变，须引用文档位置。</summary>
    public ConformanceCase StageIn(ExecutionMode mode, ExecutionStage stage, string docAnchor)
    {
        var error = CommonExpectation.Error ??
                    throw new InvalidOperationException($"用例 '{CaseId}' 不是负例，不能声明报错阶段。");
        return this with
        {
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>(ModeOverrides)
            {
                [mode] = CommonExpectation with
                {
                    Error = error with { ExpectedStage = stage },
                    DifferenceDocAnchor = docAnchor
                }
            }
        };
    }

    public bool IsKnownDefectIn(ExecutionMode mode) =>
        DefectsByMode.ContainsKey(mode) ||
        (mode == ExecutionMode.VmRoundTrip && DefectsByMode.ContainsKey(ExecutionMode.Vm));

    /// <summary>该模式适用的缺陷编号；按模式登记时，未列出的模式没有编号，按普通用例判定。</summary>
    public string? DefectLinkFor(ExecutionMode mode)
    {
        if (DefectsByMode.Count == 0)
        {
            return string.IsNullOrWhiteSpace(KnownDefectLink) ? null : KnownDefectLink;
        }

        return DefectsByMode.TryGetValue(mode, out var own) ? own
            : mode == ExecutionMode.VmRoundTrip ? DefectsByMode.GetValueOrDefault(ExecutionMode.Vm)
            : null;
    }
}

/// <summary>契约入口规则，由 <see cref="CaseValidator"/> 在执行前检查。</summary>
internal static partial class ContractRules
{
    private const int MinReasonLength = 12;

    public static void Validate(ConformanceCase caseDef, List<string> errors)
    {
        if (caseDef.KnownDefectModes.Count > 0)
        {
            ValidateKnownDefect(caseDef, errors);
        }

        if (caseDef.AwaitingByMode.Count > 0)
        {
            ValidateAwaiting(caseDef, errors);
        }

        if (!caseDef.IsContract)
        {
            return;
        }

        var id = caseDef.CaseId;
        string[] entries = [.. caseDef.FeatureIds, .. caseDef.ApiIds];
        if (caseDef.ScenarioIds.Count == 0 ||
            !caseDef.ScenarioIds.All(s => ScenarioPattern().IsMatch(s) && entries.Contains(s.Split(':')[0])))
        {
            errors.Add($"用例 '{id}' 的场景须写成“入口:维度”，且入口与 FeatureIds / ApiIds 一致。");
        }

        if (!string.IsNullOrWhiteSpace(caseDef.KnownDefectLink) && caseDef.KnownDefectModes.Count == 0)
        {
            errors.Add($"用例 '{id}' 的已知缺陷须用 KnownDefect 列出违反的模式。");
        }

        if (caseDef.ModesOverride is not null)
        {
            errors.Add($"用例 '{id}' 不得缩减执行模式；模式差异用 ModeOverrides 声明。");
        }

        var hasReason = caseDef.RoundTripExemption?.Trim().Length >= MinReasonLength;
        if (caseDef.IncludeVmRoundTrip == hasReason)
        {
            errors.Add($"用例 '{id}' 默认包含字节码往返；关闭时须用 WithoutRoundTrip 写明理由（不少于 {MinReasonLength} 字）。");
        }

        if (caseDef.OpenQuestion is { } question &&
            (question.Trim().Length < MinReasonLength || caseDef.KnownDefectModes.Count > 0))
        {
            errors.Add($"用例 '{id}' 待裁定时须写明问题（不少于 {MinReasonLength} 字），且不能同时登记缺陷。");
        }

        var lineCount = caseDef.SourceCode.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Length;
        foreach (var expectation in caseDef.ModeOverrides.Values.Prepend(caseDef.CommonExpectation))
        {
            if (expectation.OutcomeKind == ExpectedOutcomeKind.Success)
            {
                if (string.IsNullOrWhiteSpace(expectation.ExpectedStdout))
                {
                    errors.Add($"用例 '{id}' 须断言非空输出。");
                }

                continue;
            }

            if (!ErrorCodePattern().IsMatch(expectation.Error?.ErrorCode ?? ""))
            {
                errors.Add($"用例 '{id}' 的负例须写明错误码（如 TYPE_ERROR）。");
            }

            if (expectation.Error?.ExpectedLine is not { } line || line < 1 || line > lineCount)
            {
                errors.Add($"用例 '{id}' 的负例须写明源码范围内的行号（1–{lineCount}）。");
            }
        }
    }

    private static void ValidateKnownDefect(ConformanceCase caseDef, List<string> errors)
    {
        var id = caseDef.CaseId;
        if (!DefectIdPattern().IsMatch(caseDef.KnownDefectLink ?? "") ||
            !caseDef.DefectsByMode.Values.All(DefectIdPattern().IsMatch))
        {
            errors.Add($"用例 '{id}' 的缺陷编号格式应为 CMD-001。");
        }

        if (caseDef.KnownDefectModes.Except(caseDef.GetTargetModes()).Any())
        {
            errors.Add($"用例 '{id}' 登记了未执行的缺陷模式。");
        }

        if (caseDef.Policy == ExecutionPolicy.StagedGate)
        {
            errors.Add($"用例 '{id}' 不能同时使用逐级门禁和已知缺陷：前一级失败会使后续模式没有证据。");
        }
    }

    private static void ValidateAwaiting(ConformanceCase caseDef, List<string> errors)
    {
        var id = caseDef.CaseId;
        if (!caseDef.AwaitingByMode.Values.All(DefectIdPattern().IsMatch))
        {
            errors.Add($"用例 '{id}' 的缺陷编号格式应为 CMD-001。");
        }

        if (!caseDef.IsContract || caseDef.AwaitingByMode.Keys.Except(caseDef.GetTargetModes()).Any() ||
            caseDef.AwaitingByMode.Keys.Any(caseDef.IsKnownDefectIn) || caseDef.Policy == ExecutionPolicy.StagedGate)
        {
            errors.Add($"用例 '{id}' 的 AwaitVm / AwaitRoundTrip 只用于 Contract 用例中实际执行、未登记缺陷的模式，且不能与逐级门禁同用。");
        }
    }

    [GeneratedRegex(@"\A[A-Z]+(?:-[A-Z]+)*-\d+:[a-z0-9_]+\z")]
    private static partial Regex ScenarioPattern();

    [GeneratedRegex(@"\A[A-Z][A-Z0-9_]*\z")]
    private static partial Regex ErrorCodePattern();

    [GeneratedRegex(@"\A[A-Z]+-\d+\z")]
    private static partial Regex DefectIdPattern();
}
