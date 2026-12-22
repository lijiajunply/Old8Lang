using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

public sealed class IdeDebugWorkbenchTests
{
    [Fact]
    public void DebugValueDiffTracker_DetectsChangesInSameFrameAndResetsAcrossFrames()
    {
        var tracker = new DebugValueDiffTracker();

        tracker.BeginPauseSnapshot("calc@main.old8");
        Assert.False(tracker.RecordAndCheckChanged("Locals.sum", "0"));
        Assert.False(tracker.RecordAndCheckChanged("Locals.i", "0"));

        tracker.BeginPauseSnapshot("calc@main.old8");
        Assert.True(tracker.RecordAndCheckChanged("Locals.sum", "10"));
        Assert.False(tracker.RecordAndCheckChanged("Locals.i", "0"));

        // 切换到不同函数帧时清空旧快照，不误报变化
        tracker.BeginPauseSnapshot("helper@utils.old8");
        Assert.False(tracker.RecordAndCheckChanged("Locals.sum", "99"));

        tracker.Reset();
        tracker.BeginPauseSnapshot("calc@main.old8");
        Assert.False(tracker.RecordAndCheckChanged("Locals.sum", "10"));
    }

    [Fact]
    public void RunToCursorTracker_PreservesExistingUserBreakpointsAndRemovesTemporaryOnes()
    {
        var tracker = new RunToCursorTracker();
        var temp = tracker.Arm("/demo/main.old8", 42, alreadyHasUserBreakpoint: false);
        Assert.True(tracker.ShouldRemoveOnConsume(temp));
        var consumed = tracker.Consume();
        Assert.NotNull(consumed);
        Assert.Equal(42, consumed!.Line);
        Assert.Null(tracker.Active);

        var existing = tracker.Arm("/demo/main.old8", 12, alreadyHasUserBreakpoint: true);
        Assert.False(tracker.ShouldRemoveOnConsume(existing));
        Assert.NotNull(tracker.Consume());
    }

    [Fact]
    public void DebugReplHistory_NavigatesUpAndDownAndDeduplicatesAdjacent()
    {
        var history = new DebugReplHistory(maxEntries: 3);
        history.Record("x + 1");
        history.Record("x + 1");
        history.Record("items.Count()");
        history.Record("sum * 2");

        Assert.Equal(3, history.Entries.Count);
        Assert.Equal("sum * 2", history.NavigateUp());
        Assert.Equal("items.Count()", history.NavigateUp());
        Assert.Equal("x + 1", history.NavigateUp());
        Assert.Equal("x + 1", history.NavigateUp()); // 已到顶
        Assert.Equal("items.Count()", history.NavigateDown());
        Assert.Equal("sum * 2", history.NavigateDown());
        Assert.Equal("", history.NavigateDown()); // 回到底部清空
    }

    [Fact]
    public void IlExceptionStackParser_ExtractsOld8AndPdbSourceFrames()
    {
        var output = """
            Unhandled exception: System.DivideByZeroException: Attempted to divide by zero.
              [Old8Lang] /workspace/src/math.old8(18:9)
              at Generated.Main() in /workspace/src/main.old8:line 42
              [Old8Lang] /workspace/src/math.old8(18:9)
            """;

        var frames = IlExceptionStackParser.Parse(output);
        Assert.Equal(2, frames.Count);
        Assert.Equal("/workspace/src/math.old8", frames[0].FilePath);
        Assert.Equal(18, frames[0].Line);
        Assert.Equal(9, frames[0].Column);
        Assert.Equal("/workspace/src/main.old8", frames[1].FilePath);
        Assert.Equal(42, frames[1].Line);
    }

    [Fact]
    public void DebugViewModel_ManagesPersistentWatchItemsAndBreakpointGlyphs()
    {
        var vm = new DebugViewModel();
        var w1 = vm.AddWatch("orders.Count()");
        var w2 = vm.AddWatch("orders.Count()");
        Assert.Same(w1, w2);
        Assert.Single(vm.WatchItems);

        vm.RemoveWatch(w1);
        Assert.Empty(vm.WatchItems);

        var logBp = new BreakpointItemViewModel { FilePath = "a.old8", Line = 5, State = BreakpointState.Verified, LogMessage = "x={x}" };
        var condBp = new BreakpointItemViewModel { FilePath = "a.old8", Line = 6, State = BreakpointState.Verified, Condition = "i > 3" };
        Assert.Equal("◆", logBp.StateGlyph);
        Assert.Equal("◉", condBp.StateGlyph);
    }
}
