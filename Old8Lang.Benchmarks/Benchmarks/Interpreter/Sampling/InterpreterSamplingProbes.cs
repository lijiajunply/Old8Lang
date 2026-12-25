using System.Globalization;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Execution;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Sampling;

internal static class SamplingSliceMath
{
    public static (double ElapsedMs, long? AllocatedBytes) PerIteration(MeasurementSlice slice, int batch)
    {
        var elapsed = slice.ElapsedMs / batch;
        long? allocated = slice.AllocatedBytes.HasValue ? slice.AllocatedBytes.Value / batch : null;
        return (elapsed, allocated);
    }
}

/// <summary>
/// S1–S4 采样探针：准备、结果读取与断言在计时外，计时只包围被测动作；
/// 批内每次迭代保持独立解释器/新 AST 等隔离要求，再按批量折算单次耗时与分配。
/// </summary>
public static class InterpreterSamplingProbes
{
    public static InterpreterSample RunCreateInterpreter(
        Old8Host host,
        InterpreterProbeScenario scenario,
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);

        double elapsedMs = 0;
        long? allocatedBytes = null;
        var actual = string.Empty;
        try
        {
            var previous = host.CreateInterpreter();
            var previousAst = previous.Build("previous_only <- 7");
            ExecutionModeDispatcher.Execute(previousAst, previous.Manager);
            if (requiredInt(previous.Manager, "previous_only") != 7)
            {
                throw new InvalidOperationException("前一实例状态准备失败");
            }

            var created = new LangInterpreter?[batch];
            trace?.Invoke("prepare");
            var slice = SynchronousMeasurement.Measure(clock, () =>
            {
                trace?.Invoke("timed-start");
                for (var index = 0; index < batch; index++)
                {
                    created[index] = host.CreateInterpreter();
                }

                trace?.Invoke("timed-end");
            }, allocationSupported: true);
            (elapsedMs, allocatedBytes) = SamplingSliceMath.PerIteration(slice, batch);

            for (var index = 0; index < batch; index++)
            {
                var interpreter = created[index]
                    ?? throw new InvalidOperationException("创建解释器返回 null");
                if (ReferenceEquals(interpreter, previous))
                {
                    throw new InvalidOperationException("创建隔离失败：返回了前一解释器实例");
                }

                if (interpreter.Manager.IsDefined("previous_only"))
                {
                    throw new InvalidOperationException(
                        "创建隔离失败：新解释器可见前一实例用户变量 previous_only");
                }

                var capture = new InterpreterOutputCapture();
                interpreter.OutputProvider = capture;
                var ast = interpreter.Build(scenario.SourceCode);
                ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
                actual = ReadResult(interpreter.Manager, scenario);
                trace?.Invoke("read");
                InterpreterProbeSupport.VerifyResult(actual, scenario, capture);
                trace?.Invoke("verify");
            }

            return Success(InterpreterStage.CreateInterpreter, scenario, processId, sampleIndex,
                elapsedMs, allocatedBytes, actual, batch);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return Failure(InterpreterStage.CreateInterpreter, scenario, processId, sampleIndex,
                elapsedMs, actual, exception, batch);
        }
    }

    public static InterpreterSample RunBuild(
        Old8Host host,
        InterpreterProbeScenario scenario,
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);

        double elapsedMs = 0;
        long? allocatedBytes = null;
        var actual = string.Empty;
        try
        {
            var interpreters = PrepareInterpreters(host, batch);
            var asts = new BlockStatement?[batch];
            trace?.Invoke("prepare");
            var slice = SynchronousMeasurement.Measure(clock, () =>
            {
                trace?.Invoke("timed-start");
                for (var index = 0; index < batch; index++)
                {
                    asts[index] = interpreters[index].Interpreter.Build(scenario.SourceCode);
                }

                trace?.Invoke("timed-end");
            }, allocationSupported: true);
            (elapsedMs, allocatedBytes) = SamplingSliceMath.PerIteration(slice, batch);

            for (var index = 0; index < batch; index++)
            {
                var ast = asts[index] ?? throw new InvalidOperationException("Build 返回 null");
                ExecutionModeDispatcher.Execute(ast, interpreters[index].Interpreter.Manager);
                actual = ReadResult(interpreters[index].Interpreter.Manager, scenario);
                trace?.Invoke("read");
                InterpreterProbeSupport.VerifyResult(actual, scenario, interpreters[index].Capture!);
                trace?.Invoke("verify");
            }

            return Success(InterpreterStage.Build, scenario, processId, sampleIndex,
                elapsedMs, allocatedBytes, actual, batch);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return Failure(InterpreterStage.Build, scenario, processId, sampleIndex,
                elapsedMs, actual, exception, batch);
        }
    }

    public static InterpreterSample RunFirstExecution(
        Old8Host host,
        InterpreterProbeScenario scenario,
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);

        double elapsedMs = 0;
        long? allocatedBytes = null;
        var actual = string.Empty;
        try
        {
            var interpreters = PrepareInterpreters(host, batch);
            var asts = new BlockStatement?[batch];
            for (var index = 0; index < batch; index++)
            {
                asts[index] = interpreters[index].Interpreter.Build(scenario.SourceCode);
            }

            trace?.Invoke("prepare");
            var slice = SynchronousMeasurement.Measure(clock, () =>
            {
                trace?.Invoke("timed-start");
                for (var index = 0; index < batch; index++)
                {
                    ExecutionModeDispatcher.Execute(asts[index]!, interpreters[index].Interpreter.Manager);
                }

                trace?.Invoke("timed-end");
            }, allocationSupported: true);
            (elapsedMs, allocatedBytes) = SamplingSliceMath.PerIteration(slice, batch);

            for (var index = 0; index < batch; index++)
            {
                actual = ReadResult(interpreters[index].Interpreter.Manager, scenario);
                trace?.Invoke("read");
                InterpreterProbeSupport.VerifyResult(actual, scenario, interpreters[index].Capture!);
                trace?.Invoke("verify");
            }

            return Success(InterpreterStage.FirstExecution, scenario, processId, sampleIndex,
                elapsedMs, allocatedBytes, actual, batch);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return Failure(InterpreterStage.FirstExecution, scenario, processId, sampleIndex,
                elapsedMs, actual, exception, batch);
        }
    }

    private static (LangInterpreter Interpreter, InterpreterOutputCapture Capture)[] PrepareInterpreters(
        Old8Host host, int batch)
    {
        var prepared = new (LangInterpreter Interpreter, InterpreterOutputCapture Capture)[batch];
        for (var index = 0; index < batch; index++)
        {
            var interpreter = host.CreateInterpreter();
            var capture = new InterpreterOutputCapture();
            interpreter.OutputProvider = capture;
            prepared[index] = (interpreter, capture);
        }

        return prepared;
    }

    private static int requiredInt(VariateManager manager, string name)
    {
        var value = manager.GetValue(new LangId(name))
            ?? throw new InvalidOperationException($"缺少变量 '{name}'");
        return CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value) is var result && result is >= int.MinValue and <= int.MaxValue
            ? (int)result
            : throw new InvalidOperationException($"变量 '{name}' 超出 Int32");
    }

    private static string ReadResult(VariateManager manager, InterpreterProbeScenario scenario)
    {
        var value = manager.GetValue(new LangId(scenario.ResultVariable))
            ?? throw new InvalidOperationException($"缺少结果变量 '{scenario.ResultVariable}'");
        return CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value)
            .ToString(CultureInfo.InvariantCulture);
    }

    private static InterpreterSample Success(
        InterpreterStage stage,
        InterpreterProbeScenario scenario,
        int processId,
        int sampleIndex,
        double elapsedMs,
        long? allocatedBytes,
        string actual,
        int batch) =>
        new(
            InterpreterSample.CurrentSchemaVersion,
            processId,
            sampleIndex,
            stage.ToId(),
            scenario.Name,
            scenario.SourceId,
            elapsedMs,
            allocatedBytes,
            scenario.Operations,
            scenario.ExpectedResult,
            actual,
            null,
            batch);

    private static InterpreterSample Failure(
        InterpreterStage stage,
        InterpreterProbeScenario scenario,
        int processId,
        int sampleIndex,
        double elapsedMs,
        string actual,
        Exception exception,
        int batch) =>
        InterpreterProbeSupport.FailureSample(
            stage, scenario, processId, sampleIndex, elapsedMs, actual, exception, batch);
}

