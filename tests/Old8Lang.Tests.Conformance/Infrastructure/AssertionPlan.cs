namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 由模式预期推导出必须完成的断言 ID 集合。计划（inventory）与证据（JSONL）共用同一实现，
/// 门禁据此逐断言对账；无法观察的后续断言必须记为 Blocked，而不是缺失或默认通过。
/// </summary>
public static class AssertionPlan
{
    public const string Cleanup = "cleanup";
    public const string Status = "status";
    public const string Stdout = "stdout";
    public const string Stderr = "stderr";
    public const string Custom = "custom";
    public const string ErrorStage = "error.stage";
    public const string ErrorCode = "error.code";
    public const string ErrorType = "error.type";
    public const string ErrorLine = "error.line";

    public static string ErrorMessage(int index) => $"error.message.{index}";

    public static IReadOnlyList<string> ForExpectation(ModeExpectation expectation)
    {
        List<string> ids = [Cleanup, Status];
        if (expectation.OutcomeKind == ExpectedOutcomeKind.Success)
        {
            if (expectation.ExpectedStdout is not null)
            {
                ids.Add(Stdout);
            }

            if (expectation.ExpectedStderr is not null)
            {
                ids.Add(Stderr);
            }

            foreach (var name in expectation.ExpectedGlobals.Keys)
            {
                ids.Add($"global:{name}");
            }

            foreach (var path in expectation.ExpectedFiles.Keys)
            {
                ids.Add($"file:{path}");
            }

            if (expectation.CustomVerifier is not null)
            {
                ids.Add(Custom);
            }

            return ids;
        }

        ids.Add(ErrorStage);
        if (!string.IsNullOrWhiteSpace(expectation.Error?.ErrorCode))
        {
            ids.Add(ErrorCode);
        }

        if (!string.IsNullOrWhiteSpace(expectation.Error?.ExceptionTypeName))
        {
            ids.Add(ErrorType);
        }

        for (var index = 0; index < (expectation.Error?.MessageContains.Count ?? 0); index++)
        {
            ids.Add(ErrorMessage(index));
        }

        if (expectation.Error?.ExpectedLine is not null)
        {
            ids.Add(ErrorLine);
        }

        if (expectation.CustomVerifier is not null)
        {
            ids.Add(Custom);
        }

        return ids;
    }

    public static IReadOnlyList<AssertionResult> AllBlocked(ModeExpectation expectation, string reason)
    {
        var stage = expectation.OutcomeKind == ExpectedOutcomeKind.Success
            ? ExecutionStage.Execute
            : expectation.Error?.ExpectedStage ?? ExecutionStage.Prepare;
        return [.. ForExpectation(expectation)
            .Select(id => new AssertionResult
            {
                AssertionId = id,
                Status = AssertionStatus.Blocked,
                Stage = stage,
                Detail = reason
            })];
    }
}
