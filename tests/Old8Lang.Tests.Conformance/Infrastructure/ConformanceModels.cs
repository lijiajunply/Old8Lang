using System.Globalization;
using System.Text;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// Old8Lang 执行模式。
/// VM 字节码往返（VmRoundTrip）作为额外执行变体，具有独立标识，不替代 Vm 直接执行。
/// </summary>
public enum ExecutionMode
{
    Interpreter,
    Il,
    Vm,
    VmRoundTrip
}

/// <summary>
/// 单次执行的生命周期阶段。
/// </summary>
public enum ExecutionStage
{
    Prepare,
    Parse,
    Compile,
    Execute,
    Observe,
    Cleanup,
    Unknown
}

/// <summary>
/// 单模式执行结果分类。
/// </summary>
public enum ExecutionStatus
{
    Succeeded,
    LanguageError,
    HostException,
    Timeout,
    Crashed,
    Blocked,
    SkippedEnvironment
}

/// <summary>
/// 跨模式执行策略。
/// </summary>
public enum ExecutionPolicy
{
    /// <summary>普通回归：依次收集解释 → IL → VM 全部结果后统一断言，不因首端失败丢失后续证据。</summary>
    FullRegression,

    /// <summary>新增/修改语法门禁：Parse → 解释 → IL → VM 逐级推进，前级失败后续端标记为 Blocked。</summary>
    StagedGate
}

/// <summary>
/// 契约场景分类。
/// </summary>
public enum ScenarioKind
{
    Normal,
    Boundary,
    Error,
    SideEffect,
    Difference,
    Unsupported,
    Environment
}

/// <summary>
/// 用例隔离级别。
/// </summary>
public enum IsolationLevel
{
    /// <summary>进程内执行（独立宿主与临时目录）。</summary>
    InProcess,

    /// <summary>需要独占捕获 Console / 工作目录等进程级状态的顺序集合执行。</summary>
    SequentialConsole,

    /// <summary>独立子进程执行（适用于不可中止死循环、栈溢出或崩溃风险用例）。</summary>
    OutOfProcess
}

/// <summary>
/// 单个模式的预期结果类型。
/// </summary>
public enum ExpectedOutcomeKind
{
    Success,
    Error,
    Unsupported
}

/// <summary>
/// 观察到的语言值类型（严格区分 Int 与 Double，禁止静默宽松转换）。
/// </summary>
public enum ObservedValueKind
{
    Int,
    Double,
    Bool,
    Char,
    String,
    Null,
    Void,
    List,
    Array,
    Dictionary,
    Tuple,
    Object
}

/// <summary>
/// 类型化的宿主侧观察值。
/// </summary>
public sealed record ObservedValue
{
    public required ObservedValueKind Kind { get; init; }
    public long? IntValue { get; init; }
    public double? DoubleValue { get; init; }
    public bool? BoolValue { get; init; }
    public char? CharValue { get; init; }
    public string? StringValue { get; init; }
    public IReadOnlyList<ObservedValue>? Elements { get; init; }
    public IReadOnlyList<KeyValuePair<ObservedValue, ObservedValue>>? Entries { get; init; }
    public string? ObjectTypeName { get; init; }
    public string? ObjectDisplay { get; init; }

    public static ObservedValue Int(long value) => new() { Kind = ObservedValueKind.Int, IntValue = value };
    public static ObservedValue Double(double value) => new() { Kind = ObservedValueKind.Double, DoubleValue = value };
    public static ObservedValue Bool(bool value) => new() { Kind = ObservedValueKind.Bool, BoolValue = value };
    public static ObservedValue Char(char value) => new() { Kind = ObservedValueKind.Char, CharValue = value };
    public static ObservedValue String(string value) => new() { Kind = ObservedValueKind.String, StringValue = value };
    public static ObservedValue Null() => new() { Kind = ObservedValueKind.Null };
    public static ObservedValue Void() => new() { Kind = ObservedValueKind.Void };
    public static ObservedValue List(params ObservedValue[] elements) => new() { Kind = ObservedValueKind.List, Elements = elements };
    public static ObservedValue Array(params ObservedValue[] elements) => new() { Kind = ObservedValueKind.Array, Elements = elements };
    public static ObservedValue Tuple(params ObservedValue[] elements) => new() { Kind = ObservedValueKind.Tuple, Elements = elements };
    public static ObservedValue Dictionary(IReadOnlyList<KeyValuePair<ObservedValue, ObservedValue>> entries) =>
        new() { Kind = ObservedValueKind.Dictionary, Entries = entries };
    public static ObservedValue Object(string typeName, string display) =>
        new() { Kind = ObservedValueKind.Object, ObjectTypeName = typeName, ObjectDisplay = display };