/// <summary>
/// S4 复用 AST 采样器：独立预热后保留一棵 AST，每个样本前先做 A→B→A 绑定探针，
/// 每批迭代创建全新解释器并只复用同一棵 AST。
/// </summary>
public sealed class ReusedAstSamplingProbe
{
    private readonly Old8Host _host;
    private readonly BlockStatement _ast;

    private ReusedAstSamplingProbe(Old8Host host, InterpreterProbeScenario scenario, BlockStatement ast)
    {
        _host = host;
        Scenario = scenario;
        _ast = ast;
    }

    public InterpreterProbeScenario Scenario { get; }

    public static ReusedAstSamplingProbe Create(
        Old8Host host,
        InterpreterProbeScenario scenario,
        int warmupRounds = 1)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupRounds);

        for (var round = 0; round < warmupRounds; round++)
        {
            var interpreter = host.CreateInterpreter();
            var capture = new InterpreterOutputCapture();
            interpreter.OutputProvider = capture;
            var ast = interpreter.Build(scenario.SourceCode);
            ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
            var actual = Read(interpreter.Manager, scenario.ResultVariable);
            InterpreterProbeSupport.VerifyResult(actual, scenario, capture);
        }

        var builder = host.CreateInterpreter();
        var retained = builder.Build(scenario.SourceCode);
        return new ReusedAstSamplingProbe(host, scenario, retained);
    }

    public InterpreterSample RunSample(
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);

        double elapsedMs = 0;
        long? allocatedBytes = null;
        var actual = string.Empty;
        try
        {
            var binding = ReusedAstProbe.RunBindingIsolation(_host);
            if (!binding.Passed)
            {
                throw new InvalidOperationException($"A→B→A 绑定探针失败：{binding.Error ?? binding.Actual}");
            }

            var interpreters = new (LangInterpreter Interpreter, InterpreterOutputCapture Capture)[batch];
            for (var index = 0; index < batch; index++)
            {
                var interpreter = _host.CreateInterpreter();
                var capture = new InterpreterOutputCapture();
                interpreter.OutputProvider = capture;
                interpreters[index] = (interpreter, capture);
            }

            trace?.Invoke("prepare");
            var slice = SynchronousMeasurement.Measure(clock, () =>
            {
                trace?.Invoke("timed-start");
                for (var index = 0; index < batch; index++)
                {
                    ExecutionModeDispatcher.Execute(_ast, interpreters[index].Interpreter.Manager);
                }

                trace?.Invoke("timed-end");
            }, allocationSupported: true);
            (elapsedMs, allocatedBytes) = SamplingSliceMath.PerIteration(slice, batch);

            for (var index = 0; index < batch; index++)
            {
                actual = Read(interpreters[index].Interpreter.Manager, Scenario.ResultVariable);
                trace?.Invoke("read");
                InterpreterProbeSupport.VerifyResult(actual, Scenario, interpreters[index].Capture);
                trace?.Invoke("verify");
            }

            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                processId,
                sampleIndex,
                InterpreterStage.ReuseAst.ToId(),
                Scenario.Name,
                Scenario.SourceId,
                elapsedMs,
                allocatedBytes,
                Scenario.Operations,
                Scenario.ExpectedResult,
                actual,
                null,
                batch);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.ReuseAst, Scenario, processId, sampleIndex, elapsedMs, actual, exception, batch);
        }
    }

    private static string Read(VariateManager manager, string variable)
    {
        var value = manager.GetValue(new LangId(variable))
            ?? throw new InvalidOperationException($"缺少结果变量 '{variable}'");
        return CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value)
            .ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>S5 会话采样：每批迭代使用全新会话，保持累加器/遮蔽/异常恢复隔离。</summary>
