namespace Old8Lang.Tests.TestInfrastructure;

/// <summary>
/// 契约用例统一运行器：执行配置校验、环境探测、三模式运行、独立预期评估与跨模式差分比较。
/// </summary>
public sealed class ConformanceRunner
{
    private readonly IReadOnlyDictionary<ExecutionMode, IBackendAdapter> _adapters;
    private readonly ISyntaxGateChecker _syntaxGateChecker;
    private readonly IEnvironmentProbe _environmentProbe;
    private readonly CatalogRegistry? _catalog;

    public ConformanceRunner(
        IReadOnlyDictionary<ExecutionMode, IBackendAdapter>? adapters = null,
        ISyntaxGateChecker? syntaxGateChecker = null,
        IEnvironmentProbe? environmentProbe = null,
        CatalogRegistry? catalog = null)
    {
        _adapters = adapters ?? CreateDefaultAdapters();
        _syntaxGateChecker = syntaxGateChecker ?? DefaultSyntaxGateChecker.Instance;
        _environmentProbe = environmentProbe ?? DefaultEnvironmentProbe.Instance;
        _catalog = catalog;
    }

    public static ConformanceRunner Default { get; } = new(catalog: CatalogRegistry.Default);

    public static IReadOnlyDictionary<ExecutionMode, IBackendAdapter> CreateDefaultAdapters() =>
        new Dictionary<ExecutionMode, IBackendAdapter>
        {
            [ExecutionMode.Interpreter] = new InterpreterAdapter(),
            [ExecutionMode.Il] = new IlAdapter(),
            [ExecutionMode.Vm] = new VmAdapter(roundTripBytecode: false),
            [ExecutionMode.VmRoundTrip] = new VmAdapter(roundTripBytecode: true)
        };

    public ConformanceReport Run(ConformanceCase caseDef)
    {
        var configErrors = CaseValidator.Validate(caseDef, _catalog);
        if (configErrors.Count > 0)
        {
            throw new InvalidOperationException(
                $"ConformanceCase 配置校验失败 ({caseDef.CaseId}):\n- " + string.Join("\n- ", configErrors));
        }

        // 1. 环境依赖探测：缺失时单列 SkippedEnvironment，不计入通过率
        var missingDeps = caseDef.EnvironmentDependencies
            .Where(dep => !_environmentProbe.IsAvailable(dep))
            .ToArray();

        if (missingDeps.Length > 0)
        {
            var skippedResults = caseDef.GetTargetModes()
                .Select(mode => new ModeEvaluationResult
                {
                    Mode = mode,
                    Expectation = caseDef.GetExpectationFor(mode),
                    Passed = false,
                    FailureReasons = [$"缺少环境依赖: {string.Join(", ", missingDeps)}"],
                    Execution = new ModeExecutionResult
                    {
                        CaseId = caseDef.CaseId,
                        Mode = mode,
                        Status = ExecutionStatus.SkippedEnvironment,
                        ActualStage = ExecutionStage.Prepare,
                        Note = $"SkippedEnvironment: missing {string.Join(", ", missingDeps)}"
                    }
                })
                .ToArray();

            return new ConformanceReport
            {
                Case = caseDef,
                ModeResults = skippedResults,
                Discrepancies = [],
                MissingEnvironmentDependencies = missingDeps
            };
        }

        // 2. 按策略执行各模式
        var targetModes = caseDef.GetTargetModes();
        List<ModeEvaluationResult> modeResults = [];

        if (caseDef.Policy == ExecutionPolicy.StagedGate)
        {
            ExecuteStagedGate(caseDef, targetModes, modeResults);
        }
        else
        {
            ExecuteFullRegression(caseDef, targetModes, modeResults);
        }

        // 3. 共同契约模式之间的跨模式差分比较（第二道防线）
        var discrepancies = CompareCommonContractModes(caseDef, modeResults);

        return new ConformanceReport
        {
            Case = caseDef,
            ModeResults = modeResults,
            Discrepancies = discrepancies
        };
    }

    private void ExecuteFullRegression(
        ConformanceCase caseDef,
        IReadOnlyList<ExecutionMode> targetModes,
        List<ModeEvaluationResult> modeResults)
    {
        foreach (var mode in targetModes)
        {
            var adapter = ResolveAdapter(mode);
            var execution = adapter.Execute(caseDef);
            var expectation = caseDef.GetExpectationFor(mode);
            modeResults.Add(EvaluateSingleMode(mode, execution, expectation));
        }
    }

