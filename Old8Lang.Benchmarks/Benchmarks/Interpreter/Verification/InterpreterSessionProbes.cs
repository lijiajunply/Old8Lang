using System.Globalization;
using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

/// <summary>
/// S5 持久会话正确性场景：累加器、同名遮蔽、异常恢复。
/// 每批使用全新解释器会话，声明函数与状态一次，随后连续执行无解析片段。
/// </summary>
public static class InterpreterSessionScenarios
{
    private const string AccumulatorSetup = """
        counter <- 0

        func increment():int {
            counter <- counter + 1
            return counter
        }
        """;

    private const string ShadowingSetup = """
        value <- 10

        func bump(value:int):int {
            value <- value + 1
            return value
        }
        """;

    private const string RecoverySetup = """
        state <- 0

        func add(n:int):int {
            if n < 0 {
                throw "negative"
            }
            state <- state + n
            return state
        }
        """;

    public static InterpreterProbeScenario Accumulator { get; } = new(
        Name: "SessionAccumulator_100",
        SourceCode: "step <- increment()",
        ResultVariable: "step",
        ExpectedResult: $"{string.Join(",", Enumerable.Range(1, 100))};counter=100",
        Operations: 100,
        SetupSource: AccumulatorSetup);

    public static InterpreterProbeScenario Shadowing { get; } = new(
        Name: "SessionShadowing",
        SourceCode: "shadow_result <- bump(5)",
        ResultVariable: "shadow_result",
        ExpectedResult: "6;value=10",
        Operations: 1,
        SetupSource: ShadowingSetup);

    public static InterpreterProbeScenario ExceptionRecovery { get; } = new(
        Name: "SessionExceptionRecovery",
        SourceCode: "result <- add(5)",
        ResultVariable: "result",
        ExpectedResult: "5;threw;12;state=12",
        Operations: 3,
        SetupSource: RecoverySetup,
        AdditionalSources: ["result <- add(-1)", "result <- add(7)"]);
}