public static class InterpreterSessionSamplingProbe
{
    public static InterpreterProbeScenario ResolveScenario(string scenarioName) =>
        scenarioName switch
        {
            nameof(InterpreterSessionScenarios.Accumulator) => InterpreterSessionScenarios.Accumulator,
            _ when scenarioName == InterpreterSessionScenarios.Accumulator.Name => InterpreterSessionScenarios.Accumulator,
            _ when scenarioName == InterpreterSessionScenarios.Shadowing.Name => InterpreterSessionScenarios.Shadowing,
            _ when scenarioName == InterpreterSessionScenarios.ExceptionRecovery.Name => InterpreterSessionScenarios.ExceptionRecovery,
            _ => throw new InvalidOperationException($"未知 S5 会话场景 '{scenarioName}'")
        };

    public static InterpreterSample Run(
        Old8Host host,
        string scenarioName,
        ISampleClock clock,
        int batch,
        int processId,
        int sampleIndex,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);

        var scenario = ResolveScenario(scenarioName);
        var timer = new SampledStageTimer(clock);
        double elapsedMs = 0;
        long? allocatedBytes = 0;
        var actual = string.Empty;
        try
        {
            for (var index = 0; index < batch; index++)
            {
                var sample = scenario.Name switch
                {
                    _ when scenario == InterpreterSessionScenarios.Accumulator =>
                        InterpreterSessionProbes.RunAccumulatorProbe(host, timer, processId, sampleIndex, trace),
                    _ when scenario == InterpreterSessionScenarios.Shadowing =>
                        InterpreterSessionProbes.RunShadowingProbe(host, timer, processId, sampleIndex, trace),
                    _ => InterpreterSessionProbes.RunExceptionRecoveryProbe(host, timer, processId, sampleIndex, trace)
                };
                if (sample.Error is not null)
                {
                    return sample with { Batch = batch };
                }

                elapsedMs += sample.ElapsedMs;
                allocatedBytes = allocatedBytes.HasValue && sample.AllocatedBytes.HasValue
                    ? allocatedBytes + sample.AllocatedBytes
                    : null;
                actual = sample.Actual;
            }

            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                processId,
                sampleIndex,
                InterpreterStage.Session.ToId(),
                scenario.Name,
                scenario.SourceId,
                elapsedMs / batch,
                allocatedBytes.HasValue ? allocatedBytes.Value / batch : null,
                scenario.Operations,
                scenario.ExpectedResult,
                actual,
                null,
                batch);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.Session, scenario, processId, sampleIndex, elapsedMs, actual, exception, batch);
        }
    }
}
