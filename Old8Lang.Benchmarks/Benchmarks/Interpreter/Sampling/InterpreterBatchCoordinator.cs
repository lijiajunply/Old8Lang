using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

/// <summary>父进程标定/锁定后的统一批量与校准元数据；校准样本不进入正式采样结果。</summary>
public sealed record InterpreterBatchMetadata(
    int Batch,
    double EmptyTimerOverheadMs,
    bool ResolutionSufficient,
    IReadOnlyList<BatchCalibrationStep> Steps);

/// <summary>
/// 父进程先预热再确定统一批量；锁定批量模式跳过自适应选择，只校验锁定值可用。
/// 5 个独立采样子进程只接收并使用该统一值与元数据，不再各自冷启动标定。
/// </summary>
public static class InterpreterBatchCoordinator
{
    public static InterpreterBatchMetadata Calibrate(
        ISampleClock clock,
        Func<int, InterpreterSample> runProbe,
        int warmupRounds,
        int? lockedBatch = null,
        double minimumBatchMs = BatchCalibrator.DefaultMinimumBatchMs,
        int maxBatch = BatchCalibrator.DefaultMaxBatch,
        int emptyIterations = BatchCalibrator.DefaultEmptyIterations)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(runProbe);
        if (warmupRounds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(warmupRounds), warmupRounds, "预热轮数不能为负");
        }

        if (lockedBatch.HasValue && lockedBatch.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lockedBatch), lockedBatch, "锁定批量必须为正数");
        }

        for (var round = 0; round < warmupRounds; round++)
        {
            var warmupSample = runProbe(1)
                ?? throw new InvalidOperationException("预热探针返回空样本");
            if (warmupSample.Error is not null)
            {
                throw new InvalidOperationException($"预热失败：{warmupSample.Error}");
            }
        }

        if (lockedBatch is int locked)
        {
            var overhead = BatchCalibrator.MeasureEmptyTimerOverhead(clock, emptyIterations);
            var sample = runProbe(locked)
                ?? throw new InvalidOperationException("锁定批量校验返回空样本");
            if (sample.Error is not null)
            {
                throw new InvalidOperationException($"锁定批量 {locked} 校验失败：{sample.Error}");
            }

            if (!double.IsFinite(sample.ElapsedMs) || sample.ElapsedMs < 0)
            {
                throw new InvalidOperationException($"锁定批量 {locked} 耗时无效：{sample.ElapsedMs}");
            }

            var totalMs = sample.ElapsedMs * locked;
            if (!double.IsFinite(totalMs))
            {
                throw new InvalidOperationException($"锁定批量 {locked} 总耗时无效：{totalMs}");
            }

            return new InterpreterBatchMetadata(
                locked,
                overhead,
                totalMs > 0,
                [new BatchCalibrationStep(locked, totalMs)]);
        }

        var calibration = BatchCalibrator.Calibrate(
            clock,
            batch =>
            {
                var sample = runProbe(batch)
                    ?? throw new InvalidOperationException($"批量 {batch} 探针返回空样本");
                if (sample.Error is not null)
                {
                    throw new InvalidOperationException($"批量 {batch} 校准失败：{sample.Error}");
                }

                if (!double.IsFinite(sample.ElapsedMs) || sample.ElapsedMs < 0)
                {
                    throw new InvalidOperationException($"批量 {batch} 耗时无效：{sample.ElapsedMs}");
                }

                var totalMs = sample.ElapsedMs * batch;
                if (!double.IsFinite(totalMs))
                {
                    throw new InvalidOperationException($"批量 {batch} 总耗时无效：{totalMs}");
                }

                return totalMs;
            },
            minimumBatchMs,
            maxBatch,
            emptyIterations);
        return new InterpreterBatchMetadata(
            calibration.Batch,
            calibration.EmptyTimerOverheadMs,
            calibration.ResolutionSufficient,
            calibration.Steps);
    }
}

/// <summary>父进程装配宿主并执行先预热后标定；失败返回 null 并给出错误文本，调用方必须 fail closed。</summary>
public static class InterpreterBatchResolver
{
    public static InterpreterBatchMetadata? Resolve(
        InterpreterSamplingScenario entry,
        int warmupRounds,
        int? lockedBatch,
        out string? error)
    {
        error = null;
        try
        {
            var builder = new Old8HostBuilder();
            OfficialModules.RegisterAll(builder);
            var host = builder.Build();
            host.InstallAsDefault();
            var clock = new StopwatchSampleClock();
            var processId = Environment.ProcessId;
            ReusedAstSamplingProbe? reuseProbe = entry.Stage == "S4"
                ? ReusedAstSamplingProbe.Create(host, entry.Probe, warmupRounds: 1)
                : null;
            return InterpreterBatchCoordinator.Calibrate(
                clock,
                batch => InterpreterSamplingProbeExecutor.Run(
                    entry.Stage, host, entry.Probe, reuseProbe, clock, batch, processId, -1),
                warmupRounds,
                lockedBatch);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            error = $"{entry.Stage}/{entry.Scenario} 批量标定失败：{exception.GetType().Name}: {exception.Message}";
            return null;
        }
    }
}

/// <summary>父进程校准与子进程正式采样共用的阶段分发，避免两处探针路径分叉。</summary>
public static class InterpreterSamplingProbeExecutor
{
    public static InterpreterSample Run(
        string stage,
        Old8Host host,
        InterpreterProbeScenario probe,
        ReusedAstSamplingProbe? reuseProbe,
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null) => stage switch
    {
        "S1" => InterpreterSamplingProbes.RunCreateInterpreter(
            host, probe, clock, batch, processId, sampleIndex, trace),
        "S2" => InterpreterSamplingProbes.RunBuild(
            host, probe, clock, batch, processId, sampleIndex, trace),
        "S3" => InterpreterSamplingProbes.RunFirstExecution(
            host, probe, clock, batch, processId, sampleIndex, trace),
        "S4" => (reuseProbe ?? throw new InvalidOperationException("S4 缺少复用 AST 采样探针"))
            .RunSample(clock, batch, processId, sampleIndex, trace),
        "S5" => InterpreterSessionSamplingProbe.Run(
            host, probe.Name, clock, batch, processId, sampleIndex, trace),
        _ => throw new InvalidOperationException($"未知采样阶段 {stage}")
    };
}
