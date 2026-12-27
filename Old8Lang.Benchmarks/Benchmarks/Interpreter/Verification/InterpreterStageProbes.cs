using System.Globalization;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Execution;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

/// <summary>
/// 解释器正确性探针使用的真实场景定义。
/// </summary>
public static class InterpreterProbeScenarios
{
    public static InterpreterProbeScenario CreateInterpreter { get; } = new(
        Name: "CreateInterpreter",
        SourceCode: "result <- 6 * 7",
        ResultVariable: "result",
        ExpectedResult: "42");

    public static InterpreterProbeScenario BindingIsolation { get; } = new(
        Name: "BindingIsolation_A_B_A",
        SourceCode: "result <- seed",
        ResultVariable: "result",
        ExpectedResult: "11,29,11",
        Operations: 3);

    public static InterpreterProbeScenario FromCrossMode(CrossMode.CrossModeScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        return new InterpreterProbeScenario(
            Name: scenario.Name,
            SourceCode: scenario.SourceCode,
            ResultVariable: scenario.ResultVariable,
            ExpectedResult: scenario.ExpectedResult.ToString(CultureInfo.InvariantCulture),
            Operations: scenario.OperationsCount);
    }
}

internal static class InterpreterProbeSupport
{
    public static string ReadResult(VariateManager manager, InterpreterProbeScenario scenario)
    {
        var value = manager.GetValue(new LangId(scenario.ResultVariable));
        if (value is null)
        {
            throw new InvalidOperationException($"缺少结果变量 '{scenario.ResultVariable}'");
        }

        return CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value)
            .ToString(CultureInfo.InvariantCulture);
    }

    public static void VerifyResult(
        string actual,
        InterpreterProbeScenario scenario,
        InterpreterOutputCapture capture)
    {
        if (scenario.ExpectedOutput is not null)
        {
            var expectedOutput = NormalizeLines(scenario.ExpectedOutput);
            var actualOutput = NormalizeLines(capture.StandardOutput);
            if (!string.Equals(expectedOutput, actualOutput, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"输出不符：期望 '{Escape(expectedOutput)}'，实际 '{Escape(actualOutput)}'");
            }
        }

        if (!string.Equals(actual, scenario.ExpectedResult, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"结果不符：期望 {scenario.ExpectedResult}，实际 {actual}");
        }
    }

    public static InterpreterSample FailureSample(
        InterpreterStage stage,
        InterpreterProbeScenario scenario,
        int processId,
        int sampleIndex,
        double elapsedMs,
        string actual,
        object error,
        int batch = 1)
    {
        var message = error is Exception exception
            ? $"{exception.GetType().Name}: {exception.Message}"
            : error.ToString() ?? "未知错误";
        return new InterpreterSample(
            InterpreterSample.CurrentSchemaVersion,
            processId,
            sampleIndex,
            stage.ToId(),
            scenario.Name,
            scenario.SourceId,
            elapsedMs,
            null,
            scenario.Operations,
            scenario.ExpectedResult,
            actual,
            message,
            batch);
    }

    public static bool IsFatal(Exception exception) =>
        exception is OutOfMemoryException or StackOverflowException or AccessViolationException;

    private static string NormalizeLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string Escape(string text) =>
        text.Replace("\n", "\\n", StringComparison.Ordinal);
}

