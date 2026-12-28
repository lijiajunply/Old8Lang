using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Options;
using Xunit.Sdk;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// IL 强类型特化差分执行器：同一用例分别以特化开、关执行，比较输出、全局值、文件与错误。
/// 设置环境变量 <c>O8_TEST_IL_DIFF=1</c> 后，全部经 <see cref="IlAdapter"/> 的语料都会参与比较。
/// </summary>
public static class TypedLoweringDifferential
{
    private const string SwitchVariable = "O8_TEST_IL_DIFF";
    private const string LineReportVariable = "O8_TEST_IL_DIFF_LINES";
    private const string AuditVariable = "O8_TEST_IL_DIFF_AUDIT";
    private const string AuditSchema = "o8.il-p5.a8/2";
    private static readonly Lock ReportLock = new();
    private static readonly string AuditSession = Guid.NewGuid().ToString("N");
    private static long _auditSequence;

    /// <summary>
    /// 自身断言外部文件追加次数的用例（重复导入只执行一次模块体），审计也不能重复执行。
    /// 只登记精确 CaseId；其余被抑制的用例在审计时照常比较。
    /// </summary>
    private static readonly HashSet<string> SideEffectCountedCases = ["MIGRATED-Il-9B8792DCDC920C3E"];

    /// <summary>逐次执行的审计文件（JSONL）；未设置 <c>O8_TEST_IL_DIFF_AUDIT</c> 时不写任何记录，也不增加执行次数。</summary>
    private static string? AuditPath { get; } =
        System.Environment.GetEnvironmentVariable(AuditVariable) is { Length: > 0 } path ? path : null;

    public static bool IsEnabled { get; } =
        System.Environment.GetEnvironmentVariable(SwitchVariable) is "1" or "true";

    /// <summary>
    /// 用例统计外部副作用次数（例如向绝对路径文件追加）时置为 <c>true</c>：差分会重复执行程序，计数必然翻倍。
    /// </summary>
    public static readonly AsyncLocal<bool> SuppressForCurrentCase = new();

    /// <summary>以指定开关执行动作；开关随异步上下文流入用例工作线程。</summary>
    public static T WithTypedLowering<T>(bool enabled, Func<T> action)
    {
        var previous = IlCompilerOptions.TypedLoweringEnabled;
        IlCompilerOptions.TypedLoweringEnabled = enabled;
        try
        {
            return action();
        }
        finally
        {
            IlCompilerOptions.TypedLoweringEnabled = previous;
        }
    }

    /// <summary>返回 IL 后端为源码生成的 C# 文本，供形态断言使用。</summary>
    public static string GenerateSource(string source, string fileName = "shape.old8") =>
        RoslynIlCompiler.GenerateSource(new LangInterpreter().Build(source, fileName), fileName);

