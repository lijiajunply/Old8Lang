using Old8Lang.Ide.Editor;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeBreakpointMarginMenuTests
{
    [Fact]
    public void NonSourceWithoutBreakpointHasNoMenu()
    {
        Assert.Empty(BreakpointMarginMenuModel.Build(
            hasBreakpoint: false,
            enabled: true,
            canToggleBreakpoint: false));
    }

    [Fact]
    public void SourceWithoutBreakpointOffersAddAndShowAll()
    {
        var items = BreakpointMarginMenuModel.Build(
            hasBreakpoint: false,
            enabled: true,
            canToggleBreakpoint: true);

        Assert.Equal(
            [
                new BreakpointMarginMenuItem("添加断点", BreakpointMarginAction.TogglePresence),
                new BreakpointMarginMenuItem("查看所有断点", BreakpointMarginAction.ShowAll)
            ],
            items);
    }

    [Fact]
    public void ExistingBreakpointsOfferTheOppositeEnabledStateAndRemoval()
    {
        var enabled = BreakpointMarginMenuModel.Build(
            hasBreakpoint: true,
            enabled: true,
            canToggleBreakpoint: false);
        var disabled = BreakpointMarginMenuModel.Build(
            hasBreakpoint: true,
            enabled: false,
            canToggleBreakpoint: false);

        Assert.Contains(new BreakpointMarginMenuItem("禁用断点", BreakpointMarginAction.ToggleEnabled), enabled);
        Assert.Contains(new BreakpointMarginMenuItem("移除断点", BreakpointMarginAction.TogglePresence), enabled);
        Assert.DoesNotContain(enabled, item => item.Header == "添加断点");
        Assert.Contains(new BreakpointMarginMenuItem("启用断点", BreakpointMarginAction.ToggleEnabled), disabled);
        Assert.DoesNotContain(disabled, item => item.Header == "禁用断点");
        Assert.All(enabled, item => Assert.False(string.IsNullOrWhiteSpace(item.Header)));
        Assert.Contains(new BreakpointMarginMenuItem("查看所有断点", BreakpointMarginAction.ShowAll), disabled);
    }

    [Fact]
    public void BreakpointMenuHeaderFollowsEnabledState()
    {
        var breakpoint = new BreakpointItemViewModel
        {
            FilePath = "/proj/main.old8",
            Line = 12
        };

        Assert.Equal("禁用断点", breakpoint.ToggleEnabledHeader);
        breakpoint.Enabled = false;
        Assert.Equal("启用断点", breakpoint.ToggleEnabledHeader);
    }

    [Fact]
    public async Task BreakpointListCommandsSharePendingStateAndClearAll()
    {
        await using var vm = new MainViewModel();
        await vm.ToggleBreakpointAsync("/tmp/project/main.old8", 3);
        await vm.ToggleBreakpointAsync("/tmp/project/main.old8", 7);
        await vm.ToggleBreakpointAsync("/tmp/project/other.old8", 5);
        await vm.ToggleBreakpointAsync("/tmp/project/config.json", 1);

        Assert.Equal(3, vm.Debug.Breakpoints.Count);
        foreach (var breakpoint in vm.Debug.Breakpoints)
        {
            breakpoint.State = BreakpointState.Verified;
        }

        await vm.SetAllBreakpointsEnabledAsync(false);
        Assert.All(vm.Debug.Breakpoints, breakpoint =>
        {
            Assert.False(breakpoint.Enabled);
            Assert.Equal(BreakpointState.Pending, breakpoint.State);
        });

        await vm.SetBreakpointEnabledAsync("/tmp/project/main.old8", 3, true);
        Assert.True(vm.Debug.Breakpoints.Single(b => b.Line == 3).Enabled);
        Assert.False(vm.Debug.Breakpoints.Single(b => b.Line == 7).Enabled);

        await vm.SetAllBreakpointsEnabledAsync(true);
        Assert.All(vm.Debug.Breakpoints, breakpoint => Assert.True(breakpoint.Enabled));

        await vm.RemoveAllBreakpointsAsync();
        Assert.Empty(vm.Debug.Breakpoints);
    }

    [Fact]
    public async Task RenamingWorkspaceFileRemapsBreakpointAndResetsVerification()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"old8-breakpoint-rename-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var originalPath = Path.Combine(dir, "main.old8");
            await File.WriteAllTextAsync(originalPath, "PrintLine(1)\n");
            await using var vm = new MainViewModel(new IdeSettingsStore(Path.Combine(dir, "settings.json")));
            await vm.OpenFolderAsync(dir);
            await vm.ToggleBreakpointAsync(originalPath, 1);
            var breakpoint = vm.Debug.Breakpoints.Single();
            breakpoint.Enabled = false;
            breakpoint.Condition = "count > 1";
            breakpoint.State = BreakpointState.Verified;
            breakpoint.ActualLine = 4;
            breakpoint.StatusMessage = "previous verification";

            var renamedPath = await vm.RenameWorkspaceNodeAsync(originalPath, "renamed.old8");

            Assert.Equal(renamedPath, breakpoint.FilePath);
            Assert.Equal("renamed.old8", breakpoint.FileName);
            Assert.False(breakpoint.Enabled);
            Assert.Equal("count > 1", breakpoint.Condition);
            Assert.Equal(BreakpointState.Pending, breakpoint.State);
            Assert.Null(breakpoint.ActualLine);
            Assert.Null(breakpoint.StatusMessage);
            Assert.True(File.Exists(renamedPath));
            Assert.False(File.Exists(originalPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
