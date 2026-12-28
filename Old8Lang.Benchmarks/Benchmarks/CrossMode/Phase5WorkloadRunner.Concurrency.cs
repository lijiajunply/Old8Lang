using System.Globalization;
using System.Text;
using Old8Lang.Concurrency;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>一组并发扩展性配置。</summary>
internal readonly record struct ConcurrencyCase(string Mode, int Workers, int ItemsPerWorker)
{
    public long TotalMessages => (long)Workers * ItemsPerWorker;
}

/// <summary>单消息延迟探针的一次原始测量。</summary>
internal readonly record struct MessageLatencySample(int ActualCount, double[] LatencyUs, double ElapsedSeconds);

/// <summary>并发用例的循环、报告与失败诊断；测量本体留在主文件，由委托传入。</summary>
public static partial class Phase5WorkloadRunner
{
    /// <summary>逐组测量；单组失败写入报告与标准错误后继续下一组，任一失败返回 false。</summary>
    internal static bool RunConcurrencyCases(
        StringBuilder sb,
        IReadOnlyList<ConcurrencyCase> cases,
        Func<ConcurrencyCase, string> measure,
        TextWriter errorLog,
        TextWriter? outputLog = null)
    {
        bool success = true;
        foreach (var item in cases)
        {
            var (mode, workers, _) = item;
            long totalMsgs = item.TotalMessages;
            Phase5FailureLog.TryWriteLine(outputLog ?? ExecutionOutput.Out,
                $"  测试并发: {Phase5FailureLog.Sanitize(mode)} | {workers}P+{workers}C | {totalMsgs:N0} msgs...");
            try
            {
                sb.AppendLine(measure(item));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                success = false;
                var reason = Phase5FailureLog.Reason(ex);
                sb.AppendLine($"| {Phase5FailureLog.Markdown(Phase5FailureLog.Sanitize(mode))} | {workers}P+{workers}C | {totalMsgs:N0} | - | - | - | - | - | - | FAIL: {Phase5FailureLog.Markdown(reason)} |");
                Phase5FailureLog.Write(outputLog ?? ExecutionOutput.Out, "batch-scaling", mode, workers, totalMsgs, actual: null, ex, reason);
                Phase5FailureLog.Write(errorLog, "batch-scaling", mode, workers, totalMsgs, actual: null, ex, reason);
            }
        }

        return success;
    }

    internal static bool TryWriteConcurrencyReport(Action write, TextWriter errorLog, TextWriter? outputLog = null)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception error) when (Phase5FailureLog.IsNonFatal(error))
        {
            var reason = Phase5FailureLog.Reason(error);
            Phase5FailureLog.Write(outputLog ?? ExecutionOutput.Out, "report", "concurrency", 0, 0, null, error, reason);
            Phase5FailureLog.Write(errorLog, "report", "concurrency", 0, 0, null, error, reason);
            return false;
        }
    }

    internal static bool RunSingleMessageLatencyProbe(
        StringBuilder sb,
        string label,
        int workers,
        int itemsPerWorker,
        Func<int, int, int, MessageLatencySample> measure,
        TextWriter errorLog,
        TextWriter? outputLog = null)
    {
        int totalMsgs = workers * itemsPerWorker;
        int channelId = ResourceManager.CreateBoundedChannel(2048);
        try
        {
            var (actualCount, latencyUs, elapsedSeconds) = measure(channelId, workers, itemsPerWorker);
            if (actualCount != totalMsgs)
            {
                sb.AppendLine($"| {Phase5FailureLog.Markdown(Phase5FailureLog.Sanitize(label))} | {workers}P+{workers}C | {actualCount:N0} | - | - | - | - | FAIL ({actualCount}/{totalMsgs}) |");
                Phase5FailureLog.WriteMismatch(errorLog, "message-latency", label, workers, totalMsgs, actualCount);
                Phase5FailureLog.WriteMismatch(outputLog ?? ExecutionOutput.Out, "message-latency", label, workers, totalMsgs, actualCount);
                return false;
            }

            Array.Sort(latencyUs);
            double p50 = Percentile(latencyUs, 0.50);
            double p95 = Percentile(latencyUs, 0.95);
            double p99 = Percentile(latencyUs, 0.99);
            double probeThroughput = totalMsgs / elapsedSeconds;
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {label} | {workers}P+{workers}C | {totalMsgs:N0} | {p50:F2} | {p95:F2} | {p99:F2} | {probeThroughput:N0} | PASS ({totalMsgs}/{totalMsgs}) |");
            return true;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            var reason = Phase5FailureLog.Reason(ex);
            sb.AppendLine($"| {Phase5FailureLog.Markdown(Phase5FailureLog.Sanitize(label))} | {workers}P+{workers}C | 0 | - | - | - | - | FAIL: {Phase5FailureLog.Markdown(reason)} |");
            Phase5FailureLog.Write(outputLog ?? ExecutionOutput.Out, "message-latency", label, workers, totalMsgs, actual: null, ex, reason);
            Phase5FailureLog.Write(errorLog, "message-latency", label, workers, totalMsgs, actual: null, ex, reason);
            return false;
        }
        finally
        {
            ResourceManager.DisposeChannel(channelId);
        }
    }
}