/// <summary>
/// S1–S4 正确性探针：只包围被测动作计时，实例准备、结果读取与断言全部在计时外完成。
/// </summary>
public static class InterpreterStageProbes
{
    public static InterpreterSample RunCreateInterpreterProbe(
        Old8Host host,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(timer);

        var scenario = InterpreterProbeScenarios.CreateInterpreter;
        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        var actual = string.Empty;
        try
        {
            var previous = host.CreateInterpreter();
            var previousAst = previous.Build("previous_only <- 7");
            ExecutionModeDispatcher.Execute(previousAst, previous.Manager);
            if (!string.Equals(
                    InterpreterProbeSupport.ReadResult(previous.Manager, new InterpreterProbeScenario(
                        "PreviousState", "previous_only <- 7", "previous_only", "7")),
                    "7",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("前一实例状态准备失败");
            }

            LangInterpreter? created = null;
            var slice = timer.Measure(() => created = host.CreateInterpreter());
            elapsedMs = slice.ElapsedMs;

            if (created is null)
            {
                throw new InvalidOperationException("创建解释器返回 null");
            }

            if (ReferenceEquals(created, previous))
            {
                throw new InvalidOperationException("创建隔离失败：返回了前一解释器实例");
            }

            if (created.Manager.IsDefined("previous_only"))
            {
                throw new InvalidOperationException(
                    "创建隔离失败：新解释器可见前一实例用户变量 previous_only");
            }

            var capture = new InterpreterOutputCapture();
            created.OutputProvider = capture;
            var probeAst = created.Build(scenario.SourceCode);
            ExecutionModeDispatcher.Execute(probeAst, created.Manager);
            actual = InterpreterProbeSupport.ReadResult(created.Manager, scenario);
            InterpreterProbeSupport.VerifyResult(actual, scenario, capture);

            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                pid,
                sampleIndex,
                InterpreterStage.CreateInterpreter.ToId(),
                scenario.Name,
                scenario.SourceId,
                elapsedMs,
                slice.AllocatedBytes,
                scenario.Operations,
                scenario.ExpectedResult,
                actual,
                null);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.CreateInterpreter,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    public static InterpreterSample RunBuildProbe(
        Old8Host host,
        InterpreterProbeScenario scenario,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(timer);

        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        var actual = string.Empty;
        try
        {
            var interpreter = host.CreateInterpreter();
            var capture = new InterpreterOutputCapture();
            interpreter.OutputProvider = capture;

            BlockStatement? ast = null;
            var slice = timer.Measure(() => ast = interpreter.Build(scenario.SourceCode));
            elapsedMs = slice.ElapsedMs;
            if (ast is null)
            {
                throw new InvalidOperationException("Build 返回 null");
            }

            ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
            actual = InterpreterProbeSupport.ReadResult(interpreter.Manager, scenario);
            InterpreterProbeSupport.VerifyResult(actual, scenario, capture);
            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                pid,
                sampleIndex,
                InterpreterStage.Build.ToId(),
                scenario.Name,
                scenario.SourceId,
                elapsedMs,
                slice.AllocatedBytes,
                scenario.Operations,
                scenario.ExpectedResult,
                actual,
                null);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.Build,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    public static InterpreterSample RunFirstExecutionProbe(
        Old8Host host,
        InterpreterProbeScenario scenario,
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(timer);

        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        var actual = string.Empty;
        try
        {
            var interpreter = host.CreateInterpreter();
            var capture = new InterpreterOutputCapture();
            interpreter.OutputProvider = capture;
            var ast = interpreter.Build(scenario.SourceCode);

            var slice = timer.Measure(() => ExecutionModeDispatcher.Execute(ast, interpreter.Manager));
            elapsedMs = slice.ElapsedMs;

            actual = InterpreterProbeSupport.ReadResult(interpreter.Manager, scenario);
            InterpreterProbeSupport.VerifyResult(actual, scenario, capture);
            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                pid,
                sampleIndex,
                InterpreterStage.FirstExecution.ToId(),
                scenario.Name,
                scenario.SourceId,
                elapsedMs,
                slice.AllocatedBytes,
                scenario.Operations,
                scenario.ExpectedResult,
                actual,
                null);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.FirstExecution,
                scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }
}

/// <summary>
/// S4 复用 AST 探针：独立预热后保留一棵未执行 AST，每个样本使用全新解释器。
/// </summary>
public sealed class ReusedAstProbe
{
    private readonly Old8Host _host;
    private readonly BlockStatement _ast;

    private ReusedAstProbe(Old8Host host, InterpreterProbeScenario scenario, BlockStatement ast)
    {
        _host = host;
        Scenario = scenario;
        _ast = ast;
    }

    public InterpreterProbeScenario Scenario { get; }

    public static ReusedAstProbe Create(
        Old8Host host,
        InterpreterProbeScenario scenario,
        int warmupRounds = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupRounds);

        for (var round = 0; round < warmupRounds; round++)
        {
            var warmupInterpreter = host.CreateInterpreter();
            var warmupCapture = new InterpreterOutputCapture();
            warmupInterpreter.OutputProvider = warmupCapture;
            var warmupAst = warmupInterpreter.Build(scenario.SourceCode);
            ExecutionModeDispatcher.Execute(warmupAst, warmupInterpreter.Manager);
            var warmupActual = InterpreterProbeSupport.ReadResult(warmupInterpreter.Manager, scenario);
            InterpreterProbeSupport.VerifyResult(warmupActual, scenario, warmupCapture);
        }

        var builder = host.CreateInterpreter();
        var retainedAst = builder.Build(scenario.SourceCode);
        return new ReusedAstProbe(host, scenario, retainedAst);
    }

    public InterpreterSample RunSample(
        IStageTimer timer,
        int? processId = null,
        int sampleIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(timer);

        var pid = processId ?? Environment.ProcessId;
        double elapsedMs = 0;
        var actual = string.Empty;
        try
        {
            var interpreter = _host.CreateInterpreter();
            var capture = new InterpreterOutputCapture();
            interpreter.OutputProvider = capture;

            var slice = timer.Measure(() => ExecutionModeDispatcher.Execute(_ast, interpreter.Manager));
            elapsedMs = slice.ElapsedMs;

            actual = InterpreterProbeSupport.ReadResult(interpreter.Manager, Scenario);
            InterpreterProbeSupport.VerifyResult(actual, Scenario, capture);
            return new InterpreterSample(
                InterpreterSample.CurrentSchemaVersion,
                pid,
                sampleIndex,
                InterpreterStage.ReuseAst.ToId(),
                Scenario.Name,
                Scenario.SourceId,
                elapsedMs,
                slice.AllocatedBytes,
                Scenario.Operations,
                Scenario.ExpectedResult,
                actual,
                null);
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return InterpreterProbeSupport.FailureSample(
                InterpreterStage.ReuseAst,
                Scenario,
                pid,
                sampleIndex,
                elapsedMs,
                actual,
                exception);
        }
    }

    /// <summary>
    /// A→B→A 绑定探针：同一名字在三个新 Manager 中依次为 11、29、11，结果必须随之变化。
    /// </summary>
    public static BindingIsolationResult RunBindingIsolation(Old8Host host, IStageTimer? timer = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        var scenario = InterpreterProbeScenarios.BindingIsolation;
        try
        {
            var builder = host.CreateInterpreter();
            var ast = builder.Build(scenario.SourceCode);
            var actualParts = new List<string>(3);
            foreach (var seed in new[] { 11, 29, 11 })
            {
                var interpreter = host.CreateInterpreter();
                interpreter.OutputProvider = new InterpreterOutputCapture();
                interpreter.Manager.Set(new LangId("seed"), new IntLangValue(seed));

                void Execute() => ExecutionModeDispatcher.Execute(ast, interpreter.Manager);
                if (timer is not null)
                {
                    _ = timer.Measure(Execute);
                }
                else
                {
                    Execute();
                }

                var value = interpreter.Manager.GetValue(new LangId("result"));
                if (value is null)
                {
                    throw new InvalidOperationException("绑定探针缺少结果变量 result");
                }

                actualParts.Add(CrossMode.CrossModeScenarioCatalog.ConvertToInt64(value)
                    .ToString(CultureInfo.InvariantCulture));
            }

            var actual = string.Join(",", actualParts);
            var passed = string.Equals(actual, scenario.ExpectedResult, StringComparison.Ordinal);
            return new BindingIsolationResult(
                passed,
                scenario.ExpectedResult,
                actual,
                passed
                    ? null
                    : $"AST 绑定了错误的管理器作用域：期望 {scenario.ExpectedResult}，实际 {actual}");
        }
        catch (Exception exception) when (!InterpreterProbeSupport.IsFatal(exception))
        {
            return new BindingIsolationResult(
                false,
                scenario.ExpectedResult,
                string.Empty,
                $"{exception.GetType().Name}: {exception.Message}");
        }
    }
}
