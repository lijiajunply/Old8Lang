namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>分层测量共用的稳健统计。</summary>
internal static class VmTieringStatistics
{
    public static double Median(IReadOnlyCollection<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        double[] ordered = [.. values.Order()];
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 1 ? ordered[middle] : (ordered[middle - 1] + ordered[middle]) / 2;
    }

    /// <summary>进程间离散度：(最大 - 最小) / 中位数。</summary>
    public static double Spread(IReadOnlyCollection<double> processMedians) =>
        processMedians.Count < 2 ? 0 : (processMedians.Max() - processMedians.Min()) / Median(processMedians);
}