    /// <summary>
    /// 按语言类型严格比较两个观察值；浮点容差、NaN 与负零规则由调用方显式指定。
    /// </summary>
    public static bool AreEqual(
        ObservedValue expected,
        ObservedValue actual,
        double? floatTolerance = null,
        bool allowNaNEquality = false,
        bool distinguishNegativeZero = true)
    {
        if (expected.Kind != actual.Kind)
        {
            return false;
        }

        return expected.Kind switch
        {
            ObservedValueKind.Int => expected.IntValue == actual.IntValue,
            ObservedValueKind.Double => CompareDouble(
                expected.DoubleValue ?? 0.0,
                actual.DoubleValue ?? 0.0,
                floatTolerance,
                allowNaNEquality,
                distinguishNegativeZero),
            ObservedValueKind.Bool => expected.BoolValue == actual.BoolValue,
            ObservedValueKind.Char => expected.CharValue == actual.CharValue,
            ObservedValueKind.String => string.Equals(expected.StringValue, actual.StringValue, StringComparison.Ordinal),
            ObservedValueKind.Null or ObservedValueKind.Void => true,
            ObservedValueKind.List or ObservedValueKind.Array or ObservedValueKind.Tuple =>
                CompareSequence(expected.Elements, actual.Elements, floatTolerance, allowNaNEquality, distinguishNegativeZero),
            ObservedValueKind.Dictionary =>
                CompareDictionary(expected.Entries, actual.Entries, floatTolerance, allowNaNEquality, distinguishNegativeZero),
            ObservedValueKind.Object =>
                string.Equals(expected.ObjectTypeName, actual.ObjectTypeName, StringComparison.Ordinal) &&
                string.Equals(expected.ObjectDisplay, actual.ObjectDisplay, StringComparison.Ordinal),
            _ => false
        };
    }

    private static bool CompareDouble(
        double expected,
        double actual,
        double? tolerance,
        bool allowNaNEquality,
        bool distinguishNegativeZero)
    {
        if (double.IsNaN(expected) || double.IsNaN(actual))
        {
            return allowNaNEquality && double.IsNaN(expected) && double.IsNaN(actual);
        }

        if (double.IsInfinity(expected) || double.IsInfinity(actual))
        {
            return expected.Equals(actual);
        }

        if (distinguishNegativeZero && expected == 0.0 && actual == 0.0)
        {
            return BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual);
        }

        if (tolerance is { } tol)
        {
            return Math.Abs(expected - actual) <= tol;
        }