    private void ExecuteStagedGate(
        ConformanceCase caseDef,
        IReadOnlyList<ExecutionMode> targetModes,
        List<ModeEvaluationResult> modeResults)
    {
        // 门禁第 0 级：如果共同预期不是 Parse 阶段错误，先检查语法是否合法
        var expectsParseError = caseDef.CommonExpectation.OutcomeKind is ExpectedOutcomeKind.Error &&
                                caseDef.CommonExpectation.Error?.ExpectedStage == ExecutionStage.Parse;

        if (!expectsParseError)
        {
            var syntaxDiag = _syntaxGateChecker.CheckSyntax(caseDef);
            if (syntaxDiag is not null)
            {
                foreach (var mode in targetModes)
                {
                    modeResults.Add(CreateBlockedResult(
                        caseDef,
                        mode,
                        $"语法门禁失败（{syntaxDiag.ExceptionType}: {syntaxDiag.Message}），后续模式已阻断。"));
                }

                return;
            }
        }

        // 门禁第 1~N 级：解释 → IL → VM，前一级未通过则后续模式标为 Blocked
        string? blockerReason = null;
        foreach (var mode in targetModes)
        {
            if (blockerReason is not null)
            {
                modeResults.Add(CreateBlockedResult(caseDef, mode, blockerReason));
                continue;
            }

            var adapter = ResolveAdapter(mode);
            var execution = adapter.Execute(caseDef);
            var expectation = caseDef.GetExpectationFor(mode);
            var evaluation = EvaluateSingleMode(mode, execution, expectation);
            modeResults.Add(evaluation);

            if (!evaluation.Passed)
            {
                blockerReason = $"前级门禁 {mode} 未通过（{string.Join("; ", evaluation.FailureReasons)}），后续模式已阻断。";
            }
        }
    }

    private IBackendAdapter ResolveAdapter(ExecutionMode mode)
    {
        if (!_adapters.TryGetValue(mode, out var adapter))
        {
            throw new InvalidOperationException($"未注册模式 {mode} 的运行适配器。");
        }

        return adapter;
    }

