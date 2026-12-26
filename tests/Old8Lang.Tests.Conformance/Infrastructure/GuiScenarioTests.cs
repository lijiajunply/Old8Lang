namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>界面用例的反例：步骤断言失败、步骤没有执行、脚本吞掉失败，都必须使用例失败。</summary>
[Trait("Category", "Conformance")]
public class GuiScenarioTests
{
    private const string Script = """
        import "Gui"
        func Body() { return Gui.Text("hello") }
        try { Gui.Run("main", Body) } catch e { PrintLine("ignored") }
        PrintLine("done")
        """;

    private static readonly ConformanceRunner Runner = new();

    private static ConformanceCase Case(Action<HeadlessGuiDesktop> step, Action<HeadlessGuiDesktop>? afterRun = null,
        string script = Script)
    {
        var caseDef = Contract.Ok("FW-GUI", "API-MOD-316:normal", script, "done");
        return caseDef with
        {
            GuiStep = step,
            CommonExpectation = caseDef.CommonExpectation with { CustomVerifier = GuiScenario.Verify(afterRun ?? (_ => { })) }
        };
    }

    private static string[] CustomFailures(ConformanceCase caseDef) =>
        [.. Runner.Run(caseDef).ModeResults.Select(result =>
            result.Assertions.Single(a => a.AssertionId == AssertionPlan.Custom).Detail ?? "passed")];

    [Fact]
    public void EveryMode_UsesItsOwnDesktop()
    {
        HashSet<HeadlessGuiDesktop> desktops = [];
        Assert.Equal(["passed", "passed", "passed", "passed"], CustomFailures(Case(
            desktop => Assert.Equal(["hello"], desktop.Main.Texts), desktop => desktops.Add(desktop))));
        Assert.Equal(4, desktops.Count);
    }

    [Fact]
    public void StepFailure_IsReported()
    {
        var report = Runner.Run(Case(desktop => Assert.Equal(["other"], desktop.Main.Texts)));
        Assert.Equal(ConformanceOutcome.Failed, report.Outcome);
        Assert.All(report.ModeResults, result => Assert.False(result.Passed));
    }

    [Fact]
    public void StepFailure_IsReported_EvenWhenScriptFailsAsExpected()
    {
        var caseDef = Contract.Error("FW-GUI-ERROR", "API-MOD-316:normal", """
            import "Gui"
            func Body() { return Gui.Text("hello") }
            try { Gui.Run("main", Body) } catch e { PrintLine("ignored") }
            x <- 1 / 0
            """, "ZERO_DIVISION_ERROR", 4) with { IncludeVmRoundTrip = false };
        caseDef = caseDef with
        {
            GuiStep = _ => Assert.Fail("step failed"),
            CommonExpectation = caseDef.CommonExpectation with { CustomVerifier = GuiScenario.Verify(_ => { }) }
        };
        caseDef = caseDef.WithoutRoundTrip("只检查执行入口如何报告界面步骤失败");
        Assert.All(CustomFailures(caseDef), detail => Assert.Contains("step failed", detail));
    }

    [Fact]
    public void StepNotReached_IsReported() =>
        Assert.All(CustomFailures(Case(_ => { }, script: "PrintLine(\"done\")")),
            detail => Assert.Contains("实际 0 次", detail));

    [Fact]
    public void FailureAfterRun_IsReported() =>
        Assert.All(CustomFailures(Case(_ => { }, desktop => Assert.Equal(2, desktop.Windows.Count))),
            detail => Assert.Contains("自定义断言失败", detail));

    [Fact]
    public void GuiStepWithoutVerification_IsRejected()
    {
        var errors = CaseValidator.Validate(Contract.Ok("FW-GUI", "API-MOD-316:normal", Script, "done") with { GuiStep = _ => { } });
        Assert.Contains("须用 GuiScenario.Verify 核对", Assert.Single(errors));
    }
}
