namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

/// <summary>
/// 解释器正确性样本与有效报告的严格验证器。
/// 任何格式错误、期望/实际不符、错误标记、重复或缺失样本都会阻止生成有效报告。
/// </summary>
public static class InterpreterVerificationValidator
{
    public static IReadOnlyList<string> ValidateSample(
        InterpreterSample sample,
        InterpreterProbeScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(scenario);

        var errors = new List<string>();
        ValidateScenario(scenario, errors);

        if (!string.Equals(sample.SchemaVersion, InterpreterSample.CurrentSchemaVersion, StringComparison.Ordinal))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 格式版本无效：{sample.SchemaVersion}");
        }

        if (sample.ProcessId <= 0)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 进程号必须为正数：{sample.ProcessId}");
        }

        if (sample.SampleIndex < 0)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 轮序不能为负：{sample.SampleIndex}");
        }

        if (!InterpreterStageIds.TryParse(sample.Stage, out _))
        {
            errors.Add($"样本场景 {sample.Scenario} 阶段无效：{sample.Stage}");
        }

        if (!string.Equals(sample.Scenario, scenario.Name, StringComparison.Ordinal))
        {
            errors.Add($"样本场景名不匹配：期望 {scenario.Name}，实际 {sample.Scenario}");
        }

        if (!string.Equals(sample.SourceId, scenario.SourceId, StringComparison.Ordinal))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 源码标识不匹配");
        }

        if (!double.IsFinite(sample.ElapsedMs) || sample.ElapsedMs < 0)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 耗时无效：{sample.ElapsedMs}");
        }

        if (sample.AllocatedBytes is < 0)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 分配量为负：{sample.AllocatedBytes}");
        }

        if (sample.Operations <= 0)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 操作量必须为正数：{sample.Operations}");
        }
        else if (scenario.Operations > 0 && sample.Operations != scenario.Operations)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 操作量不匹配：期望 {scenario.Operations}，实际 {sample.Operations}");
        }

        if (string.IsNullOrEmpty(sample.Expected))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 缺少期望值");
        }
        else if (!string.Equals(sample.Expected, scenario.ExpectedResult, StringComparison.Ordinal))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 期望值与场景定义不符：{sample.Expected}");
        }

        if (string.IsNullOrEmpty(sample.Actual))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 缺少实际值");
        }
        else if (!string.Equals(sample.Actual, sample.Expected, StringComparison.Ordinal))
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 结果不符：期望 {sample.Expected}，实际 {sample.Actual}");
        }

        if (sample.Error is not null)
        {
            errors.Add($"样本 {sample.Stage}/{sample.Scenario} 失败：{sample.Error}");
        }

        return errors;
    }

    public static InterpreterRunValidation ValidateRun(
        string label,
        IReadOnlyList<InterpreterSample>? samples,
        IReadOnlyList<InterpreterProbeScenario>? scenarios,
        int expectedSampleCount)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(label))
        {
            errors.Add("报告标签不能为空");
        }

        if (scenarios is null || scenarios.Count == 0)
        {
            errors.Add("缺少场景定义（零发现）");
        }

        if (expectedSampleCount <= 0)
        {
            errors.Add($"预期样本数量必须为正数：{expectedSampleCount}");
        }

        if (samples is null || samples.Count == 0)
        {
            errors.Add("没有样本（零发现）");
            return new InterpreterRunValidation(false, null, errors);
        }

        if (samples.Count != expectedSampleCount)
        {
            errors.Add($"样本数量不匹配：期望 {expectedSampleCount}，实际 {samples.Count}");
        }

        var scenarioMap = new Dictionary<string, InterpreterProbeScenario>(StringComparer.Ordinal);
        if (scenarios is not null)
        {
            foreach (var scenario in scenarios)
            {
                if (scenario is null)
                {
                    errors.Add("场景定义为空");
                    continue;
                }

                if (!scenarioMap.TryAdd(scenario.Name, scenario))
                {
                    errors.Add($"场景定义重复：{scenario.Name}");
                }

                ValidateScenario(scenario, errors);
            }
        }

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenScenarios = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sample in samples)
        {
            if (sample is null)
            {
                errors.Add("样本为空");
                continue;
            }

            seenScenarios.Add(sample.Scenario);
            if (!scenarioMap.TryGetValue(sample.Scenario, out var scenario))
            {
                errors.Add($"样本引用了未登记场景：{sample.Scenario}");
                continue;
            }

            var key = $"{sample.ProcessId}|{sample.SampleIndex}|{sample.Stage}|{sample.Scenario}";
            if (!seenKeys.Add(key))
            {
                errors.Add($"样本重复：{key}");
            }

            errors.AddRange(ValidateSample(sample, scenario));
        }

        foreach (var scenario in scenarioMap.Values)
        {
            if (!seenScenarios.Contains(scenario.Name))
            {
                errors.Add($"场景 {scenario.Name} 没有样本（零发现）");
            }
        }

        if (errors.Count > 0)
        {
            return new InterpreterRunValidation(false, null, errors);
        }

        return new InterpreterRunValidation(
            true,
            new ValidatedInterpreterRun(label, [.. samples]),
            []);
    }

    private static void ValidateScenario(InterpreterProbeScenario scenario, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(scenario.Name))
        {
            errors.Add("场景名不能为空");
        }

        if (string.IsNullOrWhiteSpace(scenario.SourceCode))
        {
            errors.Add($"场景 {scenario.Name} 源码为空（禁止用空程序替代真实场景）");
        }

        if (scenario.SetupSource is not null && string.IsNullOrWhiteSpace(scenario.SetupSource))
        {
            errors.Add($"场景 {scenario.Name} 准备源码为空");
        }

        if (scenario.AdditionalSources is not null &&
            scenario.AdditionalSources.Any(static source => string.IsNullOrWhiteSpace(source)))
        {
            errors.Add($"场景 {scenario.Name} 存在空的附加源码片段");
        }

        if (string.IsNullOrWhiteSpace(scenario.ResultVariable))
        {
            errors.Add($"场景 {scenario.Name} 结果变量为空");
        }

        if (string.IsNullOrEmpty(scenario.ExpectedResult))
        {
            errors.Add($"场景 {scenario.Name} 缺少独立期望值");
        }

        if (scenario.Operations <= 0)
        {
            errors.Add($"场景 {scenario.Name} 操作量必须为正数：{scenario.Operations}");
        }
    }
}
