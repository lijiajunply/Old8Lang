using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

/// <summary>
/// 只读完整原始样本的严格汇总器：失败命令、缺进程、缺轮次、重复、零发现、
/// 期望/实际不符、错误标记、源码标识不符或批量不一致时拒绝生成有效报告。
/// </summary>
public static class InterpreterReportAggregator
{
    public static InterpreterAggregationResult Aggregate(
        IReadOnlyList<InterpreterProcessCapture>? captures,
        IReadOnlyList<InterpreterExpectedGroup>? expectedGroups,
        IEnumerable<string>? loadErrors = null,
        IReadOnlyList<string>? rawFiles = null,
        string label = "baseline",
        InterpreterReportEnvironment? environment = null,
        InterpreterReportParameters? parameters = null)
    {
        var errors = new List<string>();
        if (loadErrors is not null)
        {
            errors.AddRange(loadErrors);
        }

        if (captures is null || captures.Count == 0)
        {
            errors.Add("没有进程样本（零发现）");
        }

        if (expectedGroups is null || expectedGroups.Count == 0)
        {
            errors.Add("缺少预期采样组（零发现）");
        }

        if (errors.Count > 0)
        {
            return new InterpreterAggregationResult(false, null, errors);
        }

        if (parameters?.LockedBatch is int invalidLocked && invalidLocked <= 0)
        {
            errors.Add($"锁定批量必须为正数：{invalidLocked}");
        }

        var groupMap = new Dictionary<string, InterpreterExpectedGroup>(StringComparer.Ordinal);
        foreach (var group in expectedGroups!)
        {
            if (group is null)
            {
                errors.Add("预期采样组为空");
                continue;
            }

            var key = Key(group.Stage, group.Scenario);
            if (!groupMap.TryAdd(key, group))
            {
                errors.Add($"预期采样组重复：{key}");
                continue;
            }

            if (group.ProcessCount <= 0)
            {
                errors.Add($"采样组 {key} 的进程数必须为正数：{group.ProcessCount}");
            }

            if (group.Rounds <= 0)
            {
                errors.Add($"采样组 {key} 的正式轮数必须为正数：{group.Rounds}");
            }

            if (group.Warmup < 0)
            {
                errors.Add($"采样组 {key} 的预热轮数不能为负：{group.Warmup}");
            }

            var probe = InterpreterSamplingCatalog.FindProbe(group.Stage, group.Scenario);
            if (probe is null)
            {
                errors.Add($"采样组 {key} 未登记场景");
            }
            else if (!string.Equals(probe.SourceId, group.SourceId, StringComparison.Ordinal))
            {
                errors.Add($"采样组 {key} 源码标识与场景目录不符");
            }
        }

        var capturesByGroup = new Dictionary<string, List<InterpreterProcessCapture>>(StringComparer.Ordinal);
        var usedProcessIndices = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (var capture in captures!)
        {
            if (capture is null)
            {
                errors.Add("进程样本为空");
                continue;
            }

            var key = Key(capture.Stage, capture.Scenario);
            if (!groupMap.TryGetValue(key, out var expected))
            {
                errors.Add($"样本引用了未预期的阶段/场景：{key}");
                continue;
            }

            ValidateCapture(capture, expected, errors);
            if (parameters?.LockedBatch is int lockedBatch && lockedBatch > 0 &&
                capture.Stage != "S0" && capture.Batch != lockedBatch)
            {
                errors.Add($"进程样本 {key} 批量与锁定值不一致：锁定 {lockedBatch}，实际 {capture.Batch}");
            }

            if (!capturesByGroup.TryGetValue(key, out var list))
            {
                list = [];
                capturesByGroup[key] = list;
                usedProcessIndices[key] = [];
            }

            list.Add(capture);
            if (!usedProcessIndices[key].Add(capture.ProcessIndex))
            {
                errors.Add($"样本 {key} 进程序号重复：{capture.ProcessIndex}");
            }
        }

        var orderedGroups = expectedGroups!.OrderBy(group => InterpreterSamplingCatalog.StageOrder(group.Stage))
            .ThenBy(group => group.Scenario, StringComparer.Ordinal)
            .ToList();
        foreach (var group in orderedGroups)
        {
            var key = Key(group.Stage, group.Scenario);
            if (!capturesByGroup.TryGetValue(key, out var list))
            {
                errors.Add($"采样组 {key} 缺少全部进程样本（零发现）");
                continue;
            }

            if (list.Count != group.ProcessCount)
            {
                errors.Add($"采样组 {key} 进程样本数量不匹配：期望 {group.ProcessCount}，实际 {list.Count}");
            }

            for (var processIndex = 0; processIndex < group.ProcessCount; processIndex++)
            {
                if (!usedProcessIndices[key].Contains(processIndex))
                {
                    errors.Add($"采样组 {key} 缺少进程序号 {processIndex} 的样本");
                }
            }

            var batches = list.Select(static item => item.Batch).Distinct().ToArray();
            if (batches.Length > 1)
            {
                errors.Add($"采样组 {key} 各进程批量不一致：{string.Join(",", batches.Order())}");
            }

            if (capturesByGroup.TryGetValue(key, out var groupCaptures))
            {
                var languages = groupCaptures.Select(static item => item.SourceId).Distinct(StringComparer.Ordinal).ToArray();
                if (languages.Length > 1)
                {
                    errors.Add($"采样组 {key} 各进程源码标识不一致");
                }
            }
        }

        if (errors.Count > 0)
        {
            return new InterpreterAggregationResult(false, null, [.. errors]);
        }

        var summaries = new List<InterpreterScenarioSummary>(orderedGroups.Count);
        var allSamples = new List<InterpreterSample>();
        foreach (var group in orderedGroups)
        {
            var key = Key(group.Stage, group.Scenario);
            var groupCaptures = capturesByGroup[key].OrderBy(static item => item.ProcessIndex).ToList();
            var probe = InterpreterSamplingCatalog.FindProbe(group.Stage, group.Scenario)!;
            var category = InterpreterSamplingCatalog.All.First(item =>
                item.Stage == group.Stage && item.Scenario == group.Scenario).Category;
            var operations = probe.Operations;

            var processMedians = new List<double>();
            var processAllocations = new List<double?>();
            foreach (var capture in groupCaptures)
            {
                var orderedSamples = capture.Samples.OrderBy(static item => item.SampleIndex).ToList();
                allSamples.AddRange(orderedSamples);
                processMedians.Add(InterpreterStatistics.Median(
                    [.. orderedSamples.Select(static sample => sample.ElapsedMs)]));
                processAllocations.Add(orderedSamples.Any(static sample => sample.AllocatedBytes is null)
                    ? null
                    : InterpreterStatistics.Median(
                        [.. orderedSamples.Select(static sample => (double)sample.AllocatedBytes!.Value)]));
            }

            var medianMs = InterpreterStatistics.Median(processMedians);
            var madMs = InterpreterStatistics.MedianAbsoluteDeviation(processMedians);
            var medianAllocated = InterpreterStatistics.MedianNullable(processAllocations);
            var sampleCount = groupCaptures.Sum(static capture => capture.Samples.Count);
            summaries.Add(new InterpreterScenarioSummary(
                group.Stage,
                group.Scenario,
                probe.SourceId,
                category,
                operations,
                probeOperationsUnit(group.Stage, category),
                groupCaptures.Count,
                sampleCount,
                groupCaptures[0].Batch,
                processMedians,
                medianMs,
                madMs,
                InterpreterSamplingCatalog.ReportedUnit(group.Stage),
                InterpreterSamplingCatalog.ReportedValue(group.Stage, medianMs),
                InterpreterSamplingCatalog.ReportedValue(group.Stage, madMs),
                medianMs / operations,
                madMs / operations,
                processAllocations,
                medianAllocated,
                medianAllocated.HasValue ? medianAllocated.Value / operations : null,
                InterpreterStatistics.Median([.. groupCaptures.Select(static capture => capture.EmptyTimerOverheadMs)]),
                groupCaptures.All(static capture => capture.AllocationSupported),
                groupCaptures.All(static capture => capture.ResolutionSufficient)));
        }

        var report = new InterpreterSamplingReport(
            InterpreterSamplingCatalog.SchemaVersion,
            label,
            DateTime.UtcNow,
            environment ?? UnknownEnvironment(),
            parameters ?? new InterpreterReportParameters(0, 0, 0, 0, null, label),
            rawFiles ?? [],
            summaries,
            allSamples);
        return new InterpreterAggregationResult(true, report, []);
    }

