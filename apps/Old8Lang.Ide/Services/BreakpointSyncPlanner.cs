using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Ide.Services;

/// <summary>DAP 断点同步的计划与结果应用：把语言断点映射为适配器请求并回填状态。</summary>
public static class BreakpointSyncPlanner
{
    public static (List<BreakpointItemViewModel> Supported, List<DapSourceBreakpoint> Requested) Plan(
        IEnumerable<BreakpointItemViewModel> all,
        DapCapabilities? capabilities,
        IReadOnlySet<int> conflictingLines)
    {
        var supported = new List<BreakpointItemViewModel>();
        var requested = new List<DapSourceBreakpoint>();
        foreach (var breakpoint in all.OrderBy(b => b.Line))
        {
            breakpoint.State = BreakpointState.Pending;
            breakpoint.ActualLine = null;
            breakpoint.StatusMessage = conflictingLines.Contains(breakpoint.Line)
                ? "多个断点已移动到同一行，请检查各自配置" : null;
            if (!breakpoint.Enabled) continue;

            if (capabilities is null ||
                (!string.IsNullOrWhiteSpace(breakpoint.Condition) && !capabilities.SupportsConditionalBreakpoints) ||
                (!string.IsNullOrWhiteSpace(breakpoint.HitCondition) && !capabilities.SupportsHitConditionalBreakpoints) ||
                (!string.IsNullOrWhiteSpace(breakpoint.LogMessage) && !capabilities.SupportsLogPoints))
            {
                breakpoint.StatusMessage = string.Join("；", new[]
                {
                    breakpoint.StatusMessage, "当前调试适配器不支持此断点配置，未提交"
                }.Where(message => !string.IsNullOrWhiteSpace(message)));
                continue;
            }

            supported.Add(breakpoint);
            requested.Add(new DapSourceBreakpoint(
                breakpoint.Line,
                breakpoint.Condition,
                breakpoint.HitCondition,
                breakpoint.LogMessage));
        }

        return (supported, requested);
    }

    public static void ApplyResults(
        IReadOnlyList<BreakpointItemViewModel> supported,
        IReadOnlyList<DapBreakpointResult> results,
        IReadOnlySet<int> conflictingLines)
    {
        for (var i = 0; i < supported.Count; i++)
        {
            var breakpoint = supported[i];
            if (i < results.Count)
            {
                var result = results[i];
                breakpoint.ActualLine = result.Line;
                breakpoint.StatusMessage = string.Join("；", new[]
                {
                    conflictingLines.Contains(breakpoint.Line) ? "多个断点已移动到同一行，请检查各自配置" : null,
                    result.Message
                }.Where(message => !string.IsNullOrWhiteSpace(message)));
                breakpoint.State = result.Verified ? BreakpointState.Verified : BreakpointState.Rejected;
            }
            else
            {
                breakpoint.State = BreakpointState.Pending;
                breakpoint.ActualLine = null;
                breakpoint.StatusMessage = "适配器未返回该断点的绑定结果";
            }
        }
    }
}
