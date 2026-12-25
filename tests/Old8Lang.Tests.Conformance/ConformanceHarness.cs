
namespace Old8Lang.Tests.Conformance;

/// <summary>
/// Conformance 套件统一执行入口：运行三模式契约、输出完整诊断，并验证每个模式使用独立临时工作区。
/// </summary>
public static class ConformanceHarness
{
    public static void Verify(ConformanceCase caseDef, ConformanceRunner? runner = null)
    {
        try
        {
            var report = (runner ?? ConformanceRunner.Default).Run(caseDef);
            var postconditionError = Record.Exception(() => VerifyPostconditions(report));
            EvidenceRecorder.Record(report, postconditionError?.ToString());
            if (postconditionError is not null)
                throw new Xunit.Sdk.XunitException($"Conformance 后置检查失败: {postconditionError}");
            ConformanceAssert.Pass(report);
        }
        finally
        {
            // 无论用例通过、失败还是抛异常，都要回收用例写入的进程级状态
            // （如扩展方法注册表），避免污染同一进程里的后续用例。
            caseDef.ProcessStateCleanup?.Invoke();
        }
    }

    internal static void VerifyPostconditions(ConformanceReport report)
    {
        var caseDef = report.Case;
        var executedModes = report.ModeResults.Select(r => r.Mode).ToArray();
        Assert.Contains(ExecutionMode.Interpreter, executedModes);
        Assert.Contains(ExecutionMode.Il, executedModes);
        Assert.Contains(ExecutionMode.Vm, executedModes);
        if (caseDef.IncludeVmRoundTrip)
        {
            Assert.Contains(ExecutionMode.VmRoundTrip, executedModes);
        }

        // 逐级门禁中被阻断的模式没有执行，也就没有工作区；证据仍记为 Blocked，用例仍判失败。
        var executed = report.ModeResults.Where(r => r.Execution.Status != ExecutionStatus.Blocked).ToArray();
        var distinctTempDirs = executed
            .Select(r => r.Execution.TempDirectoryPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(executed.Length, distinctTempDirs.Length);
        Assert.All(distinctTempDirs, dir => Assert.False(Directory.Exists(dir)));
    }

    public static ConformanceReport RunCase(ConformanceCase caseDef, ConformanceRunner? runner = null,
        bool verifyPostconditions = true)
    {
        var report = (runner ?? ConformanceRunner.Default).Run(caseDef);
        try
        {
            if (verifyPostconditions)
            {
                VerifyPostconditions(report);
            }

            return report;
        }
        finally
        {
            caseDef.ProcessStateCleanup?.Invoke();
        }
    }

    public static IEnumerable<object[]> CaseRows(IReadOnlyList<ConformanceCase> cases)
    {
        foreach (var caseDef in cases)
        {
            yield return [caseDef.CaseId, caseDef];
        }
    }
}
