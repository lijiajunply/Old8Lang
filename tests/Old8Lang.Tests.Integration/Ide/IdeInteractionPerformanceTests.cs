using System.Diagnostics;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Editor;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeInteractionPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void ContextMenuAndBreakpointMenuModelBuildP95StaysWithinFiftyMilliseconds()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var context = new IdeCommandContext
        {
            HasActiveDocument = true,
            ActiveDocumentIsOld8 = true,
            IsLspRunning = true,
            IsMacOs = true
        };
        var native = new EditorNativeEditAvailability(true, true, true, true, true, true, true);
        var run = new EditorContextRunAvailability(HasSelection: true, HasExistingFile: true);

        void BuildMenus()
        {
            var groups = EditorContextMenuModel.Build(
                registry,
                context,
                native,
                hasSymbolTarget: true,
                runAvailability: run);
            var breakpointItems = BreakpointMarginMenuModel.Build(
                hasBreakpoint: true,
                enabled: true,
                canToggleBreakpoint: true);
            Assert.NotEmpty(groups);
            Assert.NotEmpty(breakpointItems);
        }

        for (var warmup = 128; warmup > 0; warmup--)
        {
            BuildMenus();
        }

        const int iterations = 1000;
        var samples = new double[iterations];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var start = Stopwatch.GetTimestamp();
            BuildMenus();
            samples[iteration] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(samples);
        var p50 = samples[iterations / 2];
        var p95 = samples[(int)Math.Ceiling(iterations * 0.95) - 1];
        var max = samples[^1];
        output.WriteLine(
            "Context menu/breakpoint menu model build: P50={0:F4}ms P95={1:F4}ms max={2:F4}ms",
            p50,
            p95,
            max);
        Assert.True(p95 <= 50, $"菜单模型构建 P95 {p95:F3}ms 超过 50ms 冒烟预算。");
    }
}