    /// <summary>对同一棵语法树先生成 C# 文本再编译执行，返回文本与执行后的宿主变量。</summary>
    public static (string Generated, VariateManager Globals) GenerateAndRun(string source, string fileName)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(source, fileName);
        var generated = RoslynIlCompiler.GenerateSource(ast, fileName);
        Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter)();
        return (generated, interpreter.Manager);
    }

    /// <summary>IL 适配器的唯一入口：执行用例，并按环境变量附加差分与审计；两者都未请求时只执行一次。</summary>
    public static ModeExecutionResult Execute(ConformanceCase caseDef,
        Func<ConformanceCase, ModeExecutionResult> execute)
    {
        // 子进程用例由 OutOfProcessCliAdapter 统一登记，这里不重复领取审计序号。
        if (caseDef.IsolationLevel == IsolationLevel.OutOfProcess) return execute(caseDef);
        var auditSequence = BeginAudit();
        var result = execute(caseDef);
        if (IsEnabled && !SuppressForCurrentCase.Value)
            Verify(caseDef, result, execute, auditSequence);
        else
            AuditUnverified(caseDef, result, execute, auditSequence);
        return result;
    }

    /// <summary>
    /// 进程内 IL 执行开始前领取审计序号；领了序号却没有记录，核验脚本即判为静默遗漏。未请求审计时为 0。
    /// </summary>
    public static long BeginAudit() => AuditPath is null ? 0 : Interlocked.Increment(ref _auditSequence);

    public static void Verify(ConformanceCase caseDef, ModeExecutionResult typed,
        Func<ConformanceCase, ModeExecutionResult> execute, long auditSequence = 0)
    {
        var dynamic = WithTypedLowering(false, () => execute(caseDef));
        var expected = Describe(dynamic);
        var actual = Describe(typed);
        if (expected != actual)
        {
            // 含时间、线程交错或随机值的用例自身不可重复：两次同形态执行不一致时不作为差分证据。
            var typedRepeat = execute(caseDef);
            var typedStable = Describe(typedRepeat) == actual;
            // 审计需要完整的四次结果才能区分“自身不可重复”与“被临时路径掩盖的真实差异”。
            var dynamicRepeat = typedStable || auditSequence != 0
                ? WithTypedLowering(false, () => execute(caseDef))
                : null;
            AuditComparison(auditSequence, caseDef, typed, dynamic, typedRepeat, dynamicRepeat);
            if (!typedStable || dynamicRepeat is null || Describe(dynamicRepeat) != expected)
                return;
            throw new XunitException(
                $"IL 强类型特化与动态形态不一致：{caseDef.CaseId}\n--- 动态\n{expected}\n--- 特化\n{actual}\n--- 源码\n{caseDef.SourceCode}");
        }

        AuditComparison(auditSequence, caseDef, typed, dynamic, null, null);
        ReportLineDifference(caseDef, dynamic, typed);
    }

    /// <summary>
    /// 未进入 <see cref="Verify"/> 的执行：说明精确原因；被抑制但可安全重复的用例补做比较，只记录、不抛出。
    /// </summary>
    public static void AuditUnverified(ConformanceCase caseDef, ModeExecutionResult typed,
        Func<ConformanceCase, ModeExecutionResult> execute, long auditSequence)
    {
        if (auditSequence == 0) return;
        var exclusion = !IsEnabled ? "differential_disabled"
            : SideEffectCountedCases.Contains(caseDef.CaseId) ? "external_side_effect_count"
            : !IlCompilerOptions.TypedLoweringEnabled ? "ambient_dynamic"
            : null;
        if (exclusion is not null)
        {
            AuditExclusion(auditSequence, caseDef, exclusion);
            return;
        }

        var dynamic = WithTypedLowering(false, () => execute(caseDef));
        if (DescribePortable(dynamic) == DescribePortable(typed))
        {
            AuditComparison(auditSequence, caseDef, typed, dynamic, null, null);
            return;
        }

        AuditComparison(auditSequence, caseDef, typed, dynamic, execute(caseDef),
            WithTypedLowering(false, () => execute(caseDef)));
    }

    /// <summary>子进程 CLI 没有特化开关，只能如实记为未比较。</summary>
    public static void AuditOutOfProcess(ConformanceCase caseDef) =>
        AuditExclusion(BeginAudit(), caseDef, "out_of_process");

    /// <summary>可观察结果的规范文本；错误行列号单独记录，允许特化形态给出更准确的位置。</summary>
    public static string Describe(ModeExecutionResult result)
    {
        var globals = string.Join('\n', result.ObservedGlobals
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => $"{pair.Key}={pair.Value.ToDisplayString()}"));
        var files = string.Join('\n', result.ObservedFiles
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => $"{pair.Key}={pair.Value}"));
        var error = result.Diagnostic is { } diagnostic
            ? $"{diagnostic.Stage}|{diagnostic.ExceptionType}|{diagnostic.ErrorCode}|{StripPosition(diagnostic.Message)}"
            : "none";
        return $"status={result.Status}\nstdout={result.Stdout}\nglobals={globals}\nfiles={files}\nerror={error}";
    }

    /// <summary>把每次执行随机生成的工作区路径换成固定占位符，其余与 <see cref="Describe"/> 相同。</summary>
    private static string DescribePortable(ModeExecutionResult result) => Portable(Describe(result), result);

    private static readonly Regex VolatileStderr = new(
        @"^\x1b\[34m时间:\x1b\[0m [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}\r?\n\x1b\[34m请求ID:\x1b\[0m [0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}(?=\r?$)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    internal static string StableStderr(string text) => VolatileStderr.Replace(text, "#");

    private static string Portable(string text, ModeExecutionResult result) =>
        result.TempDirectoryPath is { Length: > 0 } directory
            ? text.Replace(directory, "<workspace>", StringComparison.Ordinal)
                .Replace(directory.Replace('\\', '/'), "<workspace>", StringComparison.Ordinal)
            : text;

    private static string StripPosition(string message) =>
        Regex.Replace(message, @"\(\d+:\d+\)|\b\d+:\d+(:\d+)?(\.\d+)?|[0-9a-f]{8}-[0-9a-f-]{27}", "#");

    private static void ReportLineDifference(ConformanceCase caseDef, ModeExecutionResult dynamic,
        ModeExecutionResult typed)
    {
        if (dynamic.Diagnostic is not { } before || typed.Diagnostic is not { } after) return;
        if (before.Line == after.Line && before.Column == after.Column) return;
        if (System.Environment.GetEnvironmentVariable(LineReportVariable) is not { Length: > 0 } path) return;
        lock (ReportLock)
        {
            File.AppendAllText(path,
                $"{caseDef.CaseId}\t{before.ErrorCode}\t{before.Line}:{before.Column}\t{after.Line}:{after.Column}\n");
        }
    }

    private static void AuditComparison(long sequence, ConformanceCase caseDef, ModeExecutionResult typed,
        ModeExecutionResult dynamic, ModeExecutionResult? typedRepeat, ModeExecutionResult? dynamicRepeat)
    {
        if (sequence == 0) return;
        var typedText = DescribePortable(typed);
        var dynamicText = DescribePortable(dynamic);
        var typedRepeatText = typedRepeat is null ? null : DescribePortable(typedRepeat);
        var dynamicRepeatText = dynamicRepeat is null ? null : DescribePortable(dynamicRepeat);
        var outcome = typedText == dynamicText ? "same"
            : typedRepeatText == typedText && dynamicRepeatText == dynamicText ? "different"
            : "nondeterministic";

        // 调用方已显式关闭特化时，两侧都是动态形态，不能算作一次开关比较。
        if (!IlCompilerOptions.TypedLoweringEnabled && outcome != "different")
        {
            AuditExclusion(sequence, caseDef, "ambient_dynamic");
            return;
        }

        var isSame = outcome == "same";
        WriteAudit(new
        {
            schema = AuditSchema,
            session = AuditSession,
            runId = EvidenceRecorder.RunId,
            sequence,
            caseId = caseDef.CaseId,
            mode = nameof(ExecutionMode.Il),
            outcome,
            reason = (string?)null,
            typedLowering = IlCompilerOptions.TypedLoweringEnabled,
            suppressed = SuppressForCurrentCase.Value,
            sourceDigest = Digest(caseDef.SourceCode),
            typedStatus = typed.Status.ToString(),
            dynamicStatus = dynamic.Status.ToString(),
            typedDigest = Digest(typedText),
            dynamicDigest = Digest(dynamicText),
            typedRepeatDigest = typedRepeatText is null ? null : Digest(typedRepeatText),
            dynamicRepeatDigest = dynamicRepeatText is null ? null : Digest(dynamicRepeatText),
            stderrSame = StableStderr(Portable(typed.Stderr, typed)) == StableStderr(Portable(dynamic.Stderr, dynamic)),
            typedPosition = Position(typed),
            dynamicPosition = Position(dynamic),
            cleanupSucceeded = typed.CleanupSucceeded && dynamic.CleanupSucceeded,
            typedText = isSame ? null : typedText,
            dynamicText = isSame ? null : dynamicText,
            typedRepeatText = isSame ? null : typedRepeatText,
            dynamicRepeatText = isSame ? null : dynamicRepeatText,
            typedStderr = Portable(typed.Stderr, typed),
            dynamicStderr = Portable(dynamic.Stderr, dynamic),
            testMethod = CurrentTestMethod(),
            testModule = TestModule,
            testAssembly = TestAssembly,
            compilerModule = CompilerModule,
            compilerAssembly = CompilerAssembly
        });
    }

    private static void AuditExclusion(long sequence, ConformanceCase caseDef, string reason)
    {
        if (sequence == 0) return;
        WriteAudit(new
        {
            schema = AuditSchema,
            session = AuditSession,
            runId = EvidenceRecorder.RunId,
            sequence,
            caseId = caseDef.CaseId,
            mode = nameof(ExecutionMode.Il),
            outcome = "excluded",
            reason,
            typedLowering = IlCompilerOptions.TypedLoweringEnabled,
            suppressed = SuppressForCurrentCase.Value,
            sourceDigest = Digest(caseDef.SourceCode),
            testMethod = CurrentTestMethod(),
            testModule = TestModule,
            testAssembly = TestAssembly,
            compilerModule = CompilerModule,
            compilerAssembly = CompilerAssembly
        });
    }

    private static string TestModule { get; } =
        typeof(TypedLoweringDifferential).Module.ModuleVersionId.ToString("N");

    private static string CompilerModule { get; } =
        typeof(RoslynIlCompiler).Module.ModuleVersionId.ToString("N");

    /// <summary>实际载入的程序集路径，用来区分输出目录中的同名副本。</summary>
    private static string TestAssembly { get; } = typeof(TypedLoweringDifferential).Assembly.Location;

    private static string CompilerAssembly { get; } = typeof(RoslynIlCompiler).Assembly.Location;

    /// <summary>
    /// 从调用栈找出发起本次执行的测试方法，用于与 TRX 对账；在后台线程中执行或栈帧被优化掉时返回 null，由核验脚本列为未归属。
    /// </summary>
    private static string? CurrentTestMethod()
    {
        foreach (var frame in new StackTrace(fNeedFileInfo: false).GetFrames())
        {
            if (frame.GetMethod() is not { DeclaringType: { } owner } method) continue;
            var name = SourceName(method.Name) ?? method.Name;
            // 状态机与闭包类型名形如 <Method>d__1、<>c__DisplayClass0_0，逐层还原到声明它们的类型。
            var type = owner;
            while (type.Name.StartsWith('<') && type.DeclaringType is { } outer)
            {
                name = SourceName(type.Name) ?? name;
                type = outer;
            }

            const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;
            if (type.Assembly == typeof(TypedLoweringDifferential).Assembly && type.GetMethods(declared).Any(candidate =>
                    candidate.Name == name && candidate.IsDefined(typeof(FactAttribute), inherit: true)))
                return $"{type.FullName}.{name}";
        }

        return null;
    }

    private static string? SourceName(string compilerName) =>
        Regex.Match(compilerName, @"^<+(\w+)>") is { Success: true } match ? match.Groups[1].Value : null;

    private static string? Position(ModeExecutionResult result) =>
        result.Diagnostic is { } diagnostic ? $"{diagnostic.Line}:{diagnostic.Column}" : null;

    private static string Digest(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void WriteAudit<T>(T record)
    {
        var line = JsonSerializer.Serialize(record) + "\n";
        lock (ReportLock)
        {
            File.AppendAllText(AuditPath!, line);
        }
    }
}
