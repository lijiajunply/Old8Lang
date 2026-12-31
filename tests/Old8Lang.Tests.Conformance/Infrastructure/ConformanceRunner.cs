namespace Old8Lang.Tests.Conformance.Infrastructure;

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
            var skipReason = $"缺少环境依赖: {string.Join(", ", missingDeps)}";
            var skippedResults = caseDef.GetTargetModes()
                .Select(mode => new ModeEvaluationResult
                {
                    Mode = mode,
                    Expectation = caseDef.GetExpectationFor(mode),
                    Passed = false,
                    FailureReasons = [skipReason],
                    Assertions = AssertionPlan.AllBlocked(caseDef.GetExpectationFor(mode), skipReason),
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
        string reason)
    {
        var expectation = caseDef.GetExpectationFor(mode);
        return new ModeEvaluationResult
        {
            Mode = mode,
            Expectation = expectation,
            Passed = false,
            FailureReasons = [reason],
            Assertions = AssertionPlan.AllBlocked(expectation, reason),
            Execution = new ModeExecutionResult
            {
                CaseId = caseDef.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Blocked,
                ActualStage = ExecutionStage.Prepare,
                Note = reason
            }
        };
    }

    internal static ModeEvaluationResult EvaluateSingleMode(
        ExecutionMode mode,
        ModeExecutionResult execution,
        ModeExpectation expectation)
    {
        List<string> failures = [];
        List<AssertionResult> assertions = [];

        if (!execution.CleanupSucceeded)
        {
            AddFailed(assertions, failures, AssertionPlan.Cleanup, ExecutionStage.Cleanup,
                $"临时目录未成功清理: {execution.TempDirectoryPath}");
        }
        else
        {
            AddPassed(assertions, AssertionPlan.Cleanup, ExecutionStage.Cleanup);
        }

        switch (expectation.OutcomeKind)
        {
            case ExpectedOutcomeKind.Success:
                EvaluateSuccess(execution, expectation, assertions, failures);
                break;

            case ExpectedOutcomeKind.Error:
                EvaluateExpectedError(execution, expectation, isUnsupported: false, assertions, failures);
                break;

            case ExpectedOutcomeKind.Unsupported:
                EvaluateExpectedError(execution, expectation, isUnsupported: true, assertions, failures);
                break;
        }

        return new ModeEvaluationResult
        {
            Mode = mode,
            Execution = execution,
            Expectation = expectation,
            Passed = failures.Count == 0,
            FailureReasons = failures,
            Assertions = assertions
        };
    }

    private static void AddPassed(
        List<AssertionResult> assertions,
        string assertionId,
        ExecutionStage stage,
        string? expected = null,
        string? actual = null)
    {
        assertions.Add(new AssertionResult
        {
            AssertionId = assertionId,
            Status = AssertionStatus.Passed,
            Stage = stage,
            Expected = expected,
            Actual = actual
        });
    }

    private static void AddFailed(
        List<AssertionResult> assertions,
        List<string> failures,
        string assertionId,
        ExecutionStage stage,
        string message,
        string? expected = null,
        string? actual = null)
    {
        assertions.Add(new AssertionResult
        {
            AssertionId = assertionId,
            Status = AssertionStatus.Failed,
            Stage = stage,
            Expected = expected,
            Actual = actual,
            Detail = message
        });
        failures.Add(message);
    }

    private static void BlockRemaining(
        List<AssertionResult> assertions,
        ModeExpectation expectation,
        ExecutionStage stage,
        string reason)
    {
        foreach (var assertionId in AssertionPlan.ForExpectation(expectation))
        {
            if (assertions.Any(existing => existing.AssertionId == assertionId))
            {
                continue;
            }

            assertions.Add(new AssertionResult
            {
                AssertionId = assertionId,
                Status = AssertionStatus.Blocked,
                Stage = stage,
                Detail = reason
            });
        }
    }

    private static void EvaluateSuccess(
        ModeExecutionResult execution,
        ModeExpectation expectation,
        List<AssertionResult> assertions,
        List<string> failures)
    {
        if (execution.Status != ExecutionStatus.Succeeded)
        {
            var diagSummary = execution.Diagnostic is { } d
                ? $"{d.ExceptionType} (Code={d.ErrorCode ?? "<none>"}): {d.Message}"
                : execution.Note ?? "<no diagnostic>";
            var message = $"预期成功，但实际状态为 {execution.Status}（阶段 {execution.ActualStage}）: {diagSummary}";
            AddFailed(assertions, failures, AssertionPlan.Status, execution.ActualStage, message,
                expected: "Succeeded", actual: execution.Status.ToString());
            BlockRemaining(assertions, expectation, execution.ActualStage,
                $"执行未成功（{execution.Status}），该断言无法观察");
            return;
        }

        AddPassed(assertions, AssertionPlan.Status, ExecutionStage.Execute,
            expected: "Succeeded", actual: execution.Status.ToString());

        if (expectation.ExpectedStdout is not null)
        {
            var expectedText = expectation.StdoutSuffixOnly
                ? $"后缀 {Escape(expectation.ExpectedStdout)}"
                : Escape(expectation.ExpectedStdout);
            var matches = expectation.StdoutSuffixOnly
                ? execution.Stdout.EndsWith(expectation.ExpectedStdout, StringComparison.Ordinal)
                : string.Equals(expectation.ExpectedStdout, execution.Stdout, StringComparison.Ordinal);
            if (!matches)
            {
                AddFailed(assertions, failures, AssertionPlan.Stdout, ExecutionStage.Observe,
                    $"stdout 不匹配。预期: \"{expectedText}\"，实际: \"{Escape(execution.Stdout)}\"",
                    expected: expectedText, actual: Escape(execution.Stdout));
            }
            else
            {
                AddPassed(assertions, AssertionPlan.Stdout, ExecutionStage.Observe,
                    expected: expectedText, actual: Escape(execution.Stdout));
            }
        }

        if (expectation.ExpectedStderr is not null)
        {
            if (!string.Equals(expectation.ExpectedStderr, execution.Stderr, StringComparison.Ordinal))
            {
                AddFailed(assertions, failures, AssertionPlan.Stderr, ExecutionStage.Observe,
                    $"stderr 不匹配。预期: \"{Escape(expectation.ExpectedStderr)}\"，实际: \"{Escape(execution.Stderr)}\"",
                    expected: Escape(expectation.ExpectedStderr), actual: Escape(execution.Stderr));
            }
            else
            {
                AddPassed(assertions, AssertionPlan.Stderr, ExecutionStage.Observe,
                    expected: Escape(expectation.ExpectedStderr), actual: Escape(execution.Stderr));
            }
        }

        foreach (var (varName, expectedVal) in expectation.ExpectedGlobals)
        {
            var assertionId = $"global:{varName}";
            if (!execution.ObservedGlobals.TryGetValue(varName, out var actualVal))
            {
                AddFailed(assertions, failures, assertionId, ExecutionStage.Observe,
                    $"未观察到预期全局变量 '{varName}'（预期值 {expectedVal.ToDisplayString()}）。",
                    expected: expectedVal.ToDisplayString(), actual: "<missing>");
                continue;
            }

            if (!ObservedValue.AreEqual(
                    expectedVal,
                    actualVal,
                    expectation.FloatTolerance,
                    expectation.AllowNaNEquality,
                    expectation.DistinguishNegativeZero))
            {
                AddFailed(assertions, failures, assertionId, ExecutionStage.Observe,
                    $"全局变量 '{varName}' 不匹配。预期: {expectedVal.ToDisplayString()}，实际: {actualVal.ToDisplayString()}",
                    expected: expectedVal.ToDisplayString(), actual: actualVal.ToDisplayString());
            }
            else
            {
                AddPassed(assertions, assertionId, ExecutionStage.Observe,
                    expected: expectedVal.ToDisplayString(), actual: actualVal.ToDisplayString());
            }
        }

        foreach (var (relPath, expectedContent) in expectation.ExpectedFiles)
        {
            var assertionId = $"file:{relPath}";
            if (!execution.ObservedFiles.TryGetValue(relPath, out var actualContent) || actualContent is null)
            {
                AddFailed(assertions, failures, assertionId, ExecutionStage.Observe,
                    $"未观察到预期文件副作用 '{relPath}'（文件不存在）。",
                    expected: Escape(expectedContent), actual: "<missing>");
                continue;
            }

            if (!string.Equals(expectedContent, actualContent, StringComparison.Ordinal))
            {
                AddFailed(assertions, failures, assertionId, ExecutionStage.Observe,
                    $"文件副作用 '{relPath}' 内容不匹配。预期: \"{Escape(expectedContent)}\"，实际: \"{Escape(actualContent)}\"",
                    expected: Escape(expectedContent), actual: Escape(actualContent));
            }
            else
            {
                AddPassed(assertions, assertionId, ExecutionStage.Observe,
                    expected: Escape(expectedContent), actual: Escape(actualContent));
            }
        }

        EvaluateCustom(execution, expectation, assertions, failures);
    }

    private static void EvaluateCustom(
        ModeExecutionResult execution,
        ModeExpectation expectation,
        List<AssertionResult> assertions,
        List<string> failures)
    {
        if (expectation.CustomVerifier is not null)
        {
            var customError = expectation.CustomVerifier(execution);
            if (!string.IsNullOrWhiteSpace(customError))
            {
                AddFailed(assertions, failures, AssertionPlan.Custom, ExecutionStage.Observe,
                    $"自定义断言失败: {customError}", actual: customError);
            }
            else
            {
                AddPassed(assertions, AssertionPlan.Custom, ExecutionStage.Observe);
            }
        }
    }

    private static void EvaluateExpectedError(
        ModeExecutionResult execution,
        ModeExpectation expectation,
        bool isUnsupported,
        List<AssertionResult> assertions,
        List<string> failures)
    {
        var label = isUnsupported ? "明确不支持（应拒绝）" : "预期语言错误";

        if (execution.Status == ExecutionStatus.Succeeded)
        {
            var message = $"预期{label}，但实际执行成功（未拒绝）。";
            AddFailed(assertions, failures, AssertionPlan.Status, execution.ActualStage, message,
                expected: label, actual: "Succeeded");
            BlockRemaining(assertions, expectation, execution.ActualStage,
                "执行成功导致错误断言无法观察");
            return;
        }

        if (execution.Status is ExecutionStatus.Timeout or ExecutionStatus.Crashed or ExecutionStatus.HostException)
        {
            var detail = execution.Diagnostic?.Message ?? execution.Note ?? "";
            var message = $"预期{label}，但发生 {execution.Status}（严禁将超时/崩溃/未识别宿主异常视为预期语言错误）: {detail}";
            AddFailed(assertions, failures, AssertionPlan.Status, execution.ActualStage, message,
                expected: label, actual: execution.Status.ToString());
            BlockRemaining(assertions, expectation, execution.ActualStage,
                $"执行状态为 {execution.Status}，错误断言无法按语言错误观察");
            return;
        }

        if (execution.Status != ExecutionStatus.LanguageError)
        {
            var message = $"预期{label}（LanguageError），但实际状态为 {execution.Status}。";
            AddFailed(assertions, failures, AssertionPlan.Status, execution.ActualStage, message,
                expected: "LanguageError", actual: execution.Status.ToString());
            BlockRemaining(assertions, expectation, execution.ActualStage,
                $"执行状态为 {execution.Status}，错误断言无法观察");
            return;
        }

        var expectedErr = expectation.Error!;
        var actualDiag = execution.Diagnostic;
        if (actualDiag is null)
        {
            const string message = "实际状态为 LanguageError 但缺少结构化诊断信息。";
            AddFailed(assertions, failures, AssertionPlan.Status, execution.ActualStage, message,
                expected: "LanguageError", actual: "<no diagnostic>");
            BlockRemaining(assertions, expectation, execution.ActualStage,
                "缺少结构化诊断，错误断言无法观察");
            return;
        }

        AddPassed(assertions, AssertionPlan.Status, actualDiag.Stage,
            expected: "LanguageError", actual: execution.Status.ToString());

        if (actualDiag.Stage != expectedErr.ExpectedStage)
        {
            AddFailed(assertions, failures, AssertionPlan.ErrorStage, actualDiag.Stage,
                $"错误阶段不匹配。预期阶段: {expectedErr.ExpectedStage}，实际阶段: {actualDiag.Stage}（{actualDiag.ExceptionType}: {actualDiag.Message}）",
                expected: expectedErr.ExpectedStage.ToString(), actual: actualDiag.Stage.ToString());
        }
        else
        {
            AddPassed(assertions, AssertionPlan.ErrorStage, actualDiag.Stage,
                expected: expectedErr.ExpectedStage.ToString(), actual: actualDiag.Stage.ToString());
        }

        if (!string.IsNullOrWhiteSpace(expectedErr.ErrorCode))
        {
            if (!string.Equals(expectedErr.ErrorCode, actualDiag.ErrorCode, StringComparison.OrdinalIgnoreCase))
            {
                AddFailed(assertions, failures, AssertionPlan.ErrorCode, actualDiag.Stage,
                    $"错误码不匹配。预期: {expectedErr.ErrorCode}，实际: {actualDiag.ErrorCode ?? "<none>"}",
                    expected: expectedErr.ErrorCode, actual: actualDiag.ErrorCode ?? "<none>");
            }
            else
            {
                AddPassed(assertions, AssertionPlan.ErrorCode, actualDiag.Stage,
                    expected: expectedErr.ErrorCode, actual: actualDiag.ErrorCode);
            }
        }

        if (!string.IsNullOrWhiteSpace(expectedErr.ExceptionTypeName))
        {
            if (!string.Equals(expectedErr.ExceptionTypeName, actualDiag.ExceptionType, StringComparison.Ordinal))
            {
                AddFailed(assertions, failures, AssertionPlan.ErrorType, actualDiag.Stage,
                    $"异常类型不匹配。预期: {expectedErr.ExceptionTypeName}，实际: {actualDiag.ExceptionType}",
                    expected: expectedErr.ExceptionTypeName, actual: actualDiag.ExceptionType);
            }
            else
            {
                AddPassed(assertions, AssertionPlan.ErrorType, actualDiag.Stage,
                    expected: expectedErr.ExceptionTypeName, actual: actualDiag.ExceptionType);
            }
        }

        for (var index = 0; index < expectedErr.MessageContains.Count; index++)
        {
            var fragment = expectedErr.MessageContains[index];
            var assertionId = AssertionPlan.ErrorMessage(index);
            if (!actualDiag.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase) &&
                !(actualDiag.RawExceptionDetail?.Contains(fragment, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                AddFailed(assertions, failures, assertionId, actualDiag.Stage,
                    $"错误消息未包含预期片段 \"{fragment}\"。实际消息: \"{actualDiag.Message}\"",
                    expected: fragment, actual: actualDiag.Message);
            }
            else
            {
                AddPassed(assertions, assertionId, actualDiag.Stage,
                    expected: fragment, actual: actualDiag.Message);
            }
        }

        if (expectedErr.ExpectedLine is { } expectedLine)
        {
            if (actualDiag.Line != expectedLine)
            {
                AddFailed(assertions, failures, AssertionPlan.ErrorLine, actualDiag.Stage,
                    $"错误行号不匹配。预期行号: {expectedLine}，实际行号: {actualDiag.Line?.ToString() ?? "<none>"}",
                    expected: expectedLine.ToString(), actual: actualDiag.Line?.ToString() ?? "<none>");
            }
            else
            {
                AddPassed(assertions, AssertionPlan.ErrorLine, actualDiag.Stage,
                    expected: expectedLine.ToString(), actual: actualDiag.Line?.ToString());
            }
        }

        EvaluateCustom(execution, expectation, assertions, failures);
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
        // 后缀和自定义断言均已逐模式校验，未约束的原文差异不应重复判失败。
        var ignoreUncontractedStdout = caseDef.CommonExpectation.StdoutSuffixOnly ||
            (caseDef.CommonExpectation.CustomVerifier is not null &&
             string.IsNullOrEmpty(caseDef.CommonExpectation.ExpectedStdout));

        for (var i = 1; i < commonSucceeded.Length; i++)
        {
            var other = commonSucceeded[i];

            if (!ignoreUncontractedStdout &&
                !string.Equals(baseline.Execution.Stdout, other.Execution.Stdout, StringComparison.Ordinal))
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
        System.Environment.GetEnvironmentVariable("O8_CONFORMANCE_STRICT") == "1";

    public static void Pass(ConformanceReport report, KnownDefectRegistry? defects = null)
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

        var defectProblems = (defects ?? KnownDefectRegistry.Default).Validate(report);
        if (defectProblems.Count > 0)
        {
            Assert.Fail($"{string.Join("\n", defectProblems)}\n{report.FormatDiagnosticReport()}");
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

        if (report.Outcome is ConformanceOutcome.AwaitingBaseline or ConformanceOutcome.Undecided)
        {
            Assert.Fail($"严格档不接受等待基线或待裁定的用例。\n{report.FormatDiagnosticReport()}");
        }

        if (report.Outcome == ConformanceOutcome.KnownDefectRecovered)
        {
            Assert.Fail(
                "严格档检测到已知缺陷已被修复（UNEXPECTED_PASS），请更新用例并移除 KnownDefectLink。\n" +
                report.FormatDiagnosticReport());
        }
    }
}
