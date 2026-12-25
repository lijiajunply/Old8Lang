namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>用例结论：已知缺陷、等待基线与待裁定都单列，不折算为通过。</summary>
public sealed partial record ConformanceReport
{
    public bool HasCleanupFailure => ModeResults.Any(r => !r.Execution.CleanupSucceeded);
    // 清理失败属于测试基础设施缺陷，不能被 KnownDefectLink 掩盖为已知失败
    public bool IsKnownFailure => !HasCleanupFailure && !string.IsNullOrWhiteSpace(Case.KnownDefectLink) &&
                                  (IsDefectScoped ? FailsOnlyInDefectModes && !HasRecoveredDefectMode : !RawPassed);
    public bool IsKnownDefectRecovered => !string.IsNullOrWhiteSpace(Case.KnownDefectLink) &&
                                          (IsDefectScoped ? FailsOnlyInDefectModes && HasRecoveredDefectMode : RawPassed);

    // 按模式登记缺陷时，未列出的模式必须通过，否则整条用例判为失败。
    private bool IsDefectScoped => Case.KnownDefectModes.Count > 0;
    private bool PassesWhereJudged =>
        ModeResults.All(r => r.Passed || Case.IsAwaitingIn(r.Mode)) &&
        Discrepancies.All(d => Case.IsAwaitingIn(d.LeftMode) || Case.IsAwaitingIn(d.RightMode));
    private bool IsAllowedToFail(ExecutionMode mode) => Case.IsKnownDefectIn(mode) || Case.IsAwaitingIn(mode);
    private bool HasRecoveredDefectMode => ModeResults.Any(r => r.Passed && Case.IsKnownDefectIn(r.Mode));
    private bool FailsOnlyInDefectModes =>
        ModeResults.All(r => r.Passed || IsAllowedToFail(r.Mode)) &&
        Discrepancies.All(d => IsAllowedToFail(d.LeftMode) || IsAllowedToFail(d.RightMode));
    public bool RawPassed =>
        !IsSkippedEnvironment &&
        ModeResults.All(r => r.Passed) &&
        Discrepancies.Count == 0;

    /// <summary>
    /// 最终结果分类：产品缺陷按 KnownFailure/KnownDefectRecovered 单列，绝不折算为通过。
    /// </summary>
    public ConformanceOutcome Outcome =>
        IsSkippedEnvironment ? ConformanceOutcome.SkippedEnvironment
        : IsKnownDefectRecovered ? ConformanceOutcome.KnownDefectRecovered
        : IsKnownFailure ? ConformanceOutcome.KnownFailure
        : HasCleanupFailure ? ConformanceOutcome.Failed
        : Case.AwaitingByMode.Count > 0 && PassesWhereJudged ? ConformanceOutcome.AwaitingBaseline
        : RawPassed ? (Case.OpenQuestion is null ? ConformanceOutcome.Passed : ConformanceOutcome.Undecided)
        : ConformanceOutcome.Failed;
}