    private static string probeOperationsUnit(string stage, string category) => stage switch
    {
        "S0" => "launch",
        "S1" => "instance",
        "S5" => "session",
        _ => category
    };

    private static void ValidateCapture(
        InterpreterProcessCapture capture,
        InterpreterExpectedGroup expected,
        List<string> errors)
    {
        var key = Key(capture.Stage, capture.Scenario);
        if (!string.Equals(capture.SchemaVersion, InterpreterSamplingCatalog.SchemaVersion, StringComparison.Ordinal))
        {
            errors.Add($"进程样本 {key} 格式版本无效：{capture.SchemaVersion}");
        }

        if (capture.Error is not null)
        {
            errors.Add($"进程样本 {key} 失败：{capture.Error}");
        }

        if (capture.ProcessId <= 0)
        {
            errors.Add($"进程样本 {key} 进程号必须为正数：{capture.ProcessId}");
        }

        if (capture.ProcessIndex < 0)
        {
            errors.Add($"进程样本 {key} 进程序号不能为负：{capture.ProcessIndex}");
        }

        if (capture.Warmup != expected.Warmup)
        {
            errors.Add($"进程样本 {key} 预热轮数不匹配：期望 {expected.Warmup}，实际 {capture.Warmup}");
        }

        if (capture.Rounds != expected.Rounds)
        {
            errors.Add($"进程样本 {key} 正式轮数不匹配：期望 {expected.Rounds}，实际 {capture.Rounds}");
        }

        if (capture.Batch < 1)
        {
            errors.Add($"进程样本 {key} 批量必须为正数：{capture.Batch}");
        }

        if (!double.IsFinite(capture.EmptyTimerOverheadMs) || capture.EmptyTimerOverheadMs < 0)
        {
            errors.Add($"进程样本 {key} 空计时开销无效：{capture.EmptyTimerOverheadMs}");
        }

        if (!string.Equals(capture.SourceId, expected.SourceId, StringComparison.Ordinal))
        {
            errors.Add($"进程样本 {key} 源码标识与预期不符");
        }

        if (capture.Samples is null)
        {
            errors.Add($"进程样本 {key} 缺少原始样本");
            return;
        }

        if (capture.Samples.Count != capture.Rounds)
        {
            errors.Add($"进程样本 {key} 样本数量不匹配：期望 {capture.Rounds}，实际 {capture.Samples.Count}");
        }

        var probe = InterpreterSamplingCatalog.FindProbe(capture.Stage, capture.Scenario);
        if (probe is null)
        {
            errors.Add($"进程样本 {key} 场景未登记");
            return;
        }

        var seenIndices = new HashSet<int>();
        foreach (var sample in capture.Samples)
        {
            if (sample is null)
            {
                errors.Add($"进程样本 {key} 含空样本");
                continue;
            }

            if (sample.ProcessId != capture.ProcessId)
            {
                errors.Add($"进程样本 {key} 的样本进程号不一致：{sample.ProcessId}");
            }

            if (sample.Batch != capture.Batch)
            {
                errors.Add($"进程样本 {key} 的样本批量不一致：{sample.Batch}");
            }

            if (sample.SampleIndex < 0 || sample.SampleIndex >= capture.Rounds)
            {
                errors.Add($"进程样本 {key} 轮序越界：{sample.SampleIndex}");
            }
            else if (!seenIndices.Add(sample.SampleIndex))
            {
                errors.Add($"进程样本 {key} 轮序重复：{sample.SampleIndex}");
            }

            errors.AddRange(InterpreterVerificationValidator.ValidateSample(sample, probe));
        }

        for (var round = 0; round < capture.Rounds; round++)
        {
            if (!seenIndices.Contains(round))
            {
                errors.Add($"进程样本 {key} 缺少轮次 {round} 的样本");
            }
        }
    }

