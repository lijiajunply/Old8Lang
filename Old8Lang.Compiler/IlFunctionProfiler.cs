using System.Diagnostics;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Compiler;

/// <summary>
/// IL 模式的一次函数级别采样：调用次数、累计耗时与线程分配。
/// </summary>
public sealed class IlFunctionMetric
{
    public required string FunctionName { get; init; }

    public int CallCount { get; set; }

    public long TotalTicks { get; set; }

    public long MinTicks { get; set; } = long.MaxValue;

    public long MaxTicks { get; set; }

    public long AllocatedBytes { get; set; }
}

/// <summary>
/// IL 后端轻量函数埋点的运行时端：函数入口压栈、退出（包括异常路径的 finally）弹栈并累计指标。
/// 仅在 <see cref="Enabled"/> 为 true 时记录；<see cref="Old8Lang.Runtime.Options.IlCompilerOptions.FunctionProfilingEnabled"/>
/// 决定是否在生成的 IL 中发射 Enter/Exit 调用。
/// </summary>
public static class IlFunctionProfiler
{
    private sealed class Frame
    {
        public required string Name { get; init; }
        public long StartTicks { get; init; }
        public long AllocatedAtStart { get; init; }
    }

    [ThreadStatic] private static Stack<Frame>? _frames;
    [ThreadStatic] private static Dictionary<string, IlFunctionMetric>? _metrics;

    public static bool Enabled { get; set; }

    public static void Reset()
    {
        _frames = null;
        _metrics = null;
    }

    public static void Enter(string functionName)
    {
        if (!Enabled)
        {
            return;
        }

        (_frames ??= new Stack<Frame>()).Push(new Frame
        {
            Name = functionName,
            StartTicks = Stopwatch.GetTimestamp(),
            AllocatedAtStart = GC.GetAllocatedBytesForCurrentThread()
        });
    }

    public static void Exit()
    {
        if (!Enabled || _frames is null || _frames.Count == 0)
        {
            return;
        }

        var frame = _frames.Pop();
        var elapsed = Stopwatch.GetTimestamp() - frame.StartTicks;
        var allocated = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - frame.AllocatedAtStart);

        var metrics = _metrics ??= new Dictionary<string, IlFunctionMetric>(StringComparer.Ordinal);
        if (!metrics.TryGetValue(frame.Name, out var metric))
        {
            metric = new IlFunctionMetric { FunctionName = frame.Name };
            metrics[frame.Name] = metric;
        }

        metric.CallCount++;
        metric.TotalTicks += elapsed;
        metric.MinTicks = Math.Min(metric.MinTicks, elapsed);
        metric.MaxTicks = Math.Max(metric.MaxTicks, elapsed);
        metric.AllocatedBytes += allocated;
    }

    public static IReadOnlyList<IlFunctionMetric> GetMetrics()
    {
        return _metrics is null ? [] : _metrics.Values.ToArray();
    }
}
