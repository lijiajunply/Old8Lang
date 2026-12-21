using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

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
    public async Task CapabilityCombinationsGateEachAdvancedFieldIndependently()
    {
        foreach (var condition in new[] { false, true })
        foreach (var hit in new[] { false, true })
        foreach (var log in new[] { false, true })
        {
            var caps = new DapCapabilities(
                true, false, condition, hit, log, false, false, false, false, []);
            Assert.Equal(condition, BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.Condition));
            Assert.Equal(hit, BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.HitCondition));
            Assert.Equal(log, BreakpointEditRules.CanEdit(caps, BreakpointAdvancedField.LogMessage));
        }
    }

    [Fact]
    public void SyncPlannerKeepsUnsupportedConfiguredBreakpointLocalAndSkipsSubmission()
    {
        var plain = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 1 };
        var conditionOnly = new BreakpointItemViewModel
        {
            FilePath = "/p/a.old8", Line = 2, Condition = "i == 2"
        };
        var configuredUnsupported = new BreakpointItemViewModel
        {
            FilePath = "/p/a.old8", Line = 3, Condition = "i == 3", HitCondition = ">=2", LogMessage = "hit"
        };
        var disabled = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 4, Enabled = false };
        var caps = new DapCapabilities(
            true, false, SupportsConditionalBreakpoints: true,
            SupportsHitConditionalBreakpoints: false, SupportsLogPoints: false,
            false, false, false, false, []);

        var (supported, requested) = MainViewModel.PlanBreakpointSync(
            [plain, conditionOnly, configuredUnsupported, disabled],
            caps,
            new HashSet<int>());

        Assert.Equal([plain, conditionOnly], supported);
        Assert.Equal([1, 2], requested.Select(item => item.Line));
        Assert.Equal("i == 3", configuredUnsupported.Condition);
        Assert.Equal(">=2", configuredUnsupported.HitCondition);
        Assert.Equal("hit", configuredUnsupported.LogMessage);
        Assert.Contains("不支持", configuredUnsupported.StatusMessage);
        Assert.Equal(BreakpointState.Pending, configuredUnsupported.State);
        Assert.Equal(BreakpointState.Pending, disabled.State);
        Assert.DoesNotContain(disabled, supported);
    }

    [Fact]
    public void SyncPlannerDoesNotDowngradeUnsupportedConfigToPlainBreakpoint()
    {
        var configured = new BreakpointItemViewModel
        {
            FilePath = "/p/a.old8", Line = 5, Condition = "i > 0", HitCondition = "%2"
        };
        var denied = new DapCapabilities(
            true, false, false, false, false, false, false, false, false, []);

        var (supported, requested) = MainViewModel.PlanBreakpointSync(
            [configured],
            denied,
            new HashSet<int>());

        Assert.Empty(supported);
        Assert.Empty(requested);
        Assert.Equal("i > 0", configured.Condition);
        Assert.Equal("%2", configured.HitCondition);
    }

    [Fact]
    public void SyncPlannerReportsConflictingMovedLinesAndPreservesUserConfiguration()
    {
        var first = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 7, Condition = "a == 1" };
        var second = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 7, LogMessage = "log" };
        var caps = new DapCapabilities(
            true, false, true, true, true, false, false, false, false, []);

        var (supported, requested) = MainViewModel.PlanBreakpointSync(
            [first, second],
            caps,
            new HashSet<int> { 7 });

        Assert.Equal([first, second], supported);
        Assert.Equal([7, 7], requested.Select(item => item.Line));
        Assert.Contains("多个断点", first.StatusMessage);
        Assert.Contains("多个断点", second.StatusMessage);
        Assert.Equal("a == 1", first.Condition);
        Assert.Equal("log", second.LogMessage);
    }

    [Fact]
    public void SyncResultsPreserveRequestedLineWhenAdapterMovesOrOmitsBinding()
    {
        var moved = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 10 };
        var rejected = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 12 };
        var missing = new BreakpointItemViewModel { FilePath = "/p/a.old8", Line = 14 };

        MainViewModel.ApplyBreakpointSyncResults(
            [moved, rejected, missing],
            [
                new DapBreakpointResult(1, Verified: true, Line: 11, Message: null),
                new DapBreakpointResult(2, Verified: false, Line: 12, Message: "no executable code")
            ],
            new HashSet<int>());

        Assert.Equal(10, moved.Line);
        Assert.Equal(11, moved.ActualLine);
        Assert.Equal(BreakpointState.Verified, moved.State);
        Assert.Equal(12, rejected.Line);
        Assert.Equal(BreakpointState.Rejected, rejected.State);
        Assert.Contains("no executable code", rejected.StatusMessage);
        Assert.Equal(14, missing.Line);
        Assert.Null(missing.ActualLine);
        Assert.Equal(BreakpointState.Pending, missing.State);
        Assert.Contains("未返回", missing.StatusMessage);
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