    private static string Key(string stage, string scenario) => $"{stage}/{scenario}";

    private static InterpreterReportEnvironment UnknownEnvironment() =>
        new(DateTime.UtcNow, "unknown", "unknown", "unknown", "unknown", "unknown",
            "unknown", 0, "unknown", "unknown", "unknown");
}

/// <summary>同机同代码比较与初拟调查阈值（不作 CI 失败线，不自动放宽预算）。</summary>
public static class InterpreterReportComparer
{
    public const double MedianDifferenceThresholdPercent = 10;
    public const double MadOverMedianThreshold = 0.05;

    public static InterpreterReportComparison Compare(
        InterpreterSamplingReport baseline,
        InterpreterSamplingReport candidate)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);

        var reasons = new List<string>();
        if (!string.Equals(baseline.Environment.OsDescription, candidate.Environment.OsDescription, StringComparison.Ordinal) ||
            !string.Equals(baseline.Environment.OsArchitecture, candidate.Environment.OsArchitecture, StringComparison.Ordinal) ||
            !string.Equals(baseline.Environment.ProcessArchitecture, candidate.Environment.ProcessArchitecture, StringComparison.Ordinal) ||
            baseline.Environment.ProcessorCount != candidate.Environment.ProcessorCount ||
            !string.Equals(baseline.Environment.FrameworkDescription, candidate.Environment.FrameworkDescription, StringComparison.Ordinal) ||
            !string.Equals(baseline.Environment.RuntimeVersion, candidate.Environment.RuntimeVersion, StringComparison.Ordinal))
        {
            reasons.Add("机器或运行时环境不同，标记不可比");
        }

        var baselineMap = baseline.Summaries.ToDictionary(
            static item => $"{item.Stage}/{item.Scenario}", StringComparer.Ordinal);
        var candidateMap = candidate.Summaries.ToDictionary(
            static item => $"{item.Stage}/{item.Scenario}", StringComparer.Ordinal);
        if (!baselineMap.Keys.Order().SequenceEqual(candidateMap.Keys.Order(), StringComparer.Ordinal))
        {
            reasons.Add("场景集合不同，标记不可比");
        }

        var scenarioComparisons = new List<InterpreterScenarioComparison>();
        foreach (var (key, left) in baselineMap)
        {
            if (!candidateMap.TryGetValue(key, out var right))
            {
                continue;
            }

            var scenarioReasons = new List<string>();
            var comparable = true;
            if (!string.Equals(left.SourceId, right.SourceId, StringComparison.Ordinal))
            {
                comparable = false;
                scenarioReasons.Add("场景源码标识不同");
            }

            if (left.Batch != right.Batch)
            {
                comparable = false;
                scenarioReasons.Add($"批量不同：{left.Batch} vs {right.Batch}");
            }

            if (left.Operations != right.Operations)
            {
                comparable = false;
                scenarioReasons.Add($"操作量不同：{left.Operations} vs {right.Operations}");
            }

            double? differencePercent = null;
            var leftNoise = left.MedianMs > 0 ? left.MadMs / left.MedianMs : double.PositiveInfinity;
            var rightNoise = right.MedianMs > 0 ? right.MadMs / right.MedianMs : double.PositiveInfinity;
            var unstable = false;
            if (comparable)
            {
                if (left.MedianMs <= 0 || right.MedianMs <= 0)
                {
                    unstable = true;
                    scenarioReasons.Add("中位数为零或无效，精度不足");
                }
                else
                {
                    differencePercent = Math.Abs(left.MedianMs - right.MedianMs) / left.MedianMs * 100.0;
                    if (differencePercent > MedianDifferenceThresholdPercent)
                    {
                        unstable = true;
                        scenarioReasons.Add($"中位数差 {differencePercent:0.##}% 超过 {MedianDifferenceThresholdPercent}%");
                    }
                }

                if (leftNoise > MadOverMedianThreshold || rightNoise > MadOverMedianThreshold)
                {
                    unstable = true;
                    scenarioReasons.Add($"MAD/中位数超过 {MadOverMedianThreshold:P0}");
                }
            }

            scenarioComparisons.Add(new InterpreterScenarioComparison(
                left.Stage,
                left.Scenario,
                comparable,
                unstable,
                differencePercent,
                leftNoise,
                rightNoise,
                scenarioReasons));
        }

        if (scenarioComparisons.Any(static item => !item.IsComparable))
        {
            reasons.Add("存在源码标识/批量/操作量不同的场景，标记不可比");
        }

        return new InterpreterReportComparison(reasons.Count == 0, reasons, scenarioComparisons);
    }
}
