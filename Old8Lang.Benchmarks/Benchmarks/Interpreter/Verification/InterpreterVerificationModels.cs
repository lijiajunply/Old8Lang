using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

/// <summary>
/// 解释器分阶段基线中的正确性验证口径。
/// </summary>
public enum InterpreterStage
{
    ProcessStart,
    CreateInterpreter,
    Build,
    FirstExecution,
    ReuseAst,
    Session
}

/// <summary>
/// 阶段编号与设计文档中的 S1–S5 一一对应。
/// </summary>
public static class InterpreterStageIds
{
    public static string ToId(this InterpreterStage stage) => stage switch
    {
        InterpreterStage.ProcessStart => "S0",
        InterpreterStage.CreateInterpreter => "S1",
        InterpreterStage.Build => "S2",
        InterpreterStage.FirstExecution => "S3",
        InterpreterStage.ReuseAst => "S4",
        InterpreterStage.Session => "S5",
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "未知解释器阶段")
    };

    public static bool TryParse(string? id, out InterpreterStage stage)
    {
        switch (id)
        {
            case "S0":
                stage = InterpreterStage.ProcessStart;
                return true;
            case "S1":
                stage = InterpreterStage.CreateInterpreter;
                return true;
            case "S2":
                stage = InterpreterStage.Build;
                return true;
            case "S3":
                stage = InterpreterStage.FirstExecution;
                return true;
            case "S4":
                stage = InterpreterStage.ReuseAst;
                return true;
            case "S5":
                stage = InterpreterStage.Session;
                return true;
            default:
                stage = default;
                return false;
        }
    }

    public static InterpreterStage Parse(string? id) =>
        TryParse(id, out var stage)
            ? stage
            : throw new InvalidOperationException($"未知解释器阶段编号 '{id}'");
}

/// <summary>
/// 一次被测动作的计时切片；实际计时器由后续采样阶段注入，正确性阶段只依赖该契约。
/// </summary>
public readonly record struct StageSlice(double ElapsedMs, long? AllocatedBytes = null);

/// <summary>
/// 仅包围被测动作的计时器契约。委托创建、准备、结果读取和断言必须留在 Measure 之外。
/// </summary>
public interface IStageTimer
{
    StageSlice Measure(Action action);
}

/// <summary>
/// 场景源码标识：对实际参与验证的源码片段做 SHA-256。
/// </summary>
public static class InterpreterSourceIdentity
{
    public static string Compute(IEnumerable<string?> sources)
    {
        var builder = new StringBuilder();
        foreach (var source in sources)
        {
            builder.Append(source ?? string.Empty);
            builder.Append('\0');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
            .ToLowerInvariant();
    }
}

/// <summary>
/// 解释器正确性探针场景：真实源码、结果变量与独立期望值。
/// </summary>
public sealed record InterpreterProbeScenario(
    string Name,
    string SourceCode,
    string ResultVariable,
    string ExpectedResult,
    long Operations = 1,
    string? SetupSource = null,
    IReadOnlyList<string>? AdditionalSources = null,
    string? ExpectedOutput = null)
{
    public string SourceId
    {
        get
        {
            var sources = new List<string?>();
            if (SetupSource is not null)
            {
                sources.Add(SetupSource);
            }

            sources.Add(SourceCode);
            if (AdditionalSources is not null)
            {
                sources.AddRange(AdditionalSources);
            }

            return InterpreterSourceIdentity.Compute(sources);
        }
    }
}

/// <summary>
/// 单个原始样本。分配数据尚不可用时写 null，不得误写 0。
/// </summary>
public sealed record InterpreterSample(
    string SchemaVersion,
    int ProcessId,
    int SampleIndex,
    string Stage,
    string Scenario,
    string SourceId,
    double ElapsedMs,
    long? AllocatedBytes,
    long Operations,
    string Expected,
    string Actual,
    string? Error,
    int Batch = 1)
{
    public const string CurrentSchemaVersion = "1";
}

/// <summary>
/// A→B→A 绑定探针结果：同一 AST 必须在三个新 Manager 上读取各自的 seed。
/// </summary>
public sealed record BindingIsolationResult(
    bool Passed,
    string Expected,
    string Actual,
    string? Error);

/// <summary>
/// 只有通过验证器才能得到的有效运行报告，失败样本不会进入该类型。
/// 构造入口为程序集内部，且内部列表防御性复制并只读暴露，调用方无法绕过验证器或篡改成功报告。
/// </summary>
public sealed class ValidatedInterpreterRun
{
    private readonly IReadOnlyList<InterpreterSample> _samples;

    internal ValidatedInterpreterRun(string label, IEnumerable<InterpreterSample> samples)
    {
        Label = label;
        _samples = Array.AsReadOnly([.. samples]);
    }

    public string Label { get; }

    public IReadOnlyList<InterpreterSample> Samples => _samples;
}

/// <summary>
/// 验证结果；失败时 Report 必须为 null。
/// </summary>
public sealed record InterpreterRunValidation(
    bool IsValid,
    ValidatedInterpreterRun? Report,
    IReadOnlyList<string> Errors);

internal static class InterpreterProbeFormatting
{
    public static string Format(long value) => value.ToString(CultureInfo.InvariantCulture);
}
