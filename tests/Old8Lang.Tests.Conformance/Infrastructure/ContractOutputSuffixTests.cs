namespace Old8Lang.Tests.Conformance.Infrastructure;

public class ContractOutputSuffixTests
{
    [Fact]
    public void OutputSuffix_AllowsDiagnosticPrefixButRejectsMissingOrChangedMarker()
    {
        var expected = Contract.OkWithOutputSuffix("SELF-SUFFIX", "API-GLB-115:normal", "PrintLine(1)", "marker")
            .CommonExpectation;

        Assert.True(Evaluate(expected, "diagnostic\nmarker\n").Passed);
        Assert.True(Evaluate(expected, "marker\n").Passed);
        Assert.False(Evaluate(expected, "diagnostic\nother\n").Passed);
        Assert.False(Evaluate(expected, "").Passed);
        Assert.Contains(AssertionPlan.Stdout, AssertionPlan.ForExpectation(expected));
    }

    [Fact]
    public void OutputSuffix_DifferentDiagnosticPrefixesDoNotCreateCrossModeDiscrepancy()
    {
        var adapters = Enum.GetValues<ExecutionMode>().ToDictionary(
            mode => mode, mode => (IBackendAdapter)new PrefixAdapter(mode));
        var runner = new ConformanceRunner(adapters: adapters);
        var caseDef = Contract.OkWithOutputSuffix("SELF-SUFFIX", "API-GLB-115:normal", "PrintLine(1)", "marker");

        var report = runner.Run(caseDef);

        Assert.True(report.RawPassed);
        Assert.Empty(report.Discrepancies);
    }

    [Fact]
    public void OutputSuffix_RejectsAnEmptyMarker()
    {
        var caseDef = Contract.OkWithOutputSuffix("SELF-SUFFIX", "API-GLB-115:normal", "PrintLine(1)", "");

        Assert.Contains(CaseValidator.Validate(caseDef), error => error.Contains("须断言非空输出"));
    }

    private sealed class PrefixAdapter(ExecutionMode mode) : IBackendAdapter
    {
        public ExecutionMode Mode => mode;

        public ModeExecutionResult Execute(ConformanceCase caseDef) => new()
        {
            CaseId = caseDef.CaseId,
            Mode = mode,
            Status = ExecutionStatus.Succeeded,
            ActualStage = ExecutionStage.Execute,
            Stdout = $"{mode} diagnostic\nmarker\n"
        };
    }

    private static ModeEvaluationResult Evaluate(ModeExpectation expected, string stdout) =>
        ConformanceRunner.EvaluateSingleMode(ExecutionMode.Interpreter, new ModeExecutionResult
        {
            CaseId = "SELF-SUFFIX",
            Mode = ExecutionMode.Interpreter,
            Status = ExecutionStatus.Succeeded,
            ActualStage = ExecutionStage.Execute,
            Stdout = stdout
        }, expected);
}
