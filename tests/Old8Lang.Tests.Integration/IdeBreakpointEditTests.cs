using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration;

public class IdeBreakpointEditTests
{
    private static DapCapabilities Caps(
        bool condition = true,
        bool hit = true,
        bool log = true) =>
        new(true, false, condition, hit, log, false, false, false, false, []);

    [Fact]
    public void CapabilityGatesEachAdvancedFieldIndependently()
    {
        var caps = Caps(condition: true, hit: false, log: true);

        Assert.True(BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.Condition));
        Assert.False(BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.HitCondition));
        Assert.True(BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.LogMessage));
        Assert.Contains("未声明支持", BreakpointEditRules.DisabledReason(caps, BreakpointAdvancedField.HitCondition));

        Assert.False(BreakpointEditRules.CanEdit(null, BreakpointAdvancedField.Condition));
        Assert.Contains("连接调试会话", BreakpointEditRules.DisabledReason(null, BreakpointAdvancedField.Condition));
    }

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("%2")]
    [InlineData(">=3")]
    [InlineData(" != 0 ")]
    [InlineData("<10")]
    public void ValidHitConditionsPassValidation(string hit)
    {
        Assert.True(BreakpointEditRules.IsValidHitCondition(hit));
        Assert.True(BreakpointEditRules.TryValidate(null, hit, null, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("%0")]
    [InlineData(">=")]
    [InlineData("0")]
    [InlineData("-1")]
    public void InvalidHitConditionsProduceFeedback(string hit)
    {
        Assert.False(BreakpointEditRules.IsValidHitCondition(hit));
        Assert.False(BreakpointEditRules.TryValidate(null, hit, null, out var error));
        Assert.Contains("命中条件", error);
    }

    [Fact]
    public void EmptyValuesClearFieldsAndMultilineExpressionsAreRejected()
    {
        Assert.Null(BreakpointEditRules.NormalizeOptional("   "));
        Assert.Equal("i == 3", BreakpointEditRules.NormalizeOptional(" i == 3 "));
        Assert.True(BreakpointEditRules.TryValidate(" i == 3 ", " 3 ", " log {i} ", out var error));
        Assert.Null(error);
        Assert.False(BreakpointEditRules.TryValidate("i == 3\nnext", null, null, out var multiline));
        Assert.Contains("单行", multiline);
        Assert.False(BreakpointEditRules.TryValidate(null, null, "line1\nline2", out var logError));
        Assert.Contains("日志", logError);
    }

    [Fact]
    public async Task AdvancedEditWithoutDebugCapabilitiesDoesNotChangeBreakpoint()
    {
        await using var vm = new MainViewModel();
        await vm.ToggleBreakpointAsync("/tmp/no-capabilities.old8", 4);
        var breakpoint = vm.Debug.Breakpoints.Single();
        breakpoint.State = BreakpointState.Verified;
        breakpoint.ActualLine = 6;

        var applied = await vm.ApplyBreakpointAdvancedEditAsync(
            breakpoint,
            new BreakpointAdvancedEdit("i == 3", null, null));

        Assert.False(applied);
        Assert.Null(breakpoint.Condition);
        Assert.Equal(BreakpointState.Verified, breakpoint.State);
        Assert.Equal(6, breakpoint.ActualLine);
        Assert.Contains("连接调试会话", vm.StatusBarMessage);
    }
}