    private static ModeEvaluationResult CreateBlockedResult(
        ConformanceCase caseDef,
        ExecutionMode mode,
        string reason) => new()
        {
            Mode = mode,
            Expectation = caseDef.GetExpectationFor(mode),
            Passed = false,
            FailureReasons = [reason],
            Execution = new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Blocked,
                ActualStage = ExecutionStage.Prepare,
                Note = reason
            }
        };

    internal static ModeEvaluationResult EvaluateSingleMode(
        ExecutionMode mode,
        ModeExecutionResult execution,
        ModeExpectation expectation)
    {
        List<string> failures = [];

        if (!execution.CleanupSucceeded)
        {
            failures.Add($"临时目录未成功清理: {execution.TempDirectoryPath}");
        }

        switch (expectation.OutcomeKind)
        {
            case ExpectedOutcomeKind.Success:
                EvaluateSuccess(execution, expectation, failures);
                break;

            case ExpectedOutcomeKind.Error:
                EvaluateExpectedError(execution, expectation, isUnsupported: false, failures);
                break;

            case ExpectedOutcomeKind.Unsupported:
                EvaluateExpectedError(execution, expectation, isUnsupported: true, failures);
                break;
        }

        return new ModeEvaluationResult
        {
            Mode = mode,
            Execution = execution,
            Expectation = expectation,
            Passed = failures.Count == 0,
            FailureReasons = failures
        };
    }

    private static void EvaluateSuccess(
        ModeExecutionResult execution,
        ModeExpectation expectation,
        List<string> failures)
    {
        if (execution.Status != ExecutionStatus.Succeeded)
        {
            var diagSummary = execution.Diagnostic is { } d
                ? $"{d.ExceptionType} (Code={d.ErrorCode ?? "<none>"}): {d.Message}"
                : execution.Note ?? "<no diagnostic>";
            failures.Add($"预期成功，但实际状态为 {execution.Status}（阶段 {execution.ActualStage}）: {diagSummary}");
            return;
        }

        if (expectation.ExpectedStdout is not null &&
            !string.Equals(expectation.ExpectedStdout, execution.Stdout, StringComparison.Ordinal))
        {
            failures.Add($"stdout 不匹配。预期: \"{Escape(expectation.ExpectedStdout)}\"，实际: \"{Escape(execution.Stdout)}\"");
        }

        if (expectation.ExpectedStderr is not null &&
            !string.Equals(expectation.ExpectedStderr, execution.Stderr, StringComparison.Ordinal))
        {
            failures.Add($"stderr 不匹配。预期: \"{Escape(expectation.ExpectedStderr)}\"，实际: \"{Escape(execution.Stderr)}\"");
        }

        foreach (var (varName, expectedVal) in expectation.ExpectedGlobals)
        {
            if (!execution.ObservedGlobals.TryGetValue(varName, out var actualVal))
            {
                failures.Add($"未观察到预期全局变量 '{varName}'（预期值 {expectedVal.ToDisplayString()}）。");
                continue;
            }

            if (!ObservedValue.AreEqual(
                    expectedVal,
                    actualVal,
                    expectation.FloatTolerance,
                    expectation.AllowNaNEquality,
                    expectation.DistinguishNegativeZero))
            {
                failures.Add($"全局变量 '{varName}' 不匹配。预期: {expectedVal.ToDisplayString()}，实际: {actualVal.ToDisplayString()}");
            }
        }

        foreach (var (relPath, expectedContent) in expectation.ExpectedFiles)
        {
            if (!execution.ObservedFiles.TryGetValue(relPath, out var actualContent) || actualContent is null)
            {
                failures.Add($"未观察到预期文件副作用 '{relPath}'（文件不存在）。");
                continue;
            }

            if (!string.Equals(expectedContent, actualContent, StringComparison.Ordinal))
            {
                failures.Add($"文件副作用 '{relPath}' 内容不匹配。预期: \"{Escape(expectedContent)}\"，实际: \"{Escape(actualContent)}\"");
            }
        }

        if (expectation.CustomVerifier is not null)
        {
            var customError = expectation.CustomVerifier(execution);
            if (!string.IsNullOrWhiteSpace(customError))
            {
                failures.Add($"自定义断言失败: {customError}");
            }
        }
    }

    private static void EvaluateExpectedError(
        ModeExecutionResult execution,
        ModeExpectation expectation,
        bool isUnsupported,
        List<string> failures)
    {
        var label = isUnsupported ? "明确不支持（应拒绝）" : "预期语言错误";

        if (execution.Status == ExecutionStatus.Succeeded)
        {
            failures.Add($"预期{label}，但实际执行成功（未拒绝）。");
            return;
        }

        if (execution.Status is ExecutionStatus.Timeout or ExecutionStatus.Crashed or ExecutionStatus.HostException)
        {
            var detail = execution.Diagnostic?.Message ?? execution.Note ?? "";
            failures.Add($"预期{label}，但发生 {execution.Status}（严禁将超时/崩溃/未识别宿主异常视为预期语言错误）: {detail}");
            return;
        }

        if (execution.Status != ExecutionStatus.LanguageError)
        {
            failures.Add($"预期{label}（LanguageError），但实际状态为 {execution.Status}。");
            return;
        }

        var expectedErr = expectation.Error!;
        var actualDiag = execution.Diagnostic;
        if (actualDiag is null)
        {
            failures.Add($"实际状态为 LanguageError 但缺少结构化诊断信息。");
            return;
        }

        if (actualDiag.Stage != expectedErr.ExpectedStage)
        {
            failures.Add($"错误阶段不匹配。预期阶段: {expectedErr.ExpectedStage}，实际阶段: {actualDiag.Stage}（{actualDiag.ExceptionType}: {actualDiag.Message}）");
        }

        if (!string.IsNullOrWhiteSpace(expectedErr.ErrorCode) &&
            !string.Equals(expectedErr.ErrorCode, actualDiag.ErrorCode, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"错误码不匹配。预期: {expectedErr.ErrorCode}，实际: {actualDiag.ErrorCode ?? "<none>"}");
        }

        if (!string.IsNullOrWhiteSpace(expectedErr.ExceptionTypeName) &&
            !string.Equals(expectedErr.ExceptionTypeName, actualDiag.ExceptionType, StringComparison.Ordinal))
        {
            failures.Add($"异常类型不匹配。预期: {expectedErr.ExceptionTypeName}，实际: {actualDiag.ExceptionType}");
        }

        foreach (var fragment in expectedErr.MessageContains)
        {
            if (!actualDiag.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase) &&
                !(actualDiag.RawExceptionDetail?.Contains(fragment, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                failures.Add($"错误消息未包含预期片段 \"{fragment}\"。实际消息: \"{actualDiag.Message}\"");
            }
        }

        if (expectedErr.ExpectedLine is { } expectedLine && actualDiag.Line != expectedLine)
        {
            failures.Add($"错误行号不匹配。预期行号: {expectedLine}，实际行号: {actualDiag.Line?.ToString() ?? "<none>"}");
        }
    }

    private static IReadOnlyList<CrossModeDiscrepancy> CompareCommonContractModes(
        ConformanceCase caseDef,
        IReadOnlyList<ModeEvaluationResult> modeResults)
    {
        // 只对未声明既定差异覆写且执行成功的共同契约模式进行跨模式一致性差分
        var commonSucceeded = modeResults
            .Where(r => !caseDef.HasDocumentedOverride(r.Mode) && r.Execution.Status == ExecutionStatus.Succeeded)
            .ToArray();

        if (commonSucceeded.Length < 2)
        {
            return [];
        }

        List<CrossModeDiscrepancy> discrepancies = [];
        var baseline = commonSucceeded[0];
        var tol = caseDef.CommonExpectation.FloatTolerance;
        var allowNaN = caseDef.CommonExpectation.AllowNaNEquality;
        var distNegZero = caseDef.CommonExpectation.DistinguishNegativeZero;

        for (var i = 1; i < commonSucceeded.Length; i++)
        {
            var other = commonSucceeded[i];

            if (!string.Equals(baseline.Execution.Stdout, other.Execution.Stdout, StringComparison.Ordinal))
            {
                discrepancies.Add(new CrossModeDiscrepancy
                {
                    LeftMode = baseline.Mode,
                    RightMode = other.Mode,
                    Dimension = "Stdout",
                    Detail = $"\"{Escape(baseline.Execution.Stdout)}\" vs \"{Escape(other.Execution.Stdout)}\""
                });
            }

            var allGlobalKeys = baseline.Execution.ObservedGlobals.Keys
                .Union(other.Execution.ObservedGlobals.Keys, StringComparer.Ordinal);

            foreach (var key in allGlobalKeys)
            {
                var hasLeft = baseline.Execution.ObservedGlobals.TryGetValue(key, out var leftVal);
                var hasRight = other.Execution.ObservedGlobals.TryGetValue(key, out var rightVal);
                if (!hasLeft || !hasRight)
                {
                    discrepancies.Add(new CrossModeDiscrepancy
                    {
                        LeftMode = baseline.Mode,
                        RightMode = other.Mode,
                        Dimension = $"Global:{key}",
                        Detail = $"{(hasLeft ? leftVal!.ToDisplayString() : "<missing>")} vs {(hasRight ? rightVal!.ToDisplayString() : "<missing>")}"
                    });
                    continue;
                }

                if (!ObservedValue.AreEqual(leftVal!, rightVal!, tol, allowNaN, distNegZero))
                {
                    discrepancies.Add(new CrossModeDiscrepancy
                    {
                        LeftMode = baseline.Mode,
                        RightMode = other.Mode,
                        Dimension = $"Global:{key}",
                        Detail = $"{leftVal!.ToDisplayString()} vs {rightVal!.ToDisplayString()}"
                    });
                }
            }

            var allFileKeys = baseline.Execution.ObservedFiles.Keys
                .Union(other.Execution.ObservedFiles.Keys, StringComparer.Ordinal);

            foreach (var fileKey in allFileKeys)
            {
                baseline.Execution.ObservedFiles.TryGetValue(fileKey, out var leftFile);
                other.Execution.ObservedFiles.TryGetValue(fileKey, out var rightFile);
                if (!string.Equals(leftFile, rightFile, StringComparison.Ordinal))
                {
                    discrepancies.Add(new CrossModeDiscrepancy
                    {
                        LeftMode = baseline.Mode,
                        RightMode = other.Mode,
                        Dimension = $"File:{fileKey}",
                        Detail = $"{(leftFile is null ? "<missing>" : $"\"{Escape(leftFile)}\"")} vs {(rightFile is null ? "<missing>" : $"\"{Escape(rightFile)}\"")}"
                    });
                }
            }
        }

        return discrepancies;
    }

    private static string Escape(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n");
}

