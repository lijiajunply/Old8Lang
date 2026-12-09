using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance;

/// <summary>
/// Conformance 套件统一执行入口：运行三模式契约、输出完整诊断，并验证每个模式使用独立临时工作区。
/// </summary>
public static class ConformanceHarness
{
    public static void Verify(ConformanceCase caseDef, ConformanceRunner? runner = null)
    {
        var report = (runner ?? ConformanceRunner.Default).Run(caseDef);
        EvidenceRecorder.Record(report);
        ConformanceAssert.Pass(report);

        var executedModes = report.ModeResults.Select(r => r.Mode).ToArray();
        Assert.Contains(ExecutionMode.Interpreter, executedModes);
        Assert.Contains(ExecutionMode.Il, executedModes);
        Assert.Contains(ExecutionMode.Vm, executedModes);
        if (caseDef.IncludeVmRoundTrip)
        {
            Assert.Contains(ExecutionMode.VmRoundTrip, executedModes);
        }

        var distinctTempDirs = report.ModeResults
            .Select(r => r.Execution.TempDirectoryPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(report.ModeResults.Count, distinctTempDirs.Length);
        Assert.All(distinctTempDirs, dir => Assert.False(Directory.Exists(dir)));
    }

    public static IEnumerable<object[]> CaseRows(IReadOnlyList<ConformanceCase> cases)
    {
        foreach (var caseDef in cases)
        {
            yield return [caseDef.CaseId, caseDef];
        }
    }
}
