using System.Diagnostics;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

/// <summary>同步阶段单次测量结果；分配仅在当前线程可用时非空。</summary>
public readonly record struct MeasurementSlice(double ElapsedMs, long? AllocatedBytes, bool AllocationSupported);

/// <summary>可注入的计时时钟，测试使用合成时钟验证边界，运行使用 <see cref="StopwatchSampleClock"/>。</summary>
public interface ISampleClock
{
    long GetTimestamp();

    double GetElapsedMilliseconds(long startTimestamp, long endTimestamp);
}

public sealed class StopwatchSampleClock : ISampleClock
{
    public long GetTimestamp() => Stopwatch.GetTimestamp();

    public double GetElapsedMilliseconds(long startTimestamp, long endTimestamp) =>
        Stopwatch.GetElapsedTime(startTimestamp, endTimestamp).TotalMilliseconds;
}

/// <summary>
/// 同步测量：计时与当前线程分配差值只包围被测动作，跨线程或进程不支持时返回 null。
/// </summary>
public static class SynchronousMeasurement
{
    public static MeasurementSlice Measure(
        ISampleClock clock,
        Action action,
        bool allocationSupported = true)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(action);

        var originThreadId = Environment.CurrentManagedThreadId;
        long beforeAllocated = 0;
        if (allocationSupported)
        {
            beforeAllocated = GC.GetAllocatedBytesForCurrentThread();
        }

        var start = clock.GetTimestamp();
        action();
        var end = clock.GetTimestamp();

        long? allocatedBytes = null;
        if (allocationSupported && Environment.CurrentManagedThreadId == originThreadId)
        {
            var afterAllocated = GC.GetAllocatedBytesForCurrentThread();
            if (afterAllocated >= beforeAllocated)
            {
                allocatedBytes = afterAllocated - beforeAllocated;
            }
        }

        return new MeasurementSlice(
            clock.GetElapsedMilliseconds(start, end),
            allocatedBytes,
            allocatedBytes.HasValue);
    }

    /// <summary>
    /// 校验动作前后的托管线程；跨线程时不采集分配并写 null，禁止用堆净增量替代。
    /// </summary>
    public static long? TryMeasureAllocationOnThread(int originThreadId, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Environment.CurrentManagedThreadId != originThreadId)
        {
            action();
            return null;
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        var after = GC.GetAllocatedBytesForCurrentThread();
        return after >= before ? after - before : null;
    }
}

/// <summary>把可注入时钟与同步分配测量适配到 P1 探针的 <see cref="IStageTimer"/> 契约。</summary>
public sealed class SampledStageTimer(ISampleClock clock, bool allocationSupported = true) : IStageTimer
{
    public StageSlice Measure(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var slice = SynchronousMeasurement.Measure(clock, action, allocationSupported);
        return new StageSlice(slice.ElapsedMs, slice.AllocatedBytes);
    }
}

/// <summary>稳健统计：中位数与绝对中位差（MAD）。不含自动放宽预算逻辑。</summary>
public static class InterpreterStatistics
{
    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        double[] ordered = [.. values.Order()];
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 1
            ? ordered[middle]
            : (ordered[middle - 1] + ordered[middle]) / 2;
    }

    /// <summary>所有值减去中位数后的绝对值的中位数。</summary>
    public static double MedianAbsoluteDeviation(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var median = Median(values);
        double[] deviations = [.. values.Select(value => Math.Abs(value - median))];
        return Median(deviations);
    }

    /// <summary>缺任何一项分配即返回 null，不能误写为 0。</summary>
    public static double? MedianNullable(IReadOnlyList<double?> values)
    {
        if (values.Count == 0 || values.Any(static value => value is null))
        {
            return null;
        }

        return Median([.. values.Select(static value => value!.Value)]);
    }

    public static double? MedianNullable(IReadOnlyList<long?> values)
    {
        if (values.Count == 0 || values.Any(static value => value is null))
        {
            return null;
        }

        return Median([.. values.Select(static value => (double)value!.Value)]);
    }
}

public sealed record BatchCalibrationStep(int Batch, double ElapsedMs);

/// <summary>批量校准结果；记录批量、空计时开销与是否达到计时器分辨率。</summary>
public sealed record BatchCalibrationResult(
    int Batch,
    double EmptyTimerOverheadMs,
    double LastBatchElapsedMs,
    bool ResolutionSufficient,
    IReadOnlyList<BatchCalibrationStep> Steps);

/// <summary>
/// 短阶段批量标定：从 1 开始按 2 倍扩大批量直到单批耗时达到下限或达到上限；
/// 同时测量空动作的计时开销，调用方必须记录批量并在版本对照中要求同批量。
/// </summary>
public static class BatchCalibrator
{
    public const double DefaultMinimumBatchMs = 0.2;
    public const int DefaultMaxBatch = 4096;
    public const int DefaultEmptyIterations = 5;

    public static BatchCalibrationResult Calibrate(
        ISampleClock clock,
        Func<int, double> measureBatchMs,
        double minimumBatchMs = DefaultMinimumBatchMs,
        int maxBatch = DefaultMaxBatch,
        int emptyIterations = DefaultEmptyIterations)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(measureBatchMs);
        if (!double.IsFinite(minimumBatchMs) || minimumBatchMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumBatchMs), minimumBatchMs, "批量校准下限必须为正有限数");
        }

        if (maxBatch < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBatch), maxBatch, "最大批量必须为正数");
        }

        var emptyOverheadMs = MeasureEmptyTimerOverhead(clock, emptyIterations);
        var steps = new List<BatchCalibrationStep>();
        var batch = 1;
        double elapsed = 0;
        while (true)
        {
            elapsed = measureBatchMs(batch);
            if (!double.IsFinite(elapsed) || elapsed < 0)
            {
                throw new InvalidOperationException($"批量 {batch} 的测量耗时无效：{elapsed}");
            }

            steps.Add(new BatchCalibrationStep(batch, elapsed));
            if (elapsed >= minimumBatchMs || batch >= maxBatch)
            {
                break;
            }

            var next = Math.Min(batch * 2, maxBatch);
            if (next == batch)
            {
                break;
            }

            batch = next;
        }

        return new BatchCalibrationResult(
            batch,
            emptyOverheadMs,
            elapsed,
            elapsed > 0,
            [.. steps]);
    }

    /// <summary>独立测量空动作计时开销；供锁定批量与自动校准共用，不改变批量算法。</summary>
    public static double MeasureEmptyTimerOverhead(
        ISampleClock clock,
        int emptyIterations = DefaultEmptyIterations)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (emptyIterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(emptyIterations), emptyIterations, "空计时测量次数必须为正数");
        }

        var emptySamples = new List<double>(emptyIterations);
        for (var index = 0; index < emptyIterations; index++)
        {
            emptySamples.Add(SynchronousMeasurement.Measure(clock, static () => { }, allocationSupported: false).ElapsedMs);
        }

        return InterpreterStatistics.Median(emptySamples);
    }
}