/// <summary>
/// xUnit 断言桥接：失败时一次性输出全部模式的完整诊断与跨模式差异报告。
/// </summary>
public static class ConformanceAssert
{
    /// <summary>
    /// 严格档：已知缺陷与“缺陷已修复”均视为失败，供 CI 收口使用。默认档只记录状态。
    /// </summary>
    public static bool StrictMode =>
        Environment.GetEnvironmentVariable("O8_CONFORMANCE_STRICT") == "1";

    public static void Pass(ConformanceReport report)
    {
        if (report.IsSkippedEnvironment)
        {
            Assert.Fail(
                $"用例 {report.Case.CaseId} 缺少环境依赖（{string.Join(", ", report.MissingEnvironmentDependencies)}），" +
                $"环境缺失不能计为通过。\n{report.FormatDiagnosticReport()}");
        }

        if (report.Outcome == ConformanceOutcome.Failed)
        {
            Assert.Fail(report.FormatDiagnosticReport());
        }

        if (!StrictMode)
        {
            return;
        }

        if (report.Outcome == ConformanceOutcome.KnownFailure)
        {
            Assert.Fail(
                "严格档不允许已知缺陷计为通过；请在修复后移除 KnownDefectLink，" +
                $"或从本轮计划中排除。\n{report.FormatDiagnosticReport()}");
        }

        if (report.Outcome == ConformanceOutcome.KnownDefectRecovered)
        {
            Assert.Fail(
                "严格档检测到已知缺陷已被修复（UNEXPECTED_PASS），请更新用例并移除 KnownDefectLink。\n" +
                report.FormatDiagnosticReport());
        }
    }
}