        return BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual) || expected == actual;
    }

    private static bool CompareSequence(
        IReadOnlyList<ObservedValue>? expected,
        IReadOnlyList<ObservedValue>? actual,
        double? floatTolerance,
        bool allowNaNEquality,
        bool distinguishNegativeZero)
    {
        var expList = expected ?? [];
        var actList = actual ?? [];
        if (expList.Count != actList.Count)
        {
            return false;
        }

        for (var i = 0; i < expList.Count; i++)
        {
            if (!AreEqual(expList[i], actList[i], floatTolerance, allowNaNEquality, distinguishNegativeZero))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CompareDictionary(
        IReadOnlyList<KeyValuePair<ObservedValue, ObservedValue>>? expected,
        IReadOnlyList<KeyValuePair<ObservedValue, ObservedValue>>? actual,
        double? floatTolerance,
        bool allowNaNEquality,
        bool distinguishNegativeZero)
    {
        var expEntries = expected ?? [];
        var actEntries = actual ?? [];
        if (expEntries.Count != actEntries.Count)
        {
            return false;
        }

        var matched = new bool[actEntries.Count];
        foreach (var (expKey, expVal) in expEntries)
        {
            var found = false;
            for (var j = 0; j < actEntries.Count; j++)
            {
                if (matched[j])
                {
                    continue;
                }

                if (AreEqual(expKey, actEntries[j].Key, floatTolerance, allowNaNEquality, distinguishNegativeZero) &&
                    AreEqual(expVal, actEntries[j].Value, floatTolerance, allowNaNEquality, distinguishNegativeZero))
                {
                    matched[j] = true;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    public string ToDisplayString() => Kind switch
    {
        ObservedValueKind.Int => $"Int({IntValue})",
        ObservedValueKind.Double => $"Double({(DoubleValue ?? 0.0).ToString("R", CultureInfo.InvariantCulture)})",
        ObservedValueKind.Bool => $"Bool({BoolValue})",
        ObservedValueKind.Char => $"Char('{CharValue}')",
        ObservedValueKind.String => $"String(\"{StringValue}\")",
        ObservedValueKind.Null => "Null",
        ObservedValueKind.Void => "Void",
        ObservedValueKind.List => $"List({{{string.Join(", ", (Elements ?? []).Select(e => e.ToDisplayString()))}}})",
        ObservedValueKind.Array => $"Array([{string.Join(", ", (Elements ?? []).Select(e => e.ToDisplayString()))}])",
        ObservedValueKind.Tuple => $"Tuple(({string.Join(", ", (Elements ?? []).Select(e => e.ToDisplayString()))}))",
        ObservedValueKind.Dictionary => $"Dict({{{string.Join(", ", (Entries ?? []).Select(kv => $"{kv.Key.ToDisplayString()}: {kv.Value.ToDisplayString()}"))}}})",
        ObservedValueKind.Object => $"Object<{ObjectTypeName}>({ObjectDisplay})",
        _ => Kind.ToString()
    };
}

/// <summary>
/// 结构化错误诊断信息。
/// </summary>
public sealed record ObservedDiagnostic
{
    public required ExecutionStage Stage { get; init; }
    public required string ExceptionType { get; init; }
    public string? ErrorCode { get; init; }
    public required string Message { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
    public string? RawExceptionDetail { get; init; }
}

/// <summary>
/// 负例或不支持模式的精确错误预期。
/// </summary>
public sealed record ErrorExpectation
{
    public required ExecutionStage ExpectedStage { get; init; }
    public string? ErrorCode { get; init; }
    public string? ExceptionTypeName { get; init; }
    public IReadOnlyList<string> MessageContains { get; init; } = [];
    public int? ExpectedLine { get; init; }
}

/// <summary>
/// 单个模式的独立契约预期。
/// </summary>
public sealed record ModeExpectation
{
    public required ExpectedOutcomeKind OutcomeKind { get; init; }
    public string? ExpectedStdout { get; init; }
    public string? ExpectedStderr { get; init; }
    public IReadOnlyDictionary<string, ObservedValue> ExpectedGlobals { get; init; } = new Dictionary<string, ObservedValue>();
    public IReadOnlyDictionary<string, string> ExpectedFiles { get; init; } = new Dictionary<string, string>();
    public double? FloatTolerance { get; init; }
    public bool AllowNaNEquality { get; init; }
    public bool DistinguishNegativeZero { get; init; } = true;
    public ErrorExpectation? Error { get; init; }

    /// <summary>
    /// 既定模式差异或不支持能力的权威文档锚点（例如 Docs/MODE_SUPPORT.md#已知限制）。
    /// </summary>
    public string? DifferenceDocAnchor { get; init; }

    /// <summary>
    /// 可选自定义宿主侧断言；返回 null 表示通过，返回非空字符串表示失败原因。
    /// </summary>
    public Func<ModeExecutionResult, string?>? CustomVerifier { get; init; }

    public bool HasAnySuccessObservation =>
        ExpectedStdout is not null ||
        ExpectedStderr is not null ||
        ExpectedGlobals.Count > 0 ||
        ExpectedFiles.Count > 0 ||
        CustomVerifier is not null;

    public static ModeExpectation Success(
        string? stdout = null,
        IReadOnlyDictionary<string, ObservedValue>? globals = null,
        IReadOnlyDictionary<string, string>? files = null,
        double? floatTolerance = null,
        bool allowNaNEquality = false,
        bool distinguishNegativeZero = true,
        string? differenceDocAnchor = null,
        Func<ModeExecutionResult, string?>? customVerifier = null,
        string? stderr = null) => new()
        {
            OutcomeKind = ExpectedOutcomeKind.Success,
            ExpectedStdout = stdout,
            ExpectedStderr = stderr,
            ExpectedGlobals = globals ?? new Dictionary<string, ObservedValue>(),
            ExpectedFiles = files ?? new Dictionary<string, string>(),
            FloatTolerance = floatTolerance,
            AllowNaNEquality = allowNaNEquality,
            DistinguishNegativeZero = distinguishNegativeZero,
            DifferenceDocAnchor = differenceDocAnchor,
            CustomVerifier = customVerifier
        };

    public static ModeExpectation ExpectError(
        ExecutionStage stage,
        string? errorCode = null,
        string? exceptionTypeName = null,
        IReadOnlyList<string>? messageContains = null,
        int? expectedLine = null,
        string? differenceDocAnchor = null) => new()
        {
            OutcomeKind = ExpectedOutcomeKind.Error,
            Error = new ErrorExpectation
            {
                ExpectedStage = stage,
                ErrorCode = errorCode,
                ExceptionTypeName = exceptionTypeName,
                MessageContains = messageContains ?? [],
                ExpectedLine = expectedLine
            },
            DifferenceDocAnchor = differenceDocAnchor
        };

    public static ModeExpectation ExpectUnsupported(
        ExecutionStage stage,
        string differenceDocAnchor,
        string? errorCode = null,
        string? exceptionTypeName = null,
        IReadOnlyList<string>? messageContains = null,
        int? expectedLine = null) => new()
        {
            OutcomeKind = ExpectedOutcomeKind.Unsupported,
            Error = new ErrorExpectation
            {
                ExpectedStage = stage,
                ErrorCode = errorCode,
                ExceptionTypeName = exceptionTypeName,
                MessageContains = messageContains ?? [],
                ExpectedLine = expectedLine
            },
            DifferenceDocAnchor = differenceDocAnchor
        };
}

/// <summary>
/// 逻辑用例的最终结果分类。KnownFailure 只表示产品缺陷已按正确契约复现，不计入通过。
/// </summary>
public enum ConformanceOutcome
{
    Passed,
    Failed,
    KnownFailure,
    KnownDefectRecovered,
    SkippedEnvironment,
    Blocked
}

/// <summary>
/// 一份逻辑契约测试用例定义。
/// </summary>
public sealed record ConformanceCase
{
    public required string CaseId { get; init; }
    public IReadOnlyList<string> FeatureIds { get; init; } = [];
    public IReadOnlyList<string> ApiIds { get; init; } = [];
    public required ScenarioKind ScenarioKind { get; init; }

    /// <summary>
    /// 显式覆盖的场景 ID（格式 <c>{入口 ID}:{维度名}</c>，维度名取自清单 applicableDimensions）。
    /// 未显式声明时按 ScenarioKind 推导常用维度，推导不到的维度必须显式补充。
    /// </summary>
    public IReadOnlyList<string> ScenarioIds { get; init; } = [];
    public required string SourceCode { get; init; }
    public string FileName { get; init; } = "case.old8";
    public IReadOnlyDictionary<string, string> SupportFiles { get; init; } = new Dictionary<string, string>();
    public string? StandardInput { get; init; }
    public IReadOnlyList<string> ObservedGlobals { get; init; } = [];
    public IReadOnlyList<string> ObservedFiles { get; init; } = [];
    public required ModeExpectation CommonExpectation { get; init; }
    public IReadOnlyDictionary<ExecutionMode, ModeExpectation> ModeOverrides { get; init; } =
        new Dictionary<ExecutionMode, ModeExpectation>();
    public IReadOnlyList<string> EnvironmentDependencies { get; init; } = [];
    public string? KnownDefectLink { get; init; }
    public IsolationLevel IsolationLevel { get; init; } = IsolationLevel.SequentialConsole;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
    public int? Seed { get; init; }
    public bool IncludeVmRoundTrip { get; init; }

    /// <summary>可选的单模式/自定义模式集合（迁移兼容桥接用，不影响常规三模式契约）。</summary>
    public IReadOnlyList<ExecutionMode>? ModesOverride { get; init; }

    /// <summary>可选的工作目录覆盖（保留遗留多文件模块测试的相对导入基准目录）。</summary>
    public string? SourceBaseDirectory { get; init; }

    /// <summary>已登记 PersistedIlCompiler 缺口回退时跳过 ILVerify（仅兼容桥接内部使用）。</summary>
    public bool SkipIlVerification { get; init; }

    public ExecutionPolicy Policy { get; init; } = ExecutionPolicy.FullRegression;

    /// <summary>
    /// 用例级进程状态清理（在用例执行结束后无条件调用）。
    /// 扩展声明会写进进程级实例方法注册表，先后执行的多条用例会互相影响；
    /// 涉及扩展声明的用例必须在此按目标类型回收，避免污染同一进程里的后续用例。
    /// </summary>
    public Action? ProcessStateCleanup { get; init; }

    /// <summary>
    /// 供源码引用临时工作目录的占位符（每模式独立目录，自动替换）。
    /// </summary>
    public const string TempDirPlaceholder = "{{TEMP_DIR}}";

    public ModeExpectation GetExpectationFor(ExecutionMode mode)
    {
        if (ModeOverrides.TryGetValue(mode, out var specific))
        {
            return specific;
        }

        // VmRoundTrip 默认继承 Vm 的预期（若未单独覆盖）
        if (mode == ExecutionMode.VmRoundTrip && ModeOverrides.TryGetValue(ExecutionMode.Vm, out var vmSpecific))
        {
            return vmSpecific;
        }

        return CommonExpectation;
    }

    public bool HasDocumentedOverride(ExecutionMode mode) =>
        ModeOverrides.ContainsKey(mode) ||
        (mode == ExecutionMode.VmRoundTrip && ModeOverrides.ContainsKey(ExecutionMode.Vm));

    public IReadOnlyList<ExecutionMode> GetTargetModes() =>
        ModesOverride is { Count: > 0 }
            ? ModesOverride
            : IncludeVmRoundTrip
                ? [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip]
                : [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm];

    /// <summary>
    /// 解析用例覆盖的场景 ID：显式声明优先，否则按 ScenarioKind 推导常用维度。
    /// </summary>
    public IReadOnlyList<string> ResolveScenarioIds()
    {
        if (ScenarioIds.Count > 0)
        {
            return ScenarioIds;
        }

        List<string> ids = [];
        foreach (var entryId in FeatureIds.Concat(ApiIds))
        {
            switch (ScenarioKind)
            {
                case ScenarioKind.Normal:
                    ids.Add($"{entryId}:normal");
                    break;
                case ScenarioKind.Boundary:
                    ids.Add($"{entryId}:boundary");
                    break;
                case ScenarioKind.SideEffect:
                    ids.Add($"{entryId}:side_effect");
                    ids.Add($"{entryId}:return_value_and_side_effect");
                    break;
                case ScenarioKind.Error:
                    ids.Add($"{entryId}:error");
                    break;
                case ScenarioKind.Difference:
                    ids.Add($"{entryId}:difference");
                    break;
                case ScenarioKind.Unsupported:
                    ids.Add($"{entryId}:unsupported");
                    break;
                case ScenarioKind.Environment:
                    ids.Add($"{entryId}:environment");
                    break;
            }
        }

        return ids;
    }
}

/// <summary>
/// 单次模式执行的原始观察结果。
/// </summary>
public sealed record ModeExecutionResult
{
    public required string CaseId { get; init; }
    public required ExecutionMode Mode { get; init; }
    public required ExecutionStatus Status { get; init; }
    public required ExecutionStage ActualStage { get; init; }
    public string Stdout { get; init; } = "";
    public string Stderr { get; init; } = "";
    public IReadOnlyDictionary<string, ObservedValue> ObservedGlobals { get; init; } =
        new Dictionary<string, ObservedValue>();
    public IReadOnlyDictionary<string, string?> ObservedFiles { get; init; } =
        new Dictionary<string, string?>();
    public ObservedDiagnostic? Diagnostic { get; init; }
    public TimeSpan Duration { get; init; }
    public string? Note { get; init; }

    /// <summary>进程内适配器保留的原始异常（不序列化）；供兼容桥接精确保留异常类型。</summary>
    public Exception? RawException { get; init; }
    public bool CleanupSucceeded { get; init; } = true;
    public string? TempDirectoryPath { get; init; }
}

/// <summary>
/// 单条断言的终态。计划中的每个断言必须恰好得到一个终态；无法观察的后续断言记为 Blocked。
/// </summary>
public enum AssertionStatus
{
    Passed,
    Failed,
    Blocked
}

/// <summary>
/// 单条可定位断言的证据：断言 ID、终态、阶段、预期/实际与失败明细。
/// </summary>
public sealed record AssertionResult
{
    public required string AssertionId { get; init; }
    public required AssertionStatus Status { get; init; }
    public required ExecutionStage Stage { get; init; }
    public string? Expected { get; init; }
    public string? Actual { get; init; }
    public string? Detail { get; init; }
}

/// <summary>
/// 单模式预期评估结果。
/// </summary>
public sealed record ModeEvaluationResult
{
    public required ExecutionMode Mode { get; init; }
    public required ModeExecutionResult Execution { get; init; }
    public required ModeExpectation Expectation { get; init; }
    public required bool Passed { get; init; }
    public IReadOnlyList<string> FailureReasons { get; init; } = [];
    public IReadOnlyList<AssertionResult> Assertions { get; init; } = [];
}

/// <summary>
/// 共同契约模式之间的跨模式差异记录。
/// </summary>
public sealed record CrossModeDiscrepancy
{
    public required ExecutionMode LeftMode { get; init; }
    public required ExecutionMode RightMode { get; init; }
    public required string Dimension { get; init; }
    public required string Detail { get; init; }
}

/// <summary>
/// 一份逻辑用例的完整三模式评估报告。
/// </summary>
public sealed record ConformanceReport
{
    public required ConformanceCase Case { get; init; }
    public required IReadOnlyList<ModeEvaluationResult> ModeResults { get; init; }
    public required IReadOnlyList<CrossModeDiscrepancy> Discrepancies { get; init; }
    public IReadOnlyList<string> MissingEnvironmentDependencies { get; init; } = [];
    public bool IsSkippedEnvironment => MissingEnvironmentDependencies.Count > 0;
    public bool HasCleanupFailure => ModeResults.Any(r => !r.Execution.CleanupSucceeded);
    // 清理失败属于测试基础设施缺陷，不能被 KnownDefectLink 掩盖为已知失败
    public bool IsKnownFailure => !HasCleanupFailure && !string.IsNullOrWhiteSpace(Case.KnownDefectLink) && !RawPassed;
    public bool IsKnownDefectRecovered => !string.IsNullOrWhiteSpace(Case.KnownDefectLink) && RawPassed;
    public bool RawPassed =>
        !IsSkippedEnvironment &&
        ModeResults.All(r => r.Passed) &&
        Discrepancies.Count == 0;

    /// <summary>
    /// 最终结果分类：产品缺陷按 KnownFailure/KnownDefectRecovered 单列，绝不折算为通过。
    /// </summary>
    public ConformanceOutcome Outcome =>
        IsSkippedEnvironment ? ConformanceOutcome.SkippedEnvironment
        : IsKnownDefectRecovered ? ConformanceOutcome.KnownDefectRecovered
        : IsKnownFailure ? ConformanceOutcome.KnownFailure
        : RawPassed ? ConformanceOutcome.Passed
        : ConformanceOutcome.Failed;

    /// <summary>
    /// 生成面向诊断的完整跨模式报告，列出全部模式的状态、预期、实际与差异。
    /// </summary>
    public string FormatDiagnosticReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== Conformance Report: {Case.CaseId} ===");
        sb.AppendLine($"Scenario: {Case.ScenarioKind} | Policy: {Case.Policy} | Isolation: {Case.IsolationLevel} | Outcome: {Outcome}");
        if (Case.FeatureIds.Count > 0)
        {
            sb.AppendLine($"Features: {string.Join(", ", Case.FeatureIds)}");
        }
        if (Case.ApiIds.Count > 0)
        {
            sb.AppendLine($"APIs: {string.Join(", ", Case.ApiIds)}");
        }
        var scenarioIds = Case.ResolveScenarioIds();
        if (scenarioIds.Count > 0)
        {
            sb.AppendLine($"Scenarios: {string.Join(", ", scenarioIds)}");
        }
        if (Case.Seed is { } seed)
        {
            sb.AppendLine($"Seed: {seed}");
        }
        if (IsSkippedEnvironment)
        {
            sb.AppendLine($"Status: SKIPPED_ENVIRONMENT (missing: {string.Join(", ", MissingEnvironmentDependencies)})");
            return sb.ToString();
        }
        if (!string.IsNullOrWhiteSpace(Case.KnownDefectLink))
        {
            sb.AppendLine($"KnownDefect: {Case.KnownDefectLink} (Status: {(RawPassed ? "UNEXPECTED_PASS" : "KNOWN_FAILURE")})");
        }

        foreach (var modeResult in ModeResults)
        {
            var exec = modeResult.Execution;
            sb.AppendLine(CultureInfo.InvariantCulture, $"--- Mode: {modeResult.Mode} | Passed: {modeResult.Passed} | Status: {exec.Status} | Stage: {exec.ActualStage} | Duration: {exec.Duration.TotalMilliseconds:F1}ms ---");
            if (!string.IsNullOrWhiteSpace(modeResult.Expectation.DifferenceDocAnchor))
            {
                sb.AppendLine($"  DocAnchor: {modeResult.Expectation.DifferenceDocAnchor}");
            }
            if (!string.IsNullOrEmpty(exec.Stdout))
            {
                sb.AppendLine($"  Stdout: {EscapeForReport(exec.Stdout)}");
            }
            if (!string.IsNullOrEmpty(exec.Stderr))
            {
                sb.AppendLine($"  Stderr: {EscapeForReport(exec.Stderr)}");
            }
            if (exec.ObservedGlobals.Count > 0)
            {
                var globalsText = string.Join(", ", exec.ObservedGlobals.Select(kv => $"{kv.Key}={kv.Value.ToDisplayString()}"));
                sb.AppendLine($"  Globals: {globalsText}");
            }
            if (exec.ObservedFiles.Count > 0)
            {
                var filesText = string.Join(", ", exec.ObservedFiles.Select(kv => $"{kv.Key}={(kv.Value is null ? "<missing>" : EscapeForReport(kv.Value))}"));
                sb.AppendLine($"  Files: {filesText}");
            }
            if (exec.Diagnostic is { } diag)
            {
                sb.AppendLine($"  Diagnostic: [{diag.Stage}] {diag.ExceptionType} (Code={diag.ErrorCode ?? "<none>"}, Line={diag.Line?.ToString() ?? "?"}): {diag.Message}");
            }
            if (!string.IsNullOrWhiteSpace(exec.Note))
            {
                sb.AppendLine($"  Note: {exec.Note}");
            }
            foreach (var reason in modeResult.FailureReasons)
            {
                sb.AppendLine($"  FAILURE: {reason}");
            }
        }

        if (Discrepancies.Count > 0)
        {
            sb.AppendLine("--- Cross-Mode Discrepancies ---");
            foreach (var diff in Discrepancies)
            {
                sb.AppendLine($"  [{diff.LeftMode} vs {diff.RightMode}] ({diff.Dimension}): {diff.Detail}");
            }
        }

        return sb.ToString();
    }

    private static string EscapeForReport(string text) =>
        text.Replace("\r", "\\r").Replace("\n", "\\n");
}
