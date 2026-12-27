namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 校验 ConformanceCase 配置合法性，在执行前拦截空预期、悬空映射、无文档锚点的差异覆写等配置缺陷。
/// </summary>
public static class CaseValidator
{
    public static IReadOnlyList<string> Validate(ConformanceCase caseDef, CatalogRegistry? catalog = null)
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(caseDef.CaseId))
        {
            errors.Add("CaseId 不能为空。");
        }

        if (string.IsNullOrWhiteSpace(caseDef.SourceCode))
        {
            errors.Add($"用例 '{caseDef.CaseId}' 的 SourceCode 不能为空。");
        }

        if (caseDef.Timeout <= TimeSpan.Zero)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 的 Timeout 必须大于 0。");
        }

        if (caseDef.FeatureIds.Count == 0 && caseDef.ApiIds.Count == 0)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 必须至少映射一个 FeatureId 或 ApiId。");
        }

        var targetModes = caseDef.GetTargetModes();
        if (targetModes.Count == 0)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 没有可执行的模式。");
        }

        ValidateExpectation(caseDef.CaseId, "Common", caseDef.CommonExpectation, isOverride: false, errors);

        var allUnsupported = true;
        foreach (var mode in targetModes)
        {
            var exp = caseDef.GetExpectationFor(mode);
            if (exp.OutcomeKind != ExpectedOutcomeKind.Unsupported)
            {
                allUnsupported = false;
            }
        }

        if (allUnsupported)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 在所有目标模式下都被标记为 Unsupported，请至少保留一个支持端或改为语法负例。");
        }

        foreach (var (mode, overrideExp) in caseDef.ModeOverrides)
        {
            ValidateExpectation(caseDef.CaseId, mode.ToString(), overrideExp, isOverride: true, errors);
        }

        ContractRules.Validate(caseDef, errors);
        GuiScenario.Validate(caseDef, errors);
        if (caseDef.HostModules.Count > 0 && caseDef.IsolationLevel == IsolationLevel.OutOfProcess)
        {
            errors.Add($"用例 '{caseDef.CaseId}' 的隔离宿主模块不能在独立进程中使用。");
        }

        if (catalog is not null)
        {
            errors.AddRange(catalog.ValidateCaseReferences(caseDef));
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateSuite(IEnumerable<ConformanceCase> cases, CatalogRegistry? catalog = null)
    {
        List<string> errors = [];
        HashSet<string> seenIds = new(StringComparer.Ordinal);
        var count = 0;

        foreach (var caseDef in cases)
        {
            count++;
            if (!string.IsNullOrWhiteSpace(caseDef.CaseId) && !seenIds.Add(caseDef.CaseId))
            {
                errors.Add($"发现重复的 CaseId: '{caseDef.CaseId}'。");
            }

            errors.AddRange(Validate(caseDef, catalog));
        }

        if (count == 0)
        {
            errors.Add("用例集合为空（0 个用例），不允许空套件视为通过。");
        }

        return errors;
    }

    private static void ValidateExpectation(
        string caseId,
        string scopeName,
        ModeExpectation expectation,
        bool isOverride,
        List<string> errors)
    {
        if (isOverride && string.IsNullOrWhiteSpace(expectation.DifferenceDocAnchor))
        {
            errors.Add($"用例 '{caseId}' 的模式覆写 '{scopeName}' 缺少 DifferenceDocAnchor（必须引用 MODE_SUPPORT.md 等权威文档章节）。");
        }

        switch (expectation.OutcomeKind)
        {
            case ExpectedOutcomeKind.Success:
                if (!expectation.HasAnySuccessObservation)
                {
                    errors.Add($"用例 '{caseId}' ({scopeName}) 为成功预期，但未配置任何观察断言（ExpectedStdout / ExpectedStderr / ExpectedGlobals / ExpectedFiles / CustomVerifier）；禁止仅校验无异常退出。");
                }
                break;

            case ExpectedOutcomeKind.Error:
            case ExpectedOutcomeKind.Unsupported:
                if (expectation.OutcomeKind == ExpectedOutcomeKind.Unsupported &&
                    string.IsNullOrWhiteSpace(expectation.DifferenceDocAnchor))
                {
                    errors.Add($"用例 '{caseId}' ({scopeName}) 声明 Unsupported 但缺少 DifferenceDocAnchor。");
                }

                if (expectation.Error is null)
                {
                    errors.Add($"用例 '{caseId}' ({scopeName}) 为 {expectation.OutcomeKind} 预期，但缺少 ErrorExpectation。");
                }
                else
                {
                    if (expectation.Error.ExpectedStage is ExecutionStage.Prepare or ExecutionStage.Cleanup)
                    {
                        errors.Add($"用例 '{caseId}' ({scopeName}) 的 ExpectedStage 不能是 {expectation.Error.ExpectedStage}。");
                    }

                    var hasIdentifier =
                        !string.IsNullOrWhiteSpace(expectation.Error.ErrorCode) ||
                        !string.IsNullOrWhiteSpace(expectation.Error.ExceptionTypeName) ||
                        expectation.Error.MessageContains.Any(m => !string.IsNullOrWhiteSpace(m));

                    if (!hasIdentifier)
                    {
                        errors.Add($"用例 '{caseId}' ({scopeName}) 的 ErrorExpectation 必须至少指定 ErrorCode、ExceptionTypeName 或 MessageContains 之一。");
                    }
                }
                break;
        }
    }
}