/// <summary>
/// S5 会话探针：每批全新会话、状态独立重置，校验完整序列、最终状态和异常后的下一次调用。
/// </summary>
public static class InterpreterSessionProbes
{
    public static InterpreterSample RunAccumulatorProbe(
        Old8Host host,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(timer);

        var scenario = InterpreterSessionScenarios.Accumulator;
        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        long? allocatedBytes = 0;
        var actual = string.Empty;
        try
        {
            var session = host.CreateInterpreter();
            session.OutputProvider = new InterpreterOutputCapture();
            ExecuteSource(session, scenario.SetupSource!);
            var stepAst = session.Build(scenario.SourceCode);

            trace?.Invoke("prepare");
            var buffer = new long[100];
            for (var index = 0; index < buffer.Length; index++)
            {
                var slice = timer.Measure(() =>
                {
                    trace?.Invoke("timed-start");
                    ExecutionModeDispatcher.Execute(stepAst, session.Manager);
                    trace?.Invoke("timed-end");
                });
                elapsedMs += slice.ElapsedMs;
                allocatedBytes = AccumulateAllocated(allocatedBytes, slice.AllocatedBytes);
                buffer[index] = ReadInt64(session.Manager, "step");
            }

            var counter = ReadInt64(session.Manager, "counter");
            actual = $"{string.Join(",", buffer.Select(static value => value.ToString(CultureInfo.InvariantCulture)))};counter={counter.ToString(CultureInfo.InvariantCulture)}";
            trace?.Invoke("read");
            if (!string.Equals(actual, scenario.ExpectedResult, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"会话累加结果不符：期望 {scenario.ExpectedResult}，实际 {actual}");
            }

            trace?.Invoke("verify");
            return CreateSample(InterpreterStage.Session, scenario, pid, sampleIndex, elapsedMs, actual, allocatedBytes);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.Session,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    public static InterpreterSample RunShadowingProbe(
        Old8Host host,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(timer);

        var scenario = InterpreterSessionScenarios.Shadowing;
        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        long? allocatedBytes = 0;
        var actual = string.Empty;
        try
        {
            var session = host.CreateInterpreter();
            session.OutputProvider = new InterpreterOutputCapture();
            ExecuteSource(session, scenario.SetupSource!);
            var stepAst = session.Build(scenario.SourceCode);

            trace?.Invoke("prepare");
            var slice = timer.Measure(() =>
            {
                trace?.Invoke("timed-start");
                ExecutionModeDispatcher.Execute(stepAst, session.Manager);
                trace?.Invoke("timed-end");
            });
            elapsedMs = slice.ElapsedMs;
            allocatedBytes = slice.AllocatedBytes;

            var result = ReadInt64(session.Manager, "shadow_result");
            var globalValue = ReadInt64(session.Manager, "value");
            actual = $"{result.ToString(CultureInfo.InvariantCulture)};value={globalValue.ToString(CultureInfo.InvariantCulture)}";
            trace?.Invoke("read");
            if (!string.Equals(actual, scenario.ExpectedResult, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"会话同名遮蔽结果不符：期望 {scenario.ExpectedResult}，实际 {actual}");
            }

            trace?.Invoke("verify");
            return CreateSample(InterpreterStage.Session, scenario, pid, sampleIndex, elapsedMs, actual, allocatedBytes);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.Session,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    public static InterpreterSample RunExceptionRecoveryProbe(
        Old8Host host,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0,
        Action<string>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(timer);

        var scenario = InterpreterSessionScenarios.ExceptionRecovery;
        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        long? allocatedBytes = 0;
        var actual = string.Empty;
        try
        {
            var session = host.CreateInterpreter();
            session.OutputProvider = new InterpreterOutputCapture();
            ExecuteSource(session, scenario.SetupSource!);
            var firstAst = session.Build(scenario.SourceCode);
            var failingAst = session.Build(scenario.AdditionalSources![0]);
            var afterErrorAst = session.Build(scenario.AdditionalSources[1]);

            trace?.Invoke("prepare");
            var firstSlice = timer.Measure(() =>
            {
                trace?.Invoke("timed-start");
                ExecutionModeDispatcher.Execute(firstAst, session.Manager);
                trace?.Invoke("timed-end");
            });
            elapsedMs += firstSlice.ElapsedMs;
            allocatedBytes = AccumulateAllocated(allocatedBytes, firstSlice.AllocatedBytes);
            var first = ReadInt64(session.Manager, "result");

            var threw = false;
            var failingSlice = timer.Measure(() =>
            {
                trace?.Invoke("timed-start");
                try
                {
                    ExecutionModeDispatcher.Execute(failingAst, session.Manager);
                }
                catch (Exception exception) when (
                    exception is Old8Exception or LangThrownException &&
                    exception.Message.Contains("negative", StringComparison.Ordinal))
                {
                    threw = true;
                }

                trace?.Invoke("timed-end");
            });
            elapsedMs += failingSlice.ElapsedMs;
            allocatedBytes = AccumulateAllocated(allocatedBytes, failingSlice.AllocatedBytes);
            if (!threw)
            {
                throw new InvalidOperationException("异常恢复场景未抛出预期语言异常");
            }

            var afterErrorSlice = timer.Measure(() =>
            {
                trace?.Invoke("timed-start");
                ExecutionModeDispatcher.Execute(afterErrorAst, session.Manager);
                trace?.Invoke("timed-end");
            });
            elapsedMs += afterErrorSlice.ElapsedMs;
            allocatedBytes = AccumulateAllocated(allocatedBytes, afterErrorSlice.AllocatedBytes);
            var afterError = ReadInt64(session.Manager, "result");
            var state = ReadInt64(session.Manager, "state");
            actual = $"{first.ToString(CultureInfo.InvariantCulture)};{(threw ? "threw" : "no-throw")};{afterError.ToString(CultureInfo.InvariantCulture)};state={state.ToString(CultureInfo.InvariantCulture)}";
            trace?.Invoke("read");
            if (!string.Equals(actual, scenario.ExpectedResult, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"会话异常恢复结果不符：期望 {scenario.ExpectedResult}，实际 {actual}");
            }

            trace?.Invoke("verify");
            return CreateSample(InterpreterStage.Session, scenario, pid, sampleIndex, elapsedMs, actual, allocatedBytes);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.Session,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    private static void ExecuteSource(LangInterpreter interpreter, string source)
    {
        var ast = interpreter.Build(source);
        ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
    }

    private static long ReadInt64(VariateManager manager, string variable)
    {
        var value = manager.GetValue(new LangId(variable));
        if (value is null)
        {
            throw new InvalidOperationException($"缺少会话变量 '{variable}'");
        }

        return CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value);
    }

    private static InterpreterSample CreateSample(
        InterpreterStage stage,
        InterpreterProbeScenario scenario,
        int processId,
        int sampleIndex,
        double elapsedMs,
        string actual,
        long? allocatedBytes = null) =>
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
            null);

    private static long? AccumulateAllocated(long? total, long? slice) =>
        total.HasValue && slice.HasValue ? total.Value + slice.Value : null;
}
